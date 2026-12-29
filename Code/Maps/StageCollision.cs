using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>What a piece of a stage's collision does.</summary>
public enum StageVolumeKind
{
	/// <summary>Ground and walls.</summary>
	Solid,
	/// <summary>Invisible walls that only hold characters back.</summary>
	Clip,
	Water,
	/// <summary>Touching it is a fall to death.</summary>
	Death,
	/// <summary>Touching it hurts.</summary>
	Damage,
	/// <summary>Only the camera bumps into it.</summary>
	Camera,
}

/// <summary>Places the collision of a stage's point clouds (<c>.pccol</c>), and the ground of an island (<c>.heightfield</c>).</summary>
sealed class StageCollision
{
	readonly record struct Placement( PointCloudInstance Instance, string Model, StageVolumeKind Kind );

	readonly StageBuild stage;
	readonly List<PacEntry> clouds;
	readonly List<Placement>[] placed;
	readonly PacEntry groundFile;
	readonly HeightField ground;

	/// <summary>The models to load before placing.</summary>
	public IEnumerable<string> Models => placed.SelectMany( p => p ).Select( p => p.Model );

	/// <summary>Reads the placements; any thread.</summary>
	public StageCollision( StageBuild stage )
	{
		this.stage = stage;
		groundFile = stage.OfExtension( "heightfield" ).FirstOrDefault();
		if ( groundFile is not null ) ground = stage.Read( groundFile, HeightField.Read );
		clouds = stage.OfExtension( "pccol" );
		// A row with ground of its own doesn't use that of the stage it borrows the scenery from.
		if ( stage.Archives.CollisionArchives is { Count: > 0 } own )
		{
			var archives = own.Select( stage.Host.Library.Get ).ToHashSet();
			clouds.RemoveAll( c => !archives.Contains( c.Archive ) );
		}
		placed = new List<Placement>[clouds.Count];
		var instances = clouds.Select( c => stage.Read( c, d => PointCloud.Read( d ) )?.Instances ?? [] ).ToList();
		var files = instances.SelectMany( i => i ).Select( i => i.ResourceName ).Distinct()
			.Select( n => (Name: n, File: LevelResources.ResolveCollision( n, file => stage.Find( file[..file.LastIndexOf( '.' )], LevelResources.CollisionExtension ) )) )
			.Where( f => f.File is not null && stage.Row.Uses( f.File.Name, LevelResources.CollisionExtension ) ).ToList();
		var kinds = new StageVolumeKind[files.Count][];
		Sandbox.Utility.Parallel.For( 0, files.Count, i => kinds[i] = stage.Read( files[i].File, d => CollisionModel.KindsOf( BulletMesh.Read( d ) ) ) ?? [] );

		var models = new Dictionary<string, List<(string Path, StageVolumeKind Kind)>>();
		for ( int i = 0; i < files.Count; i++ )
			models[files[i].Name] = kinds[i].Select( k => (stage.Host.Asset( CollisionModel.PathOf( files[i].File, k ) ), k) ).ToList();
		for ( int i = 0; i < clouds.Count; i++ )
		{
			placed[i] = new();
			foreach ( var instance in instances[i] )
				if ( models.TryGetValue( instance.ResourceName, out var parts ) )
					foreach ( var (path, kind) in parts ) placed[i].Add( new( instance, path, kind ) );
		}
	}

	public void Place()
	{
		var root = new GameObject( stage.Root, true, "Collision" );
		if ( ground is not null ) IslandGround.Place( root, stage.Host.Asset( MountPaths.Of( groundFile, ".heightfield" ) ), ground );
		for ( int i = 0; i < clouds.Count; i++ )
		{
			if ( placed[i].Count == 0 ) continue;
			var section = new GameObject( root, true, clouds[i].Name );
			foreach ( var (instance, path, kind) in placed[i] )
			{
				if ( stage.LoadedModel( path ) is not { } model ) continue;
				var go = new GameObject( section, true, instance.Name )
				{
					WorldTransform = He2Space.Transform( instance.Position, instance.Orientation, instance.Scale ),
				};
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
				if ( kind == StageVolumeKind.Solid )
				{
					go.Tags.Add( "world" );
					go.AddComponent<StageGround>().Source = path;
					continue;
				}
				go.Tags.Add( StageVolume.TagOf( kind ) );
				if ( kind == StageVolumeKind.Clip ) continue;
				collider.IsTrigger = true;
				go.AddComponent<StageVolume>().Kind = kind;
			}
		}
	}
}

