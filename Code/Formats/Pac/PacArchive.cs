namespace HedgehogEngine2.Formats;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

/// <summary>
/// One file listed in a packfile. Root files hold their bytes in the root packfile; split-type files (textures,
/// models, materials, anims) appear in the root as proxies whose bytes live in one of the splits.
/// </summary>
public sealed class PacEntry
{
	public PacArchive Archive { get; internal set; }

	/// <summary>Resource type name from the type tree, e.g. <c>ResTexture</c>.</summary>
	public string Type { get; internal set; }

	/// <summary>File name without extension, e.g. <c>chr_shadow_body_abd</c>.</summary>
	public string Name { get; internal set; }

	/// <summary>Extension without the dot; may itself contain dots (<c>skl.pxd</c>).</summary>
	public string Ext { get; internal set; }

	public int Size { get; internal set; }
	public uint Uid { get; internal set; }

	/// <summary>1 = proxy (not here), 2 = BINA file, 4 = has split index (v405).</summary>
	public ushort Flags { get; internal set; }

	/// <summary>v405: the split holding a proxy's bytes; -1 for root files.</summary>
	public short SplitIndex { get; internal set; }

	internal long DataOffset;
	internal int Blob = -1; // -1 root, n = split n, -2 = some split (v402/v403/v301 store no index)

	public string FileName => Ext.Length > 0 ? Name + "." + Ext : Name;
	public bool IsProxy => (Flags & 1) != 0;
	public bool IsBina => (Flags & 2) != 0;

	/// <summary>The file's bytes, decoding only the compressed chunks that overlap it.</summary>
	public byte[] Read() => Archive.Read( this );

	/// <summary>Part of the file's bytes, less than <paramref name="length"/> at its end.</summary>
	public byte[] Read( int offset, int length ) => Archive.Read( this, offset, length );

	public override string ToString() => $"{Archive?.Key}/{FileName}";
}

/// <summary>
/// A byte range of a .pac file that decodes to one PACx-v3-layout packfile: the root or one split. LZ4 blobs are cut
/// into independent chunks (64 KiB decoded) and only the chunks a read overlaps are decoded. A blob whose compressed
/// size equals its decoded size is stored raw; its chunk table may be placeholder zeros, so that test comes first.
/// </summary>
public sealed class PacBlob
{
	readonly IGameFiles files;
	public string FilePath { get; }
	public long FileOffset { get; }
	public int CompressedSize { get; }
	public int UncompressedSize { get; }
	public bool Stored => CompressedSize == UncompressedSize;

	readonly bool deflate;
	readonly int[] chunkCSize, chunkUSize;
	readonly long[] chunkCOff, chunkUOff; // prefix sums, length n + 1
	readonly object gate = new();
	byte[] inflated;

	// A few decoded chunks: neighbouring files share their boundary chunks.
	const int CacheSize = 8;
	readonly int[] cacheIndex = { -1, -1, -1, -1, -1, -1, -1, -1 };
	readonly byte[][] cacheData = new byte[CacheSize][];
	int cacheNext;

	internal PacBlob( IGameFiles files, string filePath, long fileOffset, int compressedSize, int uncompressedSize, (int cs, int us)[] chunks, bool deflate )
	{
		this.files = files;
		FilePath = filePath;
		FileOffset = fileOffset;
		CompressedSize = compressedSize;
		UncompressedSize = uncompressedSize;
		this.deflate = deflate && !Stored;
		if ( Stored || this.deflate ) return;

		if ( chunks == null || chunks.Length == 0 )
			chunks = new[] { (compressedSize, uncompressedSize) };
		int n = chunks.Length;
		chunkCSize = new int[n];
		chunkUSize = new int[n];
		chunkCOff = new long[n + 1];
		chunkUOff = new long[n + 1];
		for ( int i = 0; i < n; i++ )
		{
			chunkCSize[i] = chunks[i].cs;
			chunkUSize[i] = chunks[i].us;
			chunkCOff[i + 1] = chunkCOff[i] + chunks[i].cs;
			chunkUOff[i + 1] = chunkUOff[i] + chunks[i].us;
		}
		if ( chunkCOff[n] != compressedSize || chunkUOff[n] != uncompressedSize )
			throw new InvalidDataException( $"{filePath}: chunk table sums to {chunkCOff[n]}/{chunkUOff[n]}, blob is {compressedSize}/{uncompressedSize}" );
	}

