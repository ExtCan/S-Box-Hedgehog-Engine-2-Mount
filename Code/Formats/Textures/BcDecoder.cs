namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;

/// <summary>
/// CPU decoders for BC1, BC2, BC3, BC4, BC5 and BC7 to RGBA8 (4 bytes per pixel, R G B A), for previews, thumbnails and
/// the harness's PNG export. The GPU decodes these formats itself when they are uploaded, so the mount never needs
/// these for rendering. Results are pixel-exact with Pillow 12's BCn decoder (verified on SxSG textures and random
/// blocks), including its integer rounding:
/// <list type="bullet">
/// <item>BC1: 5:6:5 endpoints widened by bit replication; c0 &gt; c1: 4 colours (2a + b) / 3, (a + 2b) / 3 truncated;
/// otherwise 3 colours with (a + b) / 2 and transparent black (punch-through alpha). BC2/BC3 colour blocks always use 4
/// colours;</item>
/// <item>BC2: explicit 4-bit alpha * 17. BC3/BC4/BC5: 8-bit endpoints; a0 &gt; a1: 6 interpolated values
/// ((7 - i) a0 + i a1) / 7, otherwise 4 values /5 plus 0 and 255, truncated;</item>
/// <item>BC4 gives grey (v, v, v, 255); BC5 gives (r, g, 0, 255) or, for normal-map previews, Z rebuilt in blue;</item>
/// <item>BC7: the 8 modes of the D3D11/Khronos spec (partitions, p-bits, rotation, index selection), weights /64
/// with + 32 rounding; the invalid mode (first byte 0) decodes to transparent black.</item>
/// </list>
/// SNORM BC4/BC5 are not supported (SxSG has none). Images whose size is not a multiple of 4 (small mips) are cropped.
/// </summary>
public static class BcDecoder
{
	/// <summary>True for the formats <see cref="DecodeRgba8"/> handles.</summary>
	public static bool CanDecode( DdsFormat format ) => format is DdsFormat.BC1_UNORM or DdsFormat.BC1_UNORM_SRGB or
		DdsFormat.BC2_UNORM or DdsFormat.BC2_UNORM_SRGB or DdsFormat.BC3_UNORM or DdsFormat.BC3_UNORM_SRGB or
		DdsFormat.BC4_UNORM or DdsFormat.BC5_UNORM or DdsFormat.BC7_UNORM or DdsFormat.BC7_UNORM_SRGB;

