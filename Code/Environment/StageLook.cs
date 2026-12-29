using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>
/// One of the settings a stage switches between: exposure, tone curve, glow, fog, light in the air. The values are the
/// game's (a <c>NeedleFxParameter</c> of the stage's <c>.rfl</c>), distances in metres.
/// </summary>
public sealed class StageLook
{
	/// <summary>Fixed exposure as a factor, or 0 to follow the picture's brightness.</summary>
	public float FixedExposure { get; set; }
	public float MiddleGray { get; set; } = 0.5f;
	public float DarkestLight { get; set; } = 1;
	public float BrightestLight { get; set; } = 1;
	/// <summary>Share of the old brightness kept from one frame of the game (1/60 s) to the next.</summary>
	public float Inertia { get; set; }

	/// <summary>White, slope, start and length of the straight part of the tone curve.</summary>
	public Vector4 Curve { get; set; } = new( 1, 1, 0.22f, 0.4f );
	public float Black { get; set; } = 1;

	public float Glow { get; set; }

	/// <summary>Strength of the colour tables, and the blend from the first to the second.</summary>
	public Vector2 Tables { get; set; }

	/// <summary>Light the air throws towards the eye, per channel.</summary>
	public Vector3 ScatterColor { get; set; }
	public Vector3 Rayleigh { get; set; }
	public float Mie { get; set; }
	public float MieFocus { get; set; }
	/// <summary>Where it starts and is complete, and how strong it is then.</summary>
	public Vector3 ScatterRange { get; set; }

	public Vector3 FogColor { get; set; }
	/// <summary>How much of the fog's colour comes from the sky, and how blurred the sky is for it.</summary>
	public Vector2 FogSky { get; set; }
	/// <summary>Start, end, amount.</summary>
	public Vector3 DistanceFog { get; set; }
	/// <summary>Lowest and highest height, start and end distance.</summary>
	public Vector4 HeightFog { get; set; }
	public float HeightFogAmount { get; set; }

	/// <summary>
	/// Haze that lies on the ground and thins out upwards, per metre at sea level: the light it takes away, and the light it
	/// throws towards the eye the way the sky does, the way haze around the sun does, and of its own.
	/// </summary>
	public Vector3 HazeLoss { get; set; }
	public Vector3 HazeFromGas { get; set; }
	public Vector3 HazeFromDrops { get; set; }
	public Vector3 HazeGlow { get; set; }
	/// <summary>How much of it goes on the way it came, metres to climb until two thirds of the haze are below, metres added to the distance.</summary>
	public Vector3 HazeShape { get; set; }
	/// <summary>How much of it one sees.</summary>
	public float HazeAmount { get; set; } = 1;

	public bool ShowSky { get; set; }
	/// <summary>How bright its picture is shown.</summary>
	public float SkyAmount { get; set; } = 1;
	public bool Sun { get; set; }
	public float LampBrightness { get; set; } = 1;
	/// <summary>Colour the light field is multiplied with. The game has one for light from above and one from below; this is their mean.</summary>
	public Vector3 Ambient { get; set; } = Vector3.One;

	/// <summary>How bright the sky is against the hour for which the stage's baked light was worked out. 1 where no time passes.</summary>
	public Vector3 Daylight { get; set; } = Vector3.One;

