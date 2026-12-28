namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

/// <summary>
/// Bounds-checked little-endian reads of a BINA v2 payload for the level readers. Offsets are relative to the data
/// start (file 0x40 in every SxSG file); pointer fields are 64-bit offsets from the same origin, 0 meaning null. Every
/// pointer field read can be recorded in a caller-supplied collection, which the harness compares with the file's
/// offset (relocation) table to prove that a layout reads exactly the pointers the file declares.
/// </summary>
internal sealed class LevelBinaReader
{
	public readonly BinaFile Bina;
	public readonly byte[] Data;

	/// <summary>Absolute position of the payload (data start).</summary>
	public readonly int Start;

	/// <summary>Bytes from <see cref="Start"/> to the end of the file: reads are checked against this, not the stored
	/// data size, because point clouds end their last struct past it (see <see cref="PointCloud"/>).</summary>
	public readonly long Limit;

	readonly string what;
	readonly ICollection<long> pointerFields;
	readonly Dictionary<long, string> strings = new();

	LevelBinaReader( BinaFile bina, string what, ICollection<long> pointerFields )
	{
		Bina = bina;
		Data = bina.Data;
		Start = bina.DataStart;
		Limit = Data.Length - (long)Start;
		this.what = what;
		this.pointerFields = pointerFields;
		if ( Limit < 0 ) throw new InvalidDataException( $"{what}: BINA data start 0x{Start:X} is past the end of the file" );
	}

	/// <summary>Opens a BINA v2 little-endian file; throws <see cref="InvalidDataException"/> if it is not one.</summary>
	public static LevelBinaReader Open( byte[] file, string what, ICollection<long> pointerFields )
	{
		if ( file == null ) throw new ArgumentNullException( nameof( file ) );
		if ( !BinaFile.IsBina( file ) ) throw new InvalidDataException( $"{what}: not a BINA file" );
		return new LevelBinaReader( BinaFile.Read( file ), what, pointerFields );
	}

	/// <summary>The first payload u32 of a little-endian BINA v2 file (its magic), or 0 if the file is not one.</summary>
	public static uint PayloadMagic( byte[] file )
	{
		if ( file == null || !BinaFile.IsBina( file ) || file[4] != (byte)'2' || file[7] != (byte)'L' ) return 0;
		int start = 0x28 + BitConverter.ToUInt16( file, 0x24 );
		return start + 4 <= file.Length ? BitConverter.ToUInt32( file, start ) : 0;
	}

	/// <summary>Throws unless [offset, offset + size) lies inside the payload.</summary>
	public void Check( long offset, long size, string field )
	{
		if ( offset < 0 || size < 0 || offset + size > Limit )
			throw new InvalidDataException( $"{what}: {field} at 0x{offset:X} (+{size} bytes) is outside the data ({Limit} bytes)" );
	}

	/// <summary>Throws unless the four payload bytes at 0 spell <paramref name="magic"/>.</summary>
	public void ExpectMagic( string magic )
	{
		Check( 0, 4, "magic" );
		for ( int i = 0; i < 4; i++ )
			if ( Data[Start + i] != (byte)magic[i] )
				throw new InvalidDataException( $"{what}: magic is '{Encoding.ASCII.GetString( Data, Start, 4 )}', expected '{magic}'" );
	}

	int At( long offset, int size )
	{
		Check( offset, size, "field" );
		return Start + (int)offset;
	}

	public byte U8( long offset ) => Data[At( offset, 1 )];
	public ushort U16( long offset ) => BitConverter.ToUInt16( Data, At( offset, 2 ) );
	public uint U32( long offset ) => BitConverter.ToUInt32( Data, At( offset, 4 ) );
	public int I32( long offset ) => BitConverter.ToInt32( Data, At( offset, 4 ) );
	public ulong U64( long offset ) => BitConverter.ToUInt64( Data, At( offset, 8 ) );
	public float F32( long offset ) => BitConverter.ToSingle( Data, At( offset, 4 ) );

	public Vector3 Vec3( long offset )
	{
		int at = At( offset, 12 );
		return new Vector3( BitConverter.ToSingle( Data, at ), BitConverter.ToSingle( Data, at + 4 ), BitConverter.ToSingle( Data, at + 8 ) );
	}

	/// <summary>A quaternion stored x, y, z, w.</summary>
	public Quaternion Quat( long offset )
	{
		int at = At( offset, 16 );
		return new Quaternion( BitConverter.ToSingle( Data, at ), BitConverter.ToSingle( Data, at + 4 ),
			BitConverter.ToSingle( Data, at + 8 ), BitConverter.ToSingle( Data, at + 12 ) );
	}

	/// <summary>
	/// Reads the pointer field at <paramref name="field"/>: the payload offset it holds, 0 for null. Non-null fields are
	/// recorded (the offset table lists exactly the non-null pointers).
	/// </summary>
	public long Pointer( long field )
	{
		ulong value = U64( field );
		if ( value == 0 ) return 0;
		pointerFields?.Add( field );
		if ( value > (ulong)Limit ) throw new InvalidDataException( $"{what}: pointer at 0x{field:X} holds 0x{value:X}, past the end of the data" );
		return (long)value;
	}

