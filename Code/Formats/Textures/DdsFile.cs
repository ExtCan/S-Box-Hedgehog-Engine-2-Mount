namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Text;

/// <summary>What a DDS file holds.</summary>
public enum TextureKind
{
	/// <summary>One 2D image and its mips.</summary>
	Texture2D,

	/// <summary>
	/// A cube: six faces in DDS order +X, -X, +Y, -Y, +Z, -Z (= Vulkan's, so s&amp;box takes them as they are). HE2 cubes
	/// are authored Y-up (+Y = sky); the conversion to s&amp;box's Z-up belongs in the shader's lookup vector. A DX10
	/// header may hold several cubes (<see cref="DdsFile.ArraySize"/>); SxSG has none.
	/// </summary>
	Cube,

	/// <summary>A 2D array (DX10 arraySize &gt; 1), e.g. the 3,944 four-slice BC6H <c>*_sg</c> GI textures.</summary>
	Array,

	/// <summary>A 3D texture; mip m holds max(1, depth &gt;&gt; m) depth slices, each a complete 2D image.</summary>
	Volume,
}

/// <summary>
/// A DDS texture: the 128-byte header ("DDS " + 124-byte DDS_HEADER), the 20-byte DDS_HEADER_DXT10 when the FourCC is
/// "DX10", then the pixel data, every case Shadow Generations has (notes/ntsp.md sections 5, 6, 9.3):
/// <list type="bullet">
/// <item>formats: DX10 DXGI codes, legacy FourCC strings DXT1/DXT2-5/ATI1/BC4U/BC4S/ATI2/BC5U/BC5S, numeric D3DFMT
/// FourCCs 36/110-116 (112 = R16G16_FLOAT, 113 = R16G16B16A16_FLOAT, 114 = R32_FLOAT, 116 = R32G32B32A32_FLOAT),
/// RGB masks (RGBA8, BGRA8, BGRX8 and a few more), luminance L8/L16/A8L8 and A8, all mapped to <see cref="DdsFormat"/>;</item>
/// <item>kind: volume when DX10 resourceDimension = 4 (texture3D), or for legacy headers when caps2 has DDSCAPS2_VOLUME
/// (0x200000) or the flags have DDSD_DEPTH (0x800000) with depth &gt; 1: the 144 legacy RGBA16F lfLocator volumes set
/// caps2 = 0x400000 instead. Cube when DX10 miscFlag has 0x4 or legacy caps2 has DDSCAPS2_CUBEMAP (0x200; the face count
/// is the number of face bits 0xFC00, 6 when none). Array when the DX10 arraySize &gt; 1. DX10 miscFlag 0x10000 (on most
/// BC7) is not a D3D11 flag and is ignored, as is miscFlags2 (alpha mode);</item>
/// <item>mipMapCount 0 means 1 mip; partial chains are kept as stored; bytes after the last subresource (the zero
/// padding of the 1,175 RGBA16F probe cubes) are ignored.</item>
/// </list>
/// Pixel data is slice-major: for each array slice / cube face, its mips largest first; a volume mip holds all its
/// depth slices. Per mip, block formats store max(1, (w+3)/4) * max(1, (h+3)/4) blocks per depth slice and uncompressed
/// formats are tight (<see cref="DdsFormats.ImageSize"/>). Nothing is copied: subresources are spans of
/// <see cref="Data"/>. Instances are immutable and may be shared between threads.
/// </summary>
public sealed class DdsFile
{
	/// <summary>"DDS " as a little-endian u32.</summary>
	public const uint Magic = 0x20534444;

	const uint FlagDepth = 0x800000; // DDSD_DEPTH
	const uint PfAlpha = 0x2, PfFourCC = 0x4, PfRgb = 0x40, PfLuminance = 0x20000;
	const uint Caps2Cubemap = 0x200, Caps2CubeFaces = 0xFC00, Caps2Volume = 0x200000;
	const uint MiscTextureCube = 0x4;
	const uint FourCCDx10 = 0x30315844; // "DX10"
	const int MaxDimension = 1 << 16;

	/// <summary>The buffer holding the file; the header starts at <see cref="HeaderOffset"/>.</summary>
	public byte[] Data { get; }
	public int HeaderOffset { get; }
	/// <summary>128 for legacy headers, 148 with the DX10 extension.</summary>
	public int HeaderSize { get; }
	/// <summary>Absolute position of the first pixel byte in <see cref="Data"/>.</summary>
	public int DataOffset => HeaderOffset + HeaderSize;
	/// <summary>False when only the header was parsed (the header copy inside an NTSI stub).</summary>
	public bool HasData { get; }

