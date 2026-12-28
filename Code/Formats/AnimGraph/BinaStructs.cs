namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

/// <summary>
/// Evidence that a reader's struct layout matches a BINA v2 file, gathered while the reader parses it (tests pass an
/// instance to <c>AsmFile.Read</c>, <c>PbaFile.Read</c> or <c>EffdbFile.Read</c>; readers ignore a null check).
/// The BINA offset table lists every non-null pointer the writer stored, so a reader with the right layout reads exactly
/// those fields as pointers, and every other byte of the struct area (the payload before the string table) is either a
/// field it read or zero padding. Struct arrays must point into the struct area and strings into the string table.
/// </summary>
public sealed class BinaLayoutCheck
{
	readonly HashSet<int> pointers = new();
	readonly HashSet<int> nullPointers = new();
	readonly List<(int field, int target, bool isString)> targets = new();
	bool[] covered;
	BinaFile file;

	/// <summary>Non-null pointer fields read.</summary>
	public int PointerFields => pointers.Count;

	/// <summary>Null pointer fields read (a null pointer is never relocated).</summary>
	public int NullPointerFields => nullPointers.Count;

	/// <summary>Entries in the file's offset table.</summary>
	public int Relocations { get; private set; }

	/// <summary>Non-null pointer fields the offset table does not list (layout error).</summary>
	public int UnrelocatedPointers { get; private set; }

	/// <summary>Null pointer fields the offset table lists (layout error).</summary>
	public int RelocatedNullPointers { get; private set; }

	/// <summary>Offset table entries that no pointer read accounts for (data the reader skipped).</summary>
	public int UnexplainedRelocations { get; private set; }

	/// <summary>Pointers into the wrong region: an array outside the struct area or a string outside the string table.</summary>
	public int MisplacedTargets { get; private set; }

	/// <summary>Size of the struct area in bytes.</summary>
	public int StructBytes { get; private set; }

	/// <summary>Struct-area bytes no field read (alignment padding when the layout is right).</summary>
	public int UnreadBytes { get; private set; }

	/// <summary>Unread struct-area bytes that are not zero: data the reader ignores.</summary>
	public int UnreadNonZeroBytes { get; private set; }

	/// <summary>Payload offset of the first unread non-zero byte, or -1.</summary>
	public int FirstUnreadNonZero { get; private set; } = -1;

	public bool IsClean => UnrelocatedPointers == 0 && RelocatedNullPointers == 0 && UnexplainedRelocations == 0 &&
		MisplacedTargets == 0 && UnreadNonZeroBytes == 0;

	public override string ToString() =>
		$"pointers {PointerFields} (+{NullPointerFields} null) vs {Relocations} relocations: unrelocated {UnrelocatedPointers}, " +
		$"relocated null {RelocatedNullPointers}, unexplained {UnexplainedRelocations}, misplaced {MisplacedTargets}; " +
		$"struct bytes {StructBytes}, unread {UnreadBytes} ({UnreadNonZeroBytes} non-zero" +
		(FirstUnreadNonZero >= 0 ? $", first at 0x{FirstUnreadNonZero:X})" : ")");

	internal void Begin( BinaFile bina )
	{
		file = bina;
		pointers.Clear();
		nullPointers.Clear();
		targets.Clear();
		covered = new bool[Math.Max( 0, bina.StringTableOffset )];
	}

	internal void Read( int absolute, int count )
	{
		int start = absolute - file.DataStart;
		for ( int i = 0; i < count; i++ ) covered[start + i] = true;
	}

	internal void Pointer( int field, int target, bool isString )
	{
		pointers.Add( field - file.DataStart );
		targets.Add( (field, target, isString) );
	}

	internal void NullPointer( int field ) => nullPointers.Add( field - file.DataStart );

