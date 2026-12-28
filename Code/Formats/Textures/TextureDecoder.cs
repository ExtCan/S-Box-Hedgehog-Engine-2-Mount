namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;

/// <summary>
/// CPU decoding of one 2D image (a DDS subresource, or one depth slice of a volume mip) for previews and thumbnails:
/// <list type="bullet">
/// <item><see cref="DecodeRgba8"/>: LDR formats exactly as stored, no colour-space change (BC1/2/3/4/5/7 through
/// <see cref="BcDecoder"/>, RGBA8, BGRA8/BGRX8, R8/A8 as grey, R8G8 as (r, g, 0, 255));</item>
/// <item><see cref="DecodeFloat"/>: every format as linear float RGBA (BC6H through <see cref="Bc6h"/>, half and
/// float formats, R11G11B10F, 16-bit and 10-bit UNORM; one-channel formats replicated to grey);</item>
/// <item><see cref="Preview"/>: LDR as stored, HDR exposure-scaled, clamped and encoded linear -&gt; sRGB for display
/// (auto exposure divides by the 95th percentile of the mean of R, G, B, as tools/ntsp.py does).</item>
/// </list>
/// Not needed for rendering: s&amp;box uploads every SxSG format as stored except BC6H_SF16 (see <see cref="TextureUpload"/>).
/// </summary>
public static class TextureDecoder
{
	/// <summary>True when <see cref="DecodeRgba8"/> reproduces the stored values exactly.</summary>
	public static bool IsLdr( DdsFormat format ) => BcDecoder.CanDecode( format ) || format is DdsFormat.R8G8B8A8_UNORM or
		DdsFormat.R8G8B8A8_UNORM_SRGB or DdsFormat.B8G8R8A8_UNORM or DdsFormat.B8G8R8A8_UNORM_SRGB or
		DdsFormat.B8G8R8X8_UNORM or DdsFormat.B8G8R8X8_UNORM_SRGB or DdsFormat.R8_UNORM or DdsFormat.A8_UNORM or
		DdsFormat.R8G8_UNORM;

	/// <summary>True for formats <see cref="DecodeFloat"/> handles (all known formats but SNORM ones and BC SNORM).</summary>
	public static bool CanDecodeFloat( DdsFormat format ) => IsLdr( format ) || format is DdsFormat.BC6H_UF16 or
		DdsFormat.BC6H_SF16 or DdsFormat.R16G16B16A16_FLOAT or DdsFormat.R32G32B32A32_FLOAT or DdsFormat.R32G32B32_FLOAT or
		DdsFormat.R32G32_FLOAT or DdsFormat.R16G16_FLOAT or DdsFormat.R32_FLOAT or DdsFormat.R16_FLOAT or
		DdsFormat.R11G11B10_FLOAT or DdsFormat.R16G16B16A16_UNORM or DdsFormat.R16G16_UNORM or DdsFormat.R16_UNORM or
		DdsFormat.R10G10B10A2_UNORM;

	/// <summary>
	/// An LDR image as RGBA8 rows (width * 4 bytes each), exactly as stored. <paramref name="reconstructNormalZ"/>: BC5
	/// and R8G8 only, put the rebuilt normal Z in blue instead of 0.
	/// </summary>
	public static byte[] DecodeRgba8( DdsFormat format, ReadOnlySpan<byte> data, int width, int height, bool reconstructNormalZ = false )
	{
		var rgba = new byte[(long)width * height * 4];
		if ( BcDecoder.CanDecode( format ) )
		{
			BcDecoder.DecodeRgba8( format, data, width, height, rgba, reconstructNormalZ );
			return rgba;
		}
		int pixels = width * height;
		int bpp = format.BytesPerPixel();
		if ( bpp == 0 || data.Length < (long)pixels * bpp ) throw new ArgumentException( "Not enough data for the image size", nameof( data ) );
		switch ( format )
		{
			case DdsFormat.R8G8B8A8_UNORM:
			case DdsFormat.R8G8B8A8_UNORM_SRGB:
				data.Slice( 0, pixels * 4 ).CopyTo( rgba );
				break;
			case DdsFormat.B8G8R8A8_UNORM:
			case DdsFormat.B8G8R8A8_UNORM_SRGB:
			case DdsFormat.B8G8R8X8_UNORM:
			case DdsFormat.B8G8R8X8_UNORM_SRGB:
				bool opaque = format is DdsFormat.B8G8R8X8_UNORM or DdsFormat.B8G8R8X8_UNORM_SRGB;
				for ( int i = 0; i < pixels; i++ )
				{
					rgba[i * 4] = data[i * 4 + 2];
					rgba[i * 4 + 1] = data[i * 4 + 1];
					rgba[i * 4 + 2] = data[i * 4];
					rgba[i * 4 + 3] = opaque ? (byte)255 : data[i * 4 + 3];
				}
				break;
			case DdsFormat.R8_UNORM:
			case DdsFormat.A8_UNORM:
				for ( int i = 0; i < pixels; i++ )
				{
					byte v = data[i];
					rgba[i * 4] = v;
					rgba[i * 4 + 1] = v;
					rgba[i * 4 + 2] = v;
					rgba[i * 4 + 3] = 255;
				}
				break;
			case DdsFormat.R8G8_UNORM:
				for ( int i = 0; i < pixels; i++ )
				{
					rgba[i * 4] = data[i * 2];
					rgba[i * 4 + 1] = data[i * 2 + 1];
					rgba[i * 4 + 3] = 255;
				}
				break;
			default:
				throw new NotSupportedException( $"{format} is not an LDR format DecodeRgba8 handles" );
		}
		if ( reconstructNormalZ && format == DdsFormat.R8G8_UNORM )
		{
			for ( int i = 0; i < pixels; i++ )
			{
				float x = rgba[i * 4] / 127.5f - 1, y = rgba[i * 4 + 1] / 127.5f - 1;
				float z = MathF.Sqrt( Math.Clamp( 1 - x * x - y * y, 0f, 1f ) );
				rgba[i * 4 + 2] = (byte)Math.Clamp( (z * 0.5f + 0.5f) * 255f, 0f, 255f );
			}
		}
		return rgba;
	}

