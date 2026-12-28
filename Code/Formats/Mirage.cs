namespace HedgehogEngine2.Formats;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

/// <summary>
/// Big-endian random-access reads for Mirage resources (.model, .terrain-model, .material, the *-anim family, .light).
/// Positions are absolute in <see cref="Data"/>. Offset fields hold values relative to <see cref="Origin"/>;
/// <see cref="Offset(int)"/> turns them into absolute positions.
/// </summary>
public sealed class BigEndianReader
{
	public readonly byte[] Data;
	public readonly int Origin;
	public int Position;
	readonly HashSet<int> offsetFields;

	public BigEndianReader( byte[] data, int origin, int position, HashSet<int> offsetFields = null )
	{
		Data = data;
		Origin = origin;
		Position = position;
		this.offsetFields = offsetFields;
	}

	public BigEndianReader At( int position ) => new( Data, Origin, position, offsetFields );
	public void Skip( int count ) => Position += count;

	// Absolute reads.
	public byte U8( int at ) => Data[at];
	public sbyte I8( int at ) => (sbyte)Data[at];
	public ushort U16( int at ) => BinaryPrimitives.ReadUInt16BigEndian( Data.AsSpan( at, 2 ) );
	public short I16( int at ) => BinaryPrimitives.ReadInt16BigEndian( Data.AsSpan( at, 2 ) );
	public uint U32( int at ) => BinaryPrimitives.ReadUInt32BigEndian( Data.AsSpan( at, 4 ) );
	public int I32( int at ) => BinaryPrimitives.ReadInt32BigEndian( Data.AsSpan( at, 4 ) );
	public float F32( int at ) => BinaryPrimitives.ReadSingleBigEndian( Data.AsSpan( at, 4 ) );
	public float F16( int at ) => (float)BitConverter.UInt16BitsToHalf( U16( at ) );
	public Vector2 Vec2( int at ) => new( F32( at ), F32( at + 4 ) );
	public Vector3 Vec3( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );
	public Vector4 Vec4( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );

	/// <summary>A quaternion stored x, y, z, w.</summary>
	public Quaternion Quat( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );

	/// <summary>
	/// A 4x4 matrix stored row by row for column vectors (translation in the 4th column, as Mirage stores bind
	/// matrices), returned in System.Numerics' row-vector convention (translation in M41..M43): the transpose.
	/// </summary>
	public Matrix4x4 Matrix( int at ) => new(
		F32( at ), F32( at + 16 ), F32( at + 32 ), F32( at + 48 ),
		F32( at + 4 ), F32( at + 20 ), F32( at + 36 ), F32( at + 52 ),
		F32( at + 8 ), F32( at + 24 ), F32( at + 40 ), F32( at + 56 ),
		F32( at + 12 ), F32( at + 28 ), F32( at + 44 ), F32( at + 60 ) );

	public float[] Floats( int at, int count )
	{
		var result = new float[count];
		for ( int i = 0; i < count; i++ ) result[i] = F32( at + i * 4 );
		return result;
	}

	public ReadOnlySpan<byte> Span( int at, int count ) => Data.AsSpan( at, count );

	/// <summary>True if <paramref name="at"/> is listed in the resource's offset table.</summary>
	public bool IsOffsetField( int at ) => offsetFields != null && offsetFields.Contains( at );

	/// <summary>
	/// Reads the offset field at <paramref name="at"/> and returns the absolute target position, or -1 for null: a zero
	/// value in a field the offset table does not list.
	/// </summary>
	public int Offset( int at )
	{
		uint value = U32( at );
		if ( value == 0 && !IsOffsetField( at ) ) return -1;
		return Origin + (int)value;
	}

	/// <summary>The NUL-terminated string an offset field points at, or null.</summary>
	public string String( int at ) => CString( Offset( at ) );

