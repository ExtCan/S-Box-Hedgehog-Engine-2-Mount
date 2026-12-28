namespace HedgehogEngine2.Cameras;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

/// <summary>
/// The settings of a camera object or parameter file by name, nested names joined with dots. A value that is zero, false
/// or empty may be missing, as in <c>StageParameters</c>.
/// </summary>
public sealed class CameraFields
{
	readonly IReadOnlyDictionary<string, string> values;

	public CameraFields( IReadOnlyDictionary<string, string> values ) => this.values = values ?? new Dictionary<string, string>();

	public bool IsEmpty => values.Count == 0;

	public string Text( string name ) => values.TryGetValue( name, out var v ) ? v : "";

	public bool Is( string name, string choice ) => string.Equals( Text( name ), choice, StringComparison.OrdinalIgnoreCase );

	public bool Flag( string name ) => Is( name, "true" );

	public float Number( string name ) => float.TryParse( Text( name ), NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;

	/// <summary>An angle the file gives in degrees.</summary>
	public float Angle( string name ) => Number( name ) * CameraMath.Degrees;

	public Vector3 Vector( string name )
	{
		var parts = Text( name ).Split( ' ' );
		float At( int i ) => parts.Length > i && float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
		return new Vector3( At( 0 ), At( 1 ), At( 2 ) );
	}

	public Guid Id( string name ) => Guid.TryParse( Text( name ), out var id ) ? id : Guid.Empty;
}
