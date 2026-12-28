namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

/// <summary>
/// Decodes reflected data (spawner parameters, .rfl roots, component data) from bytes with an <see cref="RflClass"/>
/// of an <see cref="RflTemplates"/> set. Structs are read at their natural layout: parent members first, each member
/// at its template offset; strings, dynamic arrays and pointers hold 64-bit offsets relative to <see cref="Base"/>
/// (the BINA data start), 0 meaning null. An empty dynamic array may still have a non-null data pointer, so emptiness
/// is decided by the count.
/// <para>
/// While reading, the reader records the position of every non-null pointer field (for checks against the BINA
/// relocation table, see <see cref="BinaRelocations"/>) and values that look wrong for their type (bool bytes other than
/// 0/1, enum values the enum lacks, NaN/infinite floats). Strings are shared per offset. One reader is for one thread.
/// </para>
/// </summary>
public sealed class RflReader
{
	/// <summary>Deepest struct nesting accepted (pointer cycles in damaged files end here).</summary>
	public const int MaxDepth = 64;

	/// <summary>Most elements accepted in one dynamic array.</summary>
	public const int MaxArrayLength = 1 << 22;

	public RflTemplates Templates { get; }
	public byte[] Data { get; }

	/// <summary>Index in <see cref="Data"/> that stored offsets count from.</summary>
	public int Base { get; }

	/// <summary>End (exclusive) of the bytes reads may touch.</summary>
	public int Limit { get; }

	/// <summary>Positions (relative to <see cref="Base"/>) of the non-null pointer fields read so far.</summary>
	public List<long> Pointers { get; } = new();

	/// <summary>Descriptions of suspicious values read so far (empty for clean data).</summary>
	public List<string> Anomalies { get; } = new();

	readonly Dictionary<long, string> strings = new();
	int depth;

	public RflReader( RflTemplates templates, byte[] data, int @base = 0, int limit = -1 )
	{
		Templates = templates;
		Data = data;
		Base = @base;
		Limit = limit < 0 || limit > data.Length ? data.Length : limit;
	}

	/// <summary>A reader over a BINA file's payload (pointers relative to its data start).</summary>
	public RflReader( RflTemplates templates, BinaFile bina )
		: this( templates, bina.Data, bina.DataStart, bina.Data.Length )
	{
	}

	/// <summary>Decodes a <paramref name="type"/> struct stored at <paramref name="offset"/> (relative to <see cref="Base"/>).</summary>
	public RflObject Read( RflClass type, long offset )
	{
		if ( type == null ) throw new ArgumentNullException( nameof( type ) );
		return ReadStruct( type, Absolute( offset, 0, type.Name ) );
	}

	/// <summary>A NUL-terminated UTF-8 string at <paramref name="offset"/> (relative to <see cref="Base"/>); shared per offset.</summary>
	public string ReadString( long offset )
	{
		if ( strings.TryGetValue( offset, out var s ) ) return s;
		int at = Absolute( offset, 1, "string" );
		int end = System.Array.IndexOf( Data, (byte)0, at, Limit - at );
		if ( end < 0 ) throw new InvalidDataException( $"string at 0x{offset:X} has no terminator" );
		s = Encoding.UTF8.GetString( Data, at, end - at );
		strings[offset] = s;
		return s;
	}

	/// <summary>A 64-bit offset stored at <paramref name="offset"/> (relative to <see cref="Base"/>); recorded as a pointer field when non-null.</summary>
	public long ReadPointer( long offset )
	{
		int at = Absolute( offset, 8, "pointer" );
		long p = BitConverter.ToInt64( Data, at );
		if ( p != 0 ) Pointers.Add( offset );
		return p;
	}

	RflObject ReadStruct( RflClass type, int at )
	{
		if ( depth >= MaxDepth ) throw new InvalidDataException( $"{type.Name}: structs nested deeper than {MaxDepth} (pointer cycle?)" );
		depth++;
		try
		{
			var members = type.AllMembers;
			var fields = new RflField[members.Count];
			for ( int i = 0; i < fields.Length; i++ )
				fields[i] = new RflField( members[i], ReadMember( members[i], at ) );
			return new RflObject( type, fields );
		}
		finally
		{
			depth--;
		}
	}

