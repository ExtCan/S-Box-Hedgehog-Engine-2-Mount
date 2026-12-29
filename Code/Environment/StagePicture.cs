using System;
using Sandbox.Rendering;

namespace HedgehogEngine2;

/// <summary>
/// Draws the air of a stage (fog, scattered light, the sky's picture) and brings its brightness to the screen the way the
/// game does: a slowly following exposure, glow, tone curve and colour tables. A stage's light is in the game's own units,
/// far brighter than the engine's, so without this the picture is white.
/// </summary>
[Title( "Stage Picture" ), Category( "Hedgehog Engine 2" ), Icon( "tonality" )]
public sealed class StagePicture : BasePostProcess<StagePicture>
{
	[Property] public StageEnvironment Environment { get; set; }

	/// <summary>Has the picture of the sky and the sun's disc where they are calculated; else null.</summary>
	[Property] public StageDay Day { get; set; }

	/// <summary>The engine's tone mapping, beside this component. It keeps the player's own tone mapping and exposure out.</summary>
	[Property] public Tonemapping Curve { get; set; }

	/// <summary>The picture of the sky, laid out as the game keeps it.</summary>
	[Property] public Texture Sky { get; set; }

	/// <summary>The blurred sky that colours fog, laid out as the game keeps it.</summary>
	[Property] public Texture Haze { get; set; }

	[Property] public Texture ColorTable0 { get; set; }
	[Property] public Texture ColorTable1 { get; set; }

	/// <summary>
	/// What one unit of the stage's glow strength is worth on the exposed picture. The game adds the glow before it exposes, so
	/// this is a usual exposure of its stages (their fixed exposures are 2^-3.5 to 2^-4.5). The stage's settings don't say
	/// from which brightness on things glow; here it is white.
	/// </summary>
	[Property] public float GlowScale { get; set; } = 0.06f;

	readonly RenderAttributes bright = new();

	static readonly Dictionary<object, (GpuBuffer<float> Buffer, float Seen)> measured = new();

	internal static void Forget()
	{
		foreach ( var (buffer, _) in measured.Values ) buffer.Dispose();
		measured.Clear();
	}