	/// <summary>Bytes [offset, offset + length) of the decoded blob. <paramref name="stream"/> optionally reuses an open stream of <see cref="FilePath"/>.</summary>
	public byte[] Read( long offset, int length, Stream stream = null )
	{
		if ( offset < 0 || length < 0 || offset + length > UncompressedSize )
			throw new ArgumentOutOfRangeException( nameof( offset ), $"{FilePath}: range 0x{offset:X}+{length} outside blob of {UncompressedSize}" );

		var result = new byte[length];
		if ( length == 0 ) return result;

		if ( Stored )
		{
			ReadFile( FileOffset + offset, result, stream );
			return result;
		}

		if ( deflate )
		{
			byte[] whole;
			lock ( gate ) whole = inflated ??= Inflate( stream );
			whole.AsSpan( (int)offset, length ).CopyTo( result );
			return result;
		}

		int first = ChunkAt( offset ), last = ChunkAt( offset + length - 1 );
		var decoded = new byte[last - first + 1][];
		bool missing = false;
		lock ( gate )
		{
			for ( int c = first; c <= last; c++ )
			{
				decoded[c - first] = Cached( c );
				missing |= decoded[c - first] == null;
			}
		}

		if ( missing )
		{
			// The compressed chunks are contiguous on disk: one read covers every chunk that isn't cached.
			int m0 = first, m1 = last;
			while ( decoded[m0 - first] != null ) m0++;
			while ( decoded[m1 - first] != null ) m1--;
			long start = chunkCOff[m0];
			var source = new byte[chunkCOff[m1 + 1] - start];
			ReadFile( FileOffset + start, source, stream );
			for ( int c = m0; c <= m1; c++ )
			{
				if ( decoded[c - first] != null ) continue;
				// Always LZ4 inside a compressed blob, even when a chunk's compressed size equals or exceeds its decoded size.
				var chunk = new byte[chunkUSize[c]];
				int written = Lz4.Decode( source.AsSpan( (int)(chunkCOff[c] - start), chunkCSize[c] ), chunk );
				if ( written != chunk.Length )
					throw new InvalidDataException( $"{FilePath}: chunk {c} decoded to {written} bytes, expected {chunk.Length}" );
				decoded[c - first] = chunk;
			}
			lock ( gate )
			{
				Remember( first, decoded[0] );
				if ( last != first ) Remember( last, decoded[^1] );
			}
		}

		int done = 0;
		for ( int c = first; c <= last; c++ )
		{
			var data = decoded[c - first];
			int from = (int)(offset + done - chunkUOff[c]);
			int n = Math.Min( data.Length - from, length - done );
			data.AsSpan( from, n ).CopyTo( result.AsSpan( done ) );
			done += n;
		}
		return result;
	}

	int ChunkAt( long offset )
	{
		int lo = 0, hi = chunkUSize.Length - 1;
		while ( lo < hi )
		{
			int mid = (lo + hi + 1) >> 1;
			if ( chunkUOff[mid] <= offset ) lo = mid; else hi = mid - 1;
		}
		return lo;
	}

	byte[] Cached( int chunk )
	{
		for ( int i = 0; i < CacheSize; i++ )
			if ( cacheIndex[i] == chunk ) return cacheData[i];
		return null;
	}

	void Remember( int chunk, byte[] data )
	{
		if ( Cached( chunk ) != null ) return;
		cacheIndex[cacheNext] = chunk;
		cacheData[cacheNext] = data;
		cacheNext = (cacheNext + 1) % CacheSize;
	}

	void ReadFile( long offset, Span<byte> destination, Stream stream )
	{
		if ( stream != null )
		{
			StreamUtil.ReadExactly( stream, offset, destination );
			return;
		}
		using var s = files.OpenRead( FilePath );
		StreamUtil.ReadExactly( s, offset, destination );
	}

	byte[] Inflate( Stream stream )
	{
		var source = new byte[CompressedSize];
		ReadFile( FileOffset, source, stream );
		var output = new byte[UncompressedSize];
		using var ds = new DeflateStream( new MemoryStream( source ), CompressionMode.Decompress ); // raw deflate, no zlib header
		int got = 0;
		while ( got < output.Length )
		{
			int n = ds.Read( output, got, output.Length - got );
			if ( n <= 0 ) throw new InvalidDataException( $"{FilePath}: deflate stream ended after {got} of {output.Length} bytes" );
			got += n;
		}
		return output;
	}
}