	/// <summary>A NUL-terminated ASCII string at an absolute position, or null for a negative position.</summary>
	public string CString( int at )
	{
		if ( at < 0 || at >= Data.Length ) return null;
		int end = Array.IndexOf( Data, (byte)0, at );
		if ( end < 0 ) end = Data.Length;
		return Encoding.ASCII.GetString( Data, at, end - at );
	}

	/// <summary>A fixed-size field padded with NULs or spaces.</summary>
	public string FixedString( int at, int size )
	{
		int end = Array.IndexOf( Data, (byte)0, at, size );
		return Encoding.ASCII.GetString( Data, at, (end < 0 ? at + size : end) - at ).TrimEnd( ' ' );
	}

	// Cursor reads.
	public byte U8() { var v = U8( Position ); Position += 1; return v; }
	public sbyte I8() { var v = I8( Position ); Position += 1; return v; }
	public ushort U16() { var v = U16( Position ); Position += 2; return v; }
	public short I16() { var v = I16( Position ); Position += 2; return v; }
	public uint U32() { var v = U32( Position ); Position += 4; return v; }
	public int I32() { var v = I32( Position ); Position += 4; return v; }
	public float F32() { var v = F32( Position ); Position += 4; return v; }
	public float F16() { var v = F16( Position ); Position += 2; return v; }
	public Vector2 Vec2() { var v = Vec2( Position ); Position += 8; return v; }
	public Vector3 Vec3() { var v = Vec3( Position ); Position += 12; return v; }
	public Vector4 Vec4() { var v = Vec4( Position ); Position += 16; return v; }
	public Quaternion Quat() { var v = Quat( Position ); Position += 16; return v; }
	public Matrix4x4 Matrix() { var v = Matrix( Position ); Position += 64; return v; }
	public int Offset() { var v = Offset( Position ); Position += 4; return v; }
	public string String() { var v = String( Position ); Position += 4; return v; }
}

/// <summary>
/// A node of a sample-chunk v2 tree: 16-byte header {u32 flags|size, u32 value, char[8] name (space padded)}.
/// Size (low 29 bits) includes the header and all children; 0x20000000 marks a leaf, 0x40000000 the last sibling.
/// </summary>
public sealed class MirageNode
{
	public readonly string Name;
	public readonly uint Value;
	/// <summary>Absolute position of the node header.</summary>
	public readonly int Position;
	public readonly int Size;
	public readonly bool IsLeaf;
	public readonly bool IsLast;
	public readonly List<MirageNode> Children = new();

	public MirageNode( string name, uint value, int position, int size, bool isLeaf, bool isLast )
	{
		Name = name;
		Value = value;
		Position = position;
		Size = size;
		IsLeaf = isLeaf;
		IsLast = isLast;
	}

	/// <summary>Leaf payload (e.g. AABBVal's two float4) starts after the header.</summary>
	public int PayloadStart => Position + 16;
	public int PayloadSize => Size - 16;

	/// <summary>First descendant with this name (depth-first), or null.</summary>
	public MirageNode Find( string name )
	{
		foreach ( var child in Children )
		{
			if ( child.Name == name ) return child;
			var found = child.Find( name );
			if ( found != null ) return found;
		}
		return null;
	}

	public override string ToString() => $"{Name}={Value}";
}

public enum MirageKind
{
	/// <summary>Sample-chunk v2: root header {0x80000000|size, 0x0133054A, offset table pos, offset count}, node tree, data.</summary>
	SampleChunk,
	/// <summary>Legacy header {fileSize, dataVersion, dataSize, dataOffset, offsetTableOffset, fileNameOffset}.</summary>
	Legacy,
}

