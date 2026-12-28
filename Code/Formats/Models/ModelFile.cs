namespace HedgehogEngine2.Formats.Models;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

/// <summary>Which root layout a resource uses; decided by the file extension.</summary>
public enum ModelKind
{
	/// <summary><c>.model</c>: mesh groups, morph models, nodes with inverse bind matrices, bounds.</summary>
	Model,
	/// <summary><c>.terrain-model</c>: mesh groups, name, flags; no nodes; vertices in world space.</summary>
	TerrainModel,
}

/// <summary>
/// A <c>.model</c> or <c>.terrain-model</c> file (notes/model.md): either a NEDARCV1 Needle archive with a lodinfo block
/// and one resource per LOD, or a single classic sample-chunk resource. Both are read through
/// <see cref="MirageContainer"/>, which normalises offsets. Data versions 5 and 6 are supported (all of SxSG).
/// <para>
/// Everything is in HE2 space: metres, Y-up, right-handed, characters face +Z. Triangles keep the file's clockwise-front
/// winding (see <see cref="ModelMesh.GetTriangles"/>). The object is immutable and holds no caches, so it can be shared
/// between threads; vertex decoding happens on demand per mesh.
/// </para>
/// </summary>
public sealed class ModelFile
{
	ModelFile( ModelKind kind, bool isNeedleArchive, NeedleLodInfo lodInfo, ModelLod[] lods )
	{
		Kind = kind;
		IsNeedleArchive = isNeedleArchive;
		LodInfo = lodInfo;
		Lods = lods;
	}

	public ModelKind Kind { get; }

	/// <summary>True for NEDARCV1 files (LODs); false for classic single-resource files.</summary>
	public bool IsNeedleArchive { get; }

	/// <summary>The NEDLDIV1 block of a Needle archive (cascade levels per LOD; 31 = last), or null.</summary>
	public NeedleLodInfo LodInfo { get; }

	/// <summary>One entry per LOD, most detailed first. Classic files have exactly one.</summary>
	public IReadOnlyList<ModelLod> Lods { get; }

	/// <summary>The cascade level of a LOD from <see cref="LodInfo"/>, or -1 if there is none.</summary>
	public int CascadeLevel( int lod ) => LodInfo != null && lod >= 0 && lod < LodInfo.CascadeLevels.Length ? LodInfo.CascadeLevels[lod] : -1;

	/// <summary>The kind for an extension (<c>model</c> or <c>terrain-model</c>, with or without the dot), or null.</summary>
	public static ModelKind? KindOf( string extension )
	{
		var ext = extension?.TrimStart( '.' );
		if ( string.Equals( ext, "model", StringComparison.OrdinalIgnoreCase ) ) return ModelKind.Model;
		if ( string.Equals( ext, "terrain-model", StringComparison.OrdinalIgnoreCase ) ) return ModelKind.TerrainModel;
		return null;
	}

	/// <summary>Reads a file whose extension is <c>model</c> or <c>terrain-model</c>.</summary>
	public static ModelFile Read( byte[] data, string extension ) =>
		Read( data, KindOf( extension ) ?? throw new ArgumentException( $"'{extension}' is not a model extension", nameof( extension ) ) );

	/// <summary>
	/// Parses the container and every LOD's structure (groups, meshes, nodes, parameters). Vertex data is not decoded
	/// here; the meshes reference <paramref name="data"/> (classic files) or a patched copy (Needle archives).
	/// </summary>
	public static ModelFile Read( byte[] data, ModelKind kind )
	{
		var container = MirageContainer.Read( data );
		var lods = new ModelLod[container.Lods.Count];
		for ( int i = 0; i < lods.Length; i++ ) lods[i] = ModelLod.Read( container.Lods[i], kind, i );
		return new ModelFile( kind, container.IsNeedleArchive, container.LodInfo, lods );
	}
}

