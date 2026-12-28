using System;

namespace HedgehogEngine2;

/// <summary>
/// How bright effects are in a scene. Most of the game's effects are relative to the picture: it multiplies them by the
/// brightness its exposure follows, so they look the same by day and night. The rest, and their lamps, are in the units of a
/// stage's own light. Any other scene counts as a dark stage.
/// </summary>
readonly record struct EffectLight( GpuBuffer<float> Measured, Vector4 Units, float LampUnits )
{
	/// <summary>
	/// For any other scene, chosen by eye: as in a stage at the darkest its exposure follows (3 in most), with the picture's
	/// brightness counted as 1.
	/// </summary>
	const float Ordinary = 1 / 3f;

	static GpuBuffer<float> one;

	/// <summary>
	/// The brightness a stage's picture follows, for StagePicture to set when it measures. Until it does, it is taken from
	/// the sun: what a surface of middle grey gives back.
	/// </summary>
	public static GpuBuffer<float> StageMeasured { get; set; }

	public static EffectLight Of( Scene scene )
	{
		if ( one is null || !one.IsValid )
		{
			one = new GpuBuffer<float>( 1, GpuBuffer.UsageFlags.Structured, "He2 brightness 1" );
			one.SetData( new[] { 1f } );
		}
		var stage = scene.GetAllComponents<StageEnvironment>().FirstOrDefault( s => s.Active );
		if ( stage?.Look is not { } look ) return new( one, new Vector4( 1, 1, 1, Ordinary ), Ordinary );

		if ( look.FixedExposure > 0 ) return new( one, new Vector4( 1, 1, look.MiddleGray / look.FixedExposure, 1 ), look.LampBrightness );
		if ( StageMeasured is { IsValid: true } measured )
			return new( measured, new Vector4( look.DarkestLight, look.BrightestLight, 1, 1 ), look.LampBrightness );
		var sun = look.Sun ? stage.CurrentSun?.Color ?? default : default;
		float guess = Math.Clamp( Math.Max( sun.x, Math.Max( sun.y, sun.z ) ) * 0.18f / MathF.PI, look.DarkestLight, Math.Max( look.BrightestLight, look.DarkestLight ) );
		return new( one, new Vector4( 1, 1, guess, 1 ), look.LampBrightness );
	}
}