	/// <summary>
	/// An image as linear float RGBA (4 floats per pixel). UNORM formats map to 0..1; one-channel formats are replicated to
	/// R, G and B with alpha 1; two-channel formats give (r, g, 0, 1).
	/// </summary>
	public static float[] DecodeFloat( DdsFormat format, ReadOnlySpan<byte> data, int width, int height )
	{
		int pixels = width * height;
		var result = new float[(long)pixels * 4];
		if ( IsLdr( format ) )
		{
			var rgba = DecodeRgba8( format, data, width, height );
			for ( int i = 0; i < result.Length; i++ ) result[i] = rgba[i] / 255f;
			return result;
		}
		if ( format is DdsFormat.BC6H_UF16 or DdsFormat.BC6H_SF16 )
		{
			var halves = Bc6h.DecodeImage( data, width, height, format == DdsFormat.BC6H_SF16 );
			for ( int i = 0; i < result.Length; i++ ) result[i] = Half16( halves, i * 2 );
			return result;
		}
		int bpp = format.BytesPerPixel();
		if ( bpp == 0 || data.Length < (long)pixels * bpp ) throw new ArgumentException( "Not enough data for the image size", nameof( data ) );
		for ( int i = 0; i < pixels; i++ )
		{
			var px = data.Slice( i * bpp, bpp );
			float r, g = 0, b = 0, a = 1;
			switch ( format )
			{
				case DdsFormat.R16G16B16A16_FLOAT:
					r = Half16( px, 0 ); g = Half16( px, 2 ); b = Half16( px, 4 ); a = Half16( px, 6 );
					break;
				case DdsFormat.R32G32B32A32_FLOAT:
					r = Float32( px, 0 ); g = Float32( px, 4 ); b = Float32( px, 8 ); a = Float32( px, 12 );
					break;
				case DdsFormat.R32G32B32_FLOAT:
					r = Float32( px, 0 ); g = Float32( px, 4 ); b = Float32( px, 8 );
					break;
				case DdsFormat.R32G32_FLOAT:
					r = Float32( px, 0 ); g = Float32( px, 4 );
					break;
				case DdsFormat.R16G16_FLOAT:
					r = Half16( px, 0 ); g = Half16( px, 2 );
					break;
				case DdsFormat.R32_FLOAT:
					r = g = b = Float32( px, 0 );
					break;
				case DdsFormat.R16_FLOAT:
					r = g = b = Half16( px, 0 );
					break;
				case DdsFormat.R11G11B10_FLOAT:
					uint packed = BinaryPrimitives.ReadUInt32LittleEndian( px );
					r = SmallFloat( packed & 0x7FF, 6 );
					g = SmallFloat( (packed >> 11) & 0x7FF, 6 );
					b = SmallFloat( packed >> 22, 5 );
					break;
				case DdsFormat.R16G16B16A16_UNORM:
					r = Unorm16( px, 0 ); g = Unorm16( px, 2 ); b = Unorm16( px, 4 ); a = Unorm16( px, 6 );
					break;
				case DdsFormat.R16G16_UNORM:
					r = Unorm16( px, 0 ); g = Unorm16( px, 2 );
					break;
				case DdsFormat.R16_UNORM:
					r = g = b = Unorm16( px, 0 );
					break;
				case DdsFormat.R10G10B10A2_UNORM:
					uint v = BinaryPrimitives.ReadUInt32LittleEndian( px );
					r = (v & 1023) / 1023f; g = ((v >> 10) & 1023) / 1023f; b = ((v >> 20) & 1023) / 1023f; a = (v >> 30) / 3f;
					break;
				default:
					throw new NotSupportedException( $"{format} can't be decoded to float" );
			}
			result[i * 4] = r;
			result[i * 4 + 1] = g;
			result[i * 4 + 2] = b;
			result[i * 4 + 3] = a;
		}
		return result;
	}

