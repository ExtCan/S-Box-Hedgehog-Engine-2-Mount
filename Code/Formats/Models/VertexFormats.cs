namespace HedgehogEngine2.Formats.Models;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Numerics;

/// <summary>Meaning of a vertex element (D3DDECLUSAGE).</summary>
public enum VertexUsage : byte
{
	Position = 0,
	BlendWeight = 1,
	BlendIndices = 2,
	Normal = 3,
	PointSize = 4,
	TexCoord = 5,
	Tangent = 6,
	Binormal = 7,
	TessFactor = 8,
	PositionT = 9,
	Color = 10,
	Fog = 11,
	Depth = 12,
	Sample = 13,
}

/// <summary>
/// Storage type of a vertex element: the Xbox 360 D3DDECLTYPE code Mirage keeps in its vertex declarations. Every
/// multi-byte value is big-endian. SxSG uses only <see cref="Float3"/> (positions), <see cref="Dec3N"/> (normals,
/// tangents, binormals), <see cref="Float16_2"/> and <see cref="Float2"/> (UVs), <see cref="UByte4N"/> (colours, blend
/// weights), <see cref="UByte4"/> and <see cref="UShort4"/> (blend indices) and <see cref="Float4"/> (VAT data in the
/// colour slot); the other codes are decoded the way the reference tool he2model.py decodes them (HE1/Forces-era data,
/// not exercised by SxSG; checked bit-exact against it on synthetic vertices by the harness command
/// <c>model-compare formats</c>).
/// </summary>
public enum VertexFormat : uint
{
	Float1 = 0x2C83A4,
	Float2 = 0x2C23A5,
	Float3 = 0x2A23B9,
	Float4 = 0x1A23A6,
	Int1 = 0x2C83A1,
	Int2 = 0x2C23A2,
	Int4 = 0x1A23A3,
	UInt1 = 0x2C82A1,
	UInt2 = 0x2C22A2,
	UInt4 = 0x1A22A3,
	Int1N = 0x2C81A1,
	Int2N = 0x2C21A2,
	Int4N = 0x1A21A3,
	UInt1N = 0x2C80A1,
	UInt2N = 0x2C20A2,
	UInt4N = 0x1A20A3,
	/// <summary>A u32 0xAARRGGBB, decoded to (R, G, B, A) / 255.</summary>
	D3DColor = 0x182886,
	UByte4 = 0x1A2286,
	Byte4 = 0x1A2386,
	UByte4N = 0x1A2086,
	Byte4N = 0x1A2186,
	Short2 = 0x2C2359,
	Short4 = 0x1A235A,
	UShort2 = 0x2C2259,
	UShort4 = 0x1A225A,
	Short2N = 0x2C2159,
	Short4N = 0x1A215A,
	UShort2N = 0x2C2059,
	UShort4N = 0x1A205A,
	/// <summary>A u32 with x, y, z in bits 0-9, 10-19, 20-29 and w in bits 30-31.</summary>
	UDec3 = 0x2A2287,
	Dec3 = 0x2A2387,
	UDec3N = 0x2A2087,
	/// <summary>A u32 with signed 10-bit x, y, z in bits 0-9, 10-19, 20-29, each divided by 511 (bits 30-31 ignored).</summary>
	Dec3N = 0x2A2187,
	UDec4 = 0x1A2287,
	Dec4 = 0x1A2387,
	UDec4N = 0x1A2087,
	Dec4N = 0x1A2187,
	/// <summary>A u32 with x in bits 0-10, y in 11-21, z in 22-31.</summary>
	UHend3 = 0x2A2290,
	Hend3 = 0x2A2390,
	UHend3N = 0x2A2090,
	Hend3N = 0x2A2190,
	/// <summary>A u32 with x in bits 0-9, y in 10-20, z in 21-31.</summary>
	UDhen3 = 0x2A2291,
	Dhen3 = 0x2A2391,
	UDhen3N = 0x2A2091,
	Dhen3N = 0x2A2191,
	/// <summary>Two IEEE half floats.</summary>
	Float16_2 = 0x2C235F,
	Float16_4 = 0x1A2360,
	/// <summary>Terminator of a declaration (D3DDECL_END).</summary>
	Unused = 0xFFFFFFFF,
}

