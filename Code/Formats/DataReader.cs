namespace HedgehogEngine2.Formats;

// Usings go after the namespace line in Formats files: s&box declares Vector2/3/4, Plane, Color... in the global
// namespace, and global-namespace types win over usings placed above the namespace. Placed here, System.Numerics wins
// in s&box as it does outside it.
using System;
using System.Numerics;
using System.Text;

/// <summary>
/// Little-endian random-access reads over a byte buffer, with an optional cursor. Offsets are absolute within
/// <see cref="Data"/>; <see cref="Base"/> is added to file-relative offsets (BINA data blocks address from their own start).
/// </summary>
public sealed class DataReader
{
	public readonly byte[] Data;
	public int Position;
	public int Base;

	public DataReader( byte[] data, int position = 0, int @base = 0 )
	{
		Data = data;
		Position = position;
		Base = @base;
	}

	public int Length => Data.Length;
	public DataReader At( int position ) => new( Data, position, Base );
	public DataReader AtRelative( long offset ) => new( Data, Base + (int)offset, Base );
	public void Skip( int count ) => Position += count;
	public void Align( int alignment ) => Position = (Position + alignment - 1) / alignment * alignment;

	// Absolute reads.
	public byte U8( int at ) => Data[at];
	public sbyte I8( int at ) => (sbyte)Data[at];
	public ushort U16( int at ) => BitConverter.ToUInt16( Data, at );
	public short I16( int at ) => BitConverter.ToInt16( Data, at );
	public uint U32( int at ) => BitConverter.ToUInt32( Data, at );
	public int I32( int at ) => BitConverter.ToInt32( Data, at );
	public ulong U64( int at ) => BitConverter.ToUInt64( Data, at );
	public long I64( int at ) => BitConverter.ToInt64( Data, at );
	public float F32( int at ) => BitConverter.ToSingle( Data, at );
	public float F16( int at ) => (float)BitConverter.UInt16BitsToHalf( BitConverter.ToUInt16( Data, at ) );
	public Vector2 Vec2( int at ) => new( F32( at ), F32( at + 4 ) );
	public Vector3 Vec3( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );
	public Vector4 Vec4( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );
	public Quaternion Quat( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );
	public ReadOnlySpan<byte> Span( int at, int count ) => Data.AsSpan( at, count );
	public byte[] Bytes( int at, int count ) => Data.AsSpan( at, count ).ToArray();

	/// <summary>A NUL-terminated string starting at <paramref name="at"/> (UTF-8; game names are ASCII).</summary>
	public string CString( int at )
	{
		if ( at < 0 || at >= Data.Length ) return null;
		int end = Array.IndexOf( Data, (byte)0, at );
		if ( end < 0 ) end = Data.Length;
		return Encoding.UTF8.GetString( Data, at, end - at );
	}

	/// <summary>A fixed-size, NUL-padded ASCII field.</summary>
	public string FixedString( int at, int size )
	{
		int end = Array.IndexOf( Data, (byte)0, at, size );
		return Encoding.ASCII.GetString( Data, at, (end < 0 ? at + size : end) - at );
	}

	// Cursor reads.
	public byte U8() { var v = U8( Position ); Position += 1; return v; }
	public sbyte I8() { var v = I8( Position ); Position += 1; return v; }
	public ushort U16() { var v = U16( Position ); Position += 2; return v; }
	public short I16() { var v = I16( Position ); Position += 2; return v; }
	public uint U32() { var v = U32( Position ); Position += 4; return v; }
	public int I32() { var v = I32( Position ); Position += 4; return v; }
	public ulong U64() { var v = U64( Position ); Position += 8; return v; }
	public long I64() { var v = I64( Position ); Position += 8; return v; }
	public float F32() { var v = F32( Position ); Position += 4; return v; }
	public float F16() { var v = F16( Position ); Position += 2; return v; }
	public Vector2 Vec2() { var v = Vec2( Position ); Position += 8; return v; }
	public Vector3 Vec3() { var v = Vec3( Position ); Position += 12; return v; }
	public Vector4 Vec4() { var v = Vec4( Position ); Position += 16; return v; }
	public Quaternion Quat() { var v = Quat( Position ); Position += 16; return v; }
	public byte[] Bytes( int count ) { var v = Bytes( Position, count ); Position += count; return v; }

	/// <summary>A 64-bit offset relative to <see cref="Base"/>, returned absolute; 0 stays 0 (null).</summary>
	public int Offset64() { long o = I64(); return o == 0 ? 0 : Base + (int)o; }

	/// <summary>A 32-bit offset relative to <see cref="Base"/>, returned absolute; 0 stays 0 (null).</summary>
	public int Offset32() { int o = I32(); return o == 0 ? 0 : Base + o; }

	/// <summary>The string a 64-bit offset points at, or null.</summary>
	public string StringOffset64() { int at = Offset64(); return at == 0 ? null : CString( at ); }

	/// <summary>The string a 32-bit offset points at, or null.</summary>
	public string StringOffset32() { int at = Offset32(); return at == 0 ? null : CString( at ); }
}