/// <summary>
/// Parsed directory of one PACx-v3-layout packfile: header, node trees, dependency table, data entries.
/// Offsets inside are u64 relative to the packfile's first byte.
/// </summary>
internal sealed class PacDirectory
{
	public string Version;
	public uint Uid, FileSize, DepCount;
	public readonly List<PacEntry> Entries = new();

	/// <summary>Split descriptors from the dependency table (root only).</summary>
	public readonly List<(string name, int cs, int us, long pos, (int, int)[] chunks)> Deps = new();

	public static PacDirectory Parse( PacBlob blob, DepKind depKind, Stream stream = null )
	{
		var h = blob.Read( 0, 0x30, stream );
		if ( h[7] != (byte)'L' ) throw new NotSupportedException( $"{blob.FilePath}: big-endian PACx is not supported" );
		var dir = new PacDirectory
		{
			Version = Encoding.ASCII.GetString( h, 4, 3 ),
			Uid = U32( h, 0x08 ),
			FileSize = U32( h, 0x0C ),
			DepCount = U32( h, 0x2C ),
		};
		uint trees = U32( h, 0x10 ), deps = U32( h, 0x14 ), entries = U32( h, 0x18 ), strings = U32( h, 0x1C );
		if ( dir.FileSize != (uint)blob.UncompressedSize )
			throw new InvalidDataException( $"{blob.FilePath}: inner packfile size {dir.FileSize} != blob size {blob.UncompressedSize}" );

		int depPos = 0x30 + (int)trees;
		int directoryEnd = depPos + (int)deps + (int)entries + (int)strings;
		var d = blob.Read( 0, directoryEnd, stream );
		var names = new Dictionary<string, string>( StringComparer.Ordinal ); // shares repeated type/extension strings

		foreach ( var (typeName, typeNode) in DataNodes( d, 0x30 ) )
		{
			int fileTree = (int)U64( d, typeNode + 8 );
			foreach ( var (fileName, fileNode) in DataNodes( d, fileTree ) )
			{
				int e = (int)U64( d, fileNode + 8 );
				long ext = (long)U64( d, e + 0x20 );
				dir.Entries.Add( new PacEntry
				{
					Type = Share( names, typeName ),
					Name = fileName,
					Ext = ext != 0 ? Share( names, CString( d, (int)ext ) ) : "",
					Uid = U32( d, e ),
					Size = (int)U32( d, e + 0x04 ),
					DataOffset = (long)U64( d, e + 0x10 ),
					Flags = U16( d, e + 0x28 ),
					SplitIndex = (short)U16( d, e + 0x2A ),
				} );
			}
		}

		if ( deps != 0 && depKind != DepKind.None )
		{
			int count = (int)U64( d, depPos );
			int data = (int)U64( d, depPos + 8 );
			for ( int i = 0; i < count; i++ )
			{
				switch ( depKind )
				{
					case DepKind.Lz4:
					{
						int p = data + i * 0x20;
						long name = (long)U64( d, p );
						int cc = (int)U32( d, p + 0x14 );
						int table = (int)U64( d, p + 0x18 );
						var chunks = new (int, int)[cc];
						for ( int k = 0; k < cc; k++ )
							chunks[k] = ((int)U32( d, table + 8 * k ), (int)U32( d, table + 8 * k + 4 ));
						dir.Deps.Add( (name != 0 ? CString( d, (int)name ) : null, (int)U32( d, p + 0x08 ), (int)U32( d, p + 0x0C ), U32( d, p + 0x10 ), chunks) );
						break;
					}
					case DepKind.Deflate:
					{
						int p = data + i * 0x18;
						long name = (long)U64( d, p );
						dir.Deps.Add( (name != 0 ? CString( d, (int)name ) : null, (int)U32( d, p + 0x08 ), (int)U32( d, p + 0x0C ), U32( d, p + 0x10 ), null) );
						break;
					}
					case DepKind.SiblingFiles:
					{
						long name = (long)U64( d, data + i * 8 );
						dir.Deps.Add( (name != 0 ? CString( d, (int)name ) : null, 0, 0, 0, null) );
						break;
					}
				}
			}
		}
		return dir;
	}

	static string Share( Dictionary<string, string> pool, string s )
	{
		if ( pool.TryGetValue( s, out var shared ) ) return shared;
		pool[s] = s;
		return s;
	}

