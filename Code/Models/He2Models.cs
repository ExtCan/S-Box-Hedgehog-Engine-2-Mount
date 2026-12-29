using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Materials;
using HedgehogEngine2.Formats.Models;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	partial void RegisterModels( MountContext context )
	{
		foreach ( var pac in Library.Archives )
		{
			foreach ( var entry in pac.OfExtension( "model" ) )
				context.Add( ResourceType.Model, MountPaths.Of( entry, "" ), new He2ModelLoader( entry, "model" ) );
			foreach ( var entry in pac.OfExtension( "terrain-model" ) )
			{
				// Occluders and shadow casters have no look of their own.
				bool helper = entry.Name.Contains( "_occluder", StringComparison.OrdinalIgnoreCase ) || entry.Name.EndsWith( "_ins_shadow", StringComparison.OrdinalIgnoreCase );
				var path = MountPaths.Of( entry, pac.Find( entry.Name, "model" ) is null ? "" : "_terrain" );
				context.Add( ResourceType.Model, path, new He2ModelLoader( entry, "terrain-model" ) { Flags = helper ? ResourceFlags.DeveloperOnly : default } );
			}
		}
	}
}

/// <summary>A <c>.model</c> (characters, objects) or <c>.terrain-model</c> (scenery).</summary>
sealed class He2ModelLoader( PacEntry entry, string extension ) : ResourceLoader<He2Mount>
{
	/// <summary>
	/// Characters and enemies, whose bodies come apart into limbs. Everything else is one solid thing. The add-ons and the scenes
	/// keep theirs in archives of other names, but the models are still called the same way. Sonic Frontiers keeps the guardians
	/// of its islands in a folder of their own, and its fish with the fishing.
	/// </summary>
	bool IsCreature => entry.Name.StartsWith( "chr_", StringComparison.OrdinalIgnoreCase ) || entry.Name.StartsWith( "enm_", StringComparison.OrdinalIgnoreCase )
		|| entry.Archive.Key.Split( '/' ).Any( f => f.Equals( "character", StringComparison.OrdinalIgnoreCase )
		|| f.Equals( "enemy", StringComparison.OrdinalIgnoreCase ) || f.Equals( "boss", StringComparison.OrdinalIgnoreCase )
		|| f.Equals( "miniboss", StringComparison.OrdinalIgnoreCase ) || f.Equals( "fishing", StringComparison.OrdinalIgnoreCase ) );

	protected override async Task<object> LoadAsync()
	{
		// Not thrown on: the engine would hand the exception to everything that waits for the same model
		try { return await Make(); }
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			Log.Warning( $"{Path}: {e.GetType().Name}: {e.Message}" );
			return null;
		}
	}

	/// <summary>A part's material, or the plain one when the game's can't be read.</summary>
	async Task<Material> MaterialOf( He2Mount host, He2Part part )
	{
		try { return await host.LoadMaterial( entry.Archive, part.MaterialName, part.Slot ); }
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			Log.Warning( $"{Path}: material {part.MaterialName}: {e.GetType().Name}: {e.Message}" );
			return Material.Load( "materials/default.vmat" );
		}
	}

	async Task<object> Make()
	{
		var host = Host;
		bool creature = IsCreature;
		var (geometry, ragdoll, idle) = await GameTask.RunInThreadAsync( () =>
		{
			var read = He2Geometry.Read( entry, extension );
			read.Trim( host.Library, entry.Archive );
			return (read, creature ? He2Ragdoll.Of( read ) : null, He2StockClip.Of( host, entry, read ));
		} );
		var materials = await GameTask.WhenAll( geometry.Parts.Select( p => MaterialOf( host, p ) ) );
		var builder = await GameTask.RunInThreadAsync( () => He2Models.Build( Path, geometry, materials, ragdoll, idle ) );

		// Named resources are only safe to create on the main thread (see the texture loader).
		await GameTask.MainThread();
		return builder.Create();
	}
}

/// <summary>One vertex of any mesh of the game, in s&amp;box space.</summary>
struct He2Vertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 Uv;
	[VertexLayout.TexCoord( 1 )] public Vector2 Uv1;

	/// <summary>Uv sets 2 and 3, in the stream s&amp;box paints blend amounts into.</summary>
	[VertexLayout.TexCoord( 4 )] public Vector4 Uv23;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.BlendIndices] public Color32 Bones;
	[VertexLayout.BlendWeight] public Color32 Weights;
}

