namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

/// <summary>
/// A decoded reflected struct: its class and its fields in layout order (parent members first). Field values are plain
/// .NET values, chosen by member type:
/// <list type="bullet">
/// <item>Bool → <c>bool</c>; Sint8/Uint8/Sint16/Uint16/Sint32/Uint32/Sint64/Uint64 → <c>sbyte byte short ushort int uint long ulong</c>; Float → <c>float</c></item>
/// <item>Vector2 → <see cref="Vector2"/>; Vector3 and Position → <see cref="Vector3"/>; Vector4 → <see cref="Vector4"/>; Quaternion → <see cref="Quaternion"/> (x, y, z, w)</item>
/// <item>Matrix34/Matrix44 → <see cref="Matrix4x4"/> with the 16 stored floats in memory order (M11, M12, ... M44)</item>
/// <item>Enum → <see cref="RflEnumValue"/> (raw integer plus name); Flags → the raw integer of its storage type</item>
/// <item>String (VariableString) → <c>string</c>, "" when null; CString → <c>string</c> or null</item>
/// <item>ObjectIdV2 → <see cref="Guid"/>; ColorByteAbgr → <see cref="RflColor8"/>; ColorFloatAbgr → <see cref="RflColorF"/></item>
/// <item>Struct → <see cref="RflObject"/>; fixed and dynamic arrays → <c>object[]</c> of element values</item>
/// <item>Pointer → <see cref="RflPointer"/> (offset relative to the data start, 0 = null)</item>
/// </list>
/// All vectors are in the file's (HE2) space: Y up, metres.
/// </summary>
public sealed class RflObject
{
	public RflClass Class { get; }
	public IReadOnlyList<RflField> Fields => fields;

	readonly RflField[] fields;

	public RflObject( RflClass type, RflField[] fields )
	{
		Class = type;
		this.fields = fields;
	}

	/// <summary>The value of a field (or of a dotted path, see <see cref="Get"/>), or null if there is none.</summary>
	public object this[string path] => Get( path );

	/// <summary>
	/// The field with this member name, or false. A member redeclared by a derived class hides the parent's one of the
	/// same name, as in C++ (only ObjDashRollerSpawner.visual does this); both stay in <see cref="Fields"/>.
	/// </summary>
	public bool TryGetField( string name, out RflField field )
	{
		for ( int i = fields.Length - 1; i >= 0; i-- )
		{
			if ( fields[i].Member.Name == name )
			{
				field = fields[i];
				return true;
			}
		}
		field = default;
		return false;
	}

	/// <summary>
	/// The value at a path of member names and array indices, e.g. <c>pathMovement.speed</c> or <c>actions[1].delayTime</c>,
	/// or null if any step is missing.
	/// </summary>
	public object Get( string path )
	{
		object current = this;
		int i = 0;
		while ( i < path.Length && current != null )
		{
			if ( path[i] == '.' )
			{
				i++;
				continue;
			}
			if ( path[i] == '[' )
			{
				int close = path.IndexOf( ']', i );
				if ( close < 0 || current is not object[] items ) return null;
				if ( !int.TryParse( path.AsSpan( i + 1, close - i - 1 ), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index ) ) return null;
				current = index >= 0 && index < items.Length ? items[index] : null;
				i = close + 1;
				continue;
			}
			int end = i;
			while ( end < path.Length && path[end] != '.' && path[end] != '[' ) end++;
			if ( current is not RflObject obj || !obj.TryGetField( path.Substring( i, end - i ), out var field ) ) return null;
			current = field.Value;
			i = end;
		}
		return current;
	}

	/// <summary>The value at <paramref name="path"/> if it is a <typeparamref name="T"/>, else <paramref name="fallback"/>.</summary>
	public T Get<T>( string path, T fallback = default ) => Get( path ) is T value ? value : fallback;

	/// <summary>A numeric value (any integer, float, enum or bool) as a float, else <paramref name="fallback"/>.</summary>
	public float GetFloat( string path, float fallback = 0 ) => RflValue.ToDouble( Get( path ), out var d ) ? (float)d : fallback;

	/// <summary>A numeric value (any integer, enum, bool or float, truncated) as an int, else <paramref name="fallback"/>.</summary>
	public int GetInt( string path, int fallback = 0 ) => RflValue.ToLong( Get( path ), out var l ) ? (int)l : fallback;

	/// <summary>A bool, or any integer as "not zero", else <paramref name="fallback"/>.</summary>
	public bool GetBool( string path, bool fallback = false ) => Get( path ) switch
	{
		bool b => b,
		var v when RflValue.ToLong( v, out var l ) => l != 0,
		_ => fallback,
	};

	/// <summary>A string, or the name of an enum value, else <paramref name="fallback"/>.</summary>
	public string GetString( string path, string fallback = null ) => Get( path ) switch
	{
		string s => s,
		RflEnumValue e => e.Name ?? fallback,
		_ => fallback,
	};

	/// <summary>A Vector3 (Vector3, Position, or the xyz of a Vector4), else <paramref name="fallback"/>.</summary>
	public Vector3 GetVector3( string path, Vector3 fallback = default ) => Get( path ) switch
	{
		Vector3 v => v,
		Vector4 v => new Vector3( v.X, v.Y, v.Z ),
		_ => fallback,
	};

