namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>One texture of an NTSP package: its mips are blocks FirstBlock .. FirstBlock + BlockCount - 1, largest first.</summary>
public sealed class NtspEntry
{
	/// <summary>Position in the package's entry table (sorted by <see cref="Hash"/>).</summary>
	public int Index { get; internal set; }
	/// <summary>Java String.hashCode of <see cref="Name"/> &amp; 0x7FFFFFFF.</summary>
	public uint Hash { get; internal set; }
	public int FirstBlock { get; internal set; }
	/// <summary>Number of blocks = the DDS mip count.</summary>
	public int BlockCount { get; internal set; }
	public int Width { get; internal set; }
	public int Height { get; internal set; }
	/// <summary>Texture name without extension, e.g. <c>chr_sonic_cloth_abd</c>.</summary>
	public string Name { get; internal set; }
	/// <summary>File offset of the first block.</summary>
	public long DataOffset { get; internal set; }
	/// <summary>Sum of the block sizes: the pixel data of the complete DDS.</summary>
	public int DataSize { get; internal set; }
	/// <summary>True when the blocks are back to back (always in SxSG and Frontiers), so one read gets them all.</summary>
	public bool IsContiguous { get; internal set; }

	public override string ToString() => $"#{Index} {Name} {Width}x{Height}, blocks {FirstBlock}+{BlockCount}";
}

/// <summary>
/// NTSP v1 texture streaming package, <c>texture_streaming/&lt;package&gt;.ntsp</c> (notes/ntsp.md section 2). All
/// values little-endian; the magic is u32 0x4E545350, so the file starts with the bytes "PSTN":
/// <code>
/// 0x00 u32 magic, u32 version (1), u32 entryCount, u32 blockCount, u64 dataStart
/// 0x18 entry[entryCount], 0x18 bytes each, sorted ascending by hash, no duplicate hashes:
///        u32 hash (Java String.hashCode(name) &amp; 0x7FFFFFFF), u32 firstBlock, u32 blockCount, u16 width, u16 height,
///        u64 namePtr (absolute offset of a NUL-terminated ASCII name)
///      block[blockCount], 0x10 bytes each: u64 offset (absolute), u64 size
///      names, in entry order, ending at dataStart
/// dataStart: block data packed back to back, no compression, padding or checksum
/// </code>
/// One block is one mip level of one plain 2D texture, largest first; a texture's blocks are adjacent, so the
/// complete pixel data is one read. Opening reads only the tables (at most 315 KiB in SxSG). Instances are immutable
/// and thread-safe: every read opens its own stream through <see cref="IGameFiles"/>.
/// </summary>
public sealed class NtspPackage
{
	/// <summary>u32 0x4E545350, stored as the bytes "PSTN".</summary>
	public const uint Magic = 0x4E545350;
	/// <summary>Folder of the packages under the data root.</summary>
	public const string Folder = "texture_streaming";
	const int MaxMetadata = 64 << 20;

	public IGameFiles Files { get; }
	/// <summary>Path relative to the data root, e.g. <c>texture_streaming/character.ntsp</c>.</summary>
	public string Path { get; }
	/// <summary>Package name as stubs store it, e.g. <c>character</c>.</summary>
	public string Name { get; }
	public int Version { get; }
	public long FileSize { get; }
	/// <summary>File offset of the first block (= size of header, tables and names).</summary>
	public long DataStart { get; }
	/// <summary>Entries in table order (ascending hash).</summary>
	public IReadOnlyList<NtspEntry> Entries => entries;
	public int BlockCount => blockOffsets.Length;

	readonly NtspEntry[] entries;
	readonly uint[] hashes;
	readonly long[] blockOffsets;
	readonly long[] blockSizes;