/// <summary>
/// A vertex without uv sets 2 and 3, which most scenery has no use for. The engine keeps a mesh's vertices three times over
/// (twice in memory, once on the graphics card), and a large stage has ten million. The bone data stays although scenery
/// has no bones: without it some of the game's surfaces draw with wrong colours.
/// </summary>
struct He2SceneryVertex( He2Vertex v )
{
	[VertexLayout.Position] public Vector3 Position = v.Position;
	[VertexLayout.Normal] public Vector3 Normal = v.Normal;
	[VertexLayout.Tangent] public Vector4 Tangent = v.Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 Uv = v.Uv;
	[VertexLayout.TexCoord( 1 )] public Vector2 Uv1 = v.Uv1;
	[VertexLayout.Color] public Color32 Color = v.Color;
	[VertexLayout.BlendIndices] public Color32 Bones = v.Bones;
	[VertexLayout.BlendWeight] public Color32 Weights = v.Weights;
}

/// <summary>The triangles of a model that share a material, mesh slot and visibility group.</summary>
sealed class He2Part
{
	/// <summary>Whether its vertices have bones or more than two sets of uvs.</summary>
	public bool IsRich;

	/// <summary>Whether <see cref="He2SceneryVertex"/> says all there is to say about its vertices.</summary>
	public bool IsTrimmed;

	public string Group;
	public string MaterialName;
	public MeshRenderSlot Slot;

	/// <summary>Level of detail: 0 is the finest.</summary>
	public int Lod;
	public readonly List<He2Vertex> Vertices = new();
	public readonly List<int> Indices = new();
	public BBox Bounds;
}

/// <summary>A bone of a model, in model space.</summary>
readonly record struct He2Bone( string Name, string Parent, Vector3 Position, Rotation Rotation );

/// <summary>A model with all its levels of detail, converted to s&amp;box space.</summary>
sealed class He2Geometry
{
	/// <summary>Vertices name their bones with a byte.</summary>
	const int MaxBones = 256;

	/// <summary>The engine has room for eight.</summary>
	const int MaxLods = 8;

	public readonly List<He2Part> Parts = new();
	public readonly List<He2Bone> Bones = new();
	public bool IsTerrain;

	/// <summary>For each level of detail, how small the model must get on screen (see <see cref="He2Lods"/>).</summary>
	public float[] LodDistances;

	public static He2Geometry Read( PacEntry entry, string extension )
	{
		var file = ModelFile.Read( entry.Read(), extension );
		var result = new He2Geometry { IsTerrain = file.Kind == ModelKind.TerrainModel };
		int[] boneOfNode = null;
		for ( int level = 0; level < Math.Min( file.Lods.Count, MaxLods ); level++ )
		{
			var lod = file.Lods[level];
			var decoded = new List<(MeshGroup Group, ModelMesh Mesh, MeshVertices Vertices)>();
			foreach ( var group in lod.Groups )
				foreach ( var mesh in group.Meshes )
					if ( mesh.VertexCount > 0 ) decoded.Add( (group, mesh, mesh.DecodeVertices()) );

			// A single node only places the model; more are a skeleton. Coarser levels hang on the finest one's.
			if ( level == 0 ) boneOfNode = lod.Nodes.Count > 1 ? result.AddBones( lod.Nodes, decoded.Select( d => d.Vertices ), entry.Archive.Version == "405" ) : null;
			else if ( result.Bones.Count > 0 ) boneOfNode = result.FindBones( lod.Nodes );

			var parts = new Dictionary<(string, string, MeshRenderSlot), He2Part>();
			foreach ( var (group, mesh, vertices) in decoded )
			{
				var slot = mesh.Slot switch
				{
					MeshSlot.Transparent => MeshRenderSlot.Transparent,
					MeshSlot.PunchThrough => MeshRenderSlot.PunchThrough,
					MeshSlot.Special => MeshRenderSlot.Special,
					_ => MeshRenderSlot.Opaque,
				};
				var key = (group.Name, mesh.MaterialName, slot);
				if ( !parts.TryGetValue( key, out var part ) )
				{
					parts[key] = part = new He2Part { Group = group.Name, MaterialName = mesh.MaterialName, Slot = slot, Lod = level };
					result.Parts.Add( part );
				}
				part.Add( mesh, vertices, boneOfNode );
			}
		}
		foreach ( var part in result.Parts ) part.Bounds = BBox.FromPoints( part.Vertices.Select( v => v.Position ) );
		result.Parts.RemoveAll( p => p.Indices.Count == 0 );
		result.LodDistances = He2Lods.Of( file, Math.Min( file.Lods.Count, MaxLods ) );
		return result;
	}

