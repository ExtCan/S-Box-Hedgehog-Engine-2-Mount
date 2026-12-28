using System;

namespace HedgehogEngine2;

/// <summary>Plays a stage's music while it is enabled.</summary>
[Title( "Stage Music" ), Group( "Hedgehog Engine 2" ), Icon( "music_note" )]
public sealed class StageMusic : Component
{
	/// <summary>Which mounted game the music comes from.</summary>
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>The music cue, e.g. <c>bgm_w01a11</c>.</summary>
	[Property] public string Cue { get; set; }

	CuePlayback playing;

	protected override void OnEnabled() => playing = He2Music.Play( He2Mount.Find( Game ), Cue );

	protected override void OnDisabled()
	{
		if ( playing.IsValid() && He2Music.Current == playing ) He2Music.Stop();
		playing = null;
	}
}

/// <summary>Plays a cue of the game on its object while it is enabled: machines, waterfalls, wind.</summary>
[Title( "Cue Emitter" ), Group( "Hedgehog Engine 2" ), Icon( "volume_up" )]
public sealed class CueEmitter : Component
{
	/// <summary>Which mounted game the cue comes from.</summary>
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>The cue, e.g. <c>env_water</c>, or <c>sheet/cue</c>.</summary>
	[Property] public string Cue { get; set; }

	/// <summary>Volume on top of the cue's own.</summary>
	[Property] public float Volume { get; set; } = 1;

	/// <summary>Start the cue when enabled; otherwise call <see cref="Play"/>.</summary>
	[Property] public bool PlayOnStart { get; set; } = true;

	/// <summary>The play in progress, or null.</summary>
	public CuePlayback Playing { get; private set; }

	public void Play()
	{
		Stop();
		Playing = He2Audio.PlayOn( He2Mount.Find( Game ), Cue, GameObject, volume: Volume );
	}

	public void Stop()
	{
		if ( Playing.IsValid() ) Playing.Stop();
		Playing = null;
	}

	protected override void OnEnabled()
	{
		if ( PlayOnStart ) Play();
	}

	protected override void OnDisabled() => Stop();
}