	/// <summary>(full key, node offset) of every data node of a radix tree, in dataNodeIndices order.</summary>
	static IEnumerable<(string, int)> DataNodes( byte[] d, int tree )
	{
		int nodeCount = (int)U32( d, tree );
		int dataNodeCount = (int)U32( d, tree + 4 );
		int nodes = (int)U64( d, tree + 8 );
		int indices = (int)U64( d, tree + 16 );
		var memo = new string[nodeCount];
		for ( int i = 0; i < dataNodeCount; i++ )
		{
			int index = BinaryPrimitives.ReadInt32LittleEndian( d.AsSpan( indices + 4 * i ) );
			yield return (FullName( d, nodes, index, memo ), nodes + index * 0x28);
		}
	}

	// node (0x28): u64 name, u64 data, u64 childIndices, s32 parent, s32 global, s32 dataIndex, u16 childCount, u8 hasData, u8 bufStart.
	// A data node has no fragment of its own: its key is its ancestors' fragments joined from the root down.
	// Without recursion: a damaged archive's parents can run in a circle, and a stack overflow can't be caught.
	static string FullName( byte[] d, int nodes, int index, string[] memo )
	{
		var path = new List<int>();
		for ( int i = index; i >= 0 && memo[i] == null; i = BinaryPrimitives.ReadInt32LittleEndian( d.AsSpan( nodes + i * 0x28 + 0x18 ) ) )
		{
			if ( path.Count >= memo.Length ) throw new InvalidDataException( $"archive directory: node {index} is its own ancestor" );
			path.Add( i );
		}
		if ( path.Count == 0 ) return index < 0 ? "" : memo[index];

		int top = BinaryPrimitives.ReadInt32LittleEndian( d.AsSpan( nodes + path[^1] * 0x28 + 0x18 ) );
		var full = top < 0 ? "" : memo[top];
		for ( int k = path.Count - 1; k >= 0; k-- )
		{
			long name = (long)U64( d, nodes + path[k] * 0x28 );
			memo[path[k]] = full += name != 0 ? CString( d, (int)name ) : "";
		}
		return full;
	}

	internal static uint U32( byte[] b, int o ) => BinaryPrimitives.ReadUInt32LittleEndian( b.AsSpan( o ) );
	internal static ushort U16( byte[] b, int o ) => BinaryPrimitives.ReadUInt16LittleEndian( b.AsSpan( o ) );
	internal static ulong U64( byte[] b, int o ) => BinaryPrimitives.ReadUInt64LittleEndian( b.AsSpan( o ) );

	internal static string CString( byte[] b, int o )
	{
		int end = Array.IndexOf( b, (byte)0, o );
		if ( end < 0 ) end = b.Length;
		return Encoding.UTF8.GetString( b, o, end - o );
	}
}

internal enum DepKind { None, Lz4, Deflate, SiblingFiles }

/// <summary>
/// A PACx archive: v4 (402 Tokyo/Sakura/PPT2, 403 Frontiers/Origins, 405 Shadow Generations; outer container with
/// compressed root and splits in the same file) or v3 (301 Forces; plain packfile with splits in sibling .pac.NNN files).
/// Opening reads only the headers and the root directory; file data is read on demand.
/// </summary>
public sealed class PacArchive
{
	public IGameFiles Files { get; }

	/// <summary>Path of the archive relative to the data root, e.g. <c>character/shadow.pac</c>.</summary>
	public string Path { get; }

	/// <summary><see cref="Path"/> without the .pac extension, e.g. <c>character/shadow</c>. Parents are named by key.</summary>
	public string Key { get; }

	public string Version { get; private set; }
	public uint Uid { get; private set; }
	public ushort FlagsV4 { get; private set; }
	public ushort FlagsV3 { get; private set; }

	/// <summary>Keys of the parent archives, in stored order (e.g. <c>EffectCommon</c>, <c>stage/w01a10/w01a10_trr_cmn</c>).</summary>
	public IReadOnlyList<string> Parents => parents;

	/// <summary>Every file of the archive, including proxies for split files.</summary>
	public IReadOnlyList<PacEntry> Entries => entries;

	readonly List<string> parents = new();
	readonly List<PacEntry> entries = new();
	readonly Dictionary<string, PacEntry> byFileName = new( StringComparer.OrdinalIgnoreCase );
	PacBlob root;
	readonly List<Split> splits = new();

	sealed class Split
	{
		public PacBlob Blob;
		public Dictionary<(string, string), PacEntry> Map; // (type, file name) -> real entry; built on first use
	}

