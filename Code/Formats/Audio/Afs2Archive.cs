namespace HedgehogEngine2.Formats;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// CRI AFS2 wave bank: an external <c>.awb</c> stream file, or the <c>AwbFile</c> blob embedded in an .acb. Little-endian:
/// <code>
/// 0x00 "AFS2"  0x04 u8 version (1/2)  0x05 u8 offset size (2/4)  0x06 u16 id size (2/4; 4 in every SxSG bank)
/// 0x08 s32 file count  0x0C u16 alignment (0x20)  0x0E u16 HCA subkey (0 = none)
/// 0x10 ids[count] (id size each), then offsets[count + 1] (offset size each, relative to the AFS2 start)
/// </code>
/// Entry i spans [align_up(offsets[i], alignment), offsets[i + 1]); the last offset is the bank's size. Entries are looked
/// up by id, not by position. Only the header and table of contents are kept; entry bytes are read on demand (from the
/// buffer for an embedded bank, or from the file for an external one, reading just the entry's range).
/// Thread-safe after construction.
/// </summary>
public sealed class Afs2Archive
{
	public int Version { get; }
	public int OffsetSize { get; }
	public int IdSize { get; }
	public int Count { get; }
	public int Alignment { get; }

	/// <summary>Modifies the game's HCA key for type-56 ciphers (see <see cref="HcaDecoder.MixKey"/>).</summary>
	public ushort Subkey { get; }

	/// <summary>Bytes of the header and table of contents.</summary>
	public int HeaderSize { get; }

	/// <summary>File holding the bank (relative to the data root) when it is read from disk, else null.</summary>
	public string Path { get; }

	/// <summary>Position of the AFS2 signature in its file or buffer.</summary>
	public long BaseOffset { get; }

	public IReadOnlyList<int> Ids => ids;

	readonly int[] ids;
	readonly long[] starts, ends; // absolute in the file or buffer
	readonly Dictionary<int, int> indexById;
	readonly byte[] buffer;
	readonly IGameFiles files;

	public static bool IsAfs2( ReadOnlySpan<byte> bytes ) =>
		bytes.Length >= 0x10 && bytes[0] == 'A' && bytes[1] == 'F' && bytes[2] == 'S' && bytes[3] == '2';

	Afs2Archive( ReadOnlySpan<byte> toc, long baseOffset, long length, byte[] buffer, IGameFiles files, string path )
	{
		if ( !IsAfs2( toc ) ) throw new InvalidDataException( $"{path ?? "AFS2"}: no AFS2 signature." );
		Version = toc[4];
		OffsetSize = toc[5];
		IdSize = BinaryPrimitives.ReadUInt16LittleEndian( toc[6..] );
		Count = BinaryPrimitives.ReadInt32LittleEndian( toc[8..] );
		Alignment = BinaryPrimitives.ReadUInt16LittleEndian( toc[0x0C..] );
		Subkey = BinaryPrimitives.ReadUInt16LittleEndian( toc[0x0E..] );
		if ( OffsetSize is not (2 or 4 or 8) || IdSize is not (2 or 4) || Count < 0 || Count > 1 << 20 )
			throw new InvalidDataException( $"{path ?? "AFS2"}: unsupported layout (offset size {OffsetSize}, id size {IdSize}, {Count} files)." );
		HeaderSize = TocSize( OffsetSize, IdSize, Count );
		if ( toc.Length < HeaderSize ) throw new InvalidDataException( $"{path ?? "AFS2"}: table of contents cut short ({toc.Length} of {HeaderSize} bytes)." );
		BaseOffset = baseOffset;
		Path = path;
		this.buffer = buffer;
		this.files = files;

		ids = new int[Count];
		starts = new long[Count];
		ends = new long[Count];
		indexById = new Dictionary<int, int>( Count );
		int idsAt = 0x10, offsetsAt = idsAt + Count * IdSize;
		int align = Math.Max( Alignment, 1 );
		for ( int i = 0; i < Count; i++ )
		{
			ids[i] = IdSize == 2
				? BinaryPrimitives.ReadUInt16LittleEndian( toc[(idsAt + 2 * i)..] )
				: (int)BinaryPrimitives.ReadUInt32LittleEndian( toc[(idsAt + 4 * i)..] );
			long start = Offset( toc, offsetsAt, i ), end = Offset( toc, offsetsAt, i + 1 );
			start = (start + align - 1) / align * align;
			if ( end < start ) end = start; // an empty entry whose padding reaches the next one
			if ( length >= 0 && end > length )
				throw new InvalidDataException( $"{path ?? "AFS2"}: entry {i} (id {ids[i]}) spans 0x{start:X}..0x{end:X}, bank is 0x{length:X} bytes." );
			starts[i] = baseOffset + start;
			ends[i] = baseOffset + end;
			indexById.TryAdd( ids[i], i );
		}
	}