	/// <summary>A nested struct, or null.</summary>
	public RflObject GetObject( string path ) => Get( path ) as RflObject;

	/// <summary>An array (fixed or dynamic), or an empty array.</summary>
	public object[] GetArray( string path ) => Get( path ) as object[] ?? System.Array.Empty<object>();

	public override string ToString() => $"{Class?.Name} ({fields.Length} fields)";
}

/// <summary>One field of an <see cref="RflObject"/>: the member and its decoded value.</summary>
public readonly struct RflField
{
	public RflMember Member { get; }
	public object Value { get; }

	public RflField( RflMember member, object value )
	{
		Member = member;
		Value = value;
	}

	public string Name => Member.Name;

	public override string ToString() => $"{Member.Name} = {RflValue.Format( Value )}";
}

/// <summary>
/// The value of an enum member: the raw integer as stored, and the enum's name for it. <see cref="Name"/> is null when
/// the enum has no such value (the game stores some, e.g. gate stage ids), so always keep <see cref="Value"/>.
/// </summary>
public readonly struct RflEnumValue
{
	public long Value { get; }
	public RflEnum Enum { get; }
	public string Name => Enum?.Find( Value )?.Name;

	public RflEnumValue( long value, RflEnum type )
	{
		Value = value;
		Enum = type;
	}

	public override string ToString() => Name ?? Value.ToString( CultureInfo.InvariantCulture );
}

/// <summary>An 8-bit colour, stored in memory as bytes a, b, g, r.</summary>
public readonly struct RflColor8
{
	public byte R { get; }
	public byte G { get; }
	public byte B { get; }
	public byte A { get; }

	public RflColor8( byte r, byte g, byte b, byte a )
	{
		R = r;
		G = g;
		B = b;
		A = a;
	}

	/// <summary>The colour as 0..1 floats (r, g, b, a).</summary>
	public Vector4 ToVector4() => new( R / 255f, G / 255f, B / 255f, A / 255f );

	public override string ToString() => $"rgba({R}, {G}, {B}, {A})";
}

/// <summary>A float colour, stored in memory as floats a, b, g, r.</summary>
public readonly struct RflColorF
{
	public float R { get; }
	public float G { get; }
	public float B { get; }
	public float A { get; }

	public RflColorF( float r, float g, float b, float a )
	{
		R = r;
		G = g;
		B = b;
		A = a;
	}

	/// <summary>The colour as (r, g, b, a).</summary>
	public Vector4 ToVector4() => new( R, G, B, A );

	public override string ToString() => "rgba(" + RflValue.Format( R ) + ", " + RflValue.Format( G ) + ", " + RflValue.Format( B ) + ", " + RflValue.Format( A ) + ")";
}

/// <summary>The value of a Pointer member: an offset relative to the data start (0 = null). Nothing in Shadow Generations uses one.</summary>
public readonly struct RflPointer
{
	public long Offset { get; }
	public bool IsNull => Offset == 0;

	public RflPointer( long offset )
	{
		Offset = offset;
	}

	public override string ToString() => IsNull ? "null" : "0x" + Offset.ToString( "X", CultureInfo.InvariantCulture );
}

/// <summary>Helpers for the plain values inside <see cref="RflObject"/> trees.</summary>
public static class RflValue
{
	/// <summary>Integers, bools and enums as a long; floats truncated.</summary>
	public static bool ToLong( object value, out long result )
	{
		switch ( value )
		{
			case bool b: result = b ? 1 : 0; return true;
			case sbyte v: result = v; return true;
			case byte v: result = v; return true;
			case short v: result = v; return true;
			case ushort v: result = v; return true;
			case int v: result = v; return true;
			case uint v: result = v; return true;
			case long v: result = v; return true;
			case ulong v: result = (long)v; return true;
			case float v: result = (long)v; return true;
			case double v: result = (long)v; return true;
			case RflEnumValue e: result = e.Value; return true;
			default: result = 0; return false;
		}
	}

	/// <summary>Any numeric value (bools and enums included) as a double.</summary>
	public static bool ToDouble( object value, out double result )
	{
		switch ( value )
		{
			case float v: result = v; return true;
			case double v: result = v; return true;
			case ulong v: result = v; return true;
			default:
				bool ok = ToLong( value, out long l );
				result = l;
				return ok;
		}
	}

	/// <summary>A short invariant-culture text form of a value, for logs.</summary>
	public static string Format( object value ) => value switch
	{
		null => "null",
		string s => "\"" + s + "\"",
		float f => f.ToString( "R", CultureInfo.InvariantCulture ),
		bool b => b ? "true" : "false",
		Guid g => g.ToString( "B" ).ToUpperInvariant(),
		Vector2 v => "(" + Format( v.X ) + ", " + Format( v.Y ) + ")",
		Vector3 v => "(" + Format( v.X ) + ", " + Format( v.Y ) + ", " + Format( v.Z ) + ")",
		Vector4 v => "(" + Format( v.X ) + ", " + Format( v.Y ) + ", " + Format( v.Z ) + ", " + Format( v.W ) + ")",
		Quaternion q => "(" + Format( q.X ) + ", " + Format( q.Y ) + ", " + Format( q.Z ) + ", " + Format( q.W ) + ")",
		object[] items => $"[{items.Length}]",
		IFormattable f => f.ToString( null, CultureInfo.InvariantCulture ),
		_ => value.ToString(),
	};
}
