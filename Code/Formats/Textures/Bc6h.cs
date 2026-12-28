namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

/// <summary>
/// BC6H block decoder for BC6H_UF16 and BC6H_SF16, producing RGBA half-float bit patterns with alpha 1.0 (0x3C00).
/// Written from the D3D11 functional spec and the Khronos Data Format spec. s&amp;box uploads only unsigned BC6H, so the 44 BC6H_SF16 textures of
/// SxSG (31 sky cubes, 13 vector-field volumes) are decoded to R16G16B16A16_FLOAT with this; UF16 needs no decoding.
/// <para>
/// A block is 128 bits read LSB first: the mode (2 bits, or 5 when the first two are 1x), the mode's endpoint and
/// partition bits in its own order, then the texel indices. Ten 2-subset modes (82 header bits, 3-bit indices, 32
/// partitions) and four 1-subset modes (65 header bits, 4-bit indices); reserved modes decode to black. Endpoints are
/// sign-extended (signed format or delta modes), deltas added to the base endpoint, unquantized to 16 bits,
/// interpolated with weights /64 and finished to half bits: UF16 (v * 31) &gt;&gt; 6; SF16 (|v| * 31) &gt;&gt; 5 with the
/// sign in bit 15.
/// </para>
/// </summary>
public static class Bc6h
{
	/// <summary>Half-float 1.0: the alpha of every decoded texel.</summary>
	public const ushort HalfOne = 0x3C00;

	// Endpoint precision per mode index 0..13: base endpoint (W) bits, then delta bits for R, G, B.
	static readonly byte[] BaseBits = { 10, 7, 11, 11, 11, 9, 8, 8, 8, 6, 10, 11, 12, 16 };
	static readonly byte[] DeltaBitsR = { 5, 6, 5, 4, 4, 5, 6, 5, 5, 6, 10, 9, 8, 4 };
	static readonly byte[] DeltaBitsG = { 5, 6, 4, 5, 4, 5, 5, 6, 5, 6, 10, 9, 8, 4 };
	static readonly byte[] DeltaBitsB = { 5, 6, 4, 4, 5, 5, 5, 5, 6, 6, 10, 9, 8, 4 };