/// <summary>
/// One entry of a Mirage vertex declaration (D3DVERTEXELEMENT9, 12 bytes): u16 stream, u16 offset, u32 type, u8 method,
/// u8 usage, u8 usage index, u8 pad. The list ends with type 0xFFFFFFFF. SxSG always uses stream 0 and method 0.
/// </summary>
public readonly struct VertexElement
{
	public ushort Stream { get; init; }
	/// <summary>Byte offset inside one vertex.</summary>
	public ushort Offset { get; init; }
	public VertexFormat Format { get; init; }
	public byte Method { get; init; }
	public VertexUsage Usage { get; init; }
	public byte UsageIndex { get; init; }

	/// <summary>The census spelling, e.g. <c>TEXCOORD1@28:FLOAT16_2</c>.</summary>
	public override string ToString() => $"{VertexCodec.UsageName( Usage )}{UsageIndex}@{Offset}:{VertexCodec.Name( Format )}";
}

/// <summary>Sizes, names and decoding of <see cref="VertexFormat"/> values.</summary>
public static class VertexCodec
{
	/// <summary>Bytes per value, or 0 for an unknown code.</summary>
	public static int SizeOf( VertexFormat format ) => format switch
	{
		VertexFormat.Float1 or VertexFormat.Int1 or VertexFormat.UInt1 or VertexFormat.Int1N or VertexFormat.UInt1N => 4,
		VertexFormat.Float2 or VertexFormat.Int2 or VertexFormat.UInt2 or VertexFormat.Int2N or VertexFormat.UInt2N => 8,
		VertexFormat.Float3 => 12,
		VertexFormat.Float4 or VertexFormat.Int4 or VertexFormat.UInt4 or VertexFormat.Int4N or VertexFormat.UInt4N => 16,
		VertexFormat.D3DColor or VertexFormat.UByte4 or VertexFormat.Byte4 or VertexFormat.UByte4N or VertexFormat.Byte4N => 4,
		VertexFormat.Short2 or VertexFormat.UShort2 or VertexFormat.Short2N or VertexFormat.UShort2N => 4,
		VertexFormat.Short4 or VertexFormat.UShort4 or VertexFormat.Short4N or VertexFormat.UShort4N => 8,
		VertexFormat.UDec3 or VertexFormat.Dec3 or VertexFormat.UDec3N or VertexFormat.Dec3N => 4,
		VertexFormat.UDec4 or VertexFormat.Dec4 or VertexFormat.UDec4N or VertexFormat.Dec4N => 4,
		VertexFormat.UHend3 or VertexFormat.Hend3 or VertexFormat.UHend3N or VertexFormat.Hend3N => 4,
		VertexFormat.UDhen3 or VertexFormat.Dhen3 or VertexFormat.UDhen3N or VertexFormat.Dhen3N => 4,
		VertexFormat.Float16_2 => 4,
		VertexFormat.Float16_4 => 8,
		_ => 0,
	};

	/// <summary>True for every code <see cref="Decode"/> handles.</summary>
	public static bool IsKnown( VertexFormat format ) => SizeOf( format ) > 0;