	/// <summary>
	/// Marks the parts that need neither bones nor uv sets 2 and 3. Where a material reads a set its mesh doesn't have (117
	/// meshes of the game), the first set stands in for it (see <see cref="He2Models.Add"/>), and the part stays whole.
	/// </summary>
	public void Trim( PacLibrary library, PacArchive near )
	{
		foreach ( var parts in Parts.Where( p => !p.IsRich ).GroupBy( p => p.MaterialName ) )
		{
			var material = string.IsNullOrEmpty( parts.Key ) ? null : library.Resolve( near, parts.Key, "material" );
			bool readsMore = material is not null && MaterialFile.Read( material.Read() ).Textures.Any( t => t.TexcoordIndex > 1 );
			foreach ( var part in parts ) part.IsTrimmed = !readsMore;
		}
	}

	/// <summary>The bone of each node of a coarser level, by name; a node the finest level lacks counts as its parent.</summary>
	int[] FindBones( IReadOnlyList<ModelNode> nodes )
	{
		var byName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < Bones.Count; i++ ) byName[Bones[i].Name] = i;
		var boneOfNode = new int[nodes.Count];
		for ( int i = 0; i < nodes.Count; i++ )
			boneOfNode[i] = byName.TryGetValue( nodes[i].Name ?? "", out int bone ) ? bone
				: nodes[i].Parent >= 0 && nodes[i].Parent < i ? boneOfNode[nodes[i].Parent] : 0;
		return boneOfNode;
	}

	/// <summary>
	/// Adds the skeleton and returns the bone each node became. Of one too big for byte indices some are left out; a node left out
	/// counts as its nearest kept ancestor.
	/// </summary>
	int[] AddBones( IReadOnlyList<ModelNode> nodes, IEnumerable<MeshVertices> meshes, bool firstOnes )
	{
		var keep = new bool[nodes.Count];
		if ( nodes.Count <= MaxBones ) Array.Fill( keep, true );
		else if ( !firstOnes ) keep = Choose( nodes, meshes );
		else
		{
			// The three models this big of Shadow Generations: the first bones that vertices hang on.
			foreach ( var vertices in meshes )
			{
				if ( vertices.BoneIndices is null ) continue;
				for ( int i = 0; i < vertices.BoneIndices.Length; i++ )
					if ( vertices.BoneWeights[i] > 0 ) keep[vertices.BoneIndices[i]] = true;
			}
			int used = keep.Count( k => k );
			for ( int i = 0; i < nodes.Count && used < MaxBones; i++ )
				for ( int p = keep[i] ? nodes[i].Parent : -1; p >= 0 && !keep[p] && used < MaxBones; p = nodes[p].Parent, used++ )
					keep[p] = true;
		}

		var boneOfNode = new int[nodes.Count];
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < nodes.Count; i++ )
		{
			int parent = nodes[i].Parent;
			int parentBone = parent >= 0 && parent < i ? boneOfNode[parent] : -1;
			if ( !keep[i] || Bones.Count >= MaxBones )
			{
				boneOfNode[i] = parentBone;
				continue;
			}
			var name = string.IsNullOrEmpty( nodes[i].Name ) ? $"node{i}" : nodes[i].Name;
			if ( !names.Add( name ) ) names.Add( name = $"{name}_{i}" );
			var bind = He2Space.Transform( nodes[i].Bind );
			boneOfNode[i] = Bones.Count;
			Bones.Add( new He2Bone( name, parentBone >= 0 ? Bones[parentBone].Name : null, bind.Position, bind.Rotation ) );
		}
		// What has no kept ancestor either stays with the first bone.
		for ( int i = 0; i < boneOfNode.Length; i++ ) boneOfNode[i] = Math.Max( boneOfNode[i], 0 );
		return boneOfNode;
	}

	/// <summary>
	/// The bones to keep of a skeleton too big for byte indices: all that vertices hang on, with their ancestors, less as many
	/// ends as there are too many. Ends with little on them go first, above all those of long rows: a skirt or a tentacle still
	/// bends without its last bit.
	/// </summary>
	static bool[] Choose( IReadOnlyList<ModelNode> nodes, IEnumerable<MeshVertices> meshes )
	{
		var load = new float[nodes.Count];
		foreach ( var vertices in meshes )
			for ( int i = 0; i < (vertices.BoneIndices?.Length ?? 0); i++ ) load[vertices.BoneIndices[i]] += vertices.BoneWeights[i];

		var keep = new bool[nodes.Count];
		var children = new int[nodes.Count];
		for ( int i = 0; i < nodes.Count; i++ )
			for ( int n = load[i] > 0 ? i : -1; n >= 0 && !keep[n]; n = nodes[n].Parent )
			{
				keep[n] = true;
				if ( nodes[n].Parent >= 0 ) children[nodes[n].Parent]++;
			}

		// How many bones hang one below the other down to this one, without a fork.
		int Row( int bone )
		{
			int length = 1;
			for ( int p = nodes[bone].Parent; p >= 0 && children[p] == 1 && length < nodes.Count; p = nodes[p].Parent ) length++;
			return length;
		}

		for ( int count = keep.Count( k => k ); count > MaxBones; count-- )
		{
			int end = Enumerable.Range( 0, nodes.Count ).Where( i => keep[i] && children[i] == 0 && nodes[i].Parent >= 0 ).DefaultIfEmpty( -1 ).MinBy( i => i < 0 ? 0 : load[i] / Row( i ) );
			if ( end < 0 ) break;
			keep[end] = false;
			children[nodes[end].Parent]--;
			load[nodes[end].Parent] += load[end];
		}
		return keep;
	}
}