	internal void Complete()
	{
		var table = ReadOffsetTable( file );
		var relocated = new HashSet<int>( table );
		Relocations = relocated.Count;
		UnrelocatedPointers = 0;
		foreach ( int p in pointers ) if ( !relocated.Contains( p ) ) UnrelocatedPointers++;
		RelocatedNullPointers = 0;
		foreach ( int p in nullPointers ) if ( relocated.Contains( p ) ) RelocatedNullPointers++;
		UnexplainedRelocations = 0;
		foreach ( int r in relocated ) if ( !pointers.Contains( r ) ) UnexplainedRelocations++;

		int structEnd = file.DataStart + file.StringTableOffset;
		int stringsEnd = structEnd + file.StringTableSize;
		MisplacedTargets = 0;
		foreach ( var (_, target, isString) in targets )
		{
			bool ok = isString ? target >= structEnd && target < stringsEnd : target >= file.DataStart && target <= structEnd;
			if ( !ok ) MisplacedTargets++;
		}

		StructBytes = covered.Length;
		UnreadBytes = 0;
		UnreadNonZeroBytes = 0;
		FirstUnreadNonZero = -1;
		for ( int i = 0; i < covered.Length; i++ )
		{
			if ( covered[i] ) continue;
			UnreadBytes++;
			if ( file.Data[file.DataStart + i] == 0 ) continue;
			UnreadNonZeroBytes++;
			if ( FirstUnreadNonZero < 0 ) FirstUnreadNonZero = i;
		}
	}

	/// <summary>
	/// Payload-relative positions listed in a BINA v2 offset table (it follows the string table). Each entry is a delta
	/// in 4-byte units from the previous position: top bits 01 = 6-bit delta (1 byte), 10 = 14-bit (2 bytes, big-endian),
	/// 11 = 30-bit (4 bytes); 00 ends the table.
	/// </summary>
	public static List<int> ReadOffsetTable( BinaFile bina )
	{
		var result = new List<int>();
		var data = bina.Data;
		int at = bina.DataStart + bina.StringTableOffset + bina.StringTableSize;
		int end = Math.Min( data.Length, at + bina.OffsetTableSize );
		int position = 0;
		while ( at < end )
		{
			int b = data[at];
			int delta;
			switch ( b & 0xC0 )
			{
				case 0x40: delta = b & 0x3F; at += 1; break;
				case 0x80:
					if ( at + 2 > end ) throw new InvalidDataException( "BINA offset table entry is truncated" );
					delta = (b & 0x3F) << 8 | data[at + 1];
					at += 2;
					break;
				case 0xC0:
					if ( at + 4 > end ) throw new InvalidDataException( "BINA offset table entry is truncated" );
					delta = (b & 0x3F) << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3];
					at += 4;
					break;
				default: return result;
			}
			position += delta * 4;
			result.Add( position );
		}
		return result;
	}
}

/// <summary>
/// Bounds-checked little-endian reads of the fixed-layout structs in a BINA v2 payload (x64 natural alignment, 64-bit
/// pointers relative to the payload start). Every read must lie in the struct area (the payload before the string
/// table); pointer fields are resolved to absolute positions and checked to fit. Feeds an optional
/// <see cref="BinaLayoutCheck"/>.
/// </summary>
internal sealed class BinaStructs
{
	readonly byte[] data;
	readonly BinaLayoutCheck check;

	/// <summary>Absolute position of the payload start; pointers are relative to it.</summary>
	public readonly int Start;

	/// <summary>Absolute end of the struct area (the string table start).</summary>
	public readonly int StructEnd;

	public BinaStructs( BinaFile bina, BinaLayoutCheck check )
	{
		data = bina.Data;
		Start = bina.DataStart;
		StructEnd = Start + bina.StringTableOffset;
		if ( bina.StringTableOffset < 0 || StructEnd > data.Length || (long)StructEnd + bina.StringTableSize > data.Length )
			throw new InvalidDataException( $"BINA string table (0x{bina.StringTableOffset:X} + {bina.StringTableSize}) is outside the file ({data.Length} bytes)" );
		this.check = check;
		check?.Begin( bina );
	}

	/// <summary>Finishes the layout check, if any (call after the last read).</summary>
	public void Complete() => check?.Complete();

	void Field( int at, int size )
	{
		if ( at < Start || at + size > StructEnd )
			throw new InvalidDataException( $"field at payload offset 0x{at - Start:X} (+{size}) is outside the struct area (0x{StructEnd - Start:X} bytes)" );
		check?.Read( at, size );
	}