	static readonly byte[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
	static readonly byte[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

	// Header bit layouts after the mode bits, in stream order, per mode index as the BC6H specification lists them.
	// "gy[4]" = bit 4 of endpoint y's green; "rw[9:0]" = bits 9..0 read low bit first; "d" = partition. A reversed
	// range ("rw[10:15]") is stored bit 15 first, then 14 .. 10.
	static readonly string[] LayoutSpecs =
	{
		"gy[4] by[4] bz[4] rw[9:0] gw[9:0] bw[9:0] rx[4:0] gz[4] gy[3:0] gx[4:0] bz[0] gz[3:0] " +
			"bx[4:0] bz[1] by[3:0] ry[4:0] bz[2] rz[4:0] bz[3] d[4:0]",
		"gy[5] gz[4] gz[5] rw[6:0] bz[0] bz[1] by[4] gw[6:0] by[5] bz[2] gy[4] bw[6:0] bz[3] bz[5] " +
			"bz[4] rx[5:0] gy[3:0] gx[5:0] gz[3:0] bx[5:0] by[3:0] ry[5:0] rz[5:0] d[4:0]",
		"rw[9:0] gw[9:0] bw[9:0] rx[4:0] rw[10] gy[3:0] gx[3:0] gw[10] bz[0] gz[3:0] bx[3:0] " +
			"bw[10] bz[1] by[3:0] ry[4:0] bz[2] rz[4:0] bz[3] d[4:0]",
		"rw[9:0] gw[9:0] bw[9:0] rx[3:0] rw[10] gz[4] gy[3:0] gx[4:0] gw[10] gz[3:0] bx[3:0] " +
			"bw[10] bz[1] by[3:0] ry[3:0] bz[0] bz[2] rz[3:0] gy[4] bz[3] d[4:0]",
		"rw[9:0] gw[9:0] bw[9:0] rx[3:0] rw[10] by[4] gy[3:0] gx[3:0] gw[10] bz[0] gz[3:0] " +
			"bx[4:0] bw[10] by[3:0] ry[3:0] bz[1] bz[2] rz[3:0] bz[4] bz[3] d[4:0]",
		"rw[8:0] by[4] gw[8:0] gy[4] bw[8:0] bz[4] rx[4:0] gz[4] gy[3:0] gx[4:0] bz[0] gz[3:0] " +
			"bx[4:0] bz[1] by[3:0] ry[4:0] bz[2] rz[4:0] bz[3] d[4:0]",
		"rw[7:0] gz[4] by[4] gw[7:0] bz[2] gy[4] bw[7:0] bz[3] bz[4] rx[5:0] gy[3:0] gx[4:0] " +
			"bz[0] gz[3:0] bx[4:0] bz[1] by[3:0] ry[5:0] rz[5:0] d[4:0]",
		"rw[7:0] bz[0] by[4] gw[7:0] gy[5] gy[4] bw[7:0] gz[5] bz[4] rx[4:0] gz[4] gy[3:0] " +
			"gx[5:0] gz[3:0] bx[4:0] bz[1] by[3:0] ry[4:0] bz[2] rz[4:0] bz[3] d[4:0]",
		"rw[7:0] bz[1] by[4] gw[7:0] by[5] gy[4] bw[7:0] bz[5] bz[4] rx[4:0] gz[4] gy[3:0] " +
			"gx[4:0] bz[0] gz[3:0] bx[5:0] by[3:0] ry[4:0] bz[2] rz[4:0] bz[3] d[4:0]",
		"rw[5:0] gz[4] bz[0] bz[1] by[4] gw[5:0] gy[5] by[5] bz[2] gy[4] bw[5:0] gz[5] bz[3] " +
			"bz[5] bz[4] rx[5:0] gy[3:0] gx[5:0] gz[3:0] bx[5:0] by[3:0] ry[5:0] rz[5:0] d[4:0]",
		"rw[9:0] gw[9:0] bw[9:0] rx[9:0] gx[9:0] bx[9:0]",
		"rw[9:0] gw[9:0] bw[9:0] rx[8:0] rw[10] gx[8:0] gw[10] bx[8:0] bw[10]",
		"rw[9:0] gw[9:0] bw[9:0] rx[7:0] rw[10:11] gx[7:0] gw[10:11] bx[7:0] bw[10:11]",
		"rw[9:0] gw[9:0] bw[9:0] rx[3:0] rw[10:15] gx[3:0] gw[10:15] bx[3:0] bw[10:15]",
	};

	const int PartitionField = 12;

	// Per mode index: flattened (field, lsb, count) triples; field = endpoint * 3 + channel, or 12 for the partition.
	static readonly byte[][] Layouts = BuildLayouts();

	/// <summary>Mode bits as read (2 bits, or 5 when the low two are 1x) to mode index 0..13; -1 for the 4 reserved modes.</summary>
	static int ModeIndex( int modeBits ) => modeBits switch
	{
		0b00 => 0,
		0b01 => 1,
		0b00010 => 2,
		0b00110 => 3,
		0b01010 => 4,
		0b01110 => 5,
		0b10010 => 6,
		0b10110 => 7,
		0b11010 => 8,
		0b11110 => 9,
		0b00011 => 10,
		0b00111 => 11,
		0b01011 => 12,
		0b01111 => 13,
		_ => -1,
	};

	static byte[][] BuildLayouts()
	{
		var layouts = new byte[LayoutSpecs.Length][];
		for ( int mode = 0; mode < LayoutSpecs.Length; mode++ )
		{
			var ops = new List<byte>();
			foreach ( var token in LayoutSpecs[mode].Split( ' ', StringSplitOptions.RemoveEmptyEntries ) )
			{
				int open = token.IndexOf( '[' );
				string name = token[..open];
				string range = token[(open + 1)..^1];
				int colon = range.IndexOf( ':' );
				int hi = int.Parse( colon < 0 ? range : range[..colon] );
				int lo = colon < 0 ? hi : int.Parse( range[(colon + 1)..] );
				int field = name == "d" ? PartitionField : "wxyz".IndexOf( name[1] ) * 3 + "rgb".IndexOf( name[0] );
				if ( hi >= lo )
				{
					ops.Add( (byte)field );
					ops.Add( (byte)lo );
					ops.Add( (byte)(hi - lo + 1) );
				}
				else
				{
					// Reversed field: stream order is bit lo first (the higher number), down to bit hi.
					for ( int bit = lo; bit >= hi; bit-- )
					{
						ops.Add( (byte)field );
						ops.Add( (byte)bit );
						ops.Add( 1 );
					}
				}
			}
			layouts[mode] = ops.ToArray();
		}
		return layouts;
	}

	/// <summary>
	/// Decodes one 16-byte block into <paramref name="texels"/>: 16 texels row-major, 4 half-float bit patterns each
	/// (R, G, B, A = 0x3C00).
	/// </summary>
	public static void DecodeBlock( ReadOnlySpan<byte> block, bool signed, Span<ushort> texels )
	{
		new BlockDecoder().Decode( block, signed, texels );
	}

	/// <summary>
	/// Decodes a <paramref name="width"/> x <paramref name="height"/> BC6H image (blocks row-major, as one DDS
	/// subresource or depth slice stores them) to R16G16B16A16_FLOAT: tight rows of 8 bytes per pixel, little-endian.
	/// </summary>
	public static byte[] DecodeImage( ReadOnlySpan<byte> blocks, int width, int height, bool signed )
	{
		var output = new byte[(long)width * height * 8];
		DecodeImage( blocks, width, height, signed, output );
		return output;
	}

	/// <summary>
	/// Decodes block rows <paramref name="firstBlockRow"/> .. + <paramref name="blockRows"/> (all when -1) of a BC6H image
	/// into <paramref name="destination"/>, the whole image's R16G16B16A16_FLOAT buffer (width * height * 8 bytes).
	/// Different block rows may be decoded concurrently into the same buffer.
	/// </summary>
	public static void DecodeImage( ReadOnlySpan<byte> blocks, int width, int height, bool signed, Span<byte> destination,
		int firstBlockRow = 0, int blockRows = -1 )
	{
		int bw = Math.Max( 1, (width + 3) / 4 ), bh = Math.Max( 1, (height + 3) / 4 );
		if ( blocks.Length < bw * bh * 16 ) throw new ArgumentException( "Not enough BC6H blocks for the image size", nameof( blocks ) );
		if ( destination.Length < (long)width * height * 8 ) throw new ArgumentException( "Destination is smaller than the image", nameof( destination ) );
		int lastRow = blockRows < 0 ? bh : Math.Min( bh, firstBlockRow + blockRows );

		var decoder = new BlockDecoder();
		var texels = new ushort[64];
		for ( int by = firstBlockRow; by < lastRow; by++ )
		{
			for ( int bx = 0; bx < bw; bx++ )
			{
				decoder.Decode( blocks.Slice( (by * bw + bx) * 16, 16 ), signed, texels );
				for ( int py = 0; py < 4; py++ )
				{
					int y = by * 4 + py;
					if ( y >= height ) break;
					for ( int px = 0; px < 4; px++ )
					{
						int x = bx * 4 + px;
						if ( x >= width ) break;
						int o = (y * width + x) * 8, t = (py * 4 + px) * 4;
						for ( int c = 0; c < 4; c++ )
						{
							ushort v = texels[t + c];
							destination[o + c * 2] = (byte)v;
							destination[o + c * 2 + 1] = (byte)(v >> 8);
						}
					}
				}
			}
		}
	}

	/// <summary>Decodes blocks with reusable scratch state (one instance per thread).</summary>
	sealed class BlockDecoder
	{
		readonly int[] endpoints = new int[12]; // endpoint (w, x, y, z) * 3 + channel (r, g, b)

		public void Decode( ReadOnlySpan<byte> block, bool signed, Span<ushort> texels )
		{
			if ( block.Length < 16 ) throw new ArgumentException( "A BC6H block is 16 bytes", nameof( block ) );
			if ( texels.Length < 64 ) throw new ArgumentException( "Room for 16 RGBA texels is needed", nameof( texels ) );
			var bits = new BlockBits( block );
			int modeBits = bits.Take( 2 );
			if ( modeBits > 1 ) modeBits |= bits.Take( 3 ) << 2;
			int mode = ModeIndex( modeBits );
			if ( mode < 0 )
			{
				for ( int p = 0; p < 16; p++ )
				{
					texels[p * 4] = 0;
					texels[p * 4 + 1] = 0;
					texels[p * 4 + 2] = 0;
					texels[p * 4 + 3] = HalfOne;
				}
				return;
			}

			var ep = endpoints;
			Array.Clear( ep );
			int partition = 0;
			var layout = Layouts[mode];
			for ( int i = 0; i < layout.Length; i += 3 )
			{
				int value = bits.Take( layout[i + 2] ) << layout[i + 1];
				if ( layout[i] == PartitionField ) partition |= value;
				else ep[layout[i]] |= value;
			}

			bool twoSubsets = mode < 10;
			int count = twoSubsets ? 4 : 2;
			int wb = BaseBits[mode];
			if ( signed )
				for ( int c = 0; c < 3; c++ ) ep[c] = SignExtend( ep[c], wb );
			bool transformed = mode != 9 && mode != 10;
			if ( transformed || signed )
			{
				for ( int e = 1; e < count; e++ )
				{
					ep[e * 3] = SignExtend( ep[e * 3], DeltaBitsR[mode] );
					ep[e * 3 + 1] = SignExtend( ep[e * 3 + 1], DeltaBitsG[mode] );
					ep[e * 3 + 2] = SignExtend( ep[e * 3 + 2], DeltaBitsB[mode] );
				}
			}
			if ( transformed )
			{
				int mask = (1 << wb) - 1;
				for ( int e = 1; e < count; e++ )
				{
					for ( int c = 0; c < 3; c++ )
					{
						int v = (ep[e * 3 + c] + ep[c]) & mask;
						ep[e * 3 + c] = signed ? SignExtend( v, wb ) : v;
					}
				}
			}
			for ( int i = 0; i < count * 3; i++ ) ep[i] = Unquantize( ep[i], wb, signed );

			int indexBits = twoSubsets ? 3 : 4;
			var weights = twoSubsets ? Weights3 : Weights4;
			for ( int p = 0; p < 16; p++ )
			{
				int subset = 0;
				bool anchor = p == 0;
				if ( twoSubsets )
				{
					subset = BcTables.Subset2( partition, p );
					anchor |= p == BcTables.Anchor2[partition];
				}
				int w = weights[bits.Take( anchor ? indexBits - 1 : indexBits )];
				int a = subset * 6, b = a + 3;
				for ( int c = 0; c < 3; c++ )
					texels[p * 4 + c] = Finish( (ep[a + c] * (64 - w) + ep[b + c] * w + 32) >> 6, signed );
				texels[p * 4 + 3] = HalfOne;
			}
		}

		static int SignExtend( int v, int bits )
		{
			v &= (1 << bits) - 1;
			return (v & (1 << (bits - 1))) != 0 ? v - (1 << bits) : v;
		}

		static int Unquantize( int v, int bits, bool signed )
		{
			if ( !signed )
			{
				if ( bits >= 15 ) return v;
				if ( v == 0 ) return 0;
				if ( v == (1 << bits) - 1 ) return 0xFFFF;
				return ((v << 16) + 0x8000) >> bits;
			}
			if ( bits >= 16 ) return v;
			bool negative = v < 0;
			if ( negative ) v = -v;
			int u;
			if ( v == 0 ) u = 0;
			else if ( v >= (1 << (bits - 1)) - 1 ) u = 0x7FFF;
			else u = ((v << 15) + 0x4000) >> (bits - 1);
			return negative ? -u : u;
		}

		static ushort Finish( int v, bool signed )
		{
			if ( !signed ) return (ushort)((v * 31) >> 6);
			v = v < 0 ? -(((-v) * 31) >> 5) : (v * 31) >> 5;
			return v < 0 ? (ushort)(0x8000 | -v) : (ushort)v;
		}
	}
}

/// <summary>128 bits of a BC6H/BC7 block, read LSB first.</summary>
internal struct BlockBits
{
	readonly ulong lo, hi;
	int position;

	public BlockBits( ReadOnlySpan<byte> block )
	{
		lo = BinaryPrimitives.ReadUInt64LittleEndian( block );
		hi = BinaryPrimitives.ReadUInt64LittleEndian( block.Slice( 8 ) );
		position = 0;
	}

	public int Position => position;

	/// <summary>The next <paramref name="count"/> (0..32) bits.</summary>
	public int Take( int count )
	{
		int v = Peek( position, count );
		position += count;
		return v;
	}

	/// <summary><paramref name="count"/> (0..32) bits starting at bit <paramref name="at"/>.</summary>
	public int Peek( int at, int count )
	{
		if ( count == 0 ) return 0;
		ulong v;
		if ( at >= 64 ) v = hi >> (at - 64);
		else if ( at + count <= 64 ) v = lo >> at;
		else v = (lo >> at) | (hi << (64 - at));
		return (int)(v & ((1UL << count) - 1));
	}
}
