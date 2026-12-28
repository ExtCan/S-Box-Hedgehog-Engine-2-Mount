namespace HedgehogEngine2.Formats.Models;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Render slot of a mesh inside its <see cref="MeshGroup"/> (notes/model.md 4.3): opaque = depth write, no alpha;
/// transparent = alpha-blended and sorted (the material's blend mode picks normal/additive...); punch-through =
/// alpha-tested with the material's threshold; special = a named extra slot (never used in SxSG).
/// </summary>
public enum MeshSlot
{
	Opaque,
	Transparent,
	PunchThrough,
	Special,
}

/// <summary>How a mesh's index buffer is stored: the resource's <c>Topology</c> node is 3 for lists; no node means strips.</summary>
public enum IndexTopology
{
	/// <summary>Three indices per triangle (every SxSG and Frontiers resource).</summary>
	TriangleList,
	/// <summary>A D3D strip with 0xFFFF restarts (Forces-era resources without a Topology node).</summary>
	TriangleStrip,
}

/// <summary>
/// A texture unit of a mesh: the texture type (<c>diffuse</c>, <c>specular</c>, <c>normal</c>...) and the UV set it used
/// when the model was exported. This is a copy of the material's list made at export time (it matches the
/// <c>.material</c> in 1,779 of 1,791 meshes); bind textures from the material, not from these.
/// </summary>
public sealed class TextureUnit
{
	public string Name { get; }
	public int TexCoordIndex { get; }

	public TextureUnit( string name, int texCoordIndex )
	{
		Name = name;
		TexCoordIndex = texCoordIndex;
	}

	public override string ToString() => $"{Name}:{TexCoordIndex}";
}

/// <summary>
/// One mesh of a <see cref="ModelLod"/> (Mirage Mesh, 0x2C bytes): material name, u16 big-endian index buffer, one
/// interleaved big-endian vertex buffer described by <see cref="Elements"/>, the bone palette (blend index -> model node
/// index; u8 entries in data version 5, u16 in version 6) and texture units.
/// <para>
/// Winding: triangles are kept as the file stores them, which is <b>clockwise when seen from the front</b> (D3D). An
/// engine that treats counter-clockwise as front (s&amp;box) must emit each triangle as (a, c, b).
/// </para>
/// <para>
/// The mesh keeps a reference to the bytes it was read from: <see cref="DecodeVertices"/> and <see cref="VertexData"/>
/// read them, so that buffer must not be modified. Nothing is cached, so concurrent calls are safe.
/// </para>
/// </summary>
public sealed class ModelMesh
{
	readonly byte[] data;
	readonly int vertexStart;

	internal ModelMesh( MeshSlot slot, string specialSlotName, string materialName, IndexTopology topology, ushort[] indices,
		int vertexCount, int vertexStride, byte[] data, int vertexStart, VertexElement[] elements, int[] bonePalette,
		TextureUnit[] textureUnits )
	{
		Slot = slot;
		SpecialSlotName = specialSlotName;
		MaterialName = materialName;
		Topology = topology;
		Indices = indices;
		VertexCount = vertexCount;
		VertexStride = vertexStride;
		this.data = data;
		this.vertexStart = vertexStart;
		Elements = elements;
		BonePalette = bonePalette;
		TextureUnits = textureUnits;
	}

	public MeshSlot Slot { get; }

	/// <summary>Name of the special slot for <see cref="MeshSlot.Special"/> meshes, otherwise null.</summary>
	public string SpecialSlotName { get; }

	/// <summary>Material file name without extension (<c>chr_shadow_fur</c> -> <c>chr_shadow_fur.material</c>, resolved near the model's archive).</summary>
	public string MaterialName { get; }

	public IndexTopology Topology { get; }

	/// <summary>The index buffer exactly as stored (a list, or a strip with 0xFFFF restarts). See <see cref="GetTriangles"/>.</summary>
	public ushort[] Indices { get; }

	public int VertexCount { get; }

	/// <summary>Bytes per vertex.</summary>
	public int VertexStride { get; }

	/// <summary>The vertex declaration in file order (terminator excluded).</summary>
	public IReadOnlyList<VertexElement> Elements { get; }

	/// <summary>Blend index -> model node index (<see cref="ModelLod.Nodes"/>). Terrain meshes have the single entry [0] and no nodes.</summary>
	public int[] BonePalette { get; }

	public IReadOnlyList<TextureUnit> TextureUnits { get; }

	/// <summary>The raw interleaved vertex buffer (<see cref="VertexCount"/> x <see cref="VertexStride"/> bytes, big-endian values).</summary>
	public ReadOnlySpan<byte> VertexData => data.AsSpan( vertexStart, VertexCount * VertexStride );

	/// <summary>The element with this usage and usage index, or null.</summary>
	public VertexElement? FindElement( VertexUsage usage, int usageIndex = 0 )
	{
		foreach ( var element in Elements )
			if ( element.Usage == usage && element.UsageIndex == usageIndex ) return element;
		return null;
	}