	static Vector3 Vec( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	internal static StageLook Read( RflObject p )
	{
		// Not every game has all of these groups; what is missing is switched off.
		RflObject Group( RflObject of, string path ) => of.GetObject( path ) ?? new( null, [] );
		var control = Group( p, "cameraControl" );
		var auto = Group( control, "autoExposure" );
		var curve = Group( p, "tonemap.tonemapParamGT" );
		var color = Group( p, "colorContrast" );
		var air = Group( p, "lightscattering" );
		var fog = Group( p, "fog" );
		var far = Group( fog, "distanceFogParam" );
		var low = Group( fog, "heightFogParam" );
		bool scatter = air.GetBool( "enable" ), distance = far.GetBool( "enable" ), height = low.GetBool( "enable" ), field = p.GetBool( "shlightfield.enable" );
		return new StageLook
		{
			FixedExposure = control.GetInt( "exposureType" ) == 0 ? MathF.Pow( 2, control.GetFloat( "manualExposure.exposureValue" ) ) : 0,
			MiddleGray = auto.GetFloat( "middleGray" ),
			DarkestLight = auto.GetFloat( "lumMin" ),
			BrightestLight = auto.GetFloat( "lumMax" ),
			Inertia = auto.GetFloat( "adaptedRatio" ),
			Curve = new( curve.GetFloat( "maxDisplayBrightness" ), curve.GetFloat( "contrast" ), curve.GetFloat( "linearSectionStart" ), curve.GetFloat( "linearSectionLength" ) ),
			Black = curve.GetFloat( "black" ),
			Glow = p.GetBool( "bloom.enable" ) ? p.GetFloat( "bloom.bloomScale" ) : 0,
			Tables = color.GetBool( "useLut" ) ? new( color.GetFloat( "lutRatio" ), color.GetFloat( "blendRatio" ) ) : default,
			ScatterColor = scatter ? Vec( air.GetVector3( "color" ) ) * air.GetFloat( "inScatteringScale" ) : default,
			Rayleigh = scatter ? Vec( air.GetVector3( "betaRayleigh" ) ) : default,
			Mie = scatter ? air.GetFloat( "betaMie" ) : 0,
			MieFocus = air.GetFloat( "g" ),
			ScatterRange = new( air.GetFloat( "znear" ), air.GetFloat( "zfar" ), air.GetFloat( "depthScale" ) ),
			FogColor = Vec( fog.GetVector3( "color" ) ) * fog.GetFloat( "intensity" ),
			FogSky = new( fog.GetFloat( "skyBlend" ), fog.GetFloat( "skyMips" ) ),
			DistanceFog = new( far.GetFloat( "nearDist" ), far.GetFloat( "farDist" ), distance ? far.GetFloat( "influence" ) : 0 ),
			HeightFog = new( low.GetFloat( "minHeight" ), low.GetFloat( "maxHeight" ), low.GetFloat( "nearDist" ), low.GetFloat( "farDist" ) ),
			HeightFogAmount = height ? low.GetFloat( "influence" ) : 0,
			ShowSky = p.GetBool( "atmosphere.staticSkyDome.showSkyCube" ),
			Sun = p.GetBool( "renderOption.globalLight.enable" ),
			LampBrightness = p.GetBool( "renderOption.enablePointLight" ) ? p.GetFloat( "renderOption.localLightScale" ) : 0,
			Ambient = field ? (Vec( p.GetVector3( "shlightfield.multiplyColorUp" ) ) + Vec( p.GetVector3( "shlightfield.multiplyColorDown" ) )) / 2 : default,
		};
	}

	/// <summary>
	/// The mean of the noise that the game's program has for haze. The game lets it drift by; here the haze is the same everywhere.
	/// </summary>
	const float HazeNoise = 0.6f;

	/// <summary>Puts haze on the ground, or none.</summary>
	/// <param name="thick">How thick it is, by the settings.</param>
	/// <param name="noise">What the noise does with it: above 0 it makes it thicker, below 0 one sees less of it, at -1 only the noise's share.</param>
	internal void SetHaze( GroundHaze? haze, float thick, float noise )
	{
		if ( haze is not { } h ) return;
		float more = 1 + HazeNoise * thick * Math.Clamp( noise, 0, 1 );
		(HazeLoss, HazeFromGas, HazeFromDrops, HazeGlow) = (Vec( h.Loss ) * more, Vec( h.FromGas ) * more, Vec( h.FromHaze ) * more, Vec( h.Glow ) * more);
		HazeShape = new( h.Focus, h.Height, h.Start );
		HazeAmount = 1 + (HazeNoise - 1) * Math.Clamp( -noise, 0, 1 );
	}

	/// <summary>A look between two; what can't be mixed comes from the second.</summary>
	internal static StageLook Mix( StageLook a, StageLook b, float t )
	{
		if ( t >= 1 || a is null ) return b;
		float F( float x, float y ) => x + (y - x) * t;
		return new StageLook
		{
			FixedExposure = b.FixedExposure, Inertia = b.Inertia, ShowSky = b.ShowSky, Sun = b.Sun,
			MiddleGray = F( a.MiddleGray, b.MiddleGray ), DarkestLight = F( a.DarkestLight, b.DarkestLight ), BrightestLight = F( a.BrightestLight, b.BrightestLight ),
			Curve = Vector4.Lerp( a.Curve, b.Curve, t ), Black = F( a.Black, b.Black ), Glow = F( a.Glow, b.Glow ), Tables = Vector2.Lerp( a.Tables, b.Tables, t ),
			ScatterColor = Vector3.Lerp( a.ScatterColor, b.ScatterColor, t ), Rayleigh = Vector3.Lerp( a.Rayleigh, b.Rayleigh, t ), Mie = F( a.Mie, b.Mie ),
			MieFocus = F( a.MieFocus, b.MieFocus ), ScatterRange = Vector3.Lerp( a.ScatterRange, b.ScatterRange, t ),
			FogColor = Vector3.Lerp( a.FogColor, b.FogColor, t ), FogSky = Vector2.Lerp( a.FogSky, b.FogSky, t ), DistanceFog = Vector3.Lerp( a.DistanceFog, b.DistanceFog, t ),
			HeightFog = Vector4.Lerp( a.HeightFog, b.HeightFog, t ), HeightFogAmount = F( a.HeightFogAmount, b.HeightFogAmount ),
			HazeLoss = Vector3.Lerp( a.HazeLoss, b.HazeLoss, t ), HazeFromGas = Vector3.Lerp( a.HazeFromGas, b.HazeFromGas, t ),
			HazeFromDrops = Vector3.Lerp( a.HazeFromDrops, b.HazeFromDrops, t ), HazeGlow = Vector3.Lerp( a.HazeGlow, b.HazeGlow, t ),
			// Without any haze there is no shape to come from.
			HazeShape = a.HazeLoss == Vector3.Zero ? b.HazeShape : b.HazeLoss == Vector3.Zero ? a.HazeShape : Vector3.Lerp( a.HazeShape, b.HazeShape, t ),
			HazeAmount = a.HazeLoss == Vector3.Zero ? b.HazeAmount : b.HazeLoss == Vector3.Zero ? a.HazeAmount : F( a.HazeAmount, b.HazeAmount ),
			SkyAmount = F( a.SkyAmount, b.SkyAmount ), LampBrightness = F( a.LampBrightness, b.LampBrightness ), Ambient = Vector3.Lerp( a.Ambient, b.Ambient, t ), Daylight = Vector3.Lerp( a.Daylight, b.Daylight, t ),
		};
	}
}

/// <summary>A sun of a stage: where its light goes and its colour (irradiance / pi, which is what the engine's lights want).</summary>
public sealed class StageSun
{
	public int Index { get; set; }
	public Vector3 Direction { get; set; }
	public Vector3 Color { get; set; }
}

/// <summary>An area that switches the look or the sun while the eye is inside. Sizes are in units, in the space of its own axes.</summary>
public sealed class StageLookArea
{
	public Transform Place { get; set; }
	/// <summary>0 ball, 1 upright cylinder, 2 box.</summary>
	public int Shape { get; set; }
	/// <summary>Half size of a box; radius (x) and half height (z) of the round ones.</summary>
	public Vector3 Size { get; set; }
	public int Priority { get; set; }
	public bool IsSun { get; set; }
	public int Index { get; set; }
	public float Seconds { get; set; }

	public bool Contains( Vector3 at )
	{
		var p = Place.Rotation.Inverse * (at - Place.Position);
		return Shape switch
		{
			0 => p.LengthSquared <= Size.x * Size.x,
			1 => new Vector2( p.x, p.y ).LengthSquared <= Size.x * Size.x && MathF.Abs( p.z ) <= Size.z,
			_ => MathF.Abs( p.x ) <= Size.x && MathF.Abs( p.y ) <= Size.y && MathF.Abs( p.z ) <= Size.z,
		};
	}
}