static class He2Models
{
	/// <summary>Everything a model is made of, ready to create on the main thread. Safe on any thread.</summary>
	public static ModelBuilder Build( string name, He2Geometry geometry, Material[] materials, He2Ragdoll ragdoll = null, He2StockClip idle = null )
	{
		var builder = Model.Builder.WithName( name );
		foreach ( var bone in geometry.Bones )
			builder.AddBone( bone.Name, bone.Position, bone.Rotation, bone.Parent );

		// A mesh added without a level shows at every distance, which is what a model with one level needs.
		int lods = geometry.LodDistances?.Length ?? 1;
		for ( int i = 0; lods > 1 && i < lods; i++ ) builder.WithLodDistance( i, geometry.LodDistances[i] );

		// Parts the game shows and hides by name become body groups of two choices, one of them empty. The engine starts with
		// the choice added first and has room for 64 in a model.
		var switchable = geometry.Parts.Select( p => p.Group ).Where( g => !string.IsNullOrEmpty( g ) ).Distinct().Take( 32 ).ToHashSet();
		var hidden = switchable.Where( g => StartsHidden( g, switchable ) ).ToHashSet();
		foreach ( var group in hidden ) builder.AddMesh( Nothing( materials[0] ), group, 0 );

		for ( int i = 0; i < geometry.Parts.Count; i++ )
		{
			var part = geometry.Parts[i];
			var mesh = new Mesh( part.MaterialName, materials[i] ) { Bounds = part.Bounds };
			if ( part.IsTrimmed ) mesh.CreateVertexBuffer( part.Vertices.Count, part.Vertices.ConvertAll( v => new He2SceneryVertex( v ) ) );
			else mesh.CreateVertexBuffer( part.Vertices.Count, part.Vertices );
			mesh.CreateIndexBuffer( part.Indices.Count, part.Indices );

			bool grouped = switchable.Contains( part.Group );
			int choice = grouped && hidden.Contains( part.Group ) ? 1 : 0;
			if ( lods > 1 && grouped ) builder.AddMesh( mesh, part.Lod, part.Group, choice );
			else if ( lods > 1 ) builder.AddMesh( mesh, part.Lod );
			else if ( grouped ) builder.AddMesh( mesh, part.Group, choice );
			else builder.AddMesh( mesh );
		}
		foreach ( var group in switchable.Where( g => !hidden.Contains( g ) ) ) builder.AddMesh( Nothing( materials[0] ), group, 1 );

		if ( ragdoll is not null ) ragdoll.AddTo( builder );
		else if ( !geometry.IsTerrain && He2Hull.Of( geometry ) is { } hull ) builder.AddCollisionHull( hull );
		idle?.AddTo( builder );
		return builder;
	}