	public byte U8( int at ) { Field( at, 1 ); return data[at]; }
	public sbyte I8( int at ) { Field( at, 1 ); return (sbyte)data[at]; }
	public bool Bool( int at ) => U8( at ) != 0;
	public ushort U16( int at ) { Field( at, 2 ); return BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at, 2 ) ); }
	public short I16( int at ) { Field( at, 2 ); return BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( at, 2 ) ); }
	public uint U32( int at ) { Field( at, 4 ); return BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at, 4 ) ); }
	public int I32( int at ) { Field( at, 4 ); return BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at, 4 ) ); }
	public float F32( int at ) { Field( at, 4 ); return BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( at, 4 ) ); }
	public Vector2 Vec2( int at ) => new( F32( at ), F32( at + 4 ) );
	public Vector3 Vec3( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );
	public Quaternion Quat( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );

	long Pointer64( int at )
	{
		Field( at, 8 );
		return BinaryPrimitives.ReadInt64LittleEndian( data.AsSpan( at, 8 ) );
	}

	/// <summary>
	/// An array pointer field: the absolute position of <paramref name="count"/> elements of <paramref name="stride"/>
	/// bytes, or -1 for a null pointer (allowed only when the count is 0). The writer does not pad the last element of
	/// the struct area (e.g. the 4 tail bytes of the last 16-byte <c>LayerData</c> can be the string table's first
	/// bytes), so only the start of the last element must lie inside; each field read is bounds-checked on its own.
	/// </summary>
	public int Array( int at, long count, int stride, string what )
	{
		long pointer = Pointer64( at );
		if ( count < 0 ) throw new InvalidDataException( $"{what}: negative count {count}" );
		if ( pointer == 0 )
		{
			check?.NullPointer( at );
			if ( count != 0 ) throw new InvalidDataException( $"{what}: {count} elements behind a null pointer" );
			return -1;
		}
		long target = Start + pointer;
		long lastStart = count > 0 ? target + (count - 1) * stride : target;
		if ( pointer < 0 || lastStart > StructEnd || (count > 0 && lastStart == StructEnd) )
			throw new InvalidDataException( $"{what}: {count} x {stride} bytes at payload offset 0x{pointer:X} run outside the struct area (0x{StructEnd - Start:X} bytes)" );
		check?.Pointer( at, (int)target, false );
		return (int)target;
	}

	/// <summary>A <c>char*</c> field: the NUL-terminated UTF-8 string it points at, or null for a null pointer.</summary>
	public string String( int at )
	{
		long pointer = Pointer64( at );
		if ( pointer == 0 )
		{
			check?.NullPointer( at );
			return null;
		}
		long target = Start + pointer;
		if ( pointer < 0 || target >= data.Length )
			throw new InvalidDataException( $"string pointer at payload offset 0x{at - Start:X} targets 0x{pointer:X}, outside the file" );
		check?.Pointer( at, (int)target, true );
		int end = System.Array.IndexOf( data, (byte)0, (int)target );
		if ( end < 0 ) end = data.Length;
		return Encoding.UTF8.GetString( data, (int)target, end - (int)target );
	}

	/// <summary>A <c>char**</c> array field with its count.</summary>
	public string[] Strings( int at, long count, string what )
	{
		int p = Array( at, count, 8, what );
		var result = new string[count];
		for ( int i = 0; i < result.Length; i++ ) result[i] = String( p + 8 * i );
		return result;
	}

	/// <summary>A <c>short*</c> array field with its count.</summary>
	public short[] Int16s( int at, long count, string what )
	{
		int p = Array( at, count, 2, what );
		var result = new short[count];
		for ( int i = 0; i < result.Length; i++ ) result[i] = I16( p + 2 * i );
		return result;
	}

	/// <summary>A slice of <paramref name="items"/> named by an offset/count pair, or empty when the count is 0.</summary>
	public static IReadOnlyList<T> Slice<T>( T[] items, int offset, int count, string what )
	{
		if ( count == 0 ) return System.Array.Empty<T>();
		if ( offset < 0 || (long)offset + count > items.Length )
			throw new InvalidDataException( $"{what}: range [{offset}, {offset + count}) is outside the {items.Length} entries" );
		return new ArraySegment<T>( items, offset, count );
	}
}