/// <summary>
/// One Mirage resource with its offsets normalised to big-endian origin-relative u32 values, so one reader handles
/// every variant (see notes/model.md section 3):
/// <list type="bullet">
/// <item>sample-chunk v2 (.model, .terrain-model, .material): origin = resource start + 0x10; the data follows the
/// header of the deepest last node, which is always <c>Contexts</c> (its value is the data version);</item>
/// <item>the same inside a NEDARCV1 <c>NEDMDLV5</c> block, whose offset fields are little-endian and relative to the
/// field itself (patched on a private copy);</item>
/// <item>legacy (the *-anim family and .light): origin = dataOffset (0x18); the root struct is at the origin.</item>
/// </list>
/// </summary>
public sealed class MirageResource
{
	public const uint SampleChunkSignature = 0x0133054A;
	const uint RootFlag = 0x80000000, LeafFlag = 0x20000000, LastFlag = 0x40000000, SizeMask = 0x1FFFFFFF;

	public MirageKind Kind { get; }
	/// <summary>The buffer holding the resource (a private copy when offsets had to be patched).</summary>
	public byte[] Data { get; }
	/// <summary>Absolute start and length of the resource in <see cref="Data"/>.</summary>
	public int Start { get; }
	public int Length { get; }
	/// <summary>Absolute position offsets are relative to.</summary>
	public int Origin { get; }
	/// <summary>Absolute position of the root data struct.</summary>
	public int DataStart { get; }
	/// <summary>Data version: the Contexts node value (sample chunk) or the header's dataVersion (legacy).</summary>
	public uint Version { get; }
	/// <summary>Top-level nodes of a sample chunk (empty for legacy resources).</summary>
	public IReadOnlyList<MirageNode> Nodes { get; }
	/// <summary>Absolute positions of every offset field, in offset-table order.</summary>
	public IReadOnlyList<int> OffsetFields { get; }
	/// <summary>The legacy header's file name, if any.</summary>
	public string FileName { get; }

	readonly HashSet<int> offsetSet;

	MirageResource( MirageKind kind, byte[] data, int start, int length, int origin, int dataStart, uint version,
		IReadOnlyList<MirageNode> nodes, int[] offsetFields, string fileName )
	{
		Kind = kind;
		Data = data;
		Start = start;
		Length = length;
		Origin = origin;
		DataStart = dataStart;
		Version = version;
		Nodes = nodes;
		OffsetFields = offsetFields;
		FileName = fileName;
		offsetSet = new HashSet<int>( offsetFields );
	}

	/// <summary>A reader at the root data struct.</summary>
	public BigEndianReader Reader() => new( Data, Origin, DataStart, offsetSet );

	/// <summary>A reader at an absolute position.</summary>
	public BigEndianReader Reader( int position ) => new( Data, Origin, position, offsetSet );

	public bool IsOffsetField( int at ) => offsetSet.Contains( at );

	/// <summary>First node with this name anywhere in the tree (depth-first), or null.</summary>
	public MirageNode FindNode( string name )
	{
		foreach ( var node in Nodes )
		{
			if ( node.Name == name ) return node;
			var found = node.Find( name );
			if ( found != null ) return found;
		}
		return null;
	}

	/// <summary>Number of offset fields whose target lies outside the resource (a consistency check).</summary>
	public int CountBadOffsets()
	{
		int bad = 0;
		var reader = Reader();
		foreach ( int field in OffsetFields )
		{
			int target = reader.Offset( field );
			if ( target < Start || target >= Start + Length ) bad++;
		}
		return bad;
	}

	public static bool IsSampleChunk( ReadOnlySpan<byte> data ) =>
		data.Length >= 16 && (BinaryPrimitives.ReadUInt32BigEndian( data ) & RootFlag) != 0 &&
		BinaryPrimitives.ReadUInt32BigEndian( data.Slice( 4 ) ) == SampleChunkSignature;

	/// <summary>Reads a whole file as one resource (sample chunk or legacy, detected).</summary>
	public static MirageResource Read( byte[] data ) => Read( data, 0, data.Length, false );