	// Header fields as stored.
	public uint Flags { get; }
	public uint PitchOrLinearSize { get; }
	public uint StoredDepth { get; }
	/// <summary>mipMapCount as stored (0 in 1,269 legacy files, meaning 1).</summary>
	public uint StoredMipCount { get; }
	public uint PixelFormatFlags { get; }
	public uint FourCC { get; }
	public uint RgbBitCount { get; }
	public uint RedMask { get; }
	public uint GreenMask { get; }
	public uint BlueMask { get; }
	public uint AlphaMask { get; }
	public uint Caps { get; }
	public uint Caps2 { get; }
	public bool IsDx10 { get; }
	/// <summary>DX10 header only: D3D10_RESOURCE_DIMENSION (2 = 1D, 3 = 2D, 4 = 3D).</summary>
	public uint ResourceDimension { get; }
	/// <summary>DX10 header only: misc flags (0x4 = cube; 0x10000 = unknown HE2 flag on most BC7).</summary>
	public uint MiscFlag { get; }
	public uint StoredArraySize { get; }
	/// <summary>DX10 header only: alpha mode (3 = opaque on the 31 BC6H_SF16 sky cubes).</summary>
	public uint MiscFlags2 { get; }

	public DdsFormat Format { get; }
	/// <summary>How a legacy header names the format ("DXT1", "ATI2", "D3DFMT 113", "masks", "L8"...); null for DX10.</summary>
	public string LegacyFormat { get; }
	/// <summary>"DX10" or "legacy &lt;LegacyFormat&gt;", as notes/ntsp.md's inventory table names storage.</summary>
	public string StorageLabel => IsDx10 ? "DX10" : "legacy " + LegacyFormat;

	public TextureKind Kind { get; }
	public int Width { get; }
	public int Height { get; }
	/// <summary>Depth of a volume, 1 for everything else.</summary>
	public int Depth { get; }
	/// <summary>Stored mip levels (at least 1; may be fewer than a full chain).</summary>
	public int MipCount { get; }
	/// <summary>DX10 arraySize (at least 1): number of array slices, or of cubes for a cube.</summary>
	public int ArraySize { get; }
	/// <summary>6 for cubes (fewer for a legacy cube that lists only some faces), 1 otherwise.</summary>
	public int FaceCount { get; }
	/// <summary>2D slices per mip level in DDS order: <see cref="ArraySize"/> * <see cref="FaceCount"/>.</summary>
	public int SliceCount => ArraySize * FaceCount;
	public bool IsCube => Kind == TextureKind.Cube;
	public bool IsVolume => Kind == TextureKind.Volume;

	/// <summary>Bytes of one slice's whole mip chain.</summary>
	public int SliceSize { get; }
	/// <summary>Bytes of every subresource: <see cref="SliceSize"/> * <see cref="SliceCount"/>.</summary>
	public int DataSize { get; }
	/// <summary>Bytes after the header in <see cref="Data"/> (0 when <see cref="HasData"/> is false).</summary>
	public int PayloadSize { get; }
	/// <summary>Bytes after the last subresource, ignored (zero padding on probe cubes).</summary>
	public int TrailingSize => PayloadSize - DataSize;

	readonly int[] mipOffsets; // within one slice, MipCount + 1 prefix sums