	/// <summary>
	/// Shut eyelids, the mouth for the other side of the face, wreckage and motion blur wait until the game needs them.
	/// Rouge has one mouth only, and it is called the right one: a right mouth waits when there is a left one too.
	/// So do the other faces, eyes and teeth of some characters of Sonic Frontiers, as its visibility animations start. Sage's
	/// blue eyes lie over her red ones, and her materials are those of the times when they are hidden.
	/// </summary>
	public static bool StartsHidden( string group, IEnumerable<string> all ) =>
		HiddenAtFirst.Any( word => group.Contains( word, StringComparison.OrdinalIgnoreCase ) )
		|| group.Contains( "mouthR", StringComparison.OrdinalIgnoreCase ) && all.Any( g => g.Contains( "mouthL", StringComparison.OrdinalIgnoreCase ) );

	static readonly string[] HiddenAtFirst = ["eyelid", "_brk", "break", "blur", "eye_mesh_blue", "Eye_circles", "Eye_gray", "Teeth_beast", "Surprise", "Smile", "Face_B", "Face_C", "timeball_fall", "Mesh_Open"];

	/// <summary>A mesh too small to see, for the empty choice of a body group.</summary>
	static Mesh Nothing( Material material )
	{
		var mesh = new Mesh( "nothing", material ) { Bounds = BBox.FromPositionAndSize( 0, 0 ) };
		var vertex = new He2Vertex { Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ), Weights = new Color32( 255, 0, 0, 0 ) };
		mesh.CreateVertexBuffer( 3, new List<He2Vertex> { vertex, vertex, vertex } );
		mesh.CreateIndexBuffer( 3, new List<int> { 0, 1, 2 } );
		return mesh;
	}

	/// <summary>Adds a mesh of the game to a part, converting space, winding and vertex data.</summary>
	public static void Add( this He2Part part, ModelMesh mesh, MeshVertices source, int[] boneOfNode )
	{
		int first = part.Vertices.Count;
		part.IsRich |= boneOfNode is not null || source.TexCoord( 2 ) is not null;
		var signs = source.Tangents is null ? null : source.BinormalSigns();
		var uv0 = source.TexCoord( 0 );
		var uv1 = source.TexCoord( 1 ) ?? uv0;
		var uv2 = source.TexCoord( 2 ) ?? uv0;
		var uv3 = source.TexCoord( 3 ) ?? uv0;
		// Float colours are animation data for vertex textures, not paint.
		var colors = source.ColorFormat == VertexFormat.Float4 ? null : source.Colors;

		for ( int i = 0; i < source.Count; i++ )
		{
			var normal = source.Normals is null ? Vector3.Up : He2Space.Direction( source.Normals[i] ).Normal;
			var tangent = source.Tangents is null ? Vector3.Cross( normal, MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal : He2Space.Direction( source.Tangents[i] ).Normal;
			var vertex = new He2Vertex
			{
				Position = He2Space.Position( source.Positions[i] ),
				Normal = normal,
				// The engine builds the second tangent as cross( tangent, normal ) * w, the game as cross( normal, tangent ) * sign.
				Tangent = new Vector4( tangent, signs is null ? -1 : -signs[i] ),
				Color = colors is null ? Color32.White : ToColor( colors[i] ),
			};
			if ( uv0 is not null )
			{
				vertex.Uv = uv0[i];
				vertex.Uv1 = uv1[i];
				vertex.Uv23 = new Vector4( uv2[i].X, uv2[i].Y, uv3[i].X, uv3[i].Y );
			}
			if ( boneOfNode is not null ) Weigh( ref vertex, source, i, boneOfNode );
			else vertex.Weights = new Color32( 255, 0, 0, 0 );
			part.Vertices.Add( vertex );
		}

		// The game's front faces run clockwise, s&box's counter-clockwise.
		var triangles = mesh.GetTriangles();
		for ( int i = 0; i < triangles.Length; i += 3 )
		{
			part.Indices.Add( first + triangles[i] );
			part.Indices.Add( first + triangles[i + 2] );
			part.Indices.Add( first + triangles[i + 1] );
		}
	}

	static Color32 ToColor( System.Numerics.Vector4 c ) => new( Unit( c.X ), Unit( c.Y ), Unit( c.Z ), Unit( c.W ) );

	static byte Unit( float v ) => (byte)Math.Clamp( v * 255f + 0.5f, 0, 255 );

	/// <summary>Keeps a vertex's four strongest bones, their weights scaled to add up to exactly 255.</summary>
	static void Weigh( ref He2Vertex vertex, MeshVertices source, int index, int[] boneOfNode )
	{
		int count = source.InfluenceCount;
		if ( count == 0 || source.BoneIndices is null )
		{
			vertex.Weights = new Color32( 255, 0, 0, 0 );
			return;
		}

		Span<int> bones = stackalloc int[4];
		Span<float> weights = stackalloc float[4];
		for ( int k = 0; k < count; k++ )
		{
			float weight = source.BoneWeights[index * count + k];
			if ( weight <= 0 ) continue;
			int bone = boneOfNode[source.BoneIndices[index * count + k]];
			int at = 0;
			while ( at < 4 && weights[at] >= weight ) at++;
			if ( at == 4 ) continue;
			for ( int m = 3; m > at; m-- ) (bones[m], weights[m]) = (bones[m - 1], weights[m - 1]);
			(bones[at], weights[at]) = (bone, weight);
		}

		float total = weights[0] + weights[1] + weights[2] + weights[3];
		if ( total <= 0 )
		{
			vertex.Bones = new Color32( (byte)boneOfNode[source.BoneIndices[index * count]], 0, 0, 0 );
			vertex.Weights = new Color32( 255, 0, 0, 0 );
			return;
		}
		int b = (int)(weights[1] / total * 255f + 0.5f), c = (int)(weights[2] / total * 255f + 0.5f), d = (int)(weights[3] / total * 255f + 0.5f);
		vertex.Bones = new Color32( (byte)bones[0], (byte)bones[1], (byte)bones[2], (byte)bones[3] );
		vertex.Weights = new Color32( (byte)(255 - b - c - d), (byte)b, (byte)c, (byte)d );
	}
}

