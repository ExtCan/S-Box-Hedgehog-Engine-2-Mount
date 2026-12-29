namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

/// <summary>The way of the sun over a place on one day of the year.</summary>
/// <param name="Turn">Turns the compass of the stage, degrees.</param>
public readonly record struct SunPath( float Turn, float Latitude, float Longitude, int Month, int Day )
{
	public static SunPath Read( RflObject p ) => new( p.GetFloat( "azimuthAngle" ), p.GetFloat( "latitude" ), p.GetFloat( "longitude" ), p.GetInt( "month" ), p.GetInt( "day" ) );

	/// <summary>
	/// The direction to the sun at an hour of the clock, y up. How high it stands over the equator and how far clock and sundial
	/// are apart follow the formulas in Preetham, Shirley and Smits, "A Practical Analytic Model for Daylight" (1999).
	/// </summary>
	public Vector3 At( float hour )
	{
		int month = Math.Clamp( Month, 1, 12 ), day = new DateTime( 2001, month, Math.Clamp( Day, 1, DateTime.DaysInMonth( 2001, month ) ) ).DayOfYear - 1;
		float zone = Longitude / 15;
		float sundial = hour + 0.17f * MathF.Sin( 4 * MathF.PI * (day - 80) / 373 ) - 0.129f * MathF.Sin( 2 * MathF.PI * (day - 8) / 355 ) + zone - MathF.Truncate( zone );
		var (round, back) = MathF.SinCos( sundial / 12 * MathF.PI );
		var (up, flat) = MathF.SinCos( 0.4093f * MathF.Sin( 2 * MathF.PI * (day - 81) / 368 ) );
		var (north, level) = MathF.SinCos( Latitude / 180 * MathF.PI );
		var (turn, along) = MathF.SinCos( Turn / 180 * MathF.PI );
		float x = -round * flat, z = -(flat * north * back + up * level);
		return new( x * along + z * turn, up * north - flat * level * back, x * turn - z * along );
	}
}

/// <summary>
/// Haze that lies on the ground and thins out upwards, per metre at sea level: the share of the light it takes away, and the
/// light it throws towards the eye.
/// </summary>
/// <param name="FromGas">Light it scatters as the sky does.</param>
/// <param name="FromHaze">Light it scatters mostly the way it came.</param>
/// <param name="Glow">Light it has of its own.</param>
/// <param name="Focus">How much of <paramref name="FromHaze"/> goes on roughly the way it came, 0 to 1.</param>
/// <param name="Height">Metres to climb until two thirds of it are below.</param>
/// <param name="Start">Metres to add to the distance, below 0 when it begins some way from the eye.</param>
public readonly record struct GroundHaze( Vector3 Loss, Vector3 FromGas, Vector3 FromHaze, Vector3 Glow, float Focus, float Height, float Start );

/// <summary>
/// The sky that a look of Sonic Frontiers asks for: what is in its air, and how bright its sun and moon are
/// (<c>atmosphere</c> of a NeedleFxParameter).
/// </summary>
public sealed class SkySettings
{
	/// <summary>Light of the sun outside the air and of the full moon, in lux: numbers of the game's program.</summary>
	const float SunLux = 133784, MoonLux = 0.26f;

	public AirSettings Air { get; private init; }

	/// <summary>Light of sun and moon on the air, in the unit of the stage's lamps.</summary>
	public float Sun { get; private init; }
	public float Moon { get; private init; }

	/// <summary>Their light on things, before it has come through the air.</summary>
	public Vector3 SunOnThings { get; private init; }
	public Vector3 MoonOnThings { get; private init; }

	/// <summary>How bright the picture of the moon is, and how bright the stars are.</summary>
	public float MoonPicture { get; private init; }
	public float Stars { get; private init; }

	/// <summary>
	/// Where the sky lights things, not where one sees it, directions whose y is below <see cref="GroundUpTo"/> are multiplied with
	/// this: it stands for the ground there.
	/// </summary>
	public Vector3 GroundColor { get; private init; }
	public float GroundUpTo { get; private init; }

	RflObject haze, hazeAir;
	float hazeMoon;