	/// <summary>
	/// Decodes a <paramref name="width"/> x <paramref name="height"/> image of <paramref name="format"/> blocks (row-major,
	/// one DDS subresource or volume depth slice) into <paramref name="rgba"/> (width * height * 4 bytes).
	/// <paramref name="reconstructNormalZ"/>: BC5 only, put sqrt(1 - x^2 - y^2) in blue (as tools/ntsp.py previews do).
	/// </summary>
	public static void DecodeRgba8( DdsFormat format, ReadOnlySpan<byte> blocks, int width, int height, Span<byte> rgba,
		bool reconstructNormalZ = false )
	{
		if ( !CanDecode( format ) ) throw new NotSupportedException( $"{format} can't be decoded to RGBA8 by BcDecoder" );
		int blockBytes = format.BlockBytes();
		int bw = Math.Max( 1, (width + 3) / 4 ), bh = Math.Max( 1, (height + 3) / 4 );
		if ( blocks.Length < bw * bh * blockBytes ) throw new ArgumentException( "Not enough blocks for the image size", nameof( blocks ) );
		if ( rgba.Length < (long)width * height * 4 ) throw new ArgumentException( "Destination is smaller than the image", nameof( rgba ) );

		var texels = new byte[64];
		var scratch = new int[32];
		for ( int by = 0; by < bh; by++ )
		{
			for ( int bx = 0; bx < bw; bx++ )
			{
				var block = blocks.Slice( (by * bw + bx) * blockBytes, blockBytes );
				switch ( format )
				{
					case DdsFormat.BC1_UNORM:
					case DdsFormat.BC1_UNORM_SRGB:
						DecodeBc1( block, texels, false, scratch );
						break;
					case DdsFormat.BC2_UNORM:
					case DdsFormat.BC2_UNORM_SRGB:
						DecodeBc1( block.Slice( 8 ), texels, true, scratch );
						for ( int i = 0; i < 16; i++ )
						{
							int a = (block[i >> 1] >> ((i & 1) * 4)) & 0xF;
							texels[i * 4 + 3] = (byte)(a * 17);
						}
						break;
					case DdsFormat.BC3_UNORM:
					case DdsFormat.BC3_UNORM_SRGB:
						DecodeBc1( block.Slice( 8 ), texels, true, scratch );
						DecodeBc4Channel( block, texels, 3, scratch );
						break;
					case DdsFormat.BC4_UNORM:
						DecodeBc4Channel( block, texels, 0, scratch );
						for ( int i = 0; i < 16; i++ )
						{
							texels[i * 4 + 1] = texels[i * 4];
							texels[i * 4 + 2] = texels[i * 4];
							texels[i * 4 + 3] = 255;
						}
						break;
					case DdsFormat.BC5_UNORM:
						DecodeBc4Channel( block, texels, 0, scratch );
						DecodeBc4Channel( block.Slice( 8 ), texels, 1, scratch );
						for ( int i = 0; i < 16; i++ )
						{
							texels[i * 4 + 2] = reconstructNormalZ ? NormalZ( texels[i * 4], texels[i * 4 + 1] ) : (byte)0;
							texels[i * 4 + 3] = 255;
						}
						break;
					default:
						DecodeBc7( block, texels, scratch );
						break;
				}

				for ( int py = 0; py < 4; py++ )
				{
					int y = by * 4 + py;
					if ( y >= height ) break;
					int columns = Math.Min( 4, width - bx * 4 );
					texels.AsSpan( py * 16, columns * 4 ).CopyTo( rgba.Slice( (y * width + bx * 4) * 4 ) );
				}
			}
		}
	}

	/// <summary>Blue for a BC5 normal-map preview: (sqrt(clamp(1 - x^2 - y^2, 0, 1)) * 0.5 + 0.5) * 255, truncated.</summary>
	static byte NormalZ( byte r, byte g )
	{
		float x = r / 127.5f - 1, y = g / 127.5f - 1;
		float z = MathF.Sqrt( Math.Clamp( 1 - x * x - y * y, 0f, 1f ) );
		return (byte)Math.Clamp( (z * 0.5f + 0.5f) * 255f, 0f, 255f );
	}

	/// <summary>
	/// A BC1 colour block (8 bytes) to 16 RGBA texels. <paramref name="fourColour"/>: BC2/BC3 colour blocks.
	/// <paramref name="palette"/>: scratch for 4 RGBA colours.
	/// </summary>
	static void DecodeBc1( ReadOnlySpan<byte> block, byte[] texels, bool fourColour, int[] palette )
	{
		int c0 = BinaryPrimitives.ReadUInt16LittleEndian( block );
		int c1 = BinaryPrimitives.ReadUInt16LittleEndian( block.Slice( 2 ) );
		uint indices = BinaryPrimitives.ReadUInt32LittleEndian( block.Slice( 4 ) );
		int r0 = Expand5( c0 >> 11 ), g0 = Expand6( (c0 >> 5) & 0x3F ), b0 = Expand5( c0 & 0x1F );
		int r1 = Expand5( c1 >> 11 ), g1 = Expand6( (c1 >> 5) & 0x3F ), b1 = Expand5( c1 & 0x1F );

		palette[0] = r0; palette[1] = g0; palette[2] = b0; palette[3] = 255;
		palette[4] = r1; palette[5] = g1; palette[6] = b1; palette[7] = 255;
		if ( c0 > c1 || fourColour )
		{
			palette[8] = (2 * r0 + r1) / 3; palette[9] = (2 * g0 + g1) / 3; palette[10] = (2 * b0 + b1) / 3; palette[11] = 255;
			palette[12] = (r0 + 2 * r1) / 3; palette[13] = (g0 + 2 * g1) / 3; palette[14] = (b0 + 2 * b1) / 3; palette[15] = 255;
		}
		else
		{
			palette[8] = (r0 + r1) / 2; palette[9] = (g0 + g1) / 2; palette[10] = (b0 + b1) / 2; palette[11] = 255;
			palette[12] = 0; palette[13] = 0; palette[14] = 0; palette[15] = 0;
		}
		for ( int i = 0; i < 16; i++ )
		{
			int p = (int)((indices >> (2 * i)) & 3) * 4;
			texels[i * 4] = (byte)palette[p];
			texels[i * 4 + 1] = (byte)palette[p + 1];
			texels[i * 4 + 2] = (byte)palette[p + 2];
			texels[i * 4 + 3] = (byte)palette[p + 3];
		}
	}

