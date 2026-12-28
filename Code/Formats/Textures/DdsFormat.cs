namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;

/// <summary>
/// Pixel format of a DDS texture, named and numbered like DXGI_FORMAT without its prefix, so <c>(int)format</c> is the
/// code a DX10 header stores. <see cref="DdsFile"/> maps legacy headers (FourCC strings, numeric D3DFMT FourCCs,
/// RGB/luminance masks) to the same values.
/// <para>
/// Shadow Generations uses (notes/ntsp.md section 5): BC1, BC3, BC4, BC5, BC6H_UF16, BC6H_SF16, BC7, BC7_UNORM_SRGB
/// (one volume), R16G16B16A16_FLOAT, R32G32B32A32_FLOAT, R32_FLOAT, R16G16_FLOAT, R8_UNORM (legacy L8), B8G8R8A8_UNORM and
/// R8G8B8A8_UNORM. Everything is UNORM except the one BC7_UNORM_SRGB; no SNORM, BC2 or typeless format occurs.
/// </para>
/// <para>
/// s&amp;box <c>ImageFormat</c> that takes each format's bytes unchanged (<see cref="DdsFormats.SboxImageFormat"/>):
/// BC1 -> DXT1 (Vulkan BC1_RGBA, so punch-through alpha survives), BC2 -> DXT3, BC3 -> DXT5, BC4_UNORM -> ATI1N,
/// BC5_UNORM -> ATI2N, BC6H_UF16 -> BC6H, BC7 and BC7_UNORM_SRGB -> BC7 (sRGB through the shader's <c>[Srgb]</c> read),
/// R16G16B16A16_FLOAT -> RGBA16161616F, R32G32B32A32_FLOAT -> RGBA32323232F, R32_FLOAT -> R32F, R16G16_FLOAT -> RG1616F,
/// R8_UNORM / legacy L8 -> I8, B8G8R8A8_UNORM -> BGRA8888, R8G8B8A8_UNORM -> RGBA8888. s&amp;box has no signed BC6H:
/// BC6H_SF16 is decoded to R16G16B16A16_FLOAT by <see cref="Bc6h"/> (<see cref="TextureUpload.Build"/> does it).
/// </para>
/// </summary>
public enum DdsFormat
{
	UNKNOWN = 0,
	R32G32B32A32_FLOAT = 2,
	R32G32B32_FLOAT = 6,
	R16G16B16A16_FLOAT = 10,
	R16G16B16A16_UNORM = 11,
	R16G16B16A16_SNORM = 13,
	R32G32_FLOAT = 16,
	R10G10B10A2_UNORM = 24,
	R11G11B10_FLOAT = 26,
	R8G8B8A8_UNORM = 28,
	R8G8B8A8_UNORM_SRGB = 29,
	R16G16_FLOAT = 34,
	R16G16_UNORM = 35,
	R32_FLOAT = 41,
	R8G8_UNORM = 49,
	R16_FLOAT = 54,
	R16_UNORM = 56,
	R8_UNORM = 61,
	A8_UNORM = 65,
	BC1_UNORM = 71,
	BC1_UNORM_SRGB = 72,
	BC2_UNORM = 74,
	BC2_UNORM_SRGB = 75,
	BC3_UNORM = 77,
	BC3_UNORM_SRGB = 78,
	BC4_UNORM = 80,
	BC4_SNORM = 81,
	BC5_UNORM = 83,
	BC5_SNORM = 84,
	B5G6R5_UNORM = 85,
	B5G5R5A1_UNORM = 86,
	B8G8R8A8_UNORM = 87,
	B8G8R8X8_UNORM = 88,
	B8G8R8A8_UNORM_SRGB = 91,
	B8G8R8X8_UNORM_SRGB = 93,
	BC6H_UF16 = 95,
	BC6H_SF16 = 96,
	BC7_UNORM = 98,
	BC7_UNORM_SRGB = 99,
	B4G4R4A4_UNORM = 115,
}

/// <summary>Sizes, colour space and the s&amp;box upload format of <see cref="DdsFormat"/> values.</summary>
public static class DdsFormats
{
	/// <summary>Bytes per 4x4 block of a block-compressed format; 0 for every other format.</summary>
	public static int BlockBytes( this DdsFormat format ) => format switch
	{
		DdsFormat.BC1_UNORM or DdsFormat.BC1_UNORM_SRGB or DdsFormat.BC4_UNORM or DdsFormat.BC4_SNORM => 8,
		DdsFormat.BC2_UNORM or DdsFormat.BC2_UNORM_SRGB or DdsFormat.BC3_UNORM or DdsFormat.BC3_UNORM_SRGB or
		DdsFormat.BC5_UNORM or DdsFormat.BC5_SNORM or DdsFormat.BC6H_UF16 or DdsFormat.BC6H_SF16 or
		DdsFormat.BC7_UNORM or DdsFormat.BC7_UNORM_SRGB => 16,
		_ => 0,
	};

	public static bool IsBlockCompressed( this DdsFormat format ) => format.BlockBytes() != 0;

