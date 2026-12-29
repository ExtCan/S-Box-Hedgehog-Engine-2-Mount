namespace HedgehogEngine2.Formats.Models;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.IO;
using System.Numerics;

/// <summary>
/// The decoded vertices of one <see cref="ModelMesh"/> as plain arrays in HE2 space: metres, Y-up, right-handed,
/// characters facing +Z (convert to s&amp;box in the glue). Attributes a mesh does not have are null. Conventions:
/// <list type="bullet">
/// <item>Normals, tangents and binormals are DEC3N (signed 10-bit / 511) as decoded, not renormalised. Almost all are
/// unit length within the 10-bit precision, but SxSG also stores zero vectors (of 73,827,991 vertices: 17,165 normals,
/// 133,607 tangents, 145,372 binormals) and a few hundred longer ones (up to 1.19), so normalise with a fallback.
/// The game's shaders rebuild the binormal as normalize(cross(N, T) * sign) with sign = sign(dot(B, cross(N, T))):
/// see <see cref="BinormalSigns"/>.</item>
/// <item>UVs are D3D style (origin top-left, V down) and may tile or exceed [0, 1]. A cliff of Sonic Frontiers stores
/// "not a number" on ten vertices; graphics cards look up texel 0 for that, so it reads as 0 here.</item>
/// <item>Colours are RGBA. UBYTE4N colours are stored A, B, G, R (a big-endian word with red in the low byte) and are
/// swizzled here; a FLOAT4 colour (<see cref="ColorFormat"/>) is vertex-animation-texture data, kept as stored.</item>
/// <item>Skinning: each BLENDINDICES/BLENDWEIGHT pair adds its components as influences (4 per pair; one SxSG mesh has a
/// second pair, so 8). Index k pairs with weight k in natural byte order. Indices are mapped through the bone palette to
/// model node indices. Weights are divided by their sum (raw UBYTE4N sums are 251..255 of 255); a vertex whose weights
/// are all 0 gets weight 1 on influence 0 (the engine rebuilds w0 = 1 - (w1 + w2 + w3)). Unused influences keep weight 0
/// and whatever index the file stores. A blend index outside the palette is accepted only on a zero-weight influence and then maps to
/// palette entry 0 (SxSG: <c>cmn_obj_swingreel</c> LOD 0-1, a one-node prop, stores index 255 with all weights 0, so
/// its vertices end up fully on palette entry 0 = the root node); a weighted one throws. Every influence is kept:
/// choosing the largest 4 is up to the caller.</item>
/// </list>
/// Elements the decoder does not understand (unknown formats, usages other than the ones above, a second stream)
/// throw <see cref="NotSupportedException"/>, so nothing is dropped silently.
/// </summary>
public sealed class MeshVertices
{
	/// <summary>Highest UV set index + 1 accepted (SxSG uses TEXCOORD0..3).</summary>
	public const int MaxTexCoordSets = 8;

	public int Count { get; private set; }

	/// <summary>POSITION0 (metres).</summary>
	public Vector3[] Positions { get; private set; }

	/// <summary>NORMAL0.</summary>
	public Vector3[] Normals { get; private set; }

	/// <summary>TANGENT0 / BINORMAL0.</summary>
	public Vector3[] Tangents { get; private set; }
	public Vector3[] Binormals { get; private set; }

	/// <summary>TANGENT1 / BINORMAL1: a second tangent frame (materials with <c>enable_multi_tangent_space</c>; 211 SxSG meshes).</summary>
	public Vector3[] Tangents1 { get; private set; }
	public Vector3[] Binormals1 { get; private set; }

	/// <summary>UV sets by TEXCOORD index (length = highest index + 1; entries are null for sets the mesh lacks).</summary>
	public Vector2[][] TexCoords { get; private set; }

	/// <summary>COLOR0 as RGBA (see the class notes), or null.</summary>
	public Vector4[] Colors { get; private set; }

	/// <summary>Storage format of <see cref="Colors"/> (<see cref="VertexFormat.Float4"/> = VAT data, not a colour).</summary>
	public VertexFormat ColorFormat { get; private set; }

	/// <summary>Influences per vertex: 0 (no blend data, e.g. terrain), 4, or 8.</summary>
	public int InfluenceCount { get; private set; }

	/// <summary>Model node index per influence: vertex v, influence k at [v * InfluenceCount + k]. Empty without blend data.</summary>
	public int[] BoneIndices { get; private set; }

	/// <summary>Weight per influence, summing to 1 per vertex (same layout as <see cref="BoneIndices"/>).</summary>
	public float[] BoneWeights { get; private set; }

	/// <summary>The UV set with this TEXCOORD index, or null.</summary>
	public Vector2[] TexCoord( int set ) => set >= 0 && set < TexCoords.Length ? TexCoords[set] : null;

