using System;
using System.Globalization;
using System.Text;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// The settings of a placed object, kept as text so they survive in saved scenes and can be read by anyone: one
/// <c>name=value</c> per line, nested names joined with dots (<c>volume.CollisionWidth=5</c>, <c>actions[0].action=On</c>).
/// Zero, false and empty values are left out. Numbers are the game's own: metres, seconds, Y up.
/// </summary>
public sealed class StageParameters
{
	readonly Dictionary<string, string> values = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyDictionary<string, string> Values => values;

	public StageParameters( string text )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		foreach ( var line in text.Split( '\n' ) )
		{
			int at = line.IndexOf( '=' );
			if ( at > 0 ) values[line[..at]] = line[(at + 1)..].TrimEnd( '\r' );
		}
	}

	public bool Has( string name ) => values.ContainsKey( name );

	public string Text( string name, string fallback = "" ) => values.TryGetValue( name, out var v ) ? v : fallback;

	public float Number( string name, float fallback = 0 ) =>
		values.TryGetValue( name, out var v ) && float.TryParse( v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : fallback;

	public int Whole( string name, int fallback = 0 ) => (int)Number( name, fallback );

	public bool Flag( string name ) => values.TryGetValue( name, out var v ) && v == "true";

	/// <summary>True if a choice has this name, e.g. <c>Is( "visual", "ISL" )</c>.</summary>
	public bool Is( string name, string choice ) => string.Equals( Text( name ), choice, StringComparison.OrdinalIgnoreCase );

	/// <summary>A vector in the game's axes and metres.</summary>
	public System.Numerics.Vector3 Vector( string name, System.Numerics.Vector3 fallback = default )
	{
		if ( !values.TryGetValue( name, out var v ) ) return fallback;
		var parts = v.Split( ' ' );
		float At( int i ) => parts.Length > i && float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
		return new System.Numerics.Vector3( At( 0 ), At( 1 ), At( 2 ) );
	}

	/// <summary>How many entries a list such as <c>actions</c> has values for (one past the last one used).</summary>
	public int Count( string list )
	{
		int count = 0;
		foreach ( var name in values.Keys )
			if ( name.Length > list.Length + 1 && name[list.Length] == '[' && name.StartsWith( list, StringComparison.OrdinalIgnoreCase )
				&& int.TryParse( name.AsSpan( list.Length + 1, name.IndexOf( ']', list.Length ) - list.Length - 1 ), out var i ) )
				count = Math.Max( count, i + 1 );
		return count;
	}

	/// <summary>Object references in a list or a single setting.</summary>
	public IEnumerable<Guid> Ids( string name )
	{
		if ( Guid.TryParse( Text( name ), out var single ) ) yield return single;
		for ( int i = 0, n = Count( name ); i < n; i++ )
			if ( Guid.TryParse( Text( $"{name}[{i}]" ), out var id ) ) yield return id;
	}

	/// <summary>The text form of a decoded parameter block.</summary>
	public static string Write( RflObject source )
	{
		var text = new StringBuilder();
		Write( text, "", source );
		return text.ToString();
	}

	static void Write( StringBuilder text, string name, object value )
	{
		switch ( value )
		{
			case RflObject o:
				foreach ( var field in o.Fields ) Write( text, name.Length == 0 ? field.Name : $"{name}.{field.Name}", field.Value );
				return;
			case object[] list:
				for ( int i = 0; i < list.Length; i++ ) Write( text, $"{name}[{i}]", list[i] );
				return;
		}

		var written = value switch
		{
			null => "",
			bool b => b ? "true" : "",
			string s => s.Replace( '\n', ' ' ),
			Guid g => g == Guid.Empty ? "" : g.ToString( "D" ),
			RflEnumValue e => e.ToString(),
			float f => f == 0 ? "" : f.ToString( "R", CultureInfo.InvariantCulture ),
			double d => d == 0 ? "" : d.ToString( "R", CultureInfo.InvariantCulture ),
			System.Numerics.Vector2 v => v == default ? "" : string.Create( CultureInfo.InvariantCulture, $"{v.X:R} {v.Y:R}" ),
			System.Numerics.Vector3 v => v == default ? "" : string.Create( CultureInfo.InvariantCulture, $"{v.X:R} {v.Y:R} {v.Z:R}" ),
			System.Numerics.Vector4 v => string.Create( CultureInfo.InvariantCulture, $"{v.X:R} {v.Y:R} {v.Z:R} {v.W:R}" ),
			System.Numerics.Quaternion v => string.Create( CultureInfo.InvariantCulture, $"{v.X:R} {v.Y:R} {v.Z:R} {v.W:R}" ),
			_ when RflValue.ToLong( value, out var l ) => l == 0 ? "" : l.ToString( CultureInfo.InvariantCulture ),
			_ => RflValue.Format( value ),
		};
		if ( written.Length > 0 ) text.Append( name ).Append( '=' ).Append( written ).Append( '\n' );
	}
}