	object ReadMember( RflMember m, int structAt )
	{
		int at = structAt + m.Offset;
		if ( m.IsDynamicArray ) return ReadDynamicArray( m, at );
		if ( m.ArrayLength > 0 )
		{
			var items = new object[m.ArrayLength];
			for ( int i = 0; i < items.Length; i++ )
				items[i] = ReadValue( m, m.Type, at + i * m.ElementSize );
			return items;
		}
		return ReadValue( m, m.Type, at );
	}

	object ReadDynamicArray( RflMember m, int at )
	{
		Need( at, 16, m );
		long data = BitConverter.ToInt64( Data, at );
		long count = BitConverter.ToInt64( Data, at + 8 );
		if ( data != 0 ) Pointers.Add( at - Base );
		if ( count == 0 ) return System.Array.Empty<object>();
		if ( count < 0 || count > MaxArrayLength ) throw new InvalidDataException( $"{m}: array count {count} at 0x{at - Base:X}" );
		if ( data == 0 ) throw new InvalidDataException( $"{m}: {count} elements but a null data pointer at 0x{at - Base:X}" );
		int first = Absolute( data, count * m.ElementSize, m.Name );
		var items = new object[count];
		for ( int i = 0; i < items.Length; i++ )
			items[i] = ReadValue( m, m.SubType, first + i * m.ElementSize );
		return items;
	}

	object ReadValue( RflMember m, RflMemberType type, int at )
	{
		switch ( type )
		{
			case RflMemberType.Bool:
			{
				Need( at, 1, m );
				byte b = Data[at];
				if ( b > 1 ) Anomalies.Add( $"bool {m.Name} @0x{at - Base:x} = {b}" );
				return b != 0;
			}
			case RflMemberType.Sint8:
			case RflMemberType.Uint8:
			case RflMemberType.Sint16:
			case RflMemberType.Uint16:
			case RflMemberType.Sint32:
			case RflMemberType.Uint32:
			case RflMemberType.Sint64:
			case RflMemberType.Uint64:
				return ReadInteger( m, type, at );
			case RflMemberType.Float:
			{
				Need( at, 4, m );
				float f = BitConverter.ToSingle( Data, at );
				if ( float.IsNaN( f ) || float.IsInfinity( f ) )
					Anomalies.Add( $"float {m.Name} @0x{at - Base:x} = {f.ToString( CultureInfo.InvariantCulture )}" );
				return f;
			}
			case RflMemberType.Vector2:
				Need( at, 8, m );
				return new Vector2( F( at ), F( at + 4 ) );
			case RflMemberType.Vector3:
			case RflMemberType.Position:
				Need( at, 12, m );
				return new Vector3( F( at ), F( at + 4 ), F( at + 8 ) );
			case RflMemberType.Vector4:
				Need( at, 16, m );
				return new Vector4( F( at ), F( at + 4 ), F( at + 8 ), F( at + 12 ) );
			case RflMemberType.Quaternion:
				Need( at, 16, m );
				return new Quaternion( F( at ), F( at + 4 ), F( at + 8 ), F( at + 12 ) );
			case RflMemberType.Matrix34:
			case RflMemberType.Matrix44:
				Need( at, 64, m );
				return new Matrix4x4(
					F( at ), F( at + 4 ), F( at + 8 ), F( at + 12 ),
					F( at + 16 ), F( at + 20 ), F( at + 24 ), F( at + 28 ),
					F( at + 32 ), F( at + 36 ), F( at + 40 ), F( at + 44 ),
					F( at + 48 ), F( at + 52 ), F( at + 56 ), F( at + 60 ) );
			case RflMemberType.Pointer:
			{
				Need( at, 8, m );
				long p = BitConverter.ToInt64( Data, at );
				if ( p != 0 ) Pointers.Add( at - Base );
				return new RflPointer( p );
			}
			case RflMemberType.Enum:
			{
				long value = Convert64( ReadInteger( m, m.SubType, at ) );
				if ( m.EnumType != null && m.EnumType.Find( value ) == null )
					Anomalies.Add( $"enum {m.EnumType.Owner?.Name}.{m.EnumType.Name} value {value} not defined ({m.Name} @0x{at - Base:x})" );
				return new RflEnumValue( value, m.EnumType );
			}
			case RflMemberType.Flags:
				return ReadInteger( m, m.SubType, at );
			case RflMemberType.Struct:
				return ReadStruct( m.StructType, at );
			case RflMemberType.CString:
			case RflMemberType.String:
			{
				Need( at, 8, m );
				long p = BitConverter.ToInt64( Data, at );
				if ( p == 0 ) return type == RflMemberType.String ? "" : null;
				Pointers.Add( at - Base );
				return ReadString( p );
			}
			case RflMemberType.ObjectIdV2:
				Need( at, 16, m );
				return new Guid( Data.AsSpan( at, 16 ) );
			case RflMemberType.ColorByteAbgr:
				Need( at, 4, m );
				return new RflColor8( Data[at + 3], Data[at + 2], Data[at + 1], Data[at] );
			case RflMemberType.ColorFloatAbgr:
				Need( at, 16, m );
				return new RflColorF( F( at + 12 ), F( at + 8 ), F( at + 4 ), F( at ) );
			default:
				throw new InvalidDataException( $"{m}: values of type {RflMemberTypes.Name( type ) ?? ((int)type).ToString()} cannot be read" );
		}
	}