public abstract partial class He2Mount
{
	void RegisterCollision( MountContext context )
	{
		foreach ( var pac in Library.Archives )
			foreach ( var entry in pac.OfExtension( LevelResources.CollisionExtension ) )
				context.Add( ResourceType.Model, CollisionModel.PathOf( entry, StageVolumeKind.Solid ), new CollisionModelLoader( entry, StageVolumeKind.Solid ) { Flags = ResourceFlags.DeveloperOnly } );
	}

	partial void ShutdownMaps()
	{
		CollisionModel.Forget();
		StagePicture.Forget();
	}
}

/// <summary>
/// A <c>.btmesh</c> as a model without a look: its solid parts. The other kinds are children of it
/// (<c>..._collision.vmdl/water.vmdl</c>), since only reading the file tells which there are.
/// </summary>
sealed class CollisionModelLoader( PacEntry entry, StageVolumeKind kind ) : ResourceLoader<He2Mount>
{
	protected override async Task<object> LoadAsync()
	{
		var (builder, surfaces) = await GameTask.RunInThreadAsync( () =>
		{
			var file = BulletMesh.Read( entry.Read() );
			// What the ground is made of is asked for in the middle of a game: worked out here, it costs no frame then.
			return (CollisionModel.Build( Path, file, kind ), kind == StageVolumeKind.Solid ? CollisionModel.Triangles( file, kind ).Faces.ToArray() : null);
		} );
		await GameTask.MainThread();
		if ( surfaces is not null ) CollisionModel.Keep( Path, surfaces );
		return builder.Create();
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
		return kind == StageVolumeKind.Solid && Enum.TryParse<StageVolumeKind>( name.Split( '.' )[0], true, out var child ) && child != kind
			? new CollisionModelLoader( entry, child ) : null;
	}
}

/// <summary>Turns the game's collision files into physics shapes.</summary>
static class CollisionModel
{
	public static string PathOf( PacEntry entry, StageVolumeKind kind )
	{
		var solid = MountPaths.Of( entry, "_collision.vmdl" );
		return kind == StageVolumeKind.Solid ? solid : $"{solid}/{kind.ToString().ToLowerInvariant()}.vmdl";
	}

	/// <summary>What a face does, or null when it does nothing here.</summary>
	static StageVolumeKind? KindOf( CollisionLayer layer, CollisionSurface surface ) => layer switch
	{
		CollisionLayer.Liquid => StageVolumeKind.Water,
		CollisionLayer.SolidThrough => StageVolumeKind.Clip,
		CollisionLayer.Camera => StageVolumeKind.Camera,
		CollisionLayer.Through => surface.Material switch
		{
			CollisionMaterial.Dead or CollisionMaterial.DeadAnydir => StageVolumeKind.Death,
			CollisionMaterial.Damage or CollisionMaterial.DamageThrough => StageVolumeKind.Damage,
			_ => null,
		},
		CollisionLayer.Solid or CollisionLayer.SolidOneway or CollisionLayer.SolidTiny or CollisionLayer.SolidDetail or CollisionLayer.SolidMesh or CollisionLayer.Land =>
			surface.Material == CollisionMaterial.Air ? StageVolumeKind.Clip : StageVolumeKind.Solid,
		_ => null,
	};

	public static StageVolumeKind[] KindsOf( BulletMesh file )
	{
		var kinds = new HashSet<StageVolumeKind>();
		void Add( StageVolumeKind? kind ) { if ( kind is { } k ) kinds.Add( k ); }
		foreach ( var shape in file.Shapes )
			for ( int i = 0; i < Math.Max( shape.FaceCount, shape.IsConvex ? 1 : 0 ); i++ ) Add( KindOf( shape.Layer, shape.SurfaceOf( i ) ) );
		foreach ( var primitive in file.Primitives ) Add( KindOf( primitive.Layer, primitive.Surface ) );
		return kinds.OrderBy( k => k ).ToArray();
	}