/// <summary>
/// A node of a <c>.model</c>: parent index (-1 for the root; parents always come first) and name. Node 0 is the model
/// root (named like the file, <c>chr_shadow</c> or <c>chr_shadow_lv1</c>), followed by the animation skeleton
/// (<c>Reference</c>, <c>Hips</c>...; same order as the .skl.pxd, map animation bones by name) and helper nodes
/// (<c>mesh</c>, <c>Mesh_*</c> visibility nodes with identity transforms).
/// </summary>
public sealed class ModelNode
{
	internal ModelNode( int index, int parent, string name, Matrix4x4 inverseBind )
	{
		Index = index;
		Parent = parent;
		Name = name;
		InverseBind = inverseBind;
		HasBind = Matrix4x4.Invert( inverseBind, out var bind );
		Bind = HasBind ? bind : Matrix4x4.Identity;
	}

	public int Index { get; }
	public int Parent { get; }
	public string Name { get; }

	/// <summary>
	/// Model space -> node space, in System.Numerics' row-vector convention (translation in M41..M43). The file stores the
	/// transpose (row-major with the translation in the 4th column, for column vectors); <see cref="BigEndianReader.Matrix(int)"/>
	/// converts it. SxSG bind matrices carry no scale.
	/// </summary>
	public Matrix4x4 InverseBind { get; }

	/// <summary>The node's bind transform in model space (node -> model): the inverse of <see cref="InverseBind"/>, same convention.</summary>
	public Matrix4x4 Bind { get; }

	/// <summary>False if <see cref="InverseBind"/> is singular (then <see cref="Bind"/> is the identity). Never false in SxSG.</summary>
	public bool HasBind { get; }

	public override string ToString() => $"{Index} {Name} (parent {Parent})";
}

/// <summary>
/// The SCA parameters of one node (<c>Model/NodesExt/NodePrms[value = node index]/SCAParam/&lt;leaf&gt;</c>): 8-character
/// leaf names with u32 values. Node 0 usually carries <c>ShadowCa</c> = 1 (casts shadows) and <c>ShadowRe</c> = 1
/// (receives shadows); others <c>GIOcclus</c>, <c>TerrainB</c>, <c>ColorMas</c>, <c>DisableC</c> (do not render, still
/// cast shadows), <c>RenderPa</c> (render pass 1..6), <c>Peepable</c>, <c>CyberMas</c>, <c>CPUOcclu</c>,
/// <c>GPUOcclu</c>, <c>RenderCa</c>, <c>TrRLRPre</c> (meanings from HEIO, unverified). A terrain model has one entry,
/// node 0.
/// </summary>
public sealed class NodeParameters
{
	internal NodeParameters( int nodeIndex, IReadOnlyDictionary<string, uint> values )
	{
		NodeIndex = nodeIndex;
		Values = values;
	}

	public int NodeIndex { get; }

	/// <summary>Leaf name -> raw u32 value (some engines store float bits in these; SxSG model leaves are small integers).</summary>
	public IReadOnlyDictionary<string, uint> Values { get; }

	/// <summary>The value of a leaf, or <paramref name="fallback"/> if absent.</summary>
	public uint Get( string name, uint fallback = 0 ) => Values.TryGetValue( name, out var value ) ? value : fallback;

	public override string ToString() => $"node {NodeIndex}: {string.Join( ", ", Values )}";
}

/// <summary>
/// One Mirage model resource: a classic file's only resource, or one LOD of a Needle archive. Layout (data versions
/// 5 and 6; <c>ptr</c> = u32 offset from the origin; version 6 differs only in u16 bone palette entries):
/// <code>
/// .model          +0x00 u32 groupCount  +0x04 ptr ptr[] MeshGroup  +0x08 u32 morphCount  +0x0C ptr morphs
///                 +0x10 u32 nodeCount   +0x14 ptr ptr[] {s32 parent, ptr name}  +0x18 ptr float[nodeCount][16]
///                 +0x1C ptr float[6] bounds (minX, maxX, minY, maxY, minZ, maxZ)
/// .terrain-model  +0x00 u32 groupCount  +0x04 ptr ptr[] MeshGroup  +0x08 ptr name  +0x0C u32 flags
/// MeshGroup       {u32 count, ptr ptr[] Mesh} x 3 (opaque, transparent, punch-through), u32 specialCount,
///                 ptr names[], ptr counts[], ptr meshes[][] (0xFFFFFFFF when empty), char[] name (inline)
/// Mesh (0x2C)     ptr material, u32 indexCount, ptr u16[], u32 vertexCount, u32 stride, ptr vertices,
///                 ptr VertexElement[], u32 boneCount, ptr palette, u32 textureUnitCount, ptr ptr[] {ptr name, u8 uv}
/// </code>
/// The node tree supplies the topology (<c>Topology</c> = 3: lists; absent: strips), the SCA parameters
/// (<c>NodesExt</c>) and optional user bounds (<c>UserAABB</c> = 1 with an <c>AABBVal</c> leaf of two float4).
/// Every pointer the parser follows must be listed in the resource's offset table, which catches layout mistakes.
/// </summary>
public sealed class ModelLod
{
	/// <summary>Sanity limits for counts (the largest SxSG values are 921 nodes and 241 palette entries).</summary>
	const int MaxGroups = 4096, MaxMeshes = 65536, MaxNodes = 65536, MaxIndices = 1 << 26, MaxVertices = 1 << 24;

