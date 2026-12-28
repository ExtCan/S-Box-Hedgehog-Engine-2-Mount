namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// NTSI v1 stub: what a streamed texture's <c>.dds</c> pac entry holds instead of pixels (6,982 of SxSG's 21,421
/// textures; notes/ntsp.md section 3). All values little-endian:
/// <code>
/// 0x00 "NTSI", u32 version (1), u32 reserved (0), u32 nameSize (strlen + 1), u32 inlineMipSize, i32 inlineMipIndex
/// 0x18 char package[nameSize]          -> texture_streaming/&lt;package&gt;.ntsp
///      u8   inlineMip[inlineMipSize]   copy of mip level inlineMipIndex, the first level with min(w, h) &lt;= 4
///      DDS header ("DDS " + 124 bytes, + 20 when DX10) describing the complete texture; no pixels follow
/// </code>
/// The stub never names its package entry: that is the pac entry's own name without ".dds" (exact case). Index -1 with
/// size 0 occurs on 67 BC7 textures whose partial chain never gets down to 4 px. Streamed textures are always plain 2D.
/// </summary>
public sealed class NtsiStub
{
	/// <summary>"NTSI" as a little-endian u32.</summary>
	public const uint Magic = 0x4953544E;

	/// <summary>The stub's bytes.</summary>
	public byte[] Data { get; }
	public int Version { get; }
	public uint Reserved { get; }
	/// <summary>Package name, e.g. <c>character</c> or <c>w01_stage</c>.</summary>
	public string Package { get; }
	public int InlineMipSize { get; }
	/// <summary>Mip level the inline copy holds, -1 when there is none.</summary>
	public int InlineMipIndex { get; }
	public int InlineMipOffset { get; }
	/// <summary>Position of the "DDS " header in <see cref="Data"/>.</summary>
	public int HeaderOffset { get; }
	/// <summary>The complete texture's header (no pixel data).</summary>
	public DdsFile Header { get; }
	/// <summary>Bytes after the DDS header (0 in every SxSG stub).</summary>
	public int TrailingBytes { get; }

	public ReadOnlySpan<byte> InlineMip => Data.AsSpan( InlineMipOffset, InlineMipSize );
	public ReadOnlySpan<byte> HeaderBytes => Data.AsSpan( HeaderOffset, Header.HeaderSize );
	/// <summary>Path of the package relative to the data root: <c>texture_streaming/&lt;package&gt;.ntsp</c>.</summary>
	public string PackagePath => NtspPackage.PathOf( Package );

	NtsiStub( byte[] data )
	{
		if ( !IsStub( data ) || data.Length < 0x18 ) throw new InvalidDataException( "Not an NTSI stub" );
		Data = data;
		Version = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 4 ) );
		if ( Version != 1 ) throw new NotSupportedException( $"NTSI version {Version} is not supported" );
		Reserved = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 8 ) );
		int nameSize = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 0x0C ) );
		InlineMipSize = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 0x10 ) );
		InlineMipIndex = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 0x14 ) );
		if ( nameSize < 1 || nameSize > data.Length - 0x18 ) throw new InvalidDataException( $"NTSI package name size {nameSize} is invalid" );
		if ( InlineMipSize < 0 || InlineMipSize > data.Length - 0x18 - nameSize )
			throw new InvalidDataException( $"NTSI inline mip size {InlineMipSize} is invalid" );

		int end = Array.IndexOf( data, (byte)0, 0x18, nameSize );
		Package = Encoding.ASCII.GetString( data, 0x18, (end < 0 ? 0x18 + nameSize : end) - 0x18 );
		InlineMipOffset = 0x18 + nameSize;
		HeaderOffset = InlineMipOffset + InlineMipSize;
		if ( !DdsFile.IsDds( data.AsSpan( HeaderOffset ) ) ) throw new InvalidDataException( "NTSI stub has no DDS header where expected" );
		Header = DdsFile.ReadHeader( data, HeaderOffset );
		TrailingBytes = data.Length - HeaderOffset - Header.HeaderSize;
	}

	public static bool IsStub( ReadOnlySpan<byte> data ) =>
		data.Length >= 4 && data[0] == (byte)'N' && data[1] == (byte)'T' && data[2] == (byte)'S' && data[3] == (byte)'I';

	public static NtsiStub Read( byte[] data ) => new( data );

	/// <summary>
	/// Structural mismatches between this stub's header and its package entry, which make a rebuild impossible: "size"
	/// (width/height), "mipcount" (blocks != mips), "not 2D", "block sizes" (some block is not the DDS size of its mip).
	/// Empty when the rebuild is valid; all 6,982 SxSG stubs pass (the checks of tools/ntsp.py verify).
	/// </summary>
	public List<string> CheckEntry( NtspPackage package, NtspEntry entry )
	{
		var problems = new List<string>();
		var h = Header;
		if ( entry.Width != h.Width || entry.Height != h.Height )
			problems.Add( $"size: package {entry.Width}x{entry.Height}, header {h.Width}x{h.Height}" );
		if ( entry.BlockCount != h.MipCount )
			problems.Add( $"mipcount: package {entry.BlockCount} blocks, header {h.MipCount} mips" );
		if ( h.SliceCount != 1 || h.IsVolume )
			problems.Add( $"not 2D: {h.Describe()}" );
		else
		{
			int n = Math.Min( entry.BlockCount, h.MipCount );
			for ( int m = 0; m < n; m++ )
			{
				long size = package.BlockSize( entry.FirstBlock + m );
				if ( size != h.MipSize( m ) )
				{
					problems.Add( $"block sizes: mip {m} block is {size} bytes, DDS size {h.MipSize( m )}" );
					break;
				}
			}
		}
		return problems;
	}

	/// <summary>Header oddities that do not affect the rebuild: reserved field set, bytes after the DDS header.</summary>
	public List<string> HeaderProblems()
	{
		var problems = new List<string>();
		if ( Reserved != 0 ) problems.Add( $"reserved = {Reserved}" );
		if ( TrailingBytes != 0 ) problems.Add( $"{TrailingBytes} bytes after the DDS header" );
		return problems;
	}

	public override string ToString() => $"NTSI v{Version} {Package} inline mip {InlineMipIndex} ({InlineMipSize} B), {Header.Describe()}";
}