	public static ModelBuilder Build( string path, BulletMesh file, StageVolumeKind kind )
	{
		var builder = Model.Builder.WithName( path );
		var mesh = Triangles( file, kind );
		if ( mesh.Faces.Count > 0 )
		{
			var surfaces = new List<string>();
			var faces = new List<byte>( mesh.Faces.Count );
			foreach ( var face in mesh.Faces )
			{
				var name = SurfaceName( face.Material );
				int at = surfaces.IndexOf( name );
				if ( at < 0 ) { at = surfaces.Count; surfaces.Add( name ); }
				faces.Add( (byte)at );
			}
			foreach ( var name in surfaces ) builder.AddSurface( Surface.FindByName( name ) );
			builder.AddCollisionMesh( mesh.Vertices, mesh.Indices, faces );
		}
		foreach ( var shape in file.Shapes )
			if ( shape.IsConvex && KindOf( shape.Layer, shape.SurfaceOf( 0 ) ) == kind )
				builder.AddCollisionHull( shape.Vertices.Select( He2Space.Position ).ToList() );
		// Solid boxes are part of the mesh, where every face knows its surface. Areas are real volumes.
		if ( kind != StageVolumeKind.Solid )
			foreach ( var primitive in file.Primitives )
				if ( KindOf( primitive.Layer, primitive.Surface ) == kind ) AddVolume( builder, primitive );
		return builder;
	}

	static void AddVolume( ModelBuilder builder, BulletMeshPrimitive p )
	{
		var center = He2Space.Position( p.Position );
		var rotation = He2Space.Rotation( p.Rotation );
		switch ( p.Type )
		{
			case BulletPrimitiveType.Sphere:
				builder.AddCollisionSphere( p.Dimensions.X * He2Space.Scale, center );
				break;
			case BulletPrimitiveType.Box:
				builder.AddCollisionBox( He2Space.ScaleFactors( p.Dimensions ) * He2Space.Scale, center, rotation );
				break;
			default:
				builder.AddCollisionHull( Solid( p ).Points.Select( v => center + rotation * v ).ToList() );
				break;
		}
	}

	public sealed class Mesh
	{
		public readonly List<Vector3> Vertices = new();
		public readonly List<int> Indices = new();
		public readonly List<CollisionSurface> Faces = new();
	}

	/// <summary>Every face of one kind, in file order: shapes, then boxes and cylinders cut into triangles.</summary>
	public static Mesh Triangles( BulletMesh file, StageVolumeKind kind )
	{
		var result = new Mesh();
		foreach ( var shape in file.Shapes )
		{
			if ( shape.IsConvex ) continue;
			int first = result.Vertices.Count, before = result.Faces.Count;
			for ( int face = 0; face < shape.FaceCount; face++ )
			{
				var surface = shape.SurfaceOf( face );
				if ( KindOf( shape.Layer, surface ) != kind ) continue;
				for ( int k = 0; k < 3; k++ ) result.Indices.Add( first + shape.Indices[face * 3 + k] );
				result.Faces.Add( surface );
			}
			if ( result.Faces.Count > before ) result.Vertices.AddRange( shape.Vertices.Select( He2Space.Position ) );
		}
		if ( kind != StageVolumeKind.Solid ) return result;
		foreach ( var p in file.Primitives )
		{
			if ( KindOf( p.Layer, p.Surface ) != kind ) continue;
			var (points, triangles) = Solid( p );
			int first = result.Vertices.Count;
			var (center, rotation) = (He2Space.Position( p.Position ), He2Space.Rotation( p.Rotation ));
			result.Vertices.AddRange( points.Select( v => center + rotation * v ) );
			result.Indices.AddRange( triangles.Select( t => first + t ) );
			for ( int i = 0; i < triangles.Count; i += 3 ) result.Faces.Add( p.Surface );
		}
		return result;
	}