	long Offset( ReadOnlySpan<byte> toc, int at, int i ) => OffsetSize switch
	{
		2 => BinaryPrimitives.ReadUInt16LittleEndian( toc[(at + 2 * i)..] ),
		4 => BinaryPrimitives.ReadUInt32LittleEndian( toc[(at + 4 * i)..] ),
		_ => BinaryPrimitives.ReadInt64LittleEndian( toc[(at + 8 * i)..] ),
	};

	/// <summary>Bytes of a header with this layout: 0x10 + ids + (count + 1) offsets.</summary>
	public static int TocSize( int offsetSize, int idSize, int count ) => 0x10 + count * idSize + (count + 1) * offsetSize;

	/// <summary>A bank held in memory (e.g. an .acb's AwbFile blob at <paramref name="offset"/>, <paramref name="length"/> bytes).</summary>
	public static Afs2Archive FromBytes( byte[] data, int offset = 0, int length = -1 )
	{
		if ( length < 0 ) length = data.Length - offset;
		return new Afs2Archive( data.AsSpan( offset, length ), offset, length, data, null, null );
	}

	/// <summary>A bank in a file (an external .awb, or an embedded bank at <paramref name="offset"/> of an .acb): reads only its table of contents.</summary>
	public static Afs2Archive Open( IGameFiles files, string path, long offset = 0, long length = -1 )
	{
		using var s = files.OpenRead( path );
		if ( length < 0 ) length = s.Length - offset;
		var head = new byte[0x10];
		StreamUtil.ReadExactly( s, offset, head );
		if ( !IsAfs2( head ) ) throw new InvalidDataException( $"{path}: no AFS2 signature at 0x{offset:X}." );
		int size = TocSize( head[5], BinaryPrimitives.ReadUInt16LittleEndian( head.AsSpan( 6 ) ), BinaryPrimitives.ReadInt32LittleEndian( head.AsSpan( 8 ) ) );
		if ( size < 0x10 || size > length ) throw new InvalidDataException( $"{path}: AFS2 table of contents of {size} bytes doesn't fit in {length}." );
		var toc = new byte[size];
		StreamUtil.ReadExactly( s, offset, toc );
		return new Afs2Archive( toc, offset, length, null, files, path );
	}

	/// <summary>
	/// A bank in a file whose table of contents is already known, e.g. from the copy an .acb keeps in its
	/// StreamAwbAfs2Header column, so the .awb is only touched when an entry is read.
	/// </summary>
	public static Afs2Archive FromHeader( ReadOnlySpan<byte> header, IGameFiles files, string path, long fileLength = -1 ) =>
		new( header, 0, fileLength, null, files, path );

	public bool Contains( int id ) => indexById.ContainsKey( id );

	/// <summary>Absolute byte range [start, end) of an entry in its file or buffer.</summary>
	public bool TryGetRange( int id, out long start, out long end )
	{
		if ( indexById.TryGetValue( id, out int i ) )
		{
			start = starts[i];
			end = ends[i];
			return true;
		}
		start = end = 0;
		return false;
	}

	/// <summary>Range of the i-th entry in stored order.</summary>
	public (long Start, long End) RangeAt( int index ) => (starts[index], ends[index]);

	/// <summary>An entry's bytes, read from the buffer or from just its range of the file.</summary>
	public byte[] Read( int id )
	{
		if ( !TryGetRange( id, out long start, out long end ) ) throw new KeyNotFoundException( $"{Path ?? "AFS2"}: no entry with id {id}." );
		return ReadRange( start, (int)(end - start) );
	}

	/// <summary>The first <paramref name="count"/> bytes of an entry (or fewer if it is shorter), e.g. an HCA header.</summary>
	public byte[] ReadHead( int id, int count )
	{
		if ( !TryGetRange( id, out long start, out long end ) ) throw new KeyNotFoundException( $"{Path ?? "AFS2"}: no entry with id {id}." );
		return ReadRange( start, (int)Math.Min( count, end - start ) );
	}

	byte[] ReadRange( long start, int count )
	{
		var result = new byte[count];
		if ( buffer != null )
		{
			buffer.AsSpan( (int)start, count ).CopyTo( result );
			return result;
		}
		using var s = files.OpenRead( Path );
		StreamUtil.ReadExactly( s, start, result );
		return result;
	}

	public override string ToString() => $"AFS2 v{Version} ({Count} files, id size {IdSize}, offset size {OffsetSize}, align {Alignment}, subkey {Subkey}){(Path != null ? " " + Path : "")}";
}