	/// <summary>
	/// Per vertex +1 or -1: sign(dot(B, cross(N, T))) of tangent frame <paramref name="set"/> (0 or 1), what the game's
	/// vertex shader passes on to rebuild the binormal (+1 when the dot is 0). Null if the mesh lacks that frame.
	/// </summary>
	public float[] BinormalSigns( int set = 0 )
	{
		var tangents = set == 0 ? Tangents : Tangents1;
		var binormals = set == 0 ? Binormals : Binormals1;
		if ( Normals == null || tangents == null || binormals == null ) return null;
		var signs = new float[Count];
		for ( int i = 0; i < signs.Length; i++ )
			signs[i] = Vector3.Dot( binormals[i], Vector3.Cross( Normals[i], tangents[i] ) ) < 0 ? -1f : 1f;
		return signs;
	}

	internal static MeshVertices Decode( ModelMesh mesh )
	{
		int count = mesh.VertexCount;
		var result = new MeshVertices
		{
			Count = count,
			TexCoords = Array.Empty<Vector2[]>(),
			BoneIndices = Array.Empty<int>(),
			BoneWeights = Array.Empty<float>(),
		};
		var texCoords = new Vector2[MaxTexCoordSets][];
		int texCoordSets = 0;
		VertexElement? indices0 = null, indices1 = null, weights0 = null, weights1 = null;
		var seen = new bool[14 * MaxTexCoordSets];

		foreach ( var e in mesh.Elements )
		{
			CheckElement( mesh, e );
			int usageIndex = e.UsageIndex;
			if ( (int)e.Usage < 14 && usageIndex < MaxTexCoordSets )
			{
				ref bool flag = ref seen[(int)e.Usage * MaxTexCoordSets + usageIndex];
				if ( flag ) throw new InvalidDataException( $"{mesh.MaterialName}: vertex element {e} appears twice" );
				flag = true;
			}

			switch ( e.Usage )
			{
				case VertexUsage.Position when usageIndex == 0:
					result.Positions = DecodeVector3( mesh, e );
					break;
				case VertexUsage.Normal when usageIndex == 0:
					result.Normals = DecodeVector3( mesh, e );
					break;
				case VertexUsage.Tangent when usageIndex == 0:
					result.Tangents = DecodeVector3( mesh, e );
					break;
				case VertexUsage.Tangent when usageIndex == 1:
					result.Tangents1 = DecodeVector3( mesh, e );
					break;
				case VertexUsage.Binormal when usageIndex == 0:
					result.Binormals = DecodeVector3( mesh, e );
					break;
				case VertexUsage.Binormal when usageIndex == 1:
					result.Binormals1 = DecodeVector3( mesh, e );
					break;
				case VertexUsage.TexCoord when usageIndex < MaxTexCoordSets:
					texCoords[usageIndex] = DecodeVector2( mesh, e );
					texCoordSets = Math.Max( texCoordSets, usageIndex + 1 );
					break;
				case VertexUsage.Color when usageIndex == 0:
					result.Colors = DecodeColor( mesh, e );
					result.ColorFormat = e.Format;
					break;
				case VertexUsage.BlendIndices when usageIndex <= 1:
					if ( !VertexCodec.IsInteger( e.Format ) )
						throw new NotSupportedException( $"{mesh.MaterialName}: blend indices in non-integer format ({e})" );
					if ( usageIndex == 0 ) indices0 = e; else indices1 = e;
					break;
				case VertexUsage.BlendWeight when usageIndex <= 1:
					if ( usageIndex == 0 ) weights0 = e; else weights1 = e;
					break;
				default:
					throw new NotSupportedException( $"{mesh.MaterialName}: vertex element {e} is not supported" );
			}
		}

		if ( count > 0 && result.Positions == null ) throw new InvalidDataException( $"{mesh.MaterialName}: mesh has no POSITION0" );
		if ( texCoordSets > 0 ) result.TexCoords = texCoords.AsSpan( 0, texCoordSets ).ToArray();
		if ( indices1 != null && indices0 == null ) throw new NotSupportedException( $"{mesh.MaterialName}: BLENDINDICES1 without BLENDINDICES0" );
		if ( weights0 != null && indices0 == null || weights1 != null && indices1 == null )
			throw new NotSupportedException( $"{mesh.MaterialName}: blend weights without blend indices" );
		if ( indices0 != null ) DecodeSkin( mesh, result, indices0.Value, weights0, indices1, weights1 );
		return result;
	}

	/// <summary>Throws unless the element can be decoded from this mesh's single vertex stream.</summary>
	internal static void CheckElement( ModelMesh mesh, VertexElement e )
	{
		if ( !VertexCodec.IsKnown( e.Format ) )
			throw new NotSupportedException( $"{mesh.MaterialName}: vertex element {e} has an unknown format 0x{(uint)e.Format:X}" );
		if ( e.Stream != 0 || e.Method != 0 )
			throw new NotSupportedException( $"{mesh.MaterialName}: vertex element {e} uses stream {e.Stream} / method {e.Method}" );
		if ( e.Offset + VertexCodec.SizeOf( e.Format ) > mesh.VertexStride )
			throw new InvalidDataException( $"{mesh.MaterialName}: vertex element {e} does not fit the {mesh.VertexStride}-byte stride" );
	}

