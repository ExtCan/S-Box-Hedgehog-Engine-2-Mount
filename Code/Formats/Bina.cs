namespace HedgehogEngine2.Formats;

using System;
using System.IO;
using System.Text;

/// <summary>
/// BINA v2 container (<c>BINA210L</c>), used by most HE2 root resources (.skl.pxd, .anm.pxd, .pba, .asm, .level, .gedit,
/// .rfl, .btmesh, .pcmodel, ...). Layout: 0x10 header, then a DATA chunk with a 0x18 header and an additional header
/// (0x18 in every observed file); the payload ("data start", normally file offset 0x40) follows. Pointers inside the
/// payload are 64-bit offsets relative to the data start; the string table and the offset table follow the payload.
/// </summary>
public sealed class BinaFile
{
	public byte[] Data { get; }
	public string Version { get; }
	public int DataStart { get; }
	public int StringTableOffset { get; }
	public int StringTableSize { get; }
	public int OffsetTableSize { get; }

	BinaFile( byte[] data, string version, int dataStart, int strings, int stringsSize, int offsets )
	{
		Data = data;
		Version = version;
		DataStart = dataStart;
		StringTableOffset = strings;
		StringTableSize = stringsSize;
		OffsetTableSize = offsets;
	}

	public static bool IsBina( byte[] data ) =>
		data.Length >= 0x40 && data[0] == 'B' && data[1] == 'I' && data[2] == 'N' && data[3] == 'A';

	public static BinaFile Read( byte[] data )
	{
		if ( !IsBina( data ) ) throw new InvalidDataException( "Not a BINA file" );
		if ( data[7] != (byte)'L' ) throw new NotSupportedException( "Big-endian BINA is not supported" );
		var version = Encoding.ASCII.GetString( data, 4, 3 );
		if ( version[0] != '2' ) throw new NotSupportedException( $"BINA version {version} is not supported" );
		if ( data[0x10] != 'D' || data[0x11] != 'A' || data[0x12] != 'T' || data[0x13] != 'A' )
			throw new InvalidDataException( "BINA v2 file has no DATA chunk first" );
		int strings = BitConverter.ToInt32( data, 0x18 );
		int stringsSize = BitConverter.ToInt32( data, 0x1C );
		int offsets = BitConverter.ToInt32( data, 0x20 );
		int additional = BitConverter.ToUInt16( data, 0x24 );
		int dataStart = 0x10 + 0x18 + additional;
		if ( strings < 0 || stringsSize < 0 || offsets < 0 || (long)dataStart + strings + stringsSize + offsets > data.Length )
			throw new InvalidDataException( $"BINA tables reach past the end of the file ({data.Length} bytes)" );
		return new BinaFile( data, version, dataStart, strings, stringsSize, offsets );
	}

	/// <summary>A reader positioned at the data start, with offsets resolved relative to it.</summary>
	public DataReader Reader() => new( Data, DataStart, DataStart );

	/// <summary>The payload's first four bytes as text (e.g. "NAXP" for PXAN animations, "PBA " for physics bones).</summary>
	public string Magic => Encoding.ASCII.GetString( Data, DataStart, 4 );
}
