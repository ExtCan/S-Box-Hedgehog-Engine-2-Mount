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

	/// <summary>The enabled ones, the latest last: its track gives way to the one before it when it goes.</summary>
	static readonly List<StageMusic> enabled = new();

	CuePlayback playing;

	protected override void OnEnabled()
	{
		enabled.Add( this );
		Play();
	}

	protected override void OnDisabled()
	{
		enabled.Remove( this );
		bool mine = playing.IsValid() && He2Music.Current == playing;
		playing = null;
		if ( !mine ) return;
		// Asking for the track that already plays changes nothing, so two of the same go on without a break
		var last = enabled.LastOrDefault( m => m.IsValid() && !string.IsNullOrEmpty( m.Cue ) );
		if ( last is null ) He2Music.Stop();
		else last.Play();
	}

	void Play()
	{
		var mount = He2Mount.Find( Game );
		playing = He2Music.Play( mount, Cue );
		CueEmitter.Explain( this, mount, Game, Cue );
	}
}

/// <summary>Plays a cue of the game on its object while it is enabled: machines, waterfalls, wind.</summary>
[Title( "Cue Emitter" ), Group( "Hedgehog Engine 2" ), Icon( "volume_up" )]
public sealed class CueEmitter : Component
{
	/// <summary>Which mounted game the cue comes from.</summary>
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>The cue, e.g. <c>env_water</c>, or <c>sheet/cue</c>.</summary>
	[Property]
	public string Cue
	{
		get => cue;
		set
		{
			if ( cue == value ) return;
			cue = value;
			if ( Playing.IsValid() && !Playing.Stopping ) Play();
		}
	}

	/// <summary>Volume on top of the cue's own.</summary>
	[Property]
	public float Volume
	{
		get => volume;
		set
		{
			volume = value;
			if ( Playing.IsValid() ) Playing.Volume = value;
		}
	}

	string cue;
	float volume = 1;

	/// <summary>Start the cue when enabled; otherwise call <see cref="Play"/>.</summary>
	[Property] public bool PlayOnStart { get; set; } = true;

	/// <summary>The play in progress, or null.</summary>
	public CuePlayback Playing { get; private set; }

	public void Play()
	{
		Stop();
		var mount = He2Mount.Find( Game );
		Playing = He2Audio.PlayOn( mount, Cue, GameObject, volume: Volume );
		Explain( this, mount, Game, Cue );
	}

	/// <summary>Says why a component stays silent. A cue that exists may also decide not to play this time.</summary>
	internal static void Explain( Component who, He2Mount mount, string game, string cue )
	{
		if ( string.IsNullOrWhiteSpace( cue ) || Application.IsHeadless ) return;
		if ( mount is null ) Log.Warning( $"{who.GameObject.Name}: no sound, the game '{game}' isn't installed or switched on" );
		else if ( !He2Audio.Find( mount, cue ).IsValid ) Log.Warning( $"{who.GameObject.Name}: {game} has no cue '{cue}'" );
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