	/// <summary>
	/// Reads a resource occupying <paramref name="length"/> bytes at <paramref name="start"/>.
	/// <paramref name="needleSelfRelative"/>: the offsets are NEDMDLV5-style (little-endian, self-relative).
	/// </summary>
	public static MirageResource Read( byte[] data, int start, int length, bool needleSelfRelative )
	{
		if ( start < 0 || length < 0 || start + length > data.Length )
			throw new InvalidDataException( "Mirage resource range is outside the buffer" );
		if ( IsSampleChunk( data.AsSpan( start, length ) ) )
			return ReadSampleChunk( data, start, length, needleSelfRelative );
		if ( needleSelfRelative )
			throw new InvalidDataException( "NEDMDLV5 block is not a sample-chunk v2 resource" );
		return ReadLegacy( data, start, length );
	}

	static MirageResource ReadSampleChunk( byte[] data, int start, int length, bool selfRelative )
	{
		if ( selfRelative )
		{
			// Patch a private copy so the caller's buffer stays intact.
			data = data.AsSpan( start, length ).ToArray();
			start = 0;
		}

		uint header = U32( data, start );
		uint offsetTablePos = U32( data, start + 8 );
		uint offsetCount = U32( data, start + 12 );
		int size = (int)(header & SizeMask);
		if ( size < 16 || size > length )
			throw new InvalidDataException( $"sample chunk root size {size} does not fit the resource ({length} bytes)" );

		var nodes = ReadChildren( data, start + 16, start + size, 0 );
		if ( nodes.Count == 0 ) throw new InvalidDataException( "sample chunk has no nodes" );

		// The data follows the header of the deepest last node, which is always Contexts.
		var last = nodes[^1];
		while ( last.Children.Count > 0 ) last = last.Children[^1];
		MirageNode contexts = null;
		foreach ( var node in nodes )
		{
			contexts = node.Name == "Contexts" ? node : node.Find( "Contexts" );
			if ( contexts != null ) break;
		}
		if ( contexts == null ) throw new InvalidDataException( "sample chunk has no Contexts node" );
		if ( contexts != last ) throw new InvalidDataException( "sample chunk Contexts is not the last node" );

		int origin = start + 16;
		if ( offsetTablePos + (long)offsetCount * 4 > length )
			throw new InvalidDataException( "sample chunk offset table is outside the resource" );
		var fields = new int[offsetCount];
		for ( int i = 0; i < fields.Length; i++ )
		{
			long field = origin + (long)U32( data, start + (int)offsetTablePos + i * 4 );
			if ( field < start || field + 4 > start + length )
				throw new InvalidDataException( $"sample chunk offset field {i} at 0x{field - start:X} is outside the resource" );
			fields[i] = (int)field;
		}

		if ( selfRelative )
		{
			// NEDMDLV5: each field holds a little-endian int32 relative to its own position.
			foreach ( int field in fields )
			{
				int relative = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( field, 4 ) );
				BinaryPrimitives.WriteUInt32BigEndian( data.AsSpan( field, 4 ), (uint)(field - origin + relative) );
			}
		}