	/// <summary>
	/// Reads the sky of a look, or returns null when it has none to calculate. <paramref name="scale"/> is the stage's unit of
	/// brightness (<c>config.atmosphere.illuminanceScale</c>); it takes the place of the look's own.
	/// </summary>
	public static SkySettings Read( RflObject look, float scale )
	{
		if ( look.GetObject( "atmosphere" ) is not { } p || !p.GetBool( "enable" ) ) return null;
		// Cyberspace uses an older model of the air. Its settings mean the same, so both are worked out the same way here.
		bool older = p.GetString( "commonSkyParam.skyModel" ) == "BRUNETON";
		if ( p.GetObject( older ? "brunetonSkyParam" : "sebastienSkyParam" ) is not { } air || p.GetObject( "brunetonSkyParam.night" ) is not { } night ) return null;

		// What passes for white: the sun's own colour.
		var white = new Vector3( 1.082414f, 0.967556f, 0.95003f );
		float moon = MoonLux * scale * night.GetFloat( "lunarIntensity" );
		return new SkySettings
		{
			Air = new( Share( air, "rayleighScattering" ), Share( air, "mieScattering" ), Share( air, "mieAbsorption" ), air.GetFloat( "miePhaseFunctionG" ),
				Color( air, "groundAlbedo" ), !older && air.GetBool( "enableGround" ) ),
			Sun = SunLux * scale,
			Moon = moon * night.GetFloat( "skyIntensity" ),
			SunOnThings = SunLux * scale * white * (older ? Color( air, "lightColorScale" ) : Vector3.One),
			MoonOnThings = MoonLux * scale * night.GetFloat( "lunarLightPower" ) * white * Color( night, "lunarLightColor" ),
			MoonPicture = night.GetFloat( "lunarIntensityInSky" ),
			Stars = night.GetFloat( "starIntensityInSky" ),
			GroundColor = older ? Color( air, "cubemapColorScale" ) : Vector3.One,
			GroundUpTo = older ? air.GetFloat( "cubemapColorAngleRatio" ) * 2 - 1 : -1,
			haze = p.GetObject( "heightFogParam" ),
			hazeAir = p.GetObject( "sebastienSkyParam" ),
			hazeMoon = moon,
		};
	}

	/// <summary>
	/// The light that falls on the stage with the sun in a direction: by day the sun's, by night that of the moon, which stands
	/// opposite to it. Returns the direction to the light and its brightness on a surface that faces it.
	/// </summary>
	public (Vector3 To, Vector3 Light) LightOnThings( Atmosphere air, Vector3 toSun )
	{
		bool day = toSun.Y >= 0;
		var to = day ? toSun : -toSun;
		return (to, (day ? SunOnThings : MoonOnThings) * air.Through( 0.1f, to.Y ) * Math.Clamp( 100 * to.Y, 0, 1 ));
	}

	/// <summary>The haze on the ground with the sun in a direction, or null for none.</summary>
	public GroundHaze? HazeWith( Vector3 toSun )
	{
		float thick = haze?.GetFloat( "distanceScale" ) ?? 0;
		if ( thick <= 0 || !haze.GetBool( "enable" ) || hazeAir is null ) return null;
		// The settings are per kilometre, and the haze takes one number for all colours.
		var gas = Share( hazeAir, "rayleighScattering" ) / 1000;
		float drops = Share( hazeAir, "mieScattering" ).X / 1000, lost = Share( hazeAir, "mieAbsorption" ).X / 1000;
		// It is as bright as the light above the air; the settings of an hour make up for what the air takes from it.
		bool lit = haze.GetBool( "isAtmospheric" );
		var light = lit ? new Vector3( hazeMoon + (Sun - hazeMoon) * Math.Clamp( 10 * toSun.Y, 0, 1 ) ) : haze.GetVector3( "manualFog.sunColor" );
		return new( (gas + new Vector3( drops + lost )) * thick,
			light * gas * haze.GetVector3( "rayleighScale" ) * thick,
			light * drops * haze.GetVector3( "mieScale" ) * thick,
			lit ? Vector3.Zero : (gas + new Vector3( drops )) * haze.GetVector3( "manualFog.ambColor" ) * thick,
			hazeAir.GetFloat( "miePhaseFunctionG" ), MathF.Max( 10, haze.GetFloat( "heightScale" ) ), haze.GetFloat( "distanceOffset" ) );
	}

	/// <summary>A colour of the settings times its strength.</summary>
	static Vector3 Share( RflObject p, string name ) => Color( p, name + "Color" ) * p.GetFloat( name + "Scale" );

	static Vector3 Color( RflObject p, string name ) => p.Get( name ) switch
	{
		RflColor8 c => new Vector3( c.R, c.G, c.B ) / 255,
		RflColorF c => new Vector3( c.R, c.G, c.B ),
		_ => Vector3.Zero,
	};
}