	/// <summary>Number of meaningful components (1 to 4), or 0 for an unknown code.</summary>
	public static int ComponentCount( VertexFormat format ) => format switch
	{
		VertexFormat.Float1 or VertexFormat.Int1 or VertexFormat.UInt1 or VertexFormat.Int1N or VertexFormat.UInt1N => 1,
		VertexFormat.Float2 or VertexFormat.Int2 or VertexFormat.UInt2 or VertexFormat.Int2N or VertexFormat.UInt2N => 2,
		VertexFormat.Short2 or VertexFormat.UShort2 or VertexFormat.Short2N or VertexFormat.UShort2N or VertexFormat.Float16_2 => 2,
		VertexFormat.Float3 or VertexFormat.UDec3 or VertexFormat.Dec3 or VertexFormat.UDec3N or VertexFormat.Dec3N => 3,
		VertexFormat.UHend3 or VertexFormat.Hend3 or VertexFormat.UHend3N or VertexFormat.Hend3N => 3,
		VertexFormat.UDhen3 or VertexFormat.Dhen3 or VertexFormat.UDhen3N or VertexFormat.Dhen3N => 3,
		_ => IsKnown( format ) ? 4 : 0,
	};

	/// <summary>True for formats holding plain integers (usable as blend indices).</summary>
	public static bool IsInteger( VertexFormat format ) => format is VertexFormat.UByte4 or VertexFormat.Byte4 or
		VertexFormat.Short2 or VertexFormat.Short4 or VertexFormat.UShort2 or VertexFormat.UShort4 or
		VertexFormat.Int1 or VertexFormat.Int2 or VertexFormat.Int4 or VertexFormat.UInt1 or VertexFormat.UInt2 or
		VertexFormat.UInt4 or VertexFormat.UDec3 or VertexFormat.Dec3 or VertexFormat.UDec4 or VertexFormat.Dec4 or
		VertexFormat.UHend3 or VertexFormat.Hend3 or VertexFormat.UDhen3 or VertexFormat.Dhen3;

	/// <summary>The D3D/census name (<c>FLOAT16_2</c>, <c>DEC3N</c>...), or the hex code for an unknown format.</summary>
	public static string Name( VertexFormat format ) => format switch
	{
		VertexFormat.Float1 => "FLOAT1",
		VertexFormat.Float2 => "FLOAT2",
		VertexFormat.Float3 => "FLOAT3",
		VertexFormat.Float4 => "FLOAT4",
		VertexFormat.Int1 => "INT1",
		VertexFormat.Int2 => "INT2",
		VertexFormat.Int4 => "INT4",
		VertexFormat.UInt1 => "UINT1",
		VertexFormat.UInt2 => "UINT2",
		VertexFormat.UInt4 => "UINT4",
		VertexFormat.Int1N => "INT1N",
		VertexFormat.Int2N => "INT2N",
		VertexFormat.Int4N => "INT4N",
		VertexFormat.UInt1N => "UINT1N",
		VertexFormat.UInt2N => "UINT2N",
		VertexFormat.UInt4N => "UINT4N",
		VertexFormat.D3DColor => "D3DCOLOR",
		VertexFormat.UByte4 => "UBYTE4",
		VertexFormat.Byte4 => "BYTE4",
		VertexFormat.UByte4N => "UBYTE4N",
		VertexFormat.Byte4N => "BYTE4N",
		VertexFormat.Short2 => "SHORT2",
		VertexFormat.Short4 => "SHORT4",
		VertexFormat.UShort2 => "USHORT2",
		VertexFormat.UShort4 => "USHORT4",
		VertexFormat.Short2N => "SHORT2N",
		VertexFormat.Short4N => "SHORT4N",
		VertexFormat.UShort2N => "USHORT2N",
		VertexFormat.UShort4N => "USHORT4N",
		VertexFormat.UDec3 => "UDEC3",
		VertexFormat.Dec3 => "DEC3",
		VertexFormat.UDec3N => "UDEC3N",
		VertexFormat.Dec3N => "DEC3N",
		VertexFormat.UDec4 => "UDEC4",
		VertexFormat.Dec4 => "DEC4",
		VertexFormat.UDec4N => "UDEC4N",
		VertexFormat.Dec4N => "DEC4N",
		VertexFormat.UHend3 => "UHEND3",
		VertexFormat.Hend3 => "HEND3",
		VertexFormat.UHend3N => "UHEND3N",
		VertexFormat.Hend3N => "HEND3N",
		VertexFormat.UDhen3 => "UDHEN3",
		VertexFormat.Dhen3 => "DHEN3",
		VertexFormat.UDhen3N => "UDHEN3N",
		VertexFormat.Dhen3N => "DHEN3N",
		VertexFormat.Float16_2 => "FLOAT16_2",
		VertexFormat.Float16_4 => "FLOAT16_4",
		VertexFormat.Unused => "UNUSED",
		_ => $"0x{(uint)format:X}",
	};