	DdsFile( byte[] data, int offset, bool hasData )
	{
		if ( data == null ) throw new ArgumentNullException( nameof( data ) );
		if ( offset < 0 || offset > data.Length || data.Length - offset < 128 )
			throw new InvalidDataException( "DDS file is shorter than its 128-byte header" );
		if ( U32( data, offset ) != Magic ) throw new InvalidDataException( "Not a DDS file (no \"DDS \" magic)" );
		if ( U32( data, offset + 4 ) != 124 ) throw new InvalidDataException( $"DDS header size is {U32( data, offset + 4 )}, expected 124" );

		Data = data;
		HeaderOffset = offset;
		Flags = U32( data, offset + 8 );
		uint height = U32( data, offset + 12 ), width = U32( data, offset + 16 );
		PitchOrLinearSize = U32( data, offset + 20 );
		StoredDepth = U32( data, offset + 24 );
		StoredMipCount = U32( data, offset + 28 );
		PixelFormatFlags = U32( data, offset + 80 );
		FourCC = U32( data, offset + 84 );
		RgbBitCount = U32( data, offset + 88 );
		RedMask = U32( data, offset + 92 );
		GreenMask = U32( data, offset + 96 );
		BlueMask = U32( data, offset + 100 );
		AlphaMask = U32( data, offset + 104 );
		Caps = U32( data, offset + 108 );
		Caps2 = U32( data, offset + 112 );

		bool volume, cube;
		int arraySize = 1, faces = 1;
		IsDx10 = (PixelFormatFlags & PfFourCC) != 0 && FourCC == FourCCDx10;
		if ( IsDx10 )
		{
			if ( data.Length - offset < 148 ) throw new InvalidDataException( "DDS file is shorter than its DX10 header" );
			HeaderSize = 148;
			uint dxgi = U32( data, offset + 128 );
			ResourceDimension = U32( data, offset + 132 );
			MiscFlag = U32( data, offset + 136 );
			StoredArraySize = U32( data, offset + 140 );
			MiscFlags2 = U32( data, offset + 144 );
			Format = (DdsFormat)dxgi;
			if ( dxgi > 255 || !Format.IsKnown() ) throw new NotSupportedException( $"DXGI format {dxgi} is not supported" );
			volume = ResourceDimension == 4;
			cube = (MiscFlag & MiscTextureCube) != 0;
			if ( StoredArraySize > 4096 ) throw new InvalidDataException( $"DDS array size {StoredArraySize} is implausible" );
			arraySize = Math.Max( 1, (int)StoredArraySize );
			if ( cube ) faces = 6;
		}
		else
		{
			HeaderSize = 128;
			Format = LegacyFormatOf( out string label );
			LegacyFormat = label;
			volume = (Caps2 & Caps2Volume) != 0 || ((Flags & FlagDepth) != 0 && StoredDepth > 1);
			cube = (Caps2 & Caps2Cubemap) != 0;
			if ( cube )
			{
				int listed = BitOperations.PopCount( Caps2 & Caps2CubeFaces );
				faces = listed == 0 ? 6 : listed;
			}
		}

		if ( volume && cube ) throw new InvalidDataException( "DDS header is both a volume and a cube" );
		if ( volume && arraySize > 1 ) throw new InvalidDataException( "DDS volume with an array size above 1" );
		if ( width == 0 || height == 0 || width > MaxDimension || height > MaxDimension )
			throw new InvalidDataException( $"DDS size {width}x{height} is invalid" );
		if ( volume && StoredDepth > MaxDimension ) throw new InvalidDataException( $"DDS depth {StoredDepth} is invalid" );
		if ( StoredMipCount > 32 ) throw new InvalidDataException( $"DDS mip count {StoredMipCount} is invalid" );

		Width = (int)width;
		Height = (int)height;
		Depth = volume ? Math.Max( 1, (int)StoredDepth ) : 1;
		MipCount = Math.Max( 1, (int)StoredMipCount );
		ArraySize = arraySize;
		FaceCount = faces;
		Kind = volume ? TextureKind.Volume : cube ? TextureKind.Cube : arraySize > 1 ? TextureKind.Array : TextureKind.Texture2D;

		mipOffsets = new int[MipCount + 1];
		long position = 0;
		for ( int m = 0; m < MipCount; m++ )
		{
			mipOffsets[m] = (int)position;
			position += Format.ImageSize( MipWidth( m ), MipHeight( m ), MipDepth( m ) );
			if ( position > int.MaxValue ) throw new InvalidDataException( "DDS mip chain is larger than 2 GB" );
		}
		mipOffsets[MipCount] = (int)position;
		long total = position * SliceCount;
		if ( total > int.MaxValue - DataOffset ) throw new InvalidDataException( "DDS data is larger than 2 GB" );
		SliceSize = (int)position;
		DataSize = (int)total;

		HasData = hasData;
		if ( hasData )
		{
			PayloadSize = data.Length - DataOffset;
			if ( PayloadSize < DataSize )
				throw new InvalidDataException( $"DDS data is truncated: {PayloadSize} bytes after the header, {DataSize} needed ({Describe()})" );
		}
	}

	/// <summary>True if <paramref name="data"/> starts with "DDS ".</summary>
	public static bool IsDds( ReadOnlySpan<byte> data ) =>
		data.Length >= 4 && data[0] == (byte)'D' && data[1] == (byte)'D' && data[2] == (byte)'S' && data[3] == (byte)' ';