	ModelLod() { }

	/// <summary>LOD number, 0 = most detailed.</summary>
	public int Index { get; private set; }
	public ModelKind Kind { get; private set; }

	/// <summary>Model data version (the Contexts node): 5, or 6 for u16 bone palettes.</summary>
	public uint Version { get; private set; }

	public IndexTopology Topology { get; private set; }
	public IReadOnlyList<MeshGroup> Groups { get; private set; }

	/// <summary>The node list (empty for terrain models).</summary>
	public IReadOnlyList<ModelNode> Nodes { get; private set; }

	/// <summary>Number of morph models (0 in all of SxSG; a non-zero count is rejected with <see cref="NotSupportedException"/>).</summary>
	public int MorphModelCount { get; private set; }

	/// <summary>True if the model stores bounds (.model only).</summary>
	public bool HasBounds { get; private set; }
	public Vector3 BoundsMin { get; private set; }
	public Vector3 BoundsMax { get; private set; }

	/// <summary>Terrain model name (e.g. <c>w01a10_area1_start</c>), or null for .model.</summary>
	public string TerrainName { get; private set; }

	/// <summary>Terrain model flags (bit 0 = instanced per HEIO; 0 in every SxSG file).</summary>
	public uint TerrainFlags { get; private set; }

	/// <summary>The <c>UserAABB</c> node value (1 = use <see cref="UserBoundsMin"/>/<see cref="UserBoundsMax"/>).</summary>
	public uint UserAabb { get; private set; }

	/// <summary>True if an <c>AABBVal</c> leaf is present.</summary>
	public bool HasUserBounds { get; private set; }

	/// <summary>The <c>AABBVal</c> float4 minimum and maximum as stored (xyz = bounds).</summary>
	public Vector4 UserBoundsMin { get; private set; }
	public Vector4 UserBoundsMax { get; private set; }

	/// <summary>SCA parameters in file order (one entry per node for models, one for node 0 in terrain models).</summary>
	public IReadOnlyList<NodeParameters> NodeParameters { get; private set; }

	/// <summary>The underlying resource (node tree, offset table, buffer).</summary>
	public MirageResource Resource { get; private set; }

	/// <summary>Pointer fields the parser followed; equals the offset table size when the layout was fully understood.</summary>
	public int PointerFieldsRead { get; private set; }

	/// <summary>The model's name: node 0 for models, the stored name for terrain models.</summary>
	public string Name => Kind == ModelKind.TerrainModel ? TerrainName : Nodes.Count > 0 ? Nodes[0].Name : null;

	/// <summary>Every mesh of every group, in group order.</summary>
	public IEnumerable<ModelMesh> Meshes
	{
		get
		{
			foreach ( var group in Groups )
				foreach ( var mesh in group.Meshes )
					yield return mesh;
		}
	}

	/// <summary>Index of the node with this name, or -1.</summary>
	public int FindNode( string name )
	{
		for ( int i = 0; i < Nodes.Count; i++ )
			if ( Nodes[i].Name == name ) return i;
		return -1;
	}