	public override void Render()
	{
		if ( !Environment.IsValid() || Environment.Look is not { } look || Camera is null && TargetCamera is null ) return;
		var dome = Day.IsValid() ? Day.Sky : Sky;
		bool scatter = look.Mie > 0 || look.Rayleigh != Vector3.Zero, sky = look.ShowSky && dome is not null, haze = look.HazeLoss != Vector3.Zero;
		if ( scatter || sky || haze || look.DistanceFog.z > 0 || look.HeightFogAmount > 0 )
		{
			Attributes.Set( "StageSky", dome ?? Haze );
			Attributes.Set( "StageHaze", Haze ?? dome );
			Attributes.Set( "StageShowSky", sky );
			Attributes.Set( "StageScatter", scatter );
			Attributes.Set( "StageSunDirection", Environment.CurrentSun?.Direction ?? Vector3.Down );
			Attributes.Set( "StageScatterColor", look.ScatterColor );
			Attributes.Set( "StageRayleigh", look.Rayleigh );
			Attributes.Set( "StageMie", look.Mie );
			Attributes.Set( "StageMieFocus", look.MieFocus );
			Attributes.Set( "StageScatterRange", look.ScatterRange );
			Attributes.Set( "StageFogColor", look.FogColor );
			Attributes.Set( "StageFogSky", Haze is null ? default : look.FogSky );
			Attributes.Set( "StageDistanceFog", look.DistanceFog );
			Attributes.Set( "StageHeightFog", look.HeightFog );
			Attributes.Set( "StageHeightFogAmount", look.HeightFogAmount );
			Attributes.Set( "StageHazeLoss", look.HazeLoss );
			Attributes.Set( "StageHazeFromGas", look.HazeFromGas );
			Attributes.Set( "StageHazeFromDrops", look.HazeFromDrops );
			Attributes.Set( "StageHazeGlow", look.HazeGlow );
			Attributes.Set( "StageHazeShape", haze ? look.HazeShape : default );
			Attributes.Set( "StageHazeAmount", look.HazeAmount );
			Attributes.Set( "StageSkyAmount", look.SkyAmount );
			bool disc = Day.IsValid() && Day.SunSize > 0;
			Attributes.Set( "StageDiscPlace", disc ? new Vector4( Day.ToSun, MathF.Cos( Day.SunSize ) ) : new Vector4( 0, 0, 0, 2 ) );
			Attributes.Set( "StageDiscColor", disc ? Day.SunDisc : default );
			Blit( BlitMode.WithBackbuffer( Material.FromShader( "shaders/hedgehog2_stage_air.shader" ), Stage.AfterSkybox ), "Stage air" );
		}

		var measuredLight = Measure( look );
		// Effects shaded without the stage's lights follow this brightness.
		EffectLight.StageMeasured = measuredLight;
		foreach ( var set in new[] { bright, Attributes } )
		{
			set.Set( "Measured", measuredLight );
			set.Set( "Exposure", new Vector2( look.MiddleGray, look.FixedExposure ) );
			set.Set( "BrightOnly", set == bright );
		}
		Attributes.Set( "Glow", look.Glow * GlowScale );
		var expose = Material.FromShader( "shaders/hedgehog2_stage_exposure.shader" );
		var commands = new CommandList( "Stage exposure" );
		commands.Attributes.GrabFrameTexture( "ColorBuffer", true );
		if ( look.Glow > 0 )
		{
			var glowing = commands.GetRenderTarget( "StageGlowing", 2, ImageFormat.RGBA16161616F, ImageFormat.None, MultisampleAmount.MultisampleNone, 6 );
			commands.SetRenderTarget( glowing );
			commands.Blit( expose, bright );
			commands.ClearRenderTarget();
			commands.GenerateMipMaps( glowing );
			commands.Attributes.Set( "Glowing", glowing.ColorTexture );
		}
		commands.Blit( expose, Attributes );
		InsertCommandList( commands, Stage.BeforePostProcess, -900, "Stage exposure" );

		Attributes.Set( "Curve", look.Curve );
		Attributes.Set( "Black", look.Black );
		Attributes.Set( "Tables", ColorTable0 is null ? default : look.Tables );
		Attributes.Set( "Table0", ColorTable0 ?? Texture.White );
		Attributes.Set( "Table1", ColorTable1 ?? ColorTable0 ?? Texture.White );
		var tone = Material.FromShader( "shaders/hedgehog2_stage_tone.shader" );
		Blit( BlitMode.WithBackbuffer( tone, Stage.Tonemapping, 10 ), "Stage tone" );
		// The engine's component comes first and takes the place of the player's: with this shader but no curve it changes nothing.
		if ( Curve.IsValid() ) Curve.CurveMaterial = tone;
	}

	/// <summary>Has the graphics card follow the brightness this camera sees. Each camera has a value of its own.</summary>
	GpuBuffer<float> Measure( StageLook look )
	{
		float now = RealTime.Now;
		foreach ( var old in measured.Where( m => now - m.Value.Seen > 10 ).ToList() )
		{
			old.Value.Buffer.Dispose();
			measured.Remove( old.Key );
		}
		object key = (object)TargetCamera ?? Camera;
		bool known = measured.TryGetValue( key, out var state );
		if ( !known )
		{
			state.Buffer = new GpuBuffer<float>( 1, GpuBuffer.UsageFlags.Structured, "Stage brightness" );
			state.Buffer.SetData( new[] { 0f } );
		}
		float passed = known ? Math.Clamp( now - state.Seen, 0, 1 ) : 1;
		measured[key] = (state.Buffer, now);

		var commands = new CommandList( "Stage brightness" );
		commands.Attributes.GrabFrameTexture( "ColorBuffer", true );
		commands.Attributes.Set( "Measured", state.Buffer );
		commands.Attributes.Set( "Limits", new Vector2( look.DarkestLight, look.BrightestLight ) );
		commands.Attributes.Set( "Follow", 1 - MathF.Pow( look.Inertia, passed * 60 ) );
		commands.DispatchCompute( new ComputeShader( "shaders/hedgehog2_stage_measure_cs.shader" ), 1, 1, 1 );
		commands.UavBarrier( state.Buffer );
		InsertCommandList( commands, Stage.BeforePostProcess, -1000, "Stage brightness" );
		return state.Buffer;
	}
}