	/// <summary>Parses a complete DDS file; throws if the pixel data is shorter than the header describes.</summary>
	public static DdsFile Read( byte[] data ) => new( data, 0, true );

	/// <summary>Parses only a header at <paramref name="offset"/> (pixel data may be absent), e.g. inside an NTSI stub.</summary>
	public static DdsFile ReadHeader( byte[] data, int offset = 0 ) => new( data, offset, false );

	public int MipWidth( int mip ) => Math.Max( 1, Width >> mip );
	public int MipHeight( int mip ) => Math.Max( 1, Height >> mip );
	/// <summary>Depth slices of a mip level: max(1, depth &gt;&gt; mip) for volumes, 1 otherwise.</summary>
	public int MipDepth( int mip ) => Math.Max( 1, Depth >> mip );

	/// <summary>Bytes of one slice's mip level (all its depth slices for a volume).</summary>
	public int MipSize( int mip )
	{
		CheckMip( mip );
		return mipOffsets[mip + 1] - mipOffsets[mip];
	}

	/// <summary>Bytes of one depth slice of a mip level (the mip size for non-volumes).</summary>
	public int MipSliceSize( int mip ) => MipSize( mip ) / MipDepth( mip );

	/// <summary>Absolute position in <see cref="Data"/> of slice <paramref name="slice"/>'s mip level <paramref name="mip"/>.</summary>
	public int SubresourceOffset( int slice, int mip )
	{
		if ( slice < 0 || slice >= SliceCount ) throw new ArgumentOutOfRangeException( nameof( slice ) );
		CheckMip( mip );
		return DataOffset + slice * SliceSize + mipOffsets[mip];
	}

	/// <summary>
	/// One mip level of one slice (array slice x cube face, in DDS order); for a volume, all its depth slices. Needs
	/// <see cref="HasData"/>.
	/// </summary>
	public ReadOnlySpan<byte> Subresource( int slice, int mip )
	{
		if ( !HasData ) throw new InvalidOperationException( "This DDS header has no pixel data" );
		return Data.AsSpan( SubresourceOffset( slice, mip ), MipSize( mip ) );
	}

	/// <summary>One depth slice <paramref name="z"/> of a volume's mip level (z = 0 for other kinds).</summary>
	public ReadOnlySpan<byte> Subresource( int slice, int mip, int z )
	{
		if ( z < 0 || z >= MipDepth( mip ) ) throw new ArgumentOutOfRangeException( nameof( z ) );
		int size = MipSliceSize( mip );
		return Subresource( slice, mip ).Slice( z * size, size );
	}

	/// <summary>The header bytes ("DDS " up to the end of the DX10 extension, if any).</summary>
	public ReadOnlySpan<byte> HeaderBytes => Data.AsSpan( HeaderOffset, HeaderSize );

	/// <summary>True when the mip chain goes down to 1x1 (computed from width and height, as ntsp.py does).</summary>
	public bool HasFullMipChain => MipCount == 32 - BitOperations.LeadingZeroCount( (uint)Math.Max( Width, Height ) );

	/// <summary>A one-line summary, e.g. "1024x1024 cube x6, 7 mips, BC6H_UF16 (DX10)".</summary>
	public string Describe()
	{
		var s = new StringBuilder();
		s.Append( Width ).Append( 'x' ).Append( Height );
		if ( IsVolume ) s.Append( 'x' ).Append( Depth ).Append( " volume" );
		else if ( IsCube ) s.Append( " cube x" ).Append( SliceCount );
		else if ( Kind == TextureKind.Array ) s.Append( " array x" ).Append( ArraySize );
		s.Append( ", " ).Append( MipCount ).Append( MipCount == 1 ? " mip, " : " mips, " );
		s.Append( Format ).Append( " (" ).Append( StorageLabel ).Append( ')' );
		return s.ToString();
	}

	public override string ToString() => Describe();

	void CheckMip( int mip )
	{
		if ( mip < 0 || mip >= MipCount ) throw new ArgumentOutOfRangeException( nameof( mip ) );
	}

