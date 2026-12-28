namespace HedgehogEngine2.Formats;

using System;
using System.IO;

/// <summary>
/// LZ4 block format (no frame header), as PACx v4 chunks are stored: sequences of
/// { token, literal length ext, literals, u16 offset, match length ext }, the last sequence carrying only literals.
/// </summary>
public static class Lz4
{
	/// <summary>Decodes <paramref name="source"/> into <paramref name="destination"/>; returns the number of bytes written.</summary>
	public static int Decode( ReadOnlySpan<byte> source, Span<byte> destination )
	{
		int s = 0, d = 0;
		while ( s < source.Length )
		{
			int token = source[s++];

			int literals = token >> 4;
			if ( literals == 15 )
			{
				int b;
				do { b = source[s++]; literals += b; } while ( b == 255 );
			}
			if ( literals > 0 )
			{
				if ( s + literals > source.Length || d + literals > destination.Length )
					throw new InvalidDataException( "LZ4 literal run overflows its block." );
				source.Slice( s, literals ).CopyTo( destination.Slice( d ) );
				s += literals;
				d += literals;
			}

			if ( s >= source.Length ) break; // the final sequence has literals only

			int offset = source[s] | source[s + 1] << 8;
			s += 2;
			if ( offset == 0 || offset > d )
				throw new InvalidDataException( $"LZ4 match offset {offset} is outside the {d} bytes written so far." );

			int length = token & 15;
			if ( length == 15 )
			{
				int b;
				do { b = source[s++]; length += b; } while ( b == 255 );
			}
			length += 4;
			if ( d + length > destination.Length )
				throw new InvalidDataException( "LZ4 match overflows its block." );

			int from = d - offset;
			if ( offset >= length )
			{
				destination.Slice( from, length ).CopyTo( destination.Slice( d ) );
				d += length;
			}
			else
			{
				// Overlapping match: repeats the last `offset` bytes, so it must run forwards a byte at a time.
				for ( int i = 0; i < length; i++ )
					destination[d++] = destination[from + i];
			}
		}
		return d;
	}

	/// <summary>Decodes a block whose decompressed size is known.</summary>
	public static byte[] Decode( ReadOnlySpan<byte> source, int decompressedSize )
	{
		var output = new byte[decompressedSize];
		int written = Decode( source, output );
		if ( written != decompressedSize )
			throw new InvalidDataException( $"LZ4 block decoded to {written} bytes, expected {decompressedSize}." );
		return output;
	}
}