	/// <summary>The SCA parameters of a node, or null.</summary>
	public NodeParameters ParametersOf( int nodeIndex )
	{
		foreach ( var p in NodeParameters )
			if ( p.NodeIndex == nodeIndex ) return p;
		return null;
	}

	public override string ToString() => $"LOD {Index} {Name} v{Version} ({Groups.Count} groups, {Nodes.Count} nodes)";

	internal static ModelLod Read( MirageResource resource, ModelKind kind, int index )
	{
		if ( resource.Kind != MirageKind.SampleChunk )
			throw new NotSupportedException( "legacy (pre sample-chunk) model resources are not supported" );
		uint version = resource.Version;
		if ( version != 5 && version != 6 )
			throw new NotSupportedException( $"model data version {version} is not supported (5 and 6 are)" );

		var topologyNode = resource.FindNode( "Topology" );
		IndexTopology topology;
		if ( topologyNode == null ) topology = IndexTopology.TriangleStrip;
		else if ( topologyNode.Value == 3 ) topology = IndexTopology.TriangleList;
		else throw new NotSupportedException( $"Topology node value {topologyNode.Value} is not supported (3 = triangle list)" );

		var lod = new ModelLod { Index = index, Kind = kind, Version = version, Topology = topology, Resource = resource };
		var p = new Parser( resource );
		int d = resource.DataStart;

		int groupCount = p.Count( d, MaxGroups, "mesh group count" );
		int groupTable = p.Ptr( d + 4, "mesh group table", groupCount * 4L );
		var groups = new MeshGroup[groupCount];
		for ( int i = 0; i < groupCount; i++ )
			groups[i] = ReadGroup( p, p.Ptr( groupTable + 4 * i, "mesh group", 0x28 ), version, topology );
		lod.Groups = groups;

		if ( kind == ModelKind.TerrainModel )
		{
			p.Need( d, 16, "terrain model root" );
			lod.TerrainName = p.String( d + 8, "terrain name" );
			lod.TerrainFlags = p.U32( d + 12 );
			lod.Nodes = Array.Empty<ModelNode>();
		}
		else
		{
			p.Need( d, 32, "model root" );
			lod.MorphModelCount = p.Count( d + 8, MaxMeshes, "morph model count" );
			p.Ptr( d + 12, "morph model table", lod.MorphModelCount * 4L );
			if ( lod.MorphModelCount > 0 )
				throw new NotSupportedException( $"{lod.MorphModelCount} morph models: morph models are not supported (SxSG has none)" );

			int nodeCount = p.Count( d + 16, MaxNodes, "node count" );
			int nodeTable = p.Ptr( d + 20, "node table", nodeCount * 4L );
			int matrices = p.Ptr( d + 24, "matrices", nodeCount * 64L );
			var reader = resource.Reader();
			var nodes = new ModelNode[nodeCount];
			for ( int i = 0; i < nodeCount; i++ )
			{
				int node = p.Ptr( nodeTable + 4 * i, "node", 8 );
				int parent = reader.I32( node );
				if ( parent < -1 || parent >= i ) throw new InvalidDataException( $"node {i} has parent {parent}" );
				nodes[i] = new ModelNode( i, parent, p.String( node + 4, "node name" ), reader.Matrix( matrices + 64 * i ) );
			}
			lod.Nodes = nodes;

			int bounds = p.Ptr( d + 28, "bounds", 24 );
			if ( bounds >= 0 )
			{
				lod.HasBounds = true;
				lod.BoundsMin = new Vector3( reader.F32( bounds ), reader.F32( bounds + 8 ), reader.F32( bounds + 16 ) );
				lod.BoundsMax = new Vector3( reader.F32( bounds + 4 ), reader.F32( bounds + 12 ), reader.F32( bounds + 20 ) );
			}
		}

		lod.NodeParameters = ReadNodeParameters( resource );
		var userAabb = resource.FindNode( "UserAABB" );
		lod.UserAabb = userAabb?.Value ?? 0;
		var aabb = resource.FindNode( "AABBVal" );
		if ( aabb != null )
		{
			if ( !aabb.IsLeaf || aabb.PayloadSize < 32 ) throw new InvalidDataException( $"AABBVal node has a {aabb.PayloadSize}-byte payload" );
			var reader = resource.Reader();
			lod.HasUserBounds = true;
			lod.UserBoundsMin = reader.Vec4( aabb.PayloadStart );
			lod.UserBoundsMax = reader.Vec4( aabb.PayloadStart + 16 );
		}
		lod.PointerFieldsRead = p.PointersRead;
		return lod;
	}