	/// <summary>
	/// A viewable RGBA8 image of slice <paramref name="slice"/>, mip <paramref name="mip"/>, depth slice <paramref name="z"/>:
	/// LDR formats as stored (BC5/R8G8 normal maps with Z rebuilt in blue when <paramref name="reconstructNormalZ"/>);
	/// HDR/float formats multiplied by <paramref name="exposure"/> (divided by the 95th percentile of the mean of R, G, B
	/// when <paramref name="autoExposure"/>), clamped to 0..1 and encoded linear -&gt; sRGB. 16-bit and 10-bit UNORM data
	/// is shown as stored (scaled to 8 bits).
	/// </summary>
	public static byte[] Preview( DdsFile dds, int slice, int mip, int z = 0, float exposure = 1, bool autoExposure = true,
		bool reconstructNormalZ = true )
	{
		var data = dds.Subresource( slice, mip, z );
		int width = dds.MipWidth( mip ), height = dds.MipHeight( mip );
		if ( IsLdr( dds.Format ) ) return DecodeRgba8( dds.Format, data, width, height, reconstructNormalZ );
		var values = DecodeFloat( dds.Format, data, width, height );
		if ( !dds.Format.IsFloat() ) return ToRgba8( values, 1, false );
		if ( autoExposure ) exposure *= AutoExposure( values );
		return ToRgba8( values, exposure, true );
	}

	/// <summary>
	/// The exposure that maps the 95th percentile of the mean of R, G, B to 1 (1 when that is about 0): pass it to
	/// <see cref="ToRgba8"/>, or to <see cref="Preview"/> with autoExposure false to show every face of a cube alike.
	/// </summary>
	public static float AutoExposure( float[] values )
	{
		float p = Percentile95( values );
		return p > 1e-6f ? 1 / p : 1;
	}

	/// <summary>Float RGBA to RGBA8: RGB * exposure, clamped, optionally encoded linear -&gt; sRGB; alpha clamped. NaN becomes 0.</summary>
	public static byte[] ToRgba8( float[] values, float exposure, bool srgb )
	{
		var rgba = new byte[values.Length];
		for ( int i = 0; i < values.Length; i++ )
		{
			bool alpha = (i & 3) == 3;
			float v = alpha ? values[i] : values[i] * exposure;
			v = float.IsNaN( v ) ? 0 : Math.Clamp( v, 0f, 1f );
			if ( srgb && !alpha ) v = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow( v, 1 / 2.4f ) - 0.055f;
			rgba[i] = (byte)Math.Clamp( (int)(v * 255 + 0.5f), 0, 255 );
		}
		return rgba;
	}

	/// <summary>95th percentile (linear interpolation) of the mean of R, G, B, over at most ~256K sampled pixels.</summary>
	static float Percentile95( float[] values )
	{
		int pixels = values.Length / 4;
		if ( pixels == 0 ) return 0;
		int step = Math.Max( 1, pixels / 262144 );
		var lum = new float[(pixels + step - 1) / step];
		for ( int i = 0, k = 0; i < pixels && k < lum.Length; i += step, k++ )
		{
			float v = (values[i * 4] + values[i * 4 + 1] + values[i * 4 + 2]) / 3;
			lum[k] = float.IsNaN( v ) ? 0 : v;
		}
		Array.Sort( lum );
		double rank = 0.95 * (lum.Length - 1);
		int lo = (int)rank;
		int hi = Math.Min( lo + 1, lum.Length - 1 );
		return (float)(lum[lo] + (lum[hi] - lum[lo]) * (rank - lo));
	}

	static float Half16( ReadOnlySpan<byte> data, int at ) =>
		(float)BitConverter.UInt16BitsToHalf( BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) ) );

	static float Float32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.Slice( at ) );

	static float Unorm16( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) ) / 65535f;

	/// <summary>An unsigned 11- or 10-bit float (5-bit exponent, bias 15, no sign).</summary>
	static float SmallFloat( uint bits, int mantissaBits )
	{
		uint exponent = (bits >> mantissaBits) & 31, mantissa = bits & ((1u << mantissaBits) - 1);
		float fraction = mantissa / (float)(1 << mantissaBits);
		if ( exponent == 0 ) return fraction * MathF.Pow( 2, -14 );
		if ( exponent == 31 ) return mantissa == 0 ? float.PositiveInfinity : float.NaN;
		return (1 + fraction) * MathF.Pow( 2, (int)exponent - 15 );
	}
}
