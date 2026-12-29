namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

/// <summary>
/// The looks of a stage whose sky is calculated, at an hour of its day. Time passes on the islands of Sonic Frontiers: for some
/// hours their settings say what is different then (<c>timeItems</c>: exposure, tone curve, sky, haze...), and in between it
/// is mixed. That is for the first look; the others are for caves, where it is always the same.
/// </summary>
public sealed class StageHours
{
	readonly RflObject[] looks;
	readonly (float Time, RflObject Changes)[] hours;
	readonly SunPath path;
	readonly Vector3 standing;
	readonly float scale;

	/// <summary>Whether time passes.</summary>
	public bool Passes { get; }

	/// <summary>The hour at which one arrives.</summary>
	public float Start { get; }

	/// <summary>How many seconds an hour takes.</summary>
	public float SecondsPerHour { get; }

	/// <summary>How large the sun looks: half of its width, as an angle.</summary>
	public float SunSize { get; }

	StageHours( RflObject settings, RflObject[] looks, bool passes )
	{
		this.looks = looks;
		var sun = looks[0].GetObject( "atmosphere.sunParam" );
		var day = settings.GetObject( "config.timeProgress" );
		scale = settings.GetFloat( "config.atmosphere.illuminanceScale", looks[0].GetFloat( "atmosphere.commonSkyParam.illuminanceScale" ) );
		Passes = passes;
		SunSize = 0.004675f * (passes ? day : sun).GetFloat( "solarRadiusScale" );
		path = SunPath.Read( passes ? day : sun.GetObject( "posTypeEarth" ) );
		Start = passes ? day.GetFloat( "time" ) : sun.GetFloat( "posTypeEarth.time" );
		SecondsPerHour = passes ? day.GetFloat( "hourlyTime" ) : 0;
		hours = !passes ? [] : settings.GetArray( "timeItems" ).OfType<RflObject>().Where( h => h.GetBool( "enable" ) )
			.Select( h => (h.GetFloat( "time" ), h) ).OrderBy( h => h.Item1 ).ToArray();
		if ( sun.GetString( "sunPosType" ) != "SUN_POS_TYPE_ANGLE" ) return;
		var (round, level) = MathF.SinCos( sun.GetFloat( "posTypeAngle.azimuthAngle" ) / 180 * MathF.PI );
		var (up, flat) = MathF.SinCos( sun.GetFloat( "posTypeAngle.elevationAngle" ) / 180 * MathF.PI );
		standing = new( round * flat, up, -level * flat );
	}

	/// <summary>
	/// Reads the hours of a stage from its settings (a NeedleFxSceneData), or returns null for one whose sky isn't calculated.
	/// </summary>
	public static StageHours Read( RflObject settings, StageRow row )
	{
		var looks = settings?.GetArray( "items" ).OfType<RflObject>().ToArray() ?? [];
		if ( looks.Length == 0 || SkySettings.Read( looks[0], 1 ) is null || looks[0].GetString( "atmosphere.sunParam.sunPosType" ) is null or "SUN_POS_TYPE_NONE" ) return null;
		// The settings of cyberspace have time passing as well, but with hours nobody filled in; there it is always the same hour.
		return new( settings, looks, !row.HasAttr( "cyber" ) && settings.GetBool( "config.timeProgress.enable" ) );
	}

	/// <summary>The settings of every look at an hour (NeedleFxParameter).</summary>
	public IReadOnlyList<RflObject> LooksAt( float hour )
	{
		if ( hours.Length == 0 ) return looks;
		int next = Array.FindIndex( hours, h => h.Time > hour );
		if ( next < 0 ) next = 0;
		var (before, after) = (hours[(next + hours.Length - 1) % hours.Length], hours[next]);
		float length = After( before.Time, after.Time );
		var changes = length > 0 ? Between( before.Changes, after.Changes, After( before.Time, hour ) / length ) : before.Changes;
		return [Over( looks[0], changes ), .. looks.Skip( 1 )];
	}

	/// <summary>The sky one of these looks asks for, or null for none.</summary>
	public SkySettings SkyOf( RflObject look ) => SkySettings.Read( look, scale );

	/// <summary>The direction to the sun at an hour, y up.</summary>
	public Vector3 ToSun( float hour ) => standing != Vector3.Zero ? standing : path.At( hour );

	/// <summary>Hours from one time of the day to the next time it is another.</summary>
	static float After( float from, float to ) => (to - from + 24) % 24;

	/// <summary>Settings between two of the same class: numbers are mixed, of everything else the nearer one counts.</summary>
	static RflObject Between( RflObject a, RflObject b, float t ) =>
		new( a.Class, a.Fields.Select( ( f, i ) => new RflField( f.Member, Between( f.Value, b.Fields[i].Value, t ) ) ).ToArray() );

	static object Between( object a, object b, float t ) => (a, b) switch
	{
		(float x, float y) => x + (y - x) * t,
		(Vector3 x, Vector3 y) => Vector3.Lerp( x, y, t ),
		(Vector4 x, Vector4 y) => Vector4.Lerp( x, y, t ),
		(RflColor8 x, RflColor8 y) => Color( Vector4.Lerp( x.ToVector4(), y.ToVector4(), t ) ),
		(RflObject x, RflObject y) => Between( x, y, t ),
		_ => t < 0.5f ? a : b,
	};

	static RflColorF Color( Vector4 c ) => new( c.X, c.Y, c.Z, c.W );

	/// <summary>The settings of a look with others over it that have only some of its parts.</summary>
	static RflObject Over( RflObject look, RflObject changes ) => new( look.Class, look.Fields.Select( f =>
		!changes.TryGetField( f.Name, out var changed ) ? f
		: new RflField( f.Member, f.Value is RflObject under && changed.Value is RflObject over ? Over( under, over ) : changed.Value ) ).ToArray() );
}