	/// <summary>
	/// A BC4 block (8 bytes; also BC3 alpha and each BC5 half) into channel <paramref name="channel"/> of 16 texels.
	/// <paramref name="values"/>: scratch for the 8 palette values.
	/// </summary>
	static void DecodeBc4Channel( ReadOnlySpan<byte> block, byte[] texels, int channel, int[] values )
	{
		int a0 = block[0], a1 = block[1];
		values[0] = a0;
		values[1] = a1;
		if ( a0 > a1 )
		{
			for ( int i = 1; i <= 6; i++ ) values[i + 1] = ((7 - i) * a0 + i * a1) / 7;
		}
		else
		{
			for ( int i = 1; i <= 4; i++ ) values[i + 1] = ((5 - i) * a0 + i * a1) / 5;
			values[6] = 0;
			values[7] = 255;
		}
		ulong indices = 0;
		for ( int i = 0; i < 6; i++ ) indices |= (ulong)block[2 + i] << (8 * i);
		for ( int i = 0; i < 16; i++ )
			texels[i * 4 + channel] = (byte)values[(int)((indices >> (3 * i)) & 7)];
	}

	static int Expand5( int v ) => (v << 3) | (v >> 2);
	static int Expand6( int v ) => (v << 2) | (v >> 4);

	// BC7 mode table: subsets, partition bits, rotation bits, index-selection bits, colour bits, alpha bits,
	// per-endpoint p-bit, shared p-bit, index bits, secondary index bits.
	static readonly byte[] Bc7Modes =
	{
		3, 4, 0, 0, 4, 0, 1, 0, 3, 0,
		2, 6, 0, 0, 6, 0, 0, 1, 3, 0,
		3, 6, 0, 0, 5, 0, 0, 0, 2, 0,
		2, 6, 0, 0, 7, 0, 1, 0, 2, 0,
		1, 0, 2, 1, 5, 6, 0, 0, 2, 3,
		1, 0, 2, 0, 7, 8, 0, 0, 2, 2,
		1, 0, 0, 0, 7, 7, 1, 0, 4, 0,
		2, 6, 0, 0, 5, 5, 1, 0, 2, 0,
	};