	/// <summary>DirectXTex-style mapping of a legacy DDS_PIXELFORMAT; throws for formats the mount has no use for.</summary>
	DdsFormat LegacyFormatOf( out string label )
	{
		uint pf = PixelFormatFlags, bits = RgbBitCount, r = RedMask, g = GreenMask, b = BlueMask, a = AlphaMask;
		if ( (pf & PfFourCC) != 0 )
		{
			label = FourCCText( FourCC );
			switch ( label )
			{
				case "DXT1": return DdsFormat.BC1_UNORM;
				case "DXT2": case "DXT3": return DdsFormat.BC2_UNORM;
				case "DXT4": case "DXT5": return DdsFormat.BC3_UNORM;
				case "ATI1": case "BC4U": return DdsFormat.BC4_UNORM;
				case "BC4S": return DdsFormat.BC4_SNORM;
				case "ATI2": case "BC5U": return DdsFormat.BC5_UNORM;
				case "BC5S": return DdsFormat.BC5_SNORM;
			}
			// Numeric D3DFORMAT values stored in the FourCC field.
			label = $"D3DFMT {FourCC}";
			return FourCC switch
			{
				36 => DdsFormat.R16G16B16A16_UNORM,
				110 => DdsFormat.R16G16B16A16_SNORM,
				111 => DdsFormat.R16_FLOAT,
				112 => DdsFormat.R16G16_FLOAT,
				113 => DdsFormat.R16G16B16A16_FLOAT,
				114 => DdsFormat.R32_FLOAT,
				115 => DdsFormat.R32G32_FLOAT,
				116 => DdsFormat.R32G32B32A32_FLOAT,
				_ => throw new NotSupportedException( $"DDS FourCC '{FourCCText( FourCC )}' (0x{FourCC:X8}) is not supported" ),
			};
		}
		if ( (pf & PfRgb) != 0 )
		{
			label = "masks";
			if ( bits == 32 )
			{
				if ( r == 0xFF && g == 0xFF00 && b == 0xFF0000 && a == 0xFF000000 ) return DdsFormat.R8G8B8A8_UNORM;
				if ( r == 0xFF0000 && g == 0xFF00 && b == 0xFF && a == 0xFF000000 ) return DdsFormat.B8G8R8A8_UNORM;
				if ( r == 0xFF0000 && g == 0xFF00 && b == 0xFF && a == 0 ) return DdsFormat.B8G8R8X8_UNORM;
				if ( r == 0x3FF && g == 0xFFC00 && b == 0x3FF00000 && a == 0xC0000000 ) return DdsFormat.R10G10B10A2_UNORM;
				if ( r == 0xFFFF && g == 0xFFFF0000 && b == 0 && a == 0 ) return DdsFormat.R16G16_UNORM;
				if ( r == 0xFFFFFFFF && g == 0 && b == 0 && a == 0 ) return DdsFormat.R32_FLOAT;
			}
			else if ( bits == 16 )
			{
				if ( r == 0xF800 && g == 0x7E0 && b == 0x1F && a == 0 ) return DdsFormat.B5G6R5_UNORM;
				if ( r == 0x7C00 && g == 0x3E0 && b == 0x1F && a == 0x8000 ) return DdsFormat.B5G5R5A1_UNORM;
				if ( r == 0xF00 && g == 0xF0 && b == 0xF && a == 0xF000 ) return DdsFormat.B4G4R4A4_UNORM;
			}
			throw new NotSupportedException( $"DDS RGB masks {bits} bit {r:X8}/{g:X8}/{b:X8}/{a:X8} are not supported" );
		}
		if ( (pf & PfLuminance) != 0 )
		{
			// D3D11 has no luminance: L8 becomes R8_UNORM, which samples as (l, 0, 0, 1).
			if ( bits == 8 && r == 0xFF ) { label = "L8"; return DdsFormat.R8_UNORM; }
			if ( bits == 16 && r == 0xFFFF ) { label = "L16"; return DdsFormat.R16_UNORM; }
			if ( bits == 16 && r == 0xFF && a == 0xFF00 ) { label = "A8L8"; return DdsFormat.R8G8_UNORM; }
			throw new NotSupportedException( $"DDS luminance format {bits} bit {r:X8}/{a:X8} is not supported" );
		}
		if ( (pf & PfAlpha) != 0 && bits == 8 )
		{
			label = "A8";
			return DdsFormat.A8_UNORM;
		}
		throw new NotSupportedException( $"DDS pixel format flags 0x{pf:X} ({bits} bit) are not supported" );
	}

	static string FourCCText( uint fourCC )
	{
		var chars = new char[4];
		for ( int i = 0; i < 4; i++ )
		{
			int c = (int)(fourCC >> (8 * i)) & 0xFF;
			chars[i] = c >= 32 && c < 127 ? (char)c : '?';
		}
		return new string( chars );
	}

	static uint U32( byte[] data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at, 4 ) );
}
