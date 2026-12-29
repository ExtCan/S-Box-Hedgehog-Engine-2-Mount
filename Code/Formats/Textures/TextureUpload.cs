namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// A texture's pixel data in the order s&amp;box's texture builders take it: the smallest mip
/// first; inside each mip, every array slice / cube face together, in DDS order (cube faces +X, -X, +Y, -Y, +Z, -Z,
/// which is Vulkan's); a volume mip holds its depth slices front to back. Made by <see cref="TextureUpload.Build"/>.
/// <para>
/// The glue maps <see cref="SboxFormat"/> to <c>Sandbox.ImageFormat</c> (DXT1, DXT5, ATI1N, ATI2N, BC6H, BC7,
/// RGBA16161616F, RGBA32323232F, R32F, RG1616F, I8, BGRA8888, RGBA8888 in SxSG) and creates
/// <c>Texture.Create( Width, Height, f )</c>, <c>Texture.CreateCube( Width, Height, f )</c>,
/// <c>Texture.CreateArray( Width, Height, Slices, f )</c> or <c>Texture.CreateVolume( Width, Height, Depth, f )</c>
/// by <see cref="Kind"/>, then <c>.WithMips( MipCount ).WithData( Data )</c>. Partial chains (587 SxSG textures stop
/// before 1x1) keep their stored mip count. <see cref="IsSrgb"/> marks the one BC7_UNORM_SRGB volume: s&amp;box has no
/// sRGB image formats, so the shader decodes it (<c>[Srgb]</c> read); every other SxSG texture is UNORM and the HE2
/// shaders apply their own pow 2.2 to albedo.
/// </para>
/// </summary>
public sealed class TextureUploadData
{
	public TextureKind Kind { get; }
	/// <summary>Format of <see cref="Data"/>: the stored format, or R16G16B16A16_FLOAT when BC6H_SF16 was decoded.</summary>
	public DdsFormat Format { get; }
	/// <summary>Format of the DDS.</summary>
	public DdsFormat SourceFormat { get; }
	/// <summary><c>Sandbox.ImageFormat</c> member name for <see cref="Format"/>, or null when s&amp;box has none.</summary>
	public string SboxFormat { get; }
	/// <summary>The source format is *_SRGB: the shader must decode sRGB itself.</summary>
	public bool IsSrgb { get; }
	/// <summary>True when the pixels were decoded (BC6H_SF16 to R16G16B16A16_FLOAT).</summary>
	public bool Decoded { get; }
	public int Width { get; }
	public int Height { get; }
	/// <summary>Depth of a volume, 1 otherwise.</summary>
	public int Depth { get; }
	/// <summary>2D slices per mip: 1 for 2D textures and volumes, 6 per cube, array size for arrays.</summary>
	public int Slices { get; }
	public int MipCount { get; }
	/// <summary>All mips, smallest first.</summary>
	public byte[] Data { get; }

	readonly int[] levelOffsets;
	readonly int[] levelSizes;

	internal TextureUploadData( TextureKind kind, DdsFormat format, DdsFormat sourceFormat, bool decoded, int width, int height,
		int depth, int slices, int mipCount, byte[] data, int[] levelOffsets, int[] levelSizes )
	{
		Kind = kind;
		Format = format;
		SourceFormat = sourceFormat;
		SboxFormat = format.SboxImageFormat();
		IsSrgb = sourceFormat.IsSrgb();
		Decoded = decoded;
		Width = width;
		Height = height;
		Depth = depth;
		Slices = slices;
		MipCount = mipCount;
		Data = data;
		this.levelOffsets = levelOffsets;
		this.levelSizes = levelSizes;
	}

	/// <summary>Position in <see cref="Data"/> of mip level <paramref name="mip"/> (0 = largest) with all its slices.</summary>
	public int LevelOffset( int mip ) => levelOffsets[mip];

	/// <summary>Bytes of mip level <paramref name="mip"/> (0 = largest), all slices / depth slices.</summary>
	public int LevelSize( int mip ) => levelSizes[mip];

	/// <summary>Mip level <paramref name="mip"/> (0 = largest), all its slices.</summary>
	public ReadOnlySpan<byte> Level( int mip ) => Data.AsSpan( levelOffsets[mip], levelSizes[mip] );

	/// <summary>One picture of an array or a volume as a plain texture, in full size only. A number past the last picture gets the last.</summary>
	public TextureUploadData Picture( int number )
	{
		int count = Slices * Depth, size = levelSizes[0] / count;
		var pixels = Level( 0 ).Slice( Math.Clamp( number, 0, count - 1 ) * size, size ).ToArray();
		return new TextureUploadData( TextureKind.Texture2D, Format, SourceFormat, Decoded, Width, Height, 1, 1, 1, pixels, [0], [size] );
	}

