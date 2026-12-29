namespace HedgehogEngine2.Formats;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>Value type of a @UTF column (low nibble of the column's flags byte).</summary>
public enum CriUtfType
{
	U8 = 0x0, S8 = 0x1, U16 = 0x2, S16 = 0x3, U32 = 0x4, S32 = 0x5, U64 = 0x6, S64 = 0x7,
	F32 = 0x8, F64 = 0x9, String = 0xA, Data = 0xB, U128 = 0xC,
}

/// <summary>Where a @UTF column keeps its value.</summary>
public enum CriUtfStorage
{
	/// <summary>Named only (flag 0x10 alone, or 0x80 "undefined"): no stored value; reads as 0 / null / empty.</summary>
	Zero,
	/// <summary>Flag 0x20: one value stored inline in the schema, shared by every row (also 0x70, as vgmstream reads it).</summary>
	Constant,
	/// <summary>Flag 0x40: a value in every row.</summary>
	PerRow,
}

/// <summary>One column of a <see cref="CriUtfTable"/>.</summary>
public sealed class CriUtfColumn
{
	public string Name { get; internal set; }
	public byte Flags { get; internal set; }
	public CriUtfType Type { get; internal set; }
	public CriUtfStorage Storage { get; internal set; }

	/// <summary>Constant: absolute position of the value in the table's buffer. PerRow: offset inside a row.</summary>
	public int Offset { get; internal set; }

	public int Size => CriUtfTable.SizeOf( Type );
	public override string ToString() => $"{Name}:{Type}{(Storage == CriUtfStorage.PerRow ? "" : "=" + Storage)}";
}

/// <summary>A variable-length data cell: absolute position and size in the buffer the table was read from.</summary>
public readonly struct CriUtfData
{
	public readonly int Offset;
	public readonly int Size;
	public CriUtfData( int offset, int size ) { Offset = offset; Size = size; }
	public bool IsEmpty => Size == 0;
}

/// <summary>
/// CRI @UTF table: the columnar format of .acb, .acf and .cpk files. All values are big-endian.
/// <code>
/// 0x00 "@UTF"   0x04 u32 table size after this field
/// 0x08 u16 version  0x0A u16 rows offset  0x0C u32 strings offset  0x10 u32 data offset  (offsets relative to +0x08)
/// 0x14 u32 table name (string pool offset)  0x18 u16 column count  0x1A u16 row width  0x1C u32 row count
/// 0x20 schema: per column { u8 flags|type; u32 name; [constant value when flag 0x20] }
/// </code>
/// Flags: 0x10 named, 0x20 constant (value in the schema), 0x40 per-row (value in each row at the running offset), 0x80
/// undefined. The same column can be constant in one file and per-row in another (e.g. Waveform.Streaming), so values
/// are always read through the schema. Types: u8 s8 u16 s16 u32 s32 u64 s64 f32 f64, string (u32 offset into the
/// NUL-terminated string pool), data (u32 offset into the data area + u32 size; often another @UTF table), u128.
/// <para>
/// The buffer must hold the header, schema, rows and string pool; the data area may be left out when its blobs are read
/// separately (<see cref="GetData"/> still returns their positions). Instances are immutable and thread-safe.
/// </para>
/// </summary>
public sealed class CriUtfTable
{
	readonly byte[] data;
	readonly int start, rowsStart, stringsStart, dataStart;
	readonly CriUtfColumn[] columns;
	readonly Dictionary<string, int> byName;

	/// <summary>The buffer the table was read from and the position of its "@UTF" signature.</summary>
	public byte[] Buffer => data;
	public int Start => start;

	/// <summary>Bytes the table occupies (header field + 8).</summary>
	public int Size { get; }
	public int Version { get; }
	public string Name { get; }
	public int RowCount { get; }
	public int RowWidth { get; }
	public IReadOnlyList<CriUtfColumn> Columns => columns;

	/// <summary>Absolute position of the data area in <see cref="Buffer"/>.</summary>
	public int DataStart => dataStart;

	public static bool IsUtf( ReadOnlySpan<byte> bytes ) =>
		bytes.Length >= 0x20 && bytes[0] == '@' && bytes[1] == 'U' && bytes[2] == 'T' && bytes[3] == 'F';

	/// <summary>Reads the table whose "@UTF" signature is at <paramref name="offset"/>.</summary>
	public static CriUtfTable Read( byte[] data, int offset = 0 ) => new( data, offset );

	/// <summary>Bytes of the header, schema, rows and strings: what <see cref="Read"/> needs when the data area is read separately.</summary>
	public static int HeadSize( ReadOnlySpan<byte> first32 )
	{
		if ( !IsUtf( first32 ) ) throw new InvalidDataException( "Not a @UTF table." );
		return 8 + (int)BinaryPrimitives.ReadUInt32BigEndian( first32[0x10..] );
	}

	CriUtfTable( byte[] data, int offset )
	{
		if ( offset < 0 || !IsUtf( data.AsSpan( offset ) ) ) throw new InvalidDataException( $"No @UTF table at 0x{offset:X}." );
		this.data = data;
		start = offset;
		Size = (int)U32( offset + 4 ) + 8;
		int b = offset + 8;
		Version = U16( b );
		rowsStart = b + U16( b + 2 );
		stringsStart = b + (int)U32( b + 4 );
		dataStart = b + (int)U32( b + 8 );
		int nameOffset = (int)U32( b + 12 );
		int columnCount = U16( b + 16 );
		RowWidth = U16( b + 18 );
		RowCount = (int)U32( b + 20 );
		if ( stringsStart > data.Length || rowsStart + (long)RowWidth * RowCount > data.Length )
			throw new InvalidDataException( $"@UTF table at 0x{offset:X} runs past its buffer ({data.Length} bytes)." );
		Name = StringAt( nameOffset );

		columns = new CriUtfColumn[columnCount];
		byName = new Dictionary<string, int>( columnCount, StringComparer.Ordinal );
		int p = offset + 0x20, rowOffset = 0;
		for ( int i = 0; i < columnCount; i++ )
		{
			byte info = data[p];
			var column = new CriUtfColumn
			{
				Flags = (byte)(info & 0xF0),
				Type = (CriUtfType)(info & 0x0F),
				Name = (info & 0x10) != 0 ? StringAt( (int)U32( p + 1 ) ) : "",
			};
			p += 5;
			if ( (int)column.Type > (int)CriUtfType.U128 ) throw new InvalidDataException( $"@UTF {Name}: column {i} has unknown type 0x{info & 15:X}." );
			if ( (info & 0x20) != 0 )
			{
				// Constant, stored in the schema. Has priority when the per-row flag is also set (as in vgmstream).
				column.Storage = CriUtfStorage.Constant;
				column.Offset = p;
				p += column.Size;
			}
			else if ( (info & 0x40) != 0 )
			{
				column.Storage = CriUtfStorage.PerRow;
				column.Offset = rowOffset;
				rowOffset += column.Size;
			}
			else
			{
				column.Storage = CriUtfStorage.Zero;
			}
			columns[i] = column;
			byName.TryAdd( column.Name, i );
		}
		if ( rowOffset > RowWidth )
		{
			// Sonic Frontiers' sheets got their last three columns (24 bytes) without the width of their only row being raised.
			// The width matters only from the second row on, so such a row is fine as long as it ends before the strings.
			if ( RowCount > 1 || rowsStart + rowOffset > stringsStart )
				throw new InvalidDataException( $"@UTF {Name}: per-row columns need {rowOffset} bytes, rows are {RowWidth}." );
			RowWidth = rowOffset;
		}
	}

	public static int SizeOf( CriUtfType type ) => type switch
	{
		CriUtfType.U8 or CriUtfType.S8 => 1,
		CriUtfType.U16 or CriUtfType.S16 => 2,
		CriUtfType.U32 or CriUtfType.S32 or CriUtfType.F32 or CriUtfType.String => 4,
		CriUtfType.U64 or CriUtfType.S64 or CriUtfType.F64 or CriUtfType.Data => 8,
		CriUtfType.U128 => 16,
		_ => throw new InvalidDataException( $"Unknown @UTF type {type}." ),
	};

	ushort U16( int at ) => BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( at ) );
	uint U32( int at ) => BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( at ) );

	string StringAt( int offset )
	{
		int at = stringsStart + offset;
		if ( offset < 0 || at >= data.Length ) throw new InvalidDataException( $"@UTF string offset 0x{offset:X} is outside the table." );
		int end = Array.IndexOf( data, (byte)0, at );
		if ( end < 0 ) end = data.Length;
		return Encoding.UTF8.GetString( data, at, end - at );
	}

	/// <summary>Index of a column by exact name, or -1.</summary>
	public int ColumnIndex( string name ) => byName.TryGetValue( name, out int i ) ? i : -1;

	public bool HasColumn( string name ) => byName.ContainsKey( name );

	/// <summary>Absolute position of a cell's value, or -1 when the column stores none.</summary>
	int ValueAt( int row, CriUtfColumn column )
	{
		if ( (uint)row >= (uint)RowCount ) throw new ArgumentOutOfRangeException( nameof( row ), $"@UTF {Name}: row {row} of {RowCount}" );
		return column.Storage switch
		{
			CriUtfStorage.Constant => column.Offset,
			CriUtfStorage.PerRow => rowsStart + row * RowWidth + column.Offset,
			_ => -1,
		};
	}

	/// <summary>An integer cell of any integer type (signed types sign-extended; u64 wraps), or <paramref name="fallback"/> when the column is missing.</summary>
	public long GetInt( int row, string column, long fallback = 0 )
	{
		int i = ColumnIndex( column );
		return i < 0 ? fallback : GetInt( row, i );
	}

	public long GetInt( int row, int column )
	{
		var c = columns[column];
		int at = ValueAt( row, c );
		if ( at < 0 ) return 0;
		return c.Type switch
		{
			CriUtfType.U8 => data[at],
			CriUtfType.S8 => (sbyte)data[at],
			CriUtfType.U16 => U16( at ),
			CriUtfType.S16 => (short)U16( at ),
			CriUtfType.U32 => U32( at ),
			CriUtfType.S32 => (int)U32( at ),
			CriUtfType.U64 or CriUtfType.S64 => BinaryPrimitives.ReadInt64BigEndian( data.AsSpan( at ) ),
			CriUtfType.F32 => (long)BitConverter.UInt32BitsToSingle( U32( at ) ),
			CriUtfType.F64 => (long)BitConverter.Int64BitsToDouble( BinaryPrimitives.ReadInt64BigEndian( data.AsSpan( at ) ) ),
			_ => throw new InvalidDataException( $"@UTF {Name}.{c.Name} is {c.Type}, not a number." ),
		};
	}

	/// <summary>A number cell (float, double or integer) as float, or <paramref name="fallback"/> when the column is missing.</summary>
	public float GetFloat( int row, string column, float fallback = 0 )
	{
		int i = ColumnIndex( column );
		if ( i < 0 ) return fallback;
		var c = columns[i];
		int at = ValueAt( row, c );
		if ( at < 0 ) return 0;
		return c.Type switch
		{
			CriUtfType.F32 => BitConverter.UInt32BitsToSingle( U32( at ) ),
			CriUtfType.F64 => (float)BitConverter.Int64BitsToDouble( BinaryPrimitives.ReadInt64BigEndian( data.AsSpan( at ) ) ),
			_ => GetInt( row, i ),
		};
	}

	/// <summary>A string cell, or <paramref name="fallback"/> when the column is missing; a column without storage reads as "".</summary>
	public string GetString( int row, string column, string fallback = null )
	{
		int i = ColumnIndex( column );
		return i < 0 ? fallback : GetString( row, i );
	}

	public string GetString( int row, int column )
	{
		var c = columns[column];
		if ( c.Type != CriUtfType.String ) throw new InvalidDataException( $"@UTF {Name}.{c.Name} is {c.Type}, not a string." );
		int at = ValueAt( row, c );
		return at < 0 ? "" : StringAt( (int)U32( at ) );
	}

	/// <summary>A data cell's position and size in <see cref="Buffer"/>; empty when the column is missing or stores nothing.</summary>
	public CriUtfData GetData( int row, string column )
	{
		int i = ColumnIndex( column );
		return i < 0 ? default : GetData( row, i );
	}

	public CriUtfData GetData( int row, int column )
	{
		var c = columns[column];
		if ( c.Type != CriUtfType.Data ) throw new InvalidDataException( $"@UTF {Name}.{c.Name} is {c.Type}, not data." );
		int at = ValueAt( row, c );
		if ( at < 0 ) return default;
		int size = (int)U32( at + 4 );
		return size == 0 ? default : new CriUtfData( dataStart + (int)U32( at ), size );
	}

	/// <summary>A copy of a data cell's bytes (empty array when absent). The data area must be in the buffer.</summary>
	public byte[] GetBytes( int row, string column )
	{
		var d = GetData( row, column );
		if ( d.IsEmpty ) return Array.Empty<byte>();
		CheckInBuffer( d );
		return data.AsSpan( d.Offset, d.Size ).ToArray();
	}

	/// <summary>The @UTF table stored in a data cell, or null when the cell is empty or holds something else.</summary>
	public CriUtfTable GetTable( int row, string column )
	{
		var d = GetData( row, column );
		if ( d.IsEmpty || d.Size < 0x20 ) return null;
		CheckInBuffer( d );
		return IsUtf( data.AsSpan( d.Offset, d.Size ) ) ? new CriUtfTable( data, d.Offset ) : null;
	}

	/// <summary>A u128 cell (16 bytes, e.g. GUIDs) as bytes.</summary>
	public byte[] GetU128( int row, int column )
	{
		var c = columns[column];
		int at = ValueAt( row, c );
		return at < 0 ? new byte[16] : data.AsSpan( at, 16 ).ToArray();
	}

	void CheckInBuffer( CriUtfData d )
	{
		if ( d.Offset < 0 || d.Offset + (long)d.Size > data.Length )
			throw new InvalidDataException( $"@UTF {Name}: data 0x{d.Offset:X}+{d.Size} is not in the loaded buffer ({data.Length} bytes)." );
	}

	/// <summary>A u8 list stored in a data cell (AISAC graph type indexes).</summary>
	public int[] GetU8List( int row, string column )
	{
		var d = GetData( row, column );
		if ( d.IsEmpty ) return Array.Empty<int>();
		CheckInBuffer( d );
		var list = new int[d.Size];
		for ( int i = 0; i < list.Length; i++ ) list[i] = data[d.Offset + i];
		return list;
	}

	/// <summary>A big-endian u16 list stored in a data cell (track indices, AISAC indices, weights).</summary>
	public int[] GetU16List( int row, string column )
	{
		var d = GetData( row, column );
		if ( d.IsEmpty ) return Array.Empty<int>();
		CheckInBuffer( d );
		var list = new int[d.Size / 2];
		for ( int i = 0; i < list.Length; i++ ) list[i] = U16( d.Offset + 2 * i );
		return list;
	}

	/// <summary>A big-endian f32 list stored in a data cell (AISAC graph points).</summary>
	public float[] GetF32List( int row, string column )
	{
		var d = GetData( row, column );
		if ( d.IsEmpty ) return Array.Empty<float>();
		CheckInBuffer( d );
		var list = new float[d.Size / 4];
		for ( int i = 0; i < list.Length; i++ ) list[i] = BitConverter.UInt32BitsToSingle( U32( d.Offset + 4 * i ) );
		return list;
	}

	/// <summary>Any cell as a boxed value (long, ulong, float, double, string, <see cref="CriUtfData"/>, byte[] for u128); for dumps.</summary>
	public object GetValue( int row, int column )
	{
		var c = columns[column];
		return c.Type switch
		{
			CriUtfType.String => GetString( row, column ),
			CriUtfType.Data => GetData( row, column ),
			CriUtfType.U128 => GetU128( row, column ),
			CriUtfType.F32 => ValueAt( row, c ) < 0 ? 0f : BitConverter.UInt32BitsToSingle( U32( ValueAt( row, c ) ) ),
			CriUtfType.F64 => ValueAt( row, c ) < 0 ? 0d : BitConverter.Int64BitsToDouble( BinaryPrimitives.ReadInt64BigEndian( data.AsSpan( ValueAt( row, c ) ) ) ),
			CriUtfType.U64 => ValueAt( row, c ) < 0 ? 0UL : BinaryPrimitives.ReadUInt64BigEndian( data.AsSpan( ValueAt( row, c ) ) ),
			_ => GetInt( row, column ),
		};
	}

	public override string ToString() => $"@UTF '{Name}' ({RowCount} rows, {columns.Length} columns)";
}