	PacArchive( IGameFiles files, string path )
	{
		Files = files;
		Path = path.Replace( '\\', '/' ).TrimStart( '/' );
		Key = KeyOf( Path );
	}

	/// <summary>Normalizes "stage\\w01a10\\x.pac" or "/stage/w01a10/x" to "stage/w01a10/x".</summary>
	public static string KeyOf( string path )
	{
		var key = path.Replace( '\\', '/' ).Trim( '/' );
		if ( key.EndsWith( ".pac", StringComparison.OrdinalIgnoreCase ) ) key = key[..^4];
		return key;
	}

	/// <summary>True if the file starts with the PACx signature (for archives without a .pac extension, like master.levels).</summary>
	public static bool IsPacx( IGameFiles files, string path )
	{
		try
		{
			if ( files.FileSize( path ) < 0x30 ) return false;
			var magic = StreamUtil.ReadRange( files, path, 0, 4 );
			return magic[0] == 'P' && magic[1] == 'A' && magic[2] == 'C' && magic[3] == 'x';
		}
		catch ( IOException )
		{
			return false;
		}
	}

	public static PacArchive Open( IGameFiles files, string path )
	{
		var pac = new PacArchive( files, path );
		using var s = files.OpenRead( pac.Path );
		pac.Load( s, s.Length );
		return pac;
	}

	void Load( Stream s, long length )
	{
		var h = new byte[0x20];
		StreamUtil.ReadExactly( s, 0, h );
		if ( h[0] != 'P' || h[1] != 'A' || h[2] != 'C' || h[3] != 'x' ) throw new InvalidDataException( $"{Path}: not a PACx file" );
		if ( h[7] != (byte)'L' ) throw new NotSupportedException( $"{Path}: big-endian PACx is not supported" );
		Version = Encoding.ASCII.GetString( h, 4, 3 );
		Uid = PacDirectory.U32( h, 0x08 );

		if ( h[4] == (byte)'3' ) LoadV3( s, length );
		else if ( h[4] == (byte)'4' ) LoadV4( s, h );
		else throw new NotSupportedException( $"{Path}: PACx version {Version} is not supported" );

		foreach ( var e in entries )
		{
			e.Archive = this;
			e.Blob = !e.IsProxy ? -1 : (e.Flags & 4) != 0 ? e.SplitIndex : -2;
			byFileName.TryAdd( e.FileName, e );
		}
	}

	void LoadV4( Stream s, byte[] h )
	{
		long rootOffset = PacDirectory.U32( h, 0x10 );
		int rootCs = (int)PacDirectory.U32( h, 0x14 );
		int rootUs = (int)PacDirectory.U32( h, 0x18 );
		FlagsV4 = PacDirectory.U16( h, 0x1C );
		FlagsV3 = PacDirectory.U16( h, 0x1E );
		bool lz4 = (FlagsV3 & 0x200) != 0;

		(int, int)[] rootChunks = null;
		if ( Version == "402" )
		{
			if ( lz4 ) rootChunks = ReadChunkTable( s, 0x20 );
		}
		else if ( (FlagsV4 & 0x80) != 0 )
		{
			var m = new byte[0x10];
			StreamUtil.ReadExactly( s, 0x20, m );
			uint parentsSize = PacDirectory.U32( m, 0 ), chunkTableSize = PacDirectory.U32( m, 4 );
			uint stringsSize = PacDirectory.U32( m, 8 ), offsetsSize = PacDirectory.U32( m, 12 );
			if ( parentsSize != 0 && (FlagsV4 & 0x02) != 0 )
			{
				// Parent pointers are absolute file offsets.
				var meta = new byte[0x30 + parentsSize + chunkTableSize + stringsSize + offsetsSize];
				StreamUtil.ReadExactly( s, 0, meta );
				int count = (int)PacDirectory.U64( meta, 0x30 );
				int data = (int)PacDirectory.U64( meta, 0x38 );
				for ( int i = 0; i < count; i++ )
					parents.Add( KeyOf( PacDirectory.CString( meta, (int)PacDirectory.U64( meta, data + 8 * i ) ) ) );
			}
			if ( chunkTableSize != 0 ) rootChunks = ReadChunkTable( s, 0x30 + parentsSize );
		}

		root = new PacBlob( Files, Path, rootOffset, rootCs, rootUs, rootChunks, !lz4 );
		var dir = PacDirectory.Parse( root, lz4 ? DepKind.Lz4 : DepKind.Deflate, s );
		entries.AddRange( dir.Entries );
		foreach ( var dep in dir.Deps )
			splits.Add( new Split { Blob = new PacBlob( Files, Path, dep.pos, dep.cs, dep.us, dep.chunks, !lz4 ) } );
	}