	public override string ToString() =>
		$"{Kind} {Width}x{Height}{(Kind == TextureKind.Volume ? "x" + Depth : "")} x{Slices}, {MipCount} mips, {Format} -> {SboxFormat ?? "(no s&box format)"}{(Decoded ? " (decoded)" : "")}";
}

/// <summary>Reorders (and where s&amp;box can't take the stored format, decodes) a DDS for upload.</summary>
public static class TextureUpload
{
	/// <summary>Block rows of a BC6H image decoded per work item.</summary>
	const int BlockRowsPerItem = 16;

	/// <summary>
	/// The upload data of <paramref name="dds"/> (which must have its pixels). BC6H_SF16 is decoded to
	/// R16G16B16A16_FLOAT with <see cref="Bc6h"/> unless <paramref name="decodeSignedBc6h"/> is false; that is the only
	/// SxSG format s&amp;box can't take as stored. <paramref name="parallelFor"/> (count, body) may run the decode work
	/// items concurrently, e.g. <c>( n, body ) =&gt; Sandbox.Utility.Parallel.For( 0, n, body )</c>; it must call
	/// body(i) for every i in 0 .. count - 1 and return when all are done. Legacy cubes listing only some faces are
	/// rejected with <see cref="NotSupportedException"/>.
	/// </summary>
	public static TextureUploadData Build( DdsFile dds, bool decodeSignedBc6h = true, Action<int, Action<int>> parallelFor = null )
	{
		if ( dds == null ) throw new ArgumentNullException( nameof( dds ) );
		if ( !dds.HasData ) throw new ArgumentException( "The DDS has no pixel data (an NTSI stub header?)", nameof( dds ) );
		if ( dds.IsCube && dds.FaceCount != 6 ) throw new NotSupportedException( $"Cube with {dds.FaceCount} faces can't be uploaded" );

		var source = dds.Format;
		bool decode = decodeSignedBc6h && source == DdsFormat.BC6H_SF16;
		var format = decode ? DdsFormat.R16G16B16A16_FLOAT : source;
		int slices = dds.SliceCount, mips = dds.MipCount;

		var levelOffsets = new int[mips];
		var levelSizes = new int[mips];
		long total = 0;
		for ( int m = mips - 1; m >= 0; m-- )
		{
			long size = format.ImageSize( dds.MipWidth( m ), dds.MipHeight( m ), dds.MipDepth( m ) ) * slices;
			levelOffsets[m] = (int)total;
			levelSizes[m] = (int)size;
			total += size;
			if ( total > int.MaxValue ) throw new InvalidDataException( $"Upload data of {dds.Describe()} is larger than 2 GB" );
		}
		var data = new byte[total];

		if ( !decode )
		{
			for ( int m = 0; m < mips; m++ )
			{
				int sliceSize = levelSizes[m] / slices;
				for ( int s = 0; s < slices; s++ )
					dds.Subresource( s, m ).CopyTo( data.AsSpan( levelOffsets[m] + s * sliceSize, sliceSize ) );
			}
		}
		else
		{
			var items = new List<DecodeItem>();
			for ( int m = 0; m < mips; m++ )
			{
				int w = dds.MipWidth( m ), h = dds.MipHeight( m ), depth = dds.MipDepth( m );
				int sourceSize = dds.MipSliceSize( m ), imageSize = w * h * 8;
				int blockRows = Math.Max( 1, (h + 3) / 4 );
				for ( int s = 0; s < slices; s++ )
				{
					for ( int z = 0; z < depth; z++ )
					{
						int src = dds.SubresourceOffset( s, m ) + z * sourceSize;
						int dst = levelOffsets[m] + (s * depth + z) * imageSize;
						for ( int row = 0; row < blockRows; row += BlockRowsPerItem )
							items.Add( new DecodeItem( src, sourceSize, dst, imageSize, w, h, row ) );
					}
				}
			}

			void Run( int i )
			{
				var item = items[i];
				Bc6h.DecodeImage( dds.Data.AsSpan( item.Source, item.SourceSize ), item.Width, item.Height, true,
					data.AsSpan( item.Destination, item.DestinationSize ), item.FirstBlockRow, BlockRowsPerItem );
			}

			if ( parallelFor != null && items.Count > 1 ) parallelFor( items.Count, Run );
			else for ( int i = 0; i < items.Count; i++ ) Run( i );
		}

		return new TextureUploadData( dds.Kind, format, source, decode, dds.Width, dds.Height, dds.Depth, slices, mips, data,
			levelOffsets, levelSizes );
	}

	readonly struct DecodeItem
	{
		public readonly int Source, SourceSize, Destination, DestinationSize, Width, Height, FirstBlockRow;

		public DecodeItem( int source, int sourceSize, int destination, int destinationSize, int width, int height, int firstBlockRow )
		{
			Source = source;
			SourceSize = sourceSize;
			Destination = destination;
			DestinationSize = destinationSize;
			Width = width;
			Height = height;
			FirstBlockRow = firstBlockRow;
		}
	}
}