	/// <summary>Bytes per pixel of an uncompressed format; 0 for block-compressed and unknown formats.</summary>
	public static int BytesPerPixel( this DdsFormat format ) => format switch
	{
		DdsFormat.R32G32B32A32_FLOAT => 16,
		DdsFormat.R32G32B32_FLOAT => 12,
		DdsFormat.R16G16B16A16_FLOAT or DdsFormat.R16G16B16A16_UNORM or DdsFormat.R16G16B16A16_SNORM or
		DdsFormat.R32G32_FLOAT => 8,
		DdsFormat.R10G10B10A2_UNORM or DdsFormat.R11G11B10_FLOAT or DdsFormat.R8G8B8A8_UNORM or
		DdsFormat.R8G8B8A8_UNORM_SRGB or DdsFormat.R16G16_FLOAT or DdsFormat.R16G16_UNORM or DdsFormat.R32_FLOAT or
		DdsFormat.B8G8R8A8_UNORM or DdsFormat.B8G8R8X8_UNORM or DdsFormat.B8G8R8A8_UNORM_SRGB or
		DdsFormat.B8G8R8X8_UNORM_SRGB => 4,
		DdsFormat.R8G8_UNORM or DdsFormat.R16_FLOAT or DdsFormat.R16_UNORM or DdsFormat.B5G6R5_UNORM or
		DdsFormat.B5G5R5A1_UNORM or DdsFormat.B4G4R4A4_UNORM => 2,
		DdsFormat.R8_UNORM or DdsFormat.A8_UNORM => 1,
		_ => 0,
	};

	/// <summary>True if the readers know the format's size (every value of <see cref="DdsFormat"/> but UNKNOWN).</summary>
	public static bool IsKnown( this DdsFormat format ) => format.BlockBytes() != 0 || format.BytesPerPixel() != 0;

	/// <summary>True for the *_SRGB formats: the GPU decodes them sRGB -> linear when sampling.</summary>
	public static bool IsSrgb( this DdsFormat format ) => format is DdsFormat.BC1_UNORM_SRGB or DdsFormat.BC2_UNORM_SRGB or
		DdsFormat.BC3_UNORM_SRGB or DdsFormat.BC7_UNORM_SRGB or DdsFormat.R8G8B8A8_UNORM_SRGB or
		DdsFormat.B8G8R8A8_UNORM_SRGB or DdsFormat.B8G8R8X8_UNORM_SRGB;

	/// <summary>True for formats holding floating-point (HDR) values: BC6H and the *_FLOAT formats.</summary>
	public static bool IsFloat( this DdsFormat format ) => format is DdsFormat.BC6H_UF16 or DdsFormat.BC6H_SF16 or
		DdsFormat.R32G32B32A32_FLOAT or DdsFormat.R32G32B32_FLOAT or DdsFormat.R16G16B16A16_FLOAT or
		DdsFormat.R32G32_FLOAT or DdsFormat.R11G11B10_FLOAT or DdsFormat.R16G16_FLOAT or DdsFormat.R32_FLOAT or
		DdsFormat.R16_FLOAT;

	/// <summary>
	/// Bytes of one <paramref name="width"/> x <paramref name="height"/> x <paramref name="depth"/> image: block formats
	/// store each depth slice as whole 4x4 blocks (max(1, (w+3)/4) * max(1, (h+3)/4) * block bytes); uncompressed formats
	/// are tight (w * h * bytes per pixel, no row padding). This is both DDS's and s&amp;box's per-mip size. 0 for an
	/// unknown format.
	/// </summary>
	public static long ImageSize( this DdsFormat format, int width, int height, int depth = 1 )
	{
		int block = format.BlockBytes();
		if ( block != 0 )
			return (long)Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 ) * block * Math.Max( 1, depth );
		return (long)width * height * format.BytesPerPixel() * Math.Max( 1, depth );
	}

	/// <summary>
	/// Name of the s&amp;box <c>Sandbox.ImageFormat</c> member that takes data of this format unchanged (same bytes, same
	/// per-mip sizes), or null when s&amp;box has none (BC6H_SF16, SNORM, R8G8, 16-bit 5/6-bit packed formats). The glue maps
	/// the name to the enum. For *_SRGB formats the upload format is the UNORM one; the shader reads it with <c>[Srgb]</c>.
	/// </summary>
	public static string SboxImageFormat( this DdsFormat format ) => format switch
	{
		DdsFormat.BC1_UNORM or DdsFormat.BC1_UNORM_SRGB => "DXT1",
		DdsFormat.BC2_UNORM or DdsFormat.BC2_UNORM_SRGB => "DXT3",
		DdsFormat.BC3_UNORM or DdsFormat.BC3_UNORM_SRGB => "DXT5",
		DdsFormat.BC4_UNORM => "ATI1N",
		DdsFormat.BC5_UNORM => "ATI2N",
		DdsFormat.BC6H_UF16 => "BC6H",
		DdsFormat.BC7_UNORM or DdsFormat.BC7_UNORM_SRGB => "BC7",
		DdsFormat.R16G16B16A16_FLOAT => "RGBA16161616F",
		DdsFormat.R16G16B16A16_UNORM => "RGBA16161616",
		DdsFormat.R32G32B32A32_FLOAT => "RGBA32323232F",
		DdsFormat.R32G32_FLOAT => "RG3232F",
		DdsFormat.R32_FLOAT => "R32F",
		DdsFormat.R16G16_FLOAT => "RG1616F",
		DdsFormat.R16G16_UNORM => "RG1616",
		DdsFormat.R16_FLOAT => "R16F",
		DdsFormat.R16_UNORM => "R16",
		DdsFormat.R11G11B10_FLOAT => "R11G11B10F",
		DdsFormat.R10G10B10A2_UNORM => "RGBA1010102",
		DdsFormat.R8_UNORM => "I8",
		DdsFormat.A8_UNORM => "A8",
		DdsFormat.B8G8R8A8_UNORM or DdsFormat.B8G8R8A8_UNORM_SRGB => "BGRA8888",
		DdsFormat.B8G8R8X8_UNORM or DdsFormat.B8G8R8X8_UNORM_SRGB => "BGRX8888",
		DdsFormat.R8G8B8A8_UNORM or DdsFormat.R8G8B8A8_UNORM_SRGB => "RGBA8888",
		_ => null,
	};
}