	/// <summary>The D3D/census usage name (<c>POSITION</c>, <c>TEXCOORD</c>...).</summary>
	public static string UsageName( VertexUsage usage ) => usage switch
	{
		VertexUsage.Position => "POSITION",
		VertexUsage.BlendWeight => "BLENDWEIGHT",
		VertexUsage.BlendIndices => "BLENDINDICES",
		VertexUsage.Normal => "NORMAL",
		VertexUsage.PointSize => "PSIZE",
		VertexUsage.TexCoord => "TEXCOORD",
		VertexUsage.Tangent => "TANGENT",
		VertexUsage.Binormal => "BINORMAL",
		VertexUsage.TessFactor => "TESSFACTOR",
		VertexUsage.PositionT => "POSITIONT",
		VertexUsage.Color => "COLOR",
		VertexUsage.Fog => "FOG",
		VertexUsage.Depth => "DEPTH",
		VertexUsage.Sample => "SAMPLE",
		_ => ((int)usage).ToString(),
	};

	/// <summary>
	/// Decodes one value (big-endian) into (x, y, z, w) in natural component order. Missing components are 0 and a
	/// missing w is 1. Integer formats give their integer values; normalized formats are scaled to [0, 1] or [-1, 1]
	/// (the same arithmetic as he2model.py, so results are bit-identical). <see cref="VertexFormat.D3DColor"/> is
	/// returned as (R, G, B, A). Throws <see cref="NotSupportedException"/> for an unknown code.
	/// </summary>
	public static Vector4 Decode( VertexFormat format, ReadOnlySpan<byte> s )
	{
		switch ( format )
		{
			case VertexFormat.Float1: return new Vector4( F32( s, 0 ), 0, 0, 1 );
			case VertexFormat.Float2: return new Vector4( F32( s, 0 ), F32( s, 4 ), 0, 1 );
			case VertexFormat.Float3: return new Vector4( F32( s, 0 ), F32( s, 4 ), F32( s, 8 ), 1 );
			case VertexFormat.Float4: return new Vector4( F32( s, 0 ), F32( s, 4 ), F32( s, 8 ), F32( s, 12 ) );
			case VertexFormat.Float16_2: return new Vector4( F16( s, 0 ), F16( s, 2 ), 0, 1 );
			case VertexFormat.Float16_4: return new Vector4( F16( s, 0 ), F16( s, 2 ), F16( s, 4 ), F16( s, 6 ) );

			case VertexFormat.UByte4: return new Vector4( s[0], s[1], s[2], s[3] );
			case VertexFormat.Byte4: return new Vector4( (sbyte)s[0], (sbyte)s[1], (sbyte)s[2], (sbyte)s[3] );
			case VertexFormat.UByte4N: return new Vector4( Div( s[0], 255 ), Div( s[1], 255 ), Div( s[2], 255 ), Div( s[3], 255 ) );
			case VertexFormat.Byte4N:
				return new Vector4( Div( (sbyte)s[0], 127 ), Div( (sbyte)s[1], 127 ), Div( (sbyte)s[2], 127 ), Div( (sbyte)s[3], 127 ) );
			case VertexFormat.D3DColor: return new Vector4( Div( s[1], 255 ), Div( s[2], 255 ), Div( s[3], 255 ), Div( s[0], 255 ) );

			case VertexFormat.Short2: return new Vector4( I16( s, 0 ), I16( s, 2 ), 0, 1 );
			case VertexFormat.Short4: return new Vector4( I16( s, 0 ), I16( s, 2 ), I16( s, 4 ), I16( s, 6 ) );
			case VertexFormat.UShort2: return new Vector4( U16( s, 0 ), U16( s, 2 ), 0, 1 );
			case VertexFormat.UShort4: return new Vector4( U16( s, 0 ), U16( s, 2 ), U16( s, 4 ), U16( s, 6 ) );
			// The reference divides these in single precision.
			case VertexFormat.Short2N: return new Vector4( I16( s, 0 ) / 32767f, I16( s, 2 ) / 32767f, 0, 1 );
			case VertexFormat.Short4N: return new Vector4( I16( s, 0 ) / 32767f, I16( s, 2 ) / 32767f, I16( s, 4 ) / 32767f, I16( s, 6 ) / 32767f );
			case VertexFormat.UShort2N: return new Vector4( U16( s, 0 ) / 65535f, U16( s, 2 ) / 65535f, 0, 1 );
			case VertexFormat.UShort4N: return new Vector4( U16( s, 0 ) / 65535f, U16( s, 2 ) / 65535f, U16( s, 4 ) / 65535f, U16( s, 6 ) / 65535f );

			case VertexFormat.Int1: return new Vector4( I32( s, 0 ), 0, 0, 1 );
			case VertexFormat.Int2: return new Vector4( I32( s, 0 ), I32( s, 4 ), 0, 1 );
			case VertexFormat.Int4: return new Vector4( I32( s, 0 ), I32( s, 4 ), I32( s, 8 ), I32( s, 12 ) );
			case VertexFormat.UInt1: return new Vector4( U32( s, 0 ), 0, 0, 1 );
			case VertexFormat.UInt2: return new Vector4( U32( s, 0 ), U32( s, 4 ), 0, 1 );
			case VertexFormat.UInt4: return new Vector4( U32( s, 0 ), U32( s, 4 ), U32( s, 8 ), U32( s, 12 ) );
			case VertexFormat.Int1N: return new Vector4( Div( I32( s, 0 ), 2147483647.0 ), 0, 0, 1 );
			case VertexFormat.Int2N: return new Vector4( Div( I32( s, 0 ), 2147483647.0 ), Div( I32( s, 4 ), 2147483647.0 ), 0, 1 );
			case VertexFormat.Int4N:
				return new Vector4( Div( I32( s, 0 ), 2147483647.0 ), Div( I32( s, 4 ), 2147483647.0 ), Div( I32( s, 8 ), 2147483647.0 ), Div( I32( s, 12 ), 2147483647.0 ) );
			case VertexFormat.UInt1N: return new Vector4( Div( U32( s, 0 ), 4294967295.0 ), 0, 0, 1 );
			case VertexFormat.UInt2N: return new Vector4( Div( U32( s, 0 ), 4294967295.0 ), Div( U32( s, 4 ), 4294967295.0 ), 0, 1 );
			case VertexFormat.UInt4N:
				return new Vector4( Div( U32( s, 0 ), 4294967295.0 ), Div( U32( s, 4 ), 4294967295.0 ), Div( U32( s, 8 ), 4294967295.0 ), Div( U32( s, 12 ), 4294967295.0 ) );

			case VertexFormat.Dec3N:
			{
				uint u = U32( s, 0 );
				return new Vector4( Div( Signed( u, 10 ), 511 ), Div( Signed( u >> 10, 10 ), 511 ), Div( Signed( u >> 20, 10 ), 511 ), 1 );
			}
			case VertexFormat.Dec3:
			case VertexFormat.UDec3:
			case VertexFormat.UDec3N:
			case VertexFormat.Dec4:
			case VertexFormat.UDec4:
			case VertexFormat.UDec4N:
			case VertexFormat.Dec4N:
				return Dec( format, U32( s, 0 ) );

			case VertexFormat.UHend3:
			case VertexFormat.Hend3:
			case VertexFormat.UHend3N:
			case VertexFormat.Hend3N:
				return Packed3( U32( s, 0 ), 11, 11, 10, format == VertexFormat.Hend3 || format == VertexFormat.Hend3N,
					format == VertexFormat.UHend3N || format == VertexFormat.Hend3N );

			case VertexFormat.UDhen3:
			case VertexFormat.Dhen3:
			case VertexFormat.UDhen3N:
			case VertexFormat.Dhen3N:
				return Packed3( U32( s, 0 ), 10, 11, 11, format == VertexFormat.Dhen3 || format == VertexFormat.Dhen3N,
					format == VertexFormat.UDhen3N || format == VertexFormat.Dhen3N );

			default:
				throw new NotSupportedException( $"vertex format {Name( format )} is not supported" );
		}
	}