	NtspPackage( IGameFiles files, string path, string name, int version, long fileSize, long dataStart,
		NtspEntry[] entries, long[] blockOffsets, long[] blockSizes )
	{
		Files = files;
		Path = path;
		Name = name;
		Version = version;
		FileSize = fileSize;
		DataStart = dataStart;
		this.entries = entries;
		this.blockOffsets = blockOffsets;
		this.blockSizes = blockSizes;
		hashes = new uint[entries.Length];
		for ( int i = 0; i < entries.Length; i++ ) hashes[i] = entries[i].Hash;
	}

	/// <summary><c>texture_streaming/&lt;package&gt;.ntsp</c>.</summary>
	public static string PathOf( string package ) => Folder + "/" + package + ".ntsp";

	/// <summary>The entry key: Java String.hashCode over the name's chars (h = 31 h + c), then &amp; 0x7FFFFFFF.</summary>
	public static uint Hash( string name )
	{
		int h = 0;
		foreach ( char c in name ) h = unchecked( 31 * h + c );
		return (uint)h & 0x7FFFFFFF;
	}

	/// <summary>Opens a package and reads its tables; throws <see cref="FileNotFoundException"/> if the file is missing.</summary>
	public static NtspPackage Open( IGameFiles files, string path )
	{
		if ( files == null ) throw new ArgumentNullException( nameof( files ) );
		if ( !files.FileExists( path ) ) throw new FileNotFoundException( $"{path} does not exist" );
		using var stream = files.OpenRead( path );
		long fileSize = stream.Length;
		if ( fileSize < 0x18 ) throw new InvalidDataException( $"{path}: too small for an NTSP header" );
		var header = new byte[0x18];
		StreamUtil.ReadExactly( stream, 0, header );
		uint magic = BinaryPrimitives.ReadUInt32LittleEndian( header );
		if ( magic != Magic ) throw new InvalidDataException( $"{path}: not an NTSP package (magic 0x{magic:X8})" );
		int version = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 4 ) );
		if ( version != 1 ) throw new NotSupportedException( $"{path}: NTSP version {version} is not supported" );
		uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan( 8 ) );
		uint blockCount = BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan( 12 ) );
		long dataStart = BinaryPrimitives.ReadInt64LittleEndian( header.AsSpan( 16 ) );
		long tablesEnd = 0x18 + entryCount * 0x18L + blockCount * 0x10L;
		if ( dataStart < tablesEnd || dataStart > fileSize || dataStart > MaxMetadata )
			throw new InvalidDataException( $"{path}: dataStart 0x{dataStart:X} does not fit {entryCount} entries and {blockCount} blocks" );

		var meta = new byte[dataStart];
		header.CopyTo( meta, 0 );
		StreamUtil.ReadExactly( stream, 0x18, meta.AsSpan( 0x18 ) );

		var blockOffsets = new long[blockCount];
		var blockSizes = new long[blockCount];
		long blockTable = 0x18 + entryCount * 0x18L;
		for ( int i = 0; i < blockCount; i++ )
		{
			int at = (int)(blockTable + i * 0x10L);
			long offset = BinaryPrimitives.ReadInt64LittleEndian( meta.AsSpan( at ) );
			long size = BinaryPrimitives.ReadInt64LittleEndian( meta.AsSpan( at + 8 ) );
			if ( offset < dataStart || size < 0 || size > int.MaxValue || offset > fileSize - size )
				throw new InvalidDataException( $"{path}: block {i} (0x{offset:X} + {size}) is outside the data" );
			blockOffsets[i] = offset;
			blockSizes[i] = size;
		}

		var entries = new NtspEntry[entryCount];
		for ( int i = 0; i < entryCount; i++ )
		{
			int at = 0x18 + i * 0x18;
			uint first = BinaryPrimitives.ReadUInt32LittleEndian( meta.AsSpan( at + 4 ) );
			uint count = BinaryPrimitives.ReadUInt32LittleEndian( meta.AsSpan( at + 8 ) );
			long namePtr = BinaryPrimitives.ReadInt64LittleEndian( meta.AsSpan( at + 16 ) );
			if ( count == 0 || first >= blockCount || count > blockCount - first )
				throw new InvalidDataException( $"{path}: entry {i} blocks {first}+{count} are outside the {blockCount} blocks" );
			if ( namePtr < tablesEnd || namePtr >= dataStart )
				throw new InvalidDataException( $"{path}: entry {i} name pointer 0x{namePtr:X} is outside the name pool" );
			int nameEnd = Array.IndexOf( meta, (byte)0, (int)namePtr );
			if ( nameEnd < 0 ) throw new InvalidDataException( $"{path}: entry {i} name is not terminated" );

			long total = 0;
			bool contiguous = true;
			for ( uint b = first; b < first + count; b++ )
			{
				total += blockSizes[b];
				if ( b > first && blockOffsets[b] != blockOffsets[b - 1] + blockSizes[b - 1] ) contiguous = false;
			}
			if ( total > int.MaxValue - 256 ) throw new InvalidDataException( $"{path}: entry {i} is larger than 2 GB" );

			entries[i] = new NtspEntry
			{
				Index = i,
				Hash = BinaryPrimitives.ReadUInt32LittleEndian( meta.AsSpan( at ) ),
				FirstBlock = (int)first,
				BlockCount = (int)count,
				Width = BinaryPrimitives.ReadUInt16LittleEndian( meta.AsSpan( at + 12 ) ),
				Height = BinaryPrimitives.ReadUInt16LittleEndian( meta.AsSpan( at + 14 ) ),
				Name = Encoding.ASCII.GetString( meta, (int)namePtr, nameEnd - (int)namePtr ),
				DataOffset = blockOffsets[first],
				DataSize = (int)total,
				IsContiguous = contiguous,
			};
		}

		string fileName = path.Replace( '\\', '/' );
		fileName = fileName[(fileName.LastIndexOf( '/' ) + 1)..];
		string name = fileName.EndsWith( ".ntsp", StringComparison.OrdinalIgnoreCase ) ? fileName[..^5] : fileName;
		return new NtspPackage( files, path, name, version, fileSize, dataStart, entries, blockOffsets, blockSizes );
	}

	/// <summary>
	/// The entry named <paramref name="name"/> (without extension, exact case), or null: a lower-bound binary search on
	/// the hash, then an ordinal name compare over the entries sharing that hash.
	/// </summary>
	public NtspEntry Find( string name )
	{
		if ( name == null ) return null;
		uint key = Hash( name );
		int lo = 0, hi = hashes.Length;
		while ( lo < hi )
		{
			int mid = (lo + hi) >> 1;
			if ( hashes[mid] < key ) lo = mid + 1; else hi = mid;
		}
		for ( ; lo < hashes.Length && hashes[lo] == key; lo++ )
			if ( string.Equals( entries[lo].Name, name, StringComparison.Ordinal ) ) return entries[lo];
		return null;
	}

	public long BlockOffset( int block ) => blockOffsets[block];
	public long BlockSize( int block ) => blockSizes[block];

	/// <summary>Reads every block of <paramref name="entry"/> (largest mip first) into <paramref name="destination"/>, which must hold <see cref="NtspEntry.DataSize"/> bytes.</summary>
	public void ReadEntry( NtspEntry entry, Span<byte> destination )
	{
		if ( destination.Length < entry.DataSize ) throw new ArgumentException( "Destination is smaller than the entry's data", nameof( destination ) );
		using var stream = Files.OpenRead( Path );
		if ( entry.IsContiguous )
		{
			StreamUtil.ReadExactly( stream, entry.DataOffset, destination.Slice( 0, entry.DataSize ) );
			return;
		}
		int done = 0;
		for ( int b = entry.FirstBlock; b < entry.FirstBlock + entry.BlockCount; b++ )
		{
			int size = (int)blockSizes[b];
			StreamUtil.ReadExactly( stream, blockOffsets[b], destination.Slice( done, size ) );
			done += size;
		}
	}

	/// <summary>All blocks of <paramref name="entry"/>, largest mip first: the pixel data of the complete DDS.</summary>
	public byte[] ReadEntry( NtspEntry entry )
	{
		var data = new byte[entry.DataSize];
		ReadEntry( entry, data );
		return data;
	}

	/// <summary>One block: mip level L of an entry is block <c>FirstBlock + L</c> (what a lazy mip source needs).</summary>
	public byte[] ReadBlock( int block )
	{
		var data = new byte[blockSizes[block]];
		using var stream = Files.OpenRead( Path );
		StreamUtil.ReadExactly( stream, blockOffsets[block], data );
		return data;
	}

	/// <summary>Opens the package's file for <see cref="ReadMip(Stream, NtspEntry, int, Span{byte})"/>.</summary>
	public Stream OpenRead() => Files.OpenRead( Path );

	/// <summary>Mip level <paramref name="mip"/> of <paramref name="entry"/> into <paramref name="destination"/>, which must have its size.</summary>
	public void ReadMip( Stream stream, NtspEntry entry, int mip, Span<byte> destination )
	{
		if ( mip < 0 || mip >= entry.BlockCount ) throw new ArgumentOutOfRangeException( nameof( mip ) );
		int block = entry.FirstBlock + mip;
		if ( destination.Length != blockSizes[block] ) throw new InvalidDataException( $"{Path}: level {mip} of {entry.Name} has {blockSizes[block]} bytes, not {destination.Length}" );
		StreamUtil.ReadExactly( stream, blockOffsets[block], destination );
	}

	/// <summary>Mip level <paramref name="mip"/> of <paramref name="entry"/>.</summary>
	public byte[] ReadMip( NtspEntry entry, int mip )
	{
		if ( mip < 0 || mip >= entry.BlockCount ) throw new ArgumentOutOfRangeException( nameof( mip ) );
		return ReadBlock( entry.FirstBlock + mip );
	}

	/// <summary>
	/// The format invariants of notes/ntsp.md section 2 that the reader does not rely on: hashes equal the Java hash of
	/// the names; the table is strictly ascending; entries' blocks follow each other and cover every block once; blocks
	/// are packed from dataStart to the end of the file. Empty when they all hold.
	/// </summary>
	public List<string> Validate()
	{
		var problems = new List<string>();
		for ( int i = 0; i < entries.Length; i++ )
		{
			var e = entries[i];
			if ( e.Hash != Hash( e.Name ) ) problems.Add( $"entry {i} {e.Name}: hash 0x{e.Hash:X8} != 0x{Hash( e.Name ):X8}" );
			if ( i > 0 && hashes[i] <= hashes[i - 1] ) problems.Add( $"entry {i} {e.Name}: hash not above the previous entry's" );
			if ( !e.IsContiguous ) problems.Add( $"entry {i} {e.Name}: blocks are not contiguous" );
		}
		var owner = new int[blockOffsets.Length];
		foreach ( var e in entries )
			for ( int b = e.FirstBlock; b < e.FirstBlock + e.BlockCount; b++ ) owner[b]++;
		for ( int b = 0; b < owner.Length; b++ )
			if ( owner[b] != 1 ) problems.Add( $"block {b} belongs to {owner[b]} entries" );
		long expected = DataStart;
		for ( int b = 0; b < blockOffsets.Length; b++ )
		{
			if ( blockOffsets[b] != expected ) { problems.Add( $"block {b} at 0x{blockOffsets[b]:X}, expected 0x{expected:X}" ); break; }
			expected += blockSizes[b];
		}
		if ( problems.Count == 0 && expected != FileSize ) problems.Add( $"blocks end at 0x{expected:X}, file size 0x{FileSize:X}" );
		return problems;
	}

	public override string ToString() => $"{Path} (v{Version}, {entries.Length} entries, {blockOffsets.Length} blocks)";
}