	static Vector3[] DecodeVector3( ModelMesh mesh, VertexElement e )
	{
		var data = mesh.VertexData;
		int stride = mesh.VertexStride, size = VertexCodec.SizeOf( e.Format );
		var result = new Vector3[mesh.VertexCount];
		for ( int i = 0; i < result.Length; i++ )
		{
			var v = VertexCodec.Decode( e.Format, data.Slice( i * stride + e.Offset, size ) );
			result[i] = new Vector3( v.X, v.Y, v.Z );
		}
		return result;
	}

	static Vector2[] DecodeVector2( ModelMesh mesh, VertexElement e )
	{
		var data = mesh.VertexData;
		int stride = mesh.VertexStride, size = VertexCodec.SizeOf( e.Format );
		var result = new Vector2[mesh.VertexCount];
		for ( int i = 0; i < result.Length; i++ )
		{
			var v = VertexCodec.Decode( e.Format, data.Slice( i * stride + e.Offset, size ) );
			result[i] = new Vector2( float.IsNaN( v.X ) ? 0 : v.X, float.IsNaN( v.Y ) ? 0 : v.Y );
		}
		return result;
	}

	static Vector4[] DecodeColor( ModelMesh mesh, VertexElement e )
	{
		var data = mesh.VertexData;
		int stride = mesh.VertexStride, size = VertexCodec.SizeOf( e.Format );
		// Byte colours are a big-endian word with red in the low byte: bytes A, B, G, R.
		bool swizzle = e.Format is VertexFormat.UByte4N or VertexFormat.UByte4;
		var result = new Vector4[mesh.VertexCount];
		for ( int i = 0; i < result.Length; i++ )
		{
			var v = VertexCodec.Decode( e.Format, data.Slice( i * stride + e.Offset, size ) );
			result[i] = swizzle ? new Vector4( v.W, v.Z, v.Y, v.X ) : v;
		}
		return result;
	}

	static void DecodeSkin( ModelMesh mesh, MeshVertices result, VertexElement indices0, VertexElement? weights0,
		VertexElement? indices1, VertexElement? weights1 )
	{
		int n0 = VertexCodec.ComponentCount( indices0.Format );
		int n1 = indices1 != null ? VertexCodec.ComponentCount( indices1.Value.Format ) : 0;
		if ( weights0 != null && VertexCodec.ComponentCount( weights0.Value.Format ) < n0 ||
			weights1 != null && VertexCodec.ComponentCount( weights1.Value.Format ) < n1 )
			throw new NotSupportedException( $"{mesh.MaterialName}: blend weights have fewer components than blend indices" );

		int influences = n0 + n1, count = mesh.VertexCount, stride = mesh.VertexStride;
		var data = mesh.VertexData;
		var palette = mesh.BonePalette;
		if ( palette.Length == 0 && count > 0 ) throw new InvalidDataException( $"{mesh.MaterialName}: blend data without a bone palette" );
		var ids = new int[count * influences];
		var weights = new float[count * influences];
		var raw = new double[influences];
		for ( int v = 0; v < count; v++ )
		{
			int row = v * stride, at = v * influences;
			double sum = 0;
			for ( int set = 0; set < 2; set++ )
			{
				var indexElement = set == 0 ? indices0 : indices1.GetValueOrDefault();
				var weightElement = set == 0 ? weights0 : weights1;
				int n = set == 0 ? n0 : n1;
				if ( n == 0 ) continue;
				var index = VertexCodec.Decode( indexElement.Format, data.Slice( row + indexElement.Offset, VertexCodec.SizeOf( indexElement.Format ) ) );
				var weight = weightElement != null
					? VertexCodec.Decode( weightElement.Value.Format, data.Slice( row + weightElement.Value.Offset, VertexCodec.SizeOf( weightElement.Value.Format ) ) )
					: Vector4.Zero;
				int first = set == 0 ? 0 : n0;
				for ( int k = 0; k < n; k++ )
				{
					int local = (int)Component( index, k );
					double w = Component( weight, k );
					if ( local >= 0 && local < palette.Length ) ids[at + first + k] = palette[local];
					else if ( w == 0 ) ids[at + first + k] = palette[0]; // unused influence (see the class notes)
					else throw new InvalidDataException( $"{mesh.MaterialName}: vertex {v} blend index {local} (weight {w}) is outside the {palette.Length}-entry bone palette" );
					raw[first + k] = w;
					sum += w;
				}
			}
			if ( sum > 0 )
			{
				for ( int k = 0; k < influences; k++ ) weights[at + k] = (float)(raw[k] / sum);
			}
			else
			{
				weights[at] = 1f;
			}
		}
		result.InfluenceCount = influences;
		result.BoneIndices = ids;
		result.BoneWeights = weights;
	}

	static float Component( Vector4 v, int index ) => index switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };
}