	/// <summary>True if the mesh has blend indices (every .model mesh in SxSG does, even rigid ones; terrain meshes don't).</summary>
	public bool IsSkinned => FindElement( VertexUsage.BlendIndices ) != null;

	/// <summary>Decodes every vertex attribute into plain arrays (see <see cref="MeshVertices"/>). Allocates new arrays per call.</summary>
	public MeshVertices DecodeVertices() => MeshVertices.Decode( this );

	/// <summary>
	/// Decodes one element of every vertex with <see cref="VertexCodec.Decode"/>: natural component order, no colour
	/// swizzle, no palette mapping. For inspection and tests; renderers want <see cref="DecodeVertices"/>.
	/// </summary>
	public Vector4[] DecodeElement( VertexElement element )
	{
		MeshVertices.CheckElement( this, element );
		var result = new Vector4[VertexCount];
		var buffer = VertexData;
		int size = VertexCodec.SizeOf( element.Format );
		for ( int i = 0; i < result.Length; i++ )
			result[i] = VertexCodec.Decode( element.Format, buffer.Slice( i * VertexStride + element.Offset, size ) );
		return result;
	}

	/// <summary>
	/// The triangles as a list of vertex indices, three per triangle, in the file's winding (clockwise front; emit (a, c, b)
	/// for counter-clockwise engines). Strips are expanded with 0xFFFF restarts, odd triangles swapped so every triangle
	/// keeps the strip's winding. Degenerate triangles (a repeated index) are dropped in both topologies. Throws
	/// <see cref="InvalidDataException"/> if an index is outside the vertex buffer or a list is not a multiple of 3.
	/// </summary>
	public int[] GetTriangles()
	{
		var indices = Indices;
		var result = new List<int>( Topology == IndexTopology.TriangleList ? indices.Length : indices.Length * 3 );
		if ( Topology == IndexTopology.TriangleList )
		{
			if ( indices.Length % 3 != 0 )
				throw new InvalidDataException( $"{MaterialName}: triangle list has {indices.Length} indices, not a multiple of 3" );
			for ( int i = 0; i < indices.Length; i += 3 )
				Add( result, indices[i], indices[i + 1], indices[i + 2] );
		}
		else
		{
			int run = 0;
			for ( int i = 0; i < indices.Length; i++ )
			{
				if ( indices[i] == 0xFFFF )
				{
					run = 0;
					continue;
				}
				if ( ++run < 3 ) continue;
				// The k-th triangle of a run (k = run - 3) is (i-2, i-1, i) for even k and (i-1, i-2, i) for odd k.
				if ( (run & 1) == 1 ) Add( result, indices[i - 2], indices[i - 1], indices[i] );
				else Add( result, indices[i - 1], indices[i - 2], indices[i] );
			}
		}
		return result.ToArray();
	}

	void Add( List<int> triangles, int a, int b, int c )
	{
		if ( a >= VertexCount || b >= VertexCount || c >= VertexCount )
			throw new InvalidDataException( $"{MaterialName}: triangle ({a}, {b}, {c}) indexes past {VertexCount} vertices" );
		if ( a == b || b == c || a == c ) return;
		triangles.Add( a );
		triangles.Add( b );
		triangles.Add( c );
	}

	public override string ToString() => $"{Slot} {MaterialName} ({VertexCount} vertices, {Indices.Length} indices)";
}

/// <summary>
/// A Mirage MeshGroup (0x28 bytes + inline name): per slot a mesh list (opaque, transparent, punch-through), the special
/// slots, then the group name. Group 0 is the default group (name ""); named groups (<c>Mesh_Eyelid_vis</c>,
/// <c>Mesh_MouthR_vis</c>...) are visibility groups the game toggles from code or vis-anims; each also exists as a node
/// under the <c>mesh</c> node. Map them to body groups.
/// </summary>
public sealed class MeshGroup
{
	internal MeshGroup( string name, ModelMesh[] meshes, string[] specialSlotNames )
	{
		Name = name;
		Meshes = meshes;
		SpecialSlotNames = specialSlotNames;
		Opaque = Array.FindAll( meshes, m => m.Slot == MeshSlot.Opaque );
		Transparent = Array.FindAll( meshes, m => m.Slot == MeshSlot.Transparent );
		PunchThrough = Array.FindAll( meshes, m => m.Slot == MeshSlot.PunchThrough );
		Special = Array.FindAll( meshes, m => m.Slot == MeshSlot.Special );
	}

	/// <summary>"" for the default group.</summary>
	public string Name { get; }

	/// <summary>Every mesh in file order: opaque, transparent, punch-through, then the special slots.</summary>
	public IReadOnlyList<ModelMesh> Meshes { get; }

	public IReadOnlyList<ModelMesh> Opaque { get; }
	public IReadOnlyList<ModelMesh> Transparent { get; }
	public IReadOnlyList<ModelMesh> PunchThrough { get; }
	public IReadOnlyList<ModelMesh> Special { get; }

	/// <summary>Names of the special slots in file order (empty in SxSG).</summary>
	public IReadOnlyList<string> SpecialSlotNames { get; }

	public override string ToString() => $"group '{Name}' ({Meshes.Count} meshes)";
}
