using System;

namespace HedgehogEngine2;

/// <summary>
/// How bright effects are in a scene. What glows is relative to the picture: the game multiplies it by one over the picture's
/// exposure, so 1 is white on the screen by day and by night. Smoke, dust and debris are lit like any surface; ours take the
/// light from the picture's brightness, so shadow and the colour of the sun are missing on them. The rest, and the lamps, are
/// in the units of a stage's own light.
/// </summary>
/// <param name="Surface">What a lit colour is worth as a relative one.</param>
readonly record struct EffectLight( GpuBuffer<float> Measured, Vector4 Units, float LampUnits, float Surface )
{
	/// <summary>
	/// For any other scene. Its picture goes through one of the engine's tone curves, which show 1 as a light grey; with 2,
	/// middle tones come out as bright as on the game's screen.
	/// </summary>
	const float Relative = 2;
	/// <summary>Absolute colours and lamps there. In the game's stages one unit is worth 0.04 to 0.6 of a relative 1, 0.15 in the middle.</summary>
	const float Absolute = 0.3f;

	static GpuBuffer<float> one;
	static float seen;
	static RealTimeSince asked = 1;

	/// <summary>
	/// The brightness a stage's picture follows, for StagePicture to set when it measures. Until it does, it is taken from
	/// the sun: what a surface of middle grey gives back.
	/// </summary>
	public static GpuBuffer<float> StageMeasured { get; set; }

	/// <summary>
	/// What is white on the screen, for light the effects' own shader doesn't draw. Only the graphics card knows the brightness of
	/// a stage's picture, so here it is a few frames old.
	/// </summary>
	public static float White( Scene scene )
	{
		var (measured, units, _, _) = Of( scene );
		if ( measured == one ) return units.z;
		if ( asked > 0.1f )
		{
			asked = 0;
			measured.GetDataAsync( read => seen = read[0] );
		}
		return Math.Clamp( seen, units.x, units.y ) * units.z;
	}

	public static EffectLight Of( Scene scene )
	{
		if ( one is null || !one.IsValid )
		{
			one = new GpuBuffer<float>( 1, GpuBuffer.UsageFlags.Structured, "He2 brightness 1" );
			one.SetData( new[] { 1f } );
		}
		var stage = scene.GetAllComponents<StageEnvironment>().FirstOrDefault( s => s.Active );
		if ( stage?.Look is not { } look ) return new( one, new Vector4( 1, 1, Relative, Absolute ), Absolute, 1 );

		// One over what the picture is multiplied with (see the shader of the stage's exposure): relative 1 is white on the screen
		if ( look.FixedExposure > 0 ) return new( one, new Vector4( 1, 1, 1 / look.FixedExposure, 1 ), look.LampBrightness, 1 );
		float grey = Math.Max( look.MiddleGray, 0.01f ), follow = 2 / grey;
		float surface = 4 / follow;   // surfaces give back about a quarter of the light, so the light is four times the picture's brightness
		if ( StageMeasured is { IsValid: true } measured )
			return new( measured, new Vector4( look.DarkestLight, look.BrightestLight, follow, 1 ), look.LampBrightness, surface );
		var sun = look.Sun ? stage.CurrentSun?.Color ?? default : default;
		float guess = Math.Clamp( Math.Max( sun.x, Math.Max( sun.y, sun.z ) ) * 0.18f / MathF.PI, look.DarkestLight, Math.Max( look.BrightestLight, look.DarkestLight ) );
		return new( one, new Vector4( 1, 1, guess * follow, 1 ), look.LampBrightness, surface );
	}
}