	static MeshGroup ReadGroup( Parser p, int at, uint version, IndexTopology topology )
	{
		var meshes = new List<ModelMesh>();
		for ( int slot = 0; slot < 3; slot++ )
		{
			int count = p.Count( at + 8 * slot, MaxMeshes, "mesh count" );
			int table = p.Ptr( at + 8 * slot + 4, "mesh table", count * 4L );
			for ( int i = 0; i < count; i++ )
				meshes.Add( ReadMesh( p, p.Ptr( table + 4 * i, "mesh", 0x2C ), version, topology, (MeshSlot)slot, null ) );
		}

		// Special slots: an empty one stores 0xFFFFFFFF in its three pointers (not in the offset table), so they are only read when used.
		int specialCount = p.Count( at + 24, MaxMeshes, "special slot count" );
		var specialNames = new string[specialCount];
		if ( specialCount > 0 )
		{
			int names = p.Ptr( at + 28, "special slot names", specialCount * 4L );
			int counts = p.Ptr( at + 32, "special slot counts", specialCount * 4L );
			int tables = p.Ptr( at + 36, "special slot meshes", specialCount * 4L );
			for ( int j = 0; j < specialCount; j++ )
			{
				specialNames[j] = p.String( names + 4 * j, "special slot name" );
				int count = p.Count( p.Ptr( counts + 4 * j, "special slot count", 4 ), MaxMeshes, "special mesh count" );
				int table = p.Ptr( tables + 4 * j, "special mesh table", count * 4L );
				for ( int i = 0; i < count; i++ )
					meshes.Add( ReadMesh( p, p.Ptr( table + 4 * i, "mesh", 0x2C ), version, topology, MeshSlot.Special, specialNames[j] ) );
			}
		}
		return new MeshGroup( p.CString( at + 0x28, "group name" ), meshes.ToArray(), specialNames );
	}

	static ModelMesh ReadMesh( Parser p, int at, uint version, IndexTopology topology, MeshSlot slot, string specialName )
	{
		var reader = p.Reader;
		string material = p.String( at, "material name" );
		int indexCount = p.Count( at + 4, MaxIndices, "index count" );
		int indexData = p.Ptr( at + 8, "indices", indexCount * 2L );
		int vertexCount = p.Count( at + 12, MaxVertices, "vertex count" );
		int stride = p.Count( at + 16, 1024, "vertex stride" );
		int vertexData = p.Ptr( at + 20, "vertices", (long)vertexCount * stride );
		int elementData = p.Ptr( at + 24, "vertex elements", 12 );
		int boneCount = p.Count( at + 28, MaxNodes, "bone palette size" );
		int paletteData = p.Ptr( at + 32, "bone palette", boneCount * (version >= 6 ? 2L : 1L) );
		int textureCount = p.Count( at + 36, 256, "texture unit count" );
		int textureData = p.Ptr( at + 40, "texture units", textureCount * 4L );

		var indices = new ushort[indexCount];
		for ( int i = 0; i < indexCount; i++ ) indices[i] = reader.U16( indexData + 2 * i );

		var elements = new List<VertexElement>();
		if ( elementData >= 0 )
		{
			for ( int e = elementData; ; e += 12 )
			{
				p.Need( e, 12, "vertex element" );
				var format = (VertexFormat)reader.U32( e + 4 );
				if ( format == VertexFormat.Unused ) break;
				if ( elements.Count >= 64 ) throw new InvalidDataException( $"{material}: vertex declaration has no terminator" );
				elements.Add( new VertexElement
				{
					Stream = reader.U16( e ),
					Offset = reader.U16( e + 2 ),
					Format = format,
					Method = reader.U8( e + 8 ),
					Usage = (VertexUsage)reader.U8( e + 9 ),
					UsageIndex = reader.U8( e + 10 ),
				} );
			}
		}

		var palette = new int[boneCount];
		for ( int i = 0; i < boneCount; i++ )
			palette[i] = version >= 6 ? reader.U16( paletteData + 2 * i ) : reader.U8( paletteData + i );

		var textures = new TextureUnit[textureCount];
		for ( int i = 0; i < textureCount; i++ )
		{
			int unit = p.Ptr( textureData + 4 * i, "texture unit", 5 );
			textures[i] = new TextureUnit( p.String( unit, "texture unit name" ), reader.U8( unit + 4 ) );
		}

		if ( vertexCount > 0 && vertexData < 0 ) throw new InvalidDataException( $"{material}: {vertexCount} vertices but no vertex data" );
		return new ModelMesh( slot, specialName, material, topology, indices, vertexCount, stride, reader.Data,
			Math.Max( vertexData, 0 ), elements.ToArray(), palette, textures );
	}