	/// <summary>A box, cylinder or ball as a closed prism around its own up axis, faces outwards.</summary>
	static (List<Vector3> Points, List<int> Triangles) Solid( BulletMeshPrimitive p )
	{
		var points = new List<Vector3>();
		var triangles = new List<int>();
		bool box = p.Type == BulletPrimitiveType.Box;
		int sides = box ? 4 : 16;
		// Rings from bottom to top; a ball gets several.
		var rings = p.Type == BulletPrimitiveType.Sphere ? Enumerable.Range( 0, 9 ).Select( i => -MathF.Cos( i * MathF.PI / 8 ) ).ToArray() : [-1f, 1f];
		foreach ( var height in rings )
			for ( int i = 0; i < sides; i++ )
			{
				float angle = (i + 0.5f) * MathF.Tau / sides, x = MathF.Cos( angle ), y = MathF.Sin( angle );
				var at = box ? new System.Numerics.Vector3( MathF.Sign( y ) * p.Dimensions.X, height * p.Dimensions.Y, MathF.Sign( x ) * p.Dimensions.Z )
					: p.Type == BulletPrimitiveType.Sphere ? new System.Numerics.Vector3( y * MathF.Sqrt( 1 - height * height ), height, x * MathF.Sqrt( 1 - height * height ) ) * p.Dimensions.X
					: new System.Numerics.Vector3( y * p.Dimensions.X, height * p.Dimensions.Y, x * p.Dimensions.X );
				points.Add( He2Space.Position( at ) );
			}
		int top = (rings.Length - 1) * sides;
		for ( int i = 1; i < sides - 1; i++ )
		{
			triangles.AddRange( [0, i + 1, i] );
			triangles.AddRange( [top, top + i, top + i + 1] );
		}
		for ( int ring = 0; ring < top; ring += sides )
			for ( int i = 0; i < sides; i++ )
			{
				int a = ring + i, b = ring + (i + 1) % sides;
				triangles.AddRange( [a, b, b + sides, a, b + sides, a + sides] );
			}
		return (points, triangles);
	}

	/// <summary>The engine's surface that sounds and behaves most like one of the game's.</summary>
	public static string SurfaceName( CollisionMaterial material ) => material switch
	{
		CollisionMaterial.Earth or CollisionMaterial.Sand or CollisionMaterial.Snow or CollisionMaterial.MudWater => "dirt",
		CollisionMaterial.Wood => "wood",
		CollisionMaterial.Grass or CollisionMaterial.Flower0 or CollisionMaterial.Flower1 or CollisionMaterial.Flower2
			or CollisionMaterial.Deadleaves or CollisionMaterial.DryGrass => "grass",
		CollisionMaterial.Iron => "metal",
		CollisionMaterial.Wiremesh => "metal.sheet",
		CollisionMaterial.Glass or CollisionMaterial.Ice => "glass",
		CollisionMaterial.Water or CollisionMaterial.Sea => "water",
		_ => "default",
	};

	static readonly Dictionary<string, CollisionSurface[]> faces = new();

	/// <summary>The game's surface of every triangle of a solid collision model, by its mount path. Kept once read.</summary>
	public static CollisionSurface[] FacesOf( string path )
	{
		if ( faces.TryGetValue( path, out var known ) ) return known;
		if ( path.StartsWith( "mount://" ) && path.Split( '/' ) is { Length: > 3 } parts && He2Mount.Find( parts[2] ) is { } host )
		{
			var name = parts[^1];
			var archive = host.Library.Get( string.Join( '/', parts[3..^1] ) );
			// Nothing is kept when there is no answer yet: the game may not be indexed.
			if ( archive?.Find( name[..^"_collision.vmdl".Length], LevelResources.CollisionExtension ) is { } entry )
				return faces[path] = Triangles( BulletMesh.Read( entry.Read() ), StageVolumeKind.Solid ).Faces.ToArray();
		}
		return [];
	}

	/// <summary>Remembers what a collision model's triangles are made of.</summary>
	public static void Keep( string path, CollisionSurface[] surfaces ) => faces[path] = surfaces;

	public static void Forget() => faces.Clear();
}
