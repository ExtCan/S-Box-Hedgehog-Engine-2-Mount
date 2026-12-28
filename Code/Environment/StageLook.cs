using System;
using HedgehogEngine2.Formats;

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

	public bool ShowSky { get; set; }
	public bool Sun { get; set; }
	public float LampBrightness { get; set; } = 1;
	/// <summary>Colour the light field is multiplied with. The game has one for light from above and one from below; this is their mean.</summary>
	public Vector3 Ambient { get; set; } = Vector3.One;

	static Vector3 Vec( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	internal static StageLook Read( RflObject p )
	{
		var control = p.GetObject( "cameraControl" );
		var auto = control.GetObject( "autoExposure" );
		var curve = p.GetObject( "tonemap.tonemapParamGT" );
		var color = p.GetObject( "colorContrast" );
		var air = p.GetObject( "lightscattering" );
		var fog = p.GetObject( "fog" );
		var far = fog.GetObject( "distanceFogParam" );
		var low = fog.GetObject( "heightFogParam" );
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
			LampBrightness = F( a.LampBrightness, b.LampBrightness ), Ambient = Vector3.Lerp( a.Ambient, b.Ambient, t ),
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