	static NodeParameters[] ReadNodeParameters( MirageResource resource )
	{
		var ext = resource.FindNode( "NodesExt" );
		if ( ext == null ) return Array.Empty<NodeParameters>();
		var list = new List<NodeParameters>( ext.Children.Count );
		foreach ( var node in ext.Children )
		{
			if ( node.Name != "NodePrms" ) continue;
			var values = new Dictionary<string, uint>( StringComparer.Ordinal );
			foreach ( var group in node.Children )
			{
				if ( group.Name != "SCAParam" ) continue;
				foreach ( var leaf in group.Children ) values[leaf.Name] = leaf.Value;
			}
			list.Add( new NodeParameters( (int)node.Value, values ) );
		}
		return list.ToArray();
	}

	/// <summary>Bounds-checked reads over one resource: every followed pointer must be in the offset table and in range.</summary>
	sealed class Parser
	{
		public readonly BigEndianReader Reader;
		readonly int start, end, origin;
		public int PointersRead;

		public Parser( MirageResource resource )
		{
			Reader = resource.Reader();
			start = resource.Start;
			end = resource.Start + resource.Length;
			origin = resource.Origin;
		}

		public void Need( long at, long size, string what )
		{
			if ( at < start || size < 0 || at + size > end )
				throw new InvalidDataException( $"{what} at 0x{at - start:X} (+{size}) is outside the {end - start}-byte resource" );
		}

		public uint U32( int at )
		{
			Need( at, 4, "u32" );
			return Reader.U32( at );
		}

		public int Count( int at, int max, string what )
		{
			uint value = U32( at );
			if ( value > (uint)max ) throw new InvalidDataException( $"{what} {value} at 0x{at - start:X} is implausible" );
			return (int)value;
		}

		/// <summary>
		/// Follows the pointer at <paramref name="field"/>: -1 for a null (zero, not in the offset table), otherwise the
		/// absolute target, checked to hold <paramref name="size"/> bytes.
		/// </summary>
		public int Ptr( int field, string what, long size )
		{
			Need( field, 4, what );
			uint value = Reader.U32( field );
			bool listed = Reader.IsOffsetField( field );
			if ( value == 0 && !listed ) return -1;
			if ( !listed ) throw new InvalidDataException( $"{what} pointer at 0x{field - start:X} (0x{value:X}) is not in the offset table" );
			long target = origin + (long)value;
			Need( target, size, what );
			PointersRead++;
			return (int)target;
		}

		/// <summary>The string a pointer field points at, or null.</summary>
		public string String( int field, string what )
		{
			int at = Ptr( field, what, 1 );
			return at < 0 ? null : CString( at, what );
		}

		/// <summary>A NUL-terminated ASCII string inside the resource.</summary>
		public string CString( int at, string what )
		{
			Need( at, 1, what );
			int nul = Array.IndexOf( Reader.Data, (byte)0, at, end - at );
			if ( nul < 0 ) throw new InvalidDataException( $"{what} at 0x{at - start:X} is not terminated" );
			return Encoding.ASCII.GetString( Reader.Data, at, nul - at );
		}
	}
}
