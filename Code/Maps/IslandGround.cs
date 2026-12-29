using System;
using System.Text.Json.Serialization;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>
/// The ground of an island: a height for every metre, and what each square metre is made of. The game keeps it apart from the
/// collision meshes, which only add rocks, ruins and walls to it. This is what one walks on; the look comes from other files.
/// </summary>
[Title( "Island Ground" ), Category( "Hedgehog Engine 2" ), Icon( "landscape" )]
public sealed class IslandGround : Component, Component.ExecuteInEditor
{
	/// <summary>
	/// Metres along a side of the pieces the physics engine gets. In one piece it would be 16 million heights, and the frame
	/// that adds them would last for seconds.
	/// </summary>
	const int PieceSize = 512;

	/// <summary>The game's file: <c>mount://game/archive/name.heightfield</c>.</summary>
	[Property] public string Source { get; set; }

	/// <summary>The heights, once they are loaded.</summary>
	[JsonIgnore] internal HeightField Field { get; private set; }

	/// <summary>Puts the ground into a map that is being built. It becomes solid when the map is opened.</summary>
	internal static void Place( GameObject parent, string source, HeightField field )
	{
		var go = new GameObject( parent, true, "Ground" );
		go.Tags.Add( "world" );
		var ground = go.AddComponent<IslandGround>();
		(ground.Source, ground.Field) = (source, field);
	}

	protected override async Task OnLoad( LoadingContext context )
	{
		context.Title = "Loading the ground";
		var source = Source;
		var name = System.IO.Path.GetFileNameWithoutExtension( source );
		StageSteps.Begin( name, "making the ground solid" );
		Field = await GameTask.RunInThreadAsync( () => Read( source ) );
		if ( Field is not { } field || !GameObject.IsValid() ) return;
		for ( int z = 0; z < field.Depth - 1; z += PieceSize )
			for ( int x = 0; x < field.Width - 1; x += PieceSize )
			{
				int left = x, near = z;
				// Two thirds of the square an island lies in are sea.
				if ( await GameTask.RunInThreadAsync( () => IslandGroundPiece.Of( field, left, near, PieceSize ) ) is not { } piece ) continue;
				await GameTask.MainThread();
				if ( !GameObject.IsValid() ) return;
				var go = new GameObject( GameObject, true, $"{x}_{z}" ) { Flags = GameObjectFlags.Hidden | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
				go.Tags.Add( "world" );
				go.AddComponent<IslandGroundPiece>().Show( this, piece );
			}
		StageSteps.Begin( name, "the ground is solid" );
	}

	static HeightField Read( string source )
	{
		// mount://<game>/<archive>/<name>.heightfield
		var parts = source?.Split( '/' );
		if ( parts is not { Length: > 4 } || He2Mount.Find( parts[2] ) is not { } host ) return null;
		var name = parts[^1];
		try
		{
			var entry = host.Library.Get( string.Join( '/', parts[3..^1] ) )?.Find( name[..name.LastIndexOf( '.' )], "heightfield" );
			return entry is null ? null : HeightField.Read( entry.Read() );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{source}: {e.GetType().Name}: {e.Message}" );
			return null;
		}
	}

	/// <summary>The ground's height (world Z) at a point of the map, and how level it is there (1 = flat); null where it has none.</summary>
	internal (float Z, float Level)? At( float x, float y )
	{
		// s&box (x, y, z) is the game's (z, x, y).
		float east = y / He2Space.Scale, south = x / He2Space.Scale;
		if ( Field?.HeightAt( east, south ) is not { } height ) return null;
		float Slope( float dx, float dz ) =>
			(Field.HeightAt( east + dx, south + dz ) ?? height) - (Field.HeightAt( east - dx, south - dz ) ?? height);
		float a = Slope( 0.5f, 0 ), b = Slope( 0, 0.5f );
		return (height * He2Space.Scale, 1 / MathF.Sqrt( 1 + a * a + b * b ));
	}

	/// <summary>What the ground is made of where a trace hit it, in the game's words. False when the trace hit something else.</summary>
	internal static bool Read( SceneTraceResult trace, out CollisionSurface surface )
	{
		surface = default;
		if ( !trace.Hit || trace.GameObject?.Components.Get<IslandGroundPiece>() is not { } piece ) return false;
		if ( piece.Ground?.Field?.GroundAt( trace.HitPosition.y / He2Space.Scale, trace.HitPosition.x / He2Space.Scale ) is not { } made ) return false;
		surface = made.Surface;
		return true;
	}
}

/// <summary>One piece of an <see cref="IslandGround"/> as the physics engine sees it.</summary>
[Hide]
public sealed class IslandGroundPiece : Collider
{
	/// <summary>The heights and holes of a piece in the engine's order, and where it lies.</summary>
	internal sealed record Shape( ushort[] Heights, byte[] Holes, int SizeX, int SizeY, Vector3 Position, float Spacing, float Step, CollisionMaterial Material );

	Shape shape;

	[JsonIgnore] internal IslandGround Ground { get; private set; }

	public override bool IsConcave => true;

	/// <summary>Part of a height field, or null if there is no ground in it.</summary>
	internal static Shape Of( HeightField field, int left, int near, int size )
	{
		int sizeX = Math.Min( size, field.Width - 1 - left ) + 1, sizeZ = Math.Min( size, field.Depth - 1 - near ) + 1;
		var heights = new ushort[sizeX * sizeZ];
		var holes = new byte[sizeX * sizeZ];
		var made = new int[field.Grounds.Count];
		ushort last = 0;
		for ( int x = 0; x < sizeX; x++ )
			for ( int z = 0; z < sizeZ; z++ )
			{
				// The file runs along x first, the engine along its second side. A hole keeps the height beside it: its own would
				// be a peak a thousand metres high.
				var height = field.Heights[(near + z) * field.Width + left + x];
				heights[x * sizeZ + z] = last = height == HeightField.Hole ? last : height;
				bool ground = x < sizeX - 1 && z < sizeZ - 1 && field.IsGround( left + x, near + z );
				holes[x * sizeZ + z] = ground ? (byte)0 : (byte)255;
				if ( ground ) made[field.Cells[(near + z) * (field.Width - 1) + left + x]]++;
			}
		int most = Array.IndexOf( made, made.Max() );
		if ( made[most] == 0 ) return null;
		var at = new System.Numerics.Vector3( field.Origin.X + left * field.Spacing.X, 0, field.Origin.Y + near * field.Spacing.Y );
		return new( heights, holes, sizeX, sizeZ, He2Space.Position( at ), field.Spacing.X * He2Space.Scale, field.HeightStep * He2Space.Scale, field.Grounds[most].Surface.Material );
	}

	internal void Show( IslandGround ground, Shape piece )
	{
		(Ground, shape) = (ground, piece);
		// The engine's height field lies in its own X and Z with Y up.
		WorldTransform = new Transform( piece.Position, Rotation.From( 0, 90, 90 ) );
		// One surface for the whole piece, the commonest: the engine takes more only for its own terrain. The game's
		// characters ask IslandGround.Read instead, which knows every square metre.
		Surface = Surface.FindByName( CollisionModel.SurfaceName( piece.Material ) );
		RebuildImmediately();
	}

	protected override IEnumerable<PhysicsShape> CreatePhysicsShapes( PhysicsBody targetBody, Transform local )
	{
		if ( shape is null ) yield break;
		yield return targetBody.AddHeightFieldShape( shape.Heights, shape.Holes, shape.SizeX, shape.SizeY, shape.Spacing, shape.Step );
	}
}