		return new MirageResource( MirageKind.SampleChunk, data, start, length, origin, last.Position + 16, contexts.Value,
			nodes, fields, null );
	}

	static List<MirageNode> ReadChildren( byte[] data, int position, int end, int depth )
	{
		if ( depth > 64 ) throw new InvalidDataException( "sample chunk node tree is too deep" );
		var result = new List<MirageNode>();
		while ( position + 16 <= end )
		{
			uint header = U32( data, position );
			int size = (int)(header & SizeMask);
			if ( size < 16 || position + size > end )
				throw new InvalidDataException( $"sample chunk node at 0x{position:X} has a bad size {size}" );
			string name = Encoding.ASCII.GetString( data, position + 8, 8 ).TrimEnd( ' ', '\0' );
			var node = new MirageNode( name, U32( data, position + 4 ), position, size, (header & LeafFlag) != 0,
				(header & LastFlag) != 0 );
			if ( !node.IsLeaf )
				node.Children.AddRange( ReadChildren( data, position + 16, position + size, depth + 1 ) );
			result.Add( node );
			if ( node.IsLast ) break;
			position += size;
		}
		return result;
	}

	static MirageResource ReadLegacy( byte[] data, int start, int length )
	{
		if ( length < 0x18 ) throw new InvalidDataException( "Mirage resource is too small" );
		uint fileSize = U32( data, start );
		uint version = U32( data, start + 4 );
		uint dataOffset = U32( data, start + 12 );
		uint offsetTable = U32( data, start + 16 );
		uint fileNameOffset = U32( data, start + 20 );
		if ( fileSize > length || dataOffset < 0x18 || dataOffset >= length || offsetTable + 4L > length )
			throw new InvalidDataException( "not a Mirage resource (bad legacy header)" );

		int origin = start + (int)dataOffset;
		uint count = U32( data, start + (int)offsetTable );
		if ( offsetTable + 4L + count * 4L > length )
			throw new InvalidDataException( "Mirage offset table is outside the resource" );
		var fields = new int[count];
		for ( int i = 0; i < fields.Length; i++ )
		{
			long field = origin + (long)U32( data, start + (int)offsetTable + 4 + i * 4 );
			if ( field < start || field + 4 > start + length )
				throw new InvalidDataException( $"Mirage offset field {i} is outside the resource" );
			fields[i] = (int)field;
		}

		string name = null;
		if ( fileNameOffset != 0 && fileNameOffset < length )
			name = new BigEndianReader( data, origin, 0 ).CString( start + (int)fileNameOffset );

		return new MirageResource( MirageKind.Legacy, data, start, length, origin, origin, version,
			Array.Empty<MirageNode>(), fields, name );
	}

	static uint U32( byte[] data, int at ) => BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( at, 4 ) );
}

/// <summary>
/// NEDLDIV1 "lodinfo" block of a NEDARCV1 archive (292 bytes): u8 flags, u8 lodCount, pad, s32[32] cascade flags
/// (1 &lt;&lt; level), f32[32] unknown (always -1 in SxSG), u8[32] cascade levels (31 = last). Only the first lodCount
/// entries are used; the cascade-level to switch-distance mapping is not stored.
/// </summary>
public sealed class NeedleLodInfo
{
	public byte Flags { get; }
	public int LodCount { get; }
	public int[] CascadeFlags { get; }
	public float[] UnknownFloats { get; }
	public byte[] CascadeLevels { get; }
	/// <summary>True if any entry past LodCount is non-zero (never in SxSG).</summary>
	public bool TrailingNonZero { get; }

	public NeedleLodInfo( byte[] data, int start, int length )
	{
		if ( length < 4 + 128 + 128 + 32 ) throw new InvalidDataException( "NEDLDIV1 block is too small" );
		Flags = data[start];
		LodCount = data[start + 1];
		if ( LodCount > 32 ) throw new InvalidDataException( "NEDLDIV1 lod count is over 32" );
		CascadeFlags = new int[LodCount];
		UnknownFloats = new float[LodCount];
		CascadeLevels = new byte[LodCount];
		bool trailing = false;
		for ( int i = 0; i < 32; i++ )
		{
			int flag = BinaryPrimitives.ReadInt32BigEndian( data.AsSpan( start + 4 + i * 4, 4 ) );
			float unknown = BinaryPrimitives.ReadSingleBigEndian( data.AsSpan( start + 132 + i * 4, 4 ) );
			byte level = data[start + 260 + i];
			if ( i < LodCount )
			{
				CascadeFlags[i] = flag;
				UnknownFloats[i] = unknown;
				CascadeLevels[i] = level;
			}
			else if ( flag != 0 || level != 0 ) trailing = true;
		}
		TrailingNonZero = trailing;
	}
}

/// <summary>A block of a NEDARCV1 archive: 8-char signature, type string, payload range.</summary>
public sealed class NeedleBlock
{
	public string Signature { get; }
	public string Type { get; }
	public int Start { get; }
	public int Size { get; }

	public NeedleBlock( string signature, string type, int start, int size )
	{
		Signature = signature;
		Type = type;
		Start = start;
		Size = size;
	}