	/// <summary>The DEC3/DEC4 family: 10:10:10:2 bits from the least significant end.</summary>
	static Vector4 Dec( VertexFormat format, uint u )
	{
		bool signed = format is VertexFormat.Dec3 or VertexFormat.Dec4 or VertexFormat.Dec4N;
		bool normalized = format is VertexFormat.UDec3N or VertexFormat.UDec4N or VertexFormat.Dec4N;
		bool hasW = format is VertexFormat.Dec4 or VertexFormat.UDec4 or VertexFormat.UDec4N or VertexFormat.Dec4N;
		double x = signed ? Signed( u, 10 ) : (int)(u & 0x3FF);
		double y = signed ? Signed( u >> 10, 10 ) : (int)((u >> 10) & 0x3FF);
		double z = signed ? Signed( u >> 20, 10 ) : (int)((u >> 20) & 0x3FF);
		double w = signed ? Signed( u >> 30, 2 ) : (int)(u >> 30);
		if ( normalized )
		{
			double scale = signed ? 511.0 : 1023.0;
			x /= scale;
			y /= scale;
			z /= scale;
			w /= signed ? 1.0 : 3.0;
		}
		return new Vector4( (float)x, (float)y, (float)z, hasW ? (float)w : 1f );
	}

	/// <summary>Three packed fields of the given widths from the least significant end (HEND3 11:11:10, DHEN3 10:11:11).</summary>
	static Vector4 Packed3( uint u, int bitsX, int bitsY, int bitsZ, bool signed, bool normalized )
	{
		uint fx = u & ((1u << bitsX) - 1), fy = (u >> bitsX) & ((1u << bitsY) - 1), fz = (u >> (bitsX + bitsY)) & ((1u << bitsZ) - 1);
		double x = signed ? Signed( fx, bitsX ) : fx;
		double y = signed ? Signed( fy, bitsY ) : fy;
		double z = signed ? Signed( fz, bitsZ ) : fz;
		if ( normalized )
		{
			x /= signed ? (1 << (bitsX - 1)) - 1 : (1 << bitsX) - 1;
			y /= signed ? (1 << (bitsY - 1)) - 1 : (1 << bitsY) - 1;
			z /= signed ? (1 << (bitsZ - 1)) - 1 : (1 << bitsZ) - 1;
		}
		return new Vector4( (float)x, (float)y, (float)z, 1f );
	}

	/// <summary>Sign-extends the low <paramref name="bits"/> bits.</summary>
	static int Signed( uint value, int bits )
	{
		int shift = 32 - bits;
		return (int)(value << shift) >> shift;
	}

	/// <summary>Divides in double precision and rounds once to float (the reference computes in float64).</summary>
	static float Div( double value, double scale ) => (float)(value / scale);

	static float F32( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadSingleBigEndian( s.Slice( at, 4 ) );
	static float F16( ReadOnlySpan<byte> s, int at ) => (float)BitConverter.UInt16BitsToHalf( BinaryPrimitives.ReadUInt16BigEndian( s.Slice( at, 2 ) ) );
	static short I16( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadInt16BigEndian( s.Slice( at, 2 ) );
	static ushort U16( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadUInt16BigEndian( s.Slice( at, 2 ) );
	static int I32( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadInt32BigEndian( s.Slice( at, 4 ) );
	static uint U32( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadUInt32BigEndian( s.Slice( at, 4 ) );
}