	/// <summary>An integer of a storage type, boxed as its natural .NET type.</summary>
	object ReadInteger( RflMember m, RflMemberType type, int at )
	{
		int size = RflMemberTypes.Size( type );
		Need( at, size, m );
		return type switch
		{
			RflMemberType.Sint8 => (sbyte)Data[at],
			RflMemberType.Uint8 => Data[at],
			RflMemberType.Sint16 => BitConverter.ToInt16( Data, at ),
			RflMemberType.Uint16 => BitConverter.ToUInt16( Data, at ),
			RflMemberType.Sint32 => BitConverter.ToInt32( Data, at ),
			RflMemberType.Uint32 => BitConverter.ToUInt32( Data, at ),
			RflMemberType.Sint64 => BitConverter.ToInt64( Data, at ),
			RflMemberType.Uint64 => BitConverter.ToUInt64( Data, at ),
			_ => throw new InvalidDataException( $"{m}: {RflMemberTypes.Name( type )} is not an integer storage type" ),
		};
	}

	static long Convert64( object integer ) => integer switch
	{
		sbyte v => v,
		byte v => v,
		short v => v,
		ushort v => v,
		int v => v,
		uint v => v,
		long v => v,
		ulong v => (long)v,
		_ => 0,
	};

	float F( int at ) => BitConverter.ToSingle( Data, at );

	void Need( int at, int size, RflMember m )
	{
		if ( at < 0 || size < 0 || at > Limit - size )
			throw new InvalidDataException( $"{m}: {size} bytes at 0x{at - Base:X} run past the data (limit 0x{Limit - Base:X})" );
	}

	int Absolute( long offset, long size, string what )
	{
		long at = Base + offset;
		if ( offset < 0 || size < 0 || at > Limit - size )
			throw new InvalidDataException( $"{what}: offset 0x{offset:X} (+{size}) is outside the data (limit 0x{Limit - Base:X})" );
		return (int)at;
	}
}