	/// <summary>
	/// Records a pointer field without following it (structures the readers deliberately skip, like kd-trees), so the
	/// relocation comparison still sees it. Fields outside the payload are ignored.
	/// </summary>
	public void SkipPointer( long field )
	{
		if ( pointerFields != null && field >= 0 && field + 8 <= Limit && BitConverter.ToUInt64( Data, Start + (int)field ) != 0 )
			pointerFields.Add( field );
	}

	/// <summary>The NUL-terminated string a pointer field points at, or null. Strings shared by several fields are
	/// returned as one instance.</summary>
	public string StringPointer( long field ) => StringAt( Pointer( field ) );

	/// <summary>The NUL-terminated string at a payload offset (0 = null).</summary>
	public string StringAt( long offset )
	{
		if ( offset == 0 ) return null;
		if ( strings.TryGetValue( offset, out var cached ) ) return cached;
		Check( offset, 1, "string" );
		int at = Start + (int)offset;
		int end = Array.IndexOf( Data, (byte)0, at );
		if ( end < 0 ) throw new InvalidDataException( $"{what}: string at 0x{offset:X} is not terminated" );
		var value = Encoding.UTF8.GetString( Data, at, end - at );
		strings[offset] = value;
		return value;
	}

	public Vector3[] Vec3Array( long offset, int count, string field )
	{
		if ( count == 0 ) return Array.Empty<Vector3>();
		Check( offset, count * 12L, field );
		var result = new Vector3[count];
		int at = Start + (int)offset;
		for ( int i = 0; i < count; i++, at += 12 )
			result[i] = new Vector3( BitConverter.ToSingle( Data, at ), BitConverter.ToSingle( Data, at + 4 ), BitConverter.ToSingle( Data, at + 8 ) );
		return result;
	}

	public float[] F32Array( long offset, int count, string field )
	{
		if ( count == 0 ) return Array.Empty<float>();
		Check( offset, count * 4L, field );
		var result = new float[count];
		int at = Start + (int)offset;
		for ( int i = 0; i < count; i++, at += 4 ) result[i] = BitConverter.ToSingle( Data, at );
		return result;
	}

	public byte[] U8Array( long offset, int count, string field )
	{
		if ( count == 0 ) return Array.Empty<byte>();
		Check( offset, count, field );
		return Data.AsSpan( Start + (int)offset, count ).ToArray();
	}
}

/// <summary>
/// The offset (relocation) table of a BINA v2 file: the payload offsets of every pointer field, as the engine patches
/// them on load. Encoded after the string table as a byte stream of position deltas in 4-byte units, accumulated:
/// top bits 01 = 6-bit delta (1 byte), 10 = 14-bit (2 bytes, big-endian), 11 = 30-bit (4 bytes), 00 = end.
/// </summary>
public static class LevelRelocations
{
	/// <summary>Payload offsets of every pointer field listed in the file's offset table, in table order.</summary>
	public static List<long> Read( byte[] file )
	{
		var bina = BinaFile.Read( file );
		long table = (long)bina.DataStart + bina.StringTableOffset + bina.StringTableSize;
		long end = Math.Min( table + bina.OffsetTableSize, file.Length );
		var result = new List<long>();
		long position = 0;
		long i = table;
		while ( i < end )
		{
			int c = file[i];
			long delta;
			switch ( c >> 6 )
			{
				case 0: return result;
				case 1: delta = c & 0x3F; i += 1; break;
				case 2:
					if ( i + 2 > end ) throw new InvalidDataException( "BINA offset table entry is truncated" );
					delta = (c & 0x3F) << 8 | file[i + 1]; i += 2; break;
				default:
					if ( i + 4 > end ) throw new InvalidDataException( "BINA offset table entry is truncated" );
					delta = (long)(c & 0x3F) << 24 | (long)file[i + 1] << 16 | (long)file[i + 2] << 8 | file[i + 3]; i += 4; break;
			}
			position += delta * 4;
			result.Add( position );
		}
		return result;
	}

	/// <summary>
	/// Compares the pointer fields a reader visited with the offset table: <paramref name="missing"/> = relocations the
	/// reader did not read (unknown pointers), <paramref name="extra"/> = fields read as pointers that the table does not
	/// list (a wrong layout). Both 0 means the layout accounts for every pointer.
	/// </summary>
	public static bool Matches( byte[] file, IEnumerable<long> pointerFieldsRead, out int missing, out int extra )
	{
		var table = new HashSet<long>( Read( file ) );
		var read = new HashSet<long>( pointerFieldsRead );
		missing = 0;
		extra = 0;
		foreach ( var p in table ) if ( !read.Contains( p ) ) missing++;
		foreach ( var p in read ) if ( !table.Contains( p ) ) extra++;
		return missing == 0 && extra == 0;
	}
}