	static readonly byte[] Weights2 = { 0, 21, 43, 64 };
	static readonly byte[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
	static readonly byte[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

	static byte[] WeightsFor( int bits ) => bits == 2 ? Weights2 : bits == 3 ? Weights3 : Weights4;

	/// <summary>A BC7 block (16 bytes) to 16 RGBA texels. <paramref name="ep"/>: scratch for 6 endpoints x RGBA.</summary>
	static void DecodeBc7( ReadOnlySpan<byte> block, byte[] texels, int[] ep )
	{
		int mode = 0;
		while ( mode < 8 && (block[0] & (1 << mode)) == 0 ) mode++;
		if ( mode == 8 )
		{
			Array.Clear( texels );
			return;
		}
		int m = mode * 10;
		int subsets = Bc7Modes[m], partitionBits = Bc7Modes[m + 1], rotationBits = Bc7Modes[m + 2];
		int selectionBits = Bc7Modes[m + 3], colourBits = Bc7Modes[m + 4], alphaBits = Bc7Modes[m + 5];
		bool endpointPBits = Bc7Modes[m + 6] != 0, sharedPBits = Bc7Modes[m + 7] != 0;
		int indexBits = Bc7Modes[m + 8], indexBits2 = Bc7Modes[m + 9];

		var bits = new BlockBits( block );
		bits.Take( mode + 1 );
		int partition = bits.Take( partitionBits );
		int rotation = bits.Take( rotationBits );
		int selection = bits.Take( selectionBits );

		int endpoints = subsets * 2;
		for ( int c = 0; c < 3; c++ )
			for ( int e = 0; e < endpoints; e++ ) ep[e * 4 + c] = bits.Take( colourBits );
		for ( int e = 0; e < endpoints; e++ ) ep[e * 4 + 3] = alphaBits > 0 ? bits.Take( alphaBits ) : 255;

		if ( endpointPBits || sharedPBits )
		{
			// One p-bit per endpoint, or one per subset shared by its two endpoints (mode 1), appended as the low bit.
			int p = 0;
			for ( int e = 0; e < endpoints; e++ )
			{
				if ( endpointPBits || (e & 1) == 0 ) p = bits.Take( 1 );
				for ( int c = 0; c < 3; c++ ) ep[e * 4 + c] = (ep[e * 4 + c] << 1) | p;
				if ( alphaBits > 0 ) ep[e * 4 + 3] = (ep[e * 4 + 3] << 1) | p;
			}
			colourBits++;
			if ( alphaBits > 0 ) alphaBits++;
		}

		for ( int e = 0; e < endpoints; e++ )
		{
			for ( int c = 0; c < 3; c++ ) ep[e * 4 + c] = Unquantize( ep[e * 4 + c], colourBits );
			if ( alphaBits > 0 ) ep[e * 4 + 3] = Unquantize( ep[e * 4 + 3], alphaBits );
		}

		int colourIndex = bits.Position;
		int alphaIndex = colourIndex + 16 * indexBits - subsets;
		var colourWeights = WeightsFor( indexBits );
		var alphaWeights = indexBits2 > 0 ? WeightsFor( indexBits2 ) : colourWeights;
		for ( int i = 0; i < 16; i++ )
		{
			int subset = subsets == 2 ? BcTables.Subset2( partition, i ) : subsets == 3 ? BcTables.Subset3( partition, i ) : 0;
			bool anchor = i == 0 || (subsets == 2 && i == BcTables.Anchor2[partition]) ||
				(subsets == 3 && (i == BcTables.Anchor3A[partition] || i == BcTables.Anchor3B[partition]));
			int n = anchor ? indexBits - 1 : indexBits;
			int i0 = bits.Peek( colourIndex, n );
			colourIndex += n;

			int cw, aw;
			if ( indexBits2 > 0 )
			{
				int n2 = i == 0 ? indexBits2 - 1 : indexBits2;
				int i1 = bits.Peek( alphaIndex, n2 );
				alphaIndex += n2;
				if ( selection != 0 ) { cw = alphaWeights[i1]; aw = colourWeights[i0]; }
				else { cw = colourWeights[i0]; aw = alphaWeights[i1]; }
			}
			else
			{
				cw = aw = colourWeights[i0];
			}

			int e0 = subset * 8, e1 = e0 + 4;
			int r = ((64 - cw) * ep[e0] + cw * ep[e1] + 32) >> 6;
			int g = ((64 - cw) * ep[e0 + 1] + cw * ep[e1 + 1] + 32) >> 6;
			int b = ((64 - cw) * ep[e0 + 2] + cw * ep[e1 + 2] + 32) >> 6;
			int a = ((64 - aw) * ep[e0 + 3] + aw * ep[e1 + 3] + 32) >> 6;
			switch ( rotation )
			{
				case 1: (r, a) = (a, r); break;
				case 2: (g, a) = (a, g); break;
				case 3: (b, a) = (a, b); break;
			}
			texels[i * 4] = (byte)r;
			texels[i * 4 + 1] = (byte)g;
			texels[i * 4 + 2] = (byte)b;
			texels[i * 4 + 3] = (byte)a;
		}
	}

	/// <summary>Widens a <paramref name="bits"/>-bit endpoint to 8 bits by replicating its top bits.</summary>
	static int Unquantize( int v, int bits )
	{
		v <<= 8 - bits;
		return v | (v >> bits);
	}
}

/// <summary>Partition and anchor tables shared by BC6H (the first 32 two-subset partitions) and BC7.</summary>
internal static class BcTables
{
	// 2-subset partitions: one digit per texel, row-major (BC7 spec table; BC6H uses entries 0..31).
	static readonly string[] Partition2Text =
	{
		"0011001100110011", "0001000100010001", "0111011101110111", "0001001100110111",
		"0000000100010011", "0011011101111111", "0001001101111111", "0000000100110111",
		"0000000000010011", "0011011111111111", "0000000101111111", "0000000000010111",
		"0001011111111111", "0000000011111111", "0000111111111111", "0000000000001111",
		"0000100011101111", "0111000100000000", "0000000010001110", "0111001100010000",
		"0011000100000000", "0000100011001110", "0000000010001100", "0111001100110001",
		"0011000100010000", "0000100010001100", "0110011001100110", "0011011001101100",
		"0001011111101000", "0000111111110000", "0111000110001110", "0011100110011100",
		"0101010101010101", "0000111100001111", "0101101001011010", "0011001111001100",
		"0011110000111100", "0101010110101010", "0110100101101001", "0101101010100101",
		"0111001111001110", "0001001111001000", "0011001001001100", "0011101111011100",
		"0110100110010110", "0011110011000011", "0110011010011001", "0000011001100000",
		"0100111001000000", "0010011100100000", "0000001001110010", "0000010011100100",
		"0110110010010011", "0011011011001001", "0110001110011100", "0011100111000110",
		"0110110011001001", "0110001100111001", "0111111010000001", "0001100011100111",
		"0000111100110011", "0011001111110000", "0010001011101110", "0100010001110111",
	};

	// 3-subset partitions (BC7 only).
	static readonly string[] Partition3Text =
	{
		"0011001102212222", "0001001122112221", "0000200122112211", "0222002200110111",
		"0000000011221122", "0011001100220022", "0022002211111111", "0011001122112211",
		"0000000011112222", "0000111111112222", "0000111122222222", "0012001200120012",
		"0112011201120112", "0122012201220122", "0011011211221222", "0011200122002220",
		"0001001101121122", "0111001120012200", "0000112211221122", "0022002200221111",
		"0111011102220222", "0001000122212221", "0000001101220122", "0000110022102210",
		"0122012200110000", "0012001211222222", "0110122112210110", "0000011012211221",
		"0022110211020022", "0110011020022222", "0011012201220011", "0000200022112221",
		"0000000211221222", "0222002200120011", "0011001200220222", "0120012001200120",
		"0000111122220000", "0120120120120120", "0120201212010120", "0011220011220011",
		"0011112222000011", "0101010122222222", "0000000021212121", "0022112200221122",
		"0022001100220011", "0220122102201221", "0101222222220101", "0000212121212121",
		"0101010101012222", "0222011102220111", "0002111200021112", "0000211221122112",
		"0222011101110222", "0002111211120002", "0110011001102222", "0000000021122112",
		"0110011022222222", "0022001100110022", "0022112211220022", "0000000000002112",
		"0002000100020001", "0222122202221222", "0101222222222222", "0111201122012220",
	};

	/// <summary>Anchor texel of subset 1 in each 2-subset partition (subset 0's anchor is texel 0).</summary>
	internal static readonly byte[] Anchor2 =
	{
		15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
		15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
		15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
		6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
	};

	/// <summary>Anchor texel of subset 1 in each 3-subset partition.</summary>
	internal static readonly byte[] Anchor3A =
	{
		3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
		3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
		8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
		3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
	};

	/// <summary>Anchor texel of subset 2 in each 3-subset partition.</summary>
	internal static readonly byte[] Anchor3B =
	{
		15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
		15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
		15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
		15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
	};

	static readonly byte[] Partition2 = Flatten( Partition2Text );
	static readonly byte[] Partition3 = Flatten( Partition3Text );

	static byte[] Flatten( string[] rows )
	{
		var table = new byte[rows.Length * 16];
		for ( int r = 0; r < rows.Length; r++ )
			for ( int i = 0; i < 16; i++ ) table[r * 16 + i] = (byte)(rows[r][i] - '0');
		return table;
	}

	public static int Subset2( int partition, int texel ) => Partition2[partition * 16 + texel];
	public static int Subset3( int partition, int texel ) => Partition3[partition * 16 + texel];
}