/// <summary>
/// The BINA v2 offset (relocation) table: the positions of every pointer in the payload, relative to the data start.
/// It is a byte stream of deltas from the previous position in units of 4 bytes: <c>01dddddd</c> (6-bit),
/// <c>10dddddd dddddddd</c> (14-bit), <c>11dddddd</c> + 3 bytes (30-bit); a 0 byte ends it. Readers do not need it
/// (stored pointers are already data-relative); it is used to check that a template walk found every pointer.
/// </summary>
public static class BinaRelocations
{
	/// <summary>
	/// Reads a BINA v2 container and checks that its payload, string table and offset table lie inside the bytes (the
	/// header sizes are otherwise trusted). Throws <see cref="InvalidDataException"/> for damaged or truncated files and
	/// <see cref="NotSupportedException"/> for big-endian or non-v2 containers.
	/// </summary>
	public static BinaFile ReadChecked( byte[] file )
	{
		if ( file == null ) throw new ArgumentNullException( nameof( file ) );
		var bina = BinaFile.Read( file );
		CheckLayout( bina );
		return bina;
	}

	/// <summary>
	/// Throws <see cref="InvalidDataException"/> unless the payload (<see cref="BinaFile.StringTableOffset"/> bytes from
	/// the data start), the string table and the offset table of <paramref name="bina"/> fit in its bytes.
	/// </summary>
	public static void CheckLayout( BinaFile bina )
	{
		long start = bina.DataStart, payload = bina.StringTableOffset, strings = bina.StringTableSize, offsets = bina.OffsetTableSize;
		if ( payload < 0 || strings < 0 || offsets < 0 || start + payload + strings + offsets > bina.Data.Length )
		{
			throw new InvalidDataException( $"BINA layout (data start 0x{start:X}, payload 0x{payload:X}, strings 0x{strings:X}, " +
				$"offsets 0x{offsets:X}) does not fit the {bina.Data.Length}-byte file" );
		}
	}

	/// <summary>Data-relative positions of every relocated pointer, in table order.</summary>
	public static List<long> Read( BinaFile bina )
	{
		var result = new List<long>();
		long first = (long)bina.DataStart + bina.StringTableOffset + bina.StringTableSize;
		if ( first < 0 || first > bina.Data.Length || bina.OffsetTableSize < 0 )
			throw new InvalidDataException( $"BINA offset table at 0x{first:X} is outside the {bina.Data.Length}-byte file" );
		int start = (int)first;
		int end = (int)Math.Min( first + bina.OffsetTableSize, bina.Data.Length );
		var d = bina.Data;
		long position = 0;
		int i = start;
		while ( i < end )
		{
			int b = d[i];
			int kind = b & 0xC0;
			long delta;
			if ( kind == 0 ) break;
			if ( kind == 0x40 )
			{
				delta = b & 0x3F;
				i += 1;
			}
			else if ( kind == 0x80 )
			{
				if ( i + 1 >= end ) throw new InvalidDataException( "BINA offset table ends inside an entry" );
				delta = (b & 0x3F) << 8 | d[i + 1];
				i += 2;
			}
			else
			{
				if ( i + 3 >= end ) throw new InvalidDataException( "BINA offset table ends inside an entry" );
				delta = (long)(b & 0x3F) << 24 | (long)d[i + 1] << 16 | (long)d[i + 2] << 8 | d[i + 3];
				i += 4;
			}
			position += delta * 4;
			result.Add( position );
		}
		return result;
	}

	/// <summary>
	/// Compares pointer fields found by a template walk with the relocation table: <paramref name="missing"/> are found
	/// fields the table lacks, <paramref name="unexplained"/> are table entries no field accounts for. Both empty means
	/// the template layout matched the file exactly.
	/// </summary>
	public static void Compare( IEnumerable<long> found, BinaFile bina, out List<long> missing, out List<long> unexplained )
	{
		var table = new HashSet<long>( Read( bina ) );
		var seen = new HashSet<long>( found );
		missing = new List<long>();
		unexplained = new List<long>();
		foreach ( var p in seen )
			if ( !table.Contains( p ) ) missing.Add( p );
		foreach ( var p in table )
			if ( !seen.Contains( p ) ) unexplained.Add( p );
		missing.Sort();
		unexplained.Sort();
	}
}