/// <summary>A simple convex shape around a prop, for physics and for clicking on it.</summary>
static class He2Hull
{
	/// <summary>The outermost points of a model in evenly spread directions, or null for a model without volume.</summary>
	public static List<Vector3> Of( He2Geometry geometry )
	{
		const int Directions = 48;
		var best = new float[Directions];
		var points = new Vector3[Directions];
		var directions = new Vector3[Directions];
		for ( int i = 0; i < Directions; i++ )
		{
			// Points on a sphere along a golden-angle spiral.
			float z = 1 - (2f * i + 1) / Directions, angle = i * 2.3999632f, r = MathF.Sqrt( 1 - z * z );
			directions[i] = new Vector3( r * MathF.Cos( angle ), r * MathF.Sin( angle ), z );
			best[i] = float.MinValue;
		}

		foreach ( var part in geometry.Parts.Where( p => p.Lod == 0 ) )
			foreach ( var vertex in part.Vertices )
				for ( int i = 0; i < Directions; i++ )
				{
					float reach = Vector3.Dot( vertex.Position, directions[i] );
					if ( reach > best[i] ) (best[i], points[i]) = (reach, vertex.Position);
				}

		var hull = points.Distinct().ToList();
		var size = hull.Count < 4 ? Vector3.Zero : BBox.FromPoints( hull ).Size;
		return MathF.Min( size.x, MathF.Min( size.y, size.z ) ) > 0.1f ? hull : null;
	}
}
