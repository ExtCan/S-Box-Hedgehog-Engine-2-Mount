using System;
using System.Text.Json.Serialization;

namespace HedgehogEngine2;

/// <summary>
/// Follows the eye through a stage and sets what the game sets there: the look (exposure, fog, tone curve...) and the sun.
/// </summary>
[Title( "Stage Environment" ), Category( "Hedgehog Engine 2" ), Icon( "wb_twilight" )]
public sealed class StageEnvironment : Component, Component.ExecuteInEditor
{
	[Property] public List<StageLook> Looks { get; set; } = new();
	[Property] public List<StageSun> Suns { get; set; } = new();
	[Property] public List<StageLookArea> Areas { get; set; } = new();
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public IndirectLightVolume[] LightField { get; set; } = [];

	/// <summary>The light fields and reflections worked out with a calculated sky, which get brighter and darker with it.</summary>
	[Property] public IndirectLightVolume[] SkyField { get; set; } = [];
	[Property] public EnvmapProbe[] SkyProbes { get; set; } = [];

	/// <summary>Takes the look of this number and ignores the areas; -1 lets the areas decide.</summary>
	[Property] public int ForcedLook { get; set; } = -1;

	/// <summary>The look in use now, mixed while it changes.</summary>
	[JsonIgnore] public StageLook Look { get; private set; }

	[JsonIgnore] public StageSun CurrentSun { get; private set; }

	StageLook from;
	int look = -1;
	float mixed = 1, seconds = 1;
	Vector3 ambient = new( -1 ), daylight;
	readonly Dictionary<Light, Color> lamps = new();
	float lampBrightness = 1;
	CameraComponent seer;
	float seerDistance;

	protected override void OnEnabled()
	{
		(look, ambient) = (-1, new( -1 ));
		// Pictures are drawn before the first update while the scene still loads.
		Snap( Scene.Camera?.WorldPosition ?? WorldPosition );
	}

	protected override void OnDisabled() => SeeFar( null );

	/// <summary>
	/// The sky is a dome kilometres away that a player's camera would cut off. Lets the camera see as far as the game's does,
	/// and gives it its own distance back when it changes or the stage goes.
	/// </summary>
	void SeeFar( CameraComponent camera )
	{
		if ( camera != seer )
		{
			if ( seer.IsValid() ) seer.ZFar = seerDistance;
			seer = camera;
			seerDistance = camera?.ZFar ?? 0;
		}
		if ( camera.IsValid() && StageInfo.Of( Scene ) is { } stage && camera.ZFar < stage.ViewDistance ) camera.ZFar = stage.ViewDistance;
	}

	/// <summary>Jumps to the look at a place without the slow change, for a cut of the camera.</summary>
	public void Snap( Vector3 eye )
	{
		Choose( eye );
		mixed = 1;
		Apply();
	}

	protected override void OnUpdate()
	{
		if ( Game.IsPlaying ) SeeFar( Scene.Camera );
		if ( Scene.Camera is { } camera ) Choose( camera.WorldPosition );
		else if ( look < 0 ) Choose( WorldPosition );
		if ( mixed < 1 ) mixed = MathF.Min( 1, mixed + Time.Delta / MathF.Max( seconds, 0.001f ) );
		Apply();
	}

	void Choose( Vector3 eye )
	{
		if ( Looks.Count == 0 ) return;
		StageLookArea forLook = null, forSun = null;
		foreach ( var area in Areas )
		{
			var best = area.IsSun ? forSun : forLook;
			if ( best is not null && best.Priority >= area.Priority || !area.Contains( eye ) ) continue;
			if ( area.IsSun ) forSun = area; else forLook = area;
		}
		CurrentSun = Suns.Find( s => forSun is not null && s.Index == forSun.Index ) ?? Suns.FirstOrDefault();

		int next = Math.Clamp( ForcedLook >= 0 ? ForcedLook : forLook?.Index ?? 0, 0, Looks.Count - 1 );
		if ( next == look ) return;
		from = Look;
		mixed = look < 0 ? 1 : 0;
		seconds = forLook?.Seconds ?? 1;
		look = next;
	}

	void Apply()
	{
		if ( look < 0 || look >= Looks.Count ) return;
		Look = StageLook.Mix( from, Looks[look], mixed );
		if ( Sun.IsValid() && CurrentSun is { } sun )
		{
			var rotation = Rotation.LookAt( sun.Direction );
			if ( Sun.WorldRotation.Distance( rotation ) > 0.01f ) Sun.WorldRotation = rotation;
			var color = Look.Sun ? new Color( sun.Color.x, sun.Color.y, sun.Color.z ) : Color.Black;
			if ( Sun.LightColor != color ) Sun.LightColor = color;
		}
		if ( Look.Ambient != ambient || Look.Daylight != daylight )
		{
			(ambient, daylight) = (Look.Ambient, Look.Daylight);
			foreach ( var volume in LightField )
				if ( volume.IsValid() ) volume.RuntimeTint = new Color( ambient.x, ambient.y, ambient.z );
			var sky = ambient * daylight;
			foreach ( var volume in SkyField )
				if ( volume.IsValid() ) volume.RuntimeTint = new Color( sky.x, sky.y, sky.z );
			foreach ( var probe in SkyProbes )
				if ( probe.IsValid() ) probe.TintColor = new Color( daylight.x, daylight.y, daylight.z );
		}
		if ( Look.LampBrightness == lampBrightness ) return;
		if ( lamps.Count == 0 )
			foreach ( var lamp in GameObject.GetComponentsInChildren<Light>( true ) )
				if ( lamp is not DirectionalLight ) lamps[lamp] = lamp.LightColor;
		lampBrightness = Look.LampBrightness;
		foreach ( var (lamp, color) in lamps )
			if ( lamp.IsValid() ) lamp.LightColor = new Color( color.r * lampBrightness, color.g * lampBrightness, color.b * lampBrightness );
	}
}