	void LoadV3( Stream s, long length )
	{
		root = new PacBlob( Files, Path, 0, (int)length, (int)length, null, false );
		var dir = PacDirectory.Parse( root, DepKind.SiblingFiles, s );
		entries.AddRange( dir.Entries );
		int slash = Path.LastIndexOf( '/' );
		string folder = slash < 0 ? "" : Path[..(slash + 1)];
		foreach ( var dep in dir.Deps )
		{
			if ( dep.name == null ) continue;
			string splitPath = folder + dep.name.Replace( '\\', '/' );
			if ( !Files.FileExists( splitPath ) ) continue;
			int size = (int)Files.FileSize( splitPath );
			splits.Add( new Split { Blob = new PacBlob( Files, splitPath, 0, size, size, null, false ) } );
		}
	}

	static (int, int)[] ReadChunkTable( Stream s, long position )
	{
		var c = new byte[4];
		StreamUtil.ReadExactly( s, position, c );
		int n = (int)PacDirectory.U32( c, 0 );
		var t = new byte[n * 8];
		StreamUtil.ReadExactly( s, position + 4, t );
		var chunks = new (int, int)[n];
		for ( int i = 0; i < n; i++ ) chunks[i] = ((int)PacDirectory.U32( t, 8 * i ), (int)PacDirectory.U32( t, 8 * i + 4 ));
		return chunks;
	}

	public int SplitCount => splits.Count;

	/// <summary>A file by <c>name.ext</c>, case-insensitive, or null.</summary>
	public PacEntry Find( string fileName ) => byFileName.TryGetValue( fileName, out var e ) ? e : null;

	public PacEntry Find( string name, string ext ) => Find( ext.Length > 0 ? name + "." + ext : name );

	public IEnumerable<PacEntry> OfExtension( string ext )
	{
		foreach ( var e in entries )
			if ( string.Equals( e.Ext, ext, StringComparison.OrdinalIgnoreCase ) ) yield return e;
	}

	/// <summary>Reads one file. Proxies are looked up in their split's directory, which is parsed on first use.</summary>
	public byte[] Read( PacEntry e )
	{
		var (blob, real) = Locate( e );
		return blob.Read( real.DataOffset, real.Size );
	}

	/// <summary>Reads part of a file, decoding only the chunks that overlap it; less than <paramref name="length"/> at its end.</summary>
	public byte[] Read( PacEntry e, int offset, int length )
	{
		var (blob, real) = Locate( e );
		if ( offset < 0 || offset > real.Size || length < 0 ) throw new ArgumentOutOfRangeException( nameof( offset ), $"{e}: {offset}+{length} of {real.Size}" );
		return blob.Read( real.DataOffset + offset, Math.Min( length, real.Size - offset ) );
	}

	(PacBlob Blob, PacEntry Real) Locate( PacEntry e )
	{
		if ( e.Archive != this ) throw new ArgumentException( $"{e} belongs to another archive" );
		if ( !e.IsProxy ) return (root, e);

		if ( e.Blob >= 0 && e.Blob < splits.Count && Lookup( e.Blob, e ) is { } direct ) return (splits[e.Blob].Blob, direct);

		for ( int i = 0; i < splits.Count; i++ )
			if ( Lookup( i, e ) is { } found ) return (splits[i].Blob, found);

		throw new FileNotFoundException( $"{this.Path}: {e.FileName} is not in any of its {splits.Count} splits" );
	}

	PacEntry Lookup( int split, PacEntry proxy )
	{
		var sp = splits[split];
		lock ( sp )
		{
			if ( sp.Map == null )
			{
				var dir = PacDirectory.Parse( sp.Blob, DepKind.None );
				var map = new Dictionary<(string, string), PacEntry>();
				foreach ( var se in dir.Entries )
					if ( !se.IsProxy ) map.TryAdd( (se.Type, se.FileName.ToLowerInvariant()), se );
				sp.Map = map;
			}
			return sp.Map.TryGetValue( (proxy.Type, proxy.FileName.ToLowerInvariant()), out var hit ) ? hit : null;
		}
	}

	public override string ToString() => $"{Key} (PACx{Version}, {entries.Count} files, {splits.Count} splits)";
}