	public override string ToString() => $"{Signature} {Type} @0x{Start:X} ({Size} bytes)";
}

/// <summary>
/// The container of a .model, .terrain-model or .material file: either one classic sample-chunk resource, or a
/// NEDARCV1 "Needle archive" ({"NEDARCV1", u32 BE size from 0x08, "arc\0", blocks {char[8] signature, type string
/// padded to 4, u32 BE size, data}}) holding a NEDLDIV1 lodinfo block and one NEDMDLV5 block per LOD, LOD0 first.
/// </summary>
public sealed class MirageContainer
{
	public bool IsNeedleArchive { get; }
	/// <summary>The NEDLDIV1 block, or null for classic files.</summary>
	public NeedleLodInfo LodInfo { get; }
	/// <summary>Every block of a Needle archive (empty for classic files).</summary>
	public IReadOnlyList<NeedleBlock> Blocks { get; }
	/// <summary>The resources: one for classic files, one per LOD (most detailed first) for Needle archives.</summary>
	public IReadOnlyList<MirageResource> Lods { get; }

	MirageContainer( bool isNeedle, NeedleLodInfo lodInfo, IReadOnlyList<NeedleBlock> blocks, IReadOnlyList<MirageResource> lods )
	{
		IsNeedleArchive = isNeedle;
		LodInfo = lodInfo;
		Blocks = blocks;
		Lods = lods;
	}

	public static bool IsNeedle( ReadOnlySpan<byte> data ) =>
		data.Length >= 8 && data[0] == (byte)'N' && data[1] == (byte)'E' && data[2] == (byte)'D' && data[3] == (byte)'A' &&
		data[4] == (byte)'R' && data[5] == (byte)'C' && data[6] == (byte)'V' && data[7] == (byte)'1';

	public static MirageContainer Read( byte[] data )
	{
		if ( !IsNeedle( data ) )
			return new MirageContainer( false, null, Array.Empty<NeedleBlock>(), new[] { MirageResource.Read( data ) } );

		long end = 8 + (long)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( 8, 4 ) );
		if ( end > data.Length ) throw new InvalidDataException( "NEDARCV1 size is past the end of the file" );
		int position = SkipString( data, 12, out _ );
		var blocks = new List<NeedleBlock>();
		var lods = new List<MirageResource>();
		NeedleLodInfo lodInfo = null;
		while ( position < end )
		{
			if ( position + 12 > end ) throw new InvalidDataException( "NEDARCV1 block header is truncated" );
			string signature = Encoding.ASCII.GetString( data, position, 8 );
			position = SkipString( data, position + 8, out string type );
			if ( position + 4 > end ) throw new InvalidDataException( "NEDARCV1 block header is truncated" );
			int size = (int)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( position, 4 ) );
			position += 4;
			if ( size < 0 || position + (long)size > end ) throw new InvalidDataException( $"NEDARCV1 block {signature} is truncated" );
			blocks.Add( new NeedleBlock( signature, type, position, size ) );
			if ( signature.StartsWith( "NEDLDI", StringComparison.Ordinal ) )
				lodInfo = new NeedleLodInfo( data, position, size );
			else if ( signature.StartsWith( "NEDMDL", StringComparison.Ordinal ) )
				lods.Add( MirageResource.Read( data, position, size, true ) );
			position += size;
		}
		if ( lods.Count == 0 ) throw new InvalidDataException( "NEDARCV1 archive has no model blocks" );
		return new MirageContainer( true, lodInfo, blocks, lods );
	}

	/// <summary>Reads a NUL-terminated string and returns the position after it, aligned to 4 (file-relative).</summary>
	static int SkipString( byte[] data, int position, out string value )
	{
		int end = Array.IndexOf( data, (byte)0, position );
		if ( end < 0 ) throw new InvalidDataException( "NEDARCV1 string is not terminated" );
		value = Encoding.ASCII.GetString( data, position, end - position );
		return (end + 1 + 3) & ~3;
	}
}
