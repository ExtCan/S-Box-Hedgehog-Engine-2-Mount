using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>The music that plays right now, one track at a time. A new track fades in while the old one fades out.</summary>
public static class He2Music
{
	/// <summary>
	/// Seconds one track takes to replace another. The game's own times for this sit in its program; the one fade-out its
	/// data has between two places (SoundCommonParameter.leaveWhitespaceResultFadeOutTime) is this long.
	/// </summary>
	public const float DefaultFade = 1;

	static CuePlayback current;

	/// <summary>The cue playing now, or null.</summary>
	public static CuePlayback Current => current.IsValid() ? current : null;

	/// <summary>Plays a music cue (<c>bgm_w01a11</c>). Asking for the one that already plays changes nothing.</summary>
	public static CuePlayback Play( He2Mount mount, string cue, float fade = DefaultFade )
	{
		var found = He2Audio.Find( mount, cue );
		if ( !found.IsValid ) return null;
		if ( current.IsValid() && !current.Stopping && current.Plan.Cue == found.Cue ) return current;
		bool replaces = current.IsValid() && !current.Stopping;
		Stop( fade );
		// The first track starts at full level, as in the game; only a change fades.
		return current = He2Audio.Start( mount, found, new CuePlace(), 1, replaces ? fade : 0, music: true );
	}

	/// <summary>Plays the music of a stage, if it has any.</summary>
	public static CuePlayback PlayStage( He2Mount mount, StageRow stage, float fade = DefaultFade ) =>
		StageCue( mount, stage ) is { } cue ? Play( mount, cue, fade ) : null;

	public static void Stop( float fade = DefaultFade )
	{
		if ( current.IsValid() ) current.Stop( fade );
		current = null;
	}

	/// <summary>
	/// The music cue of a stage: the one its row names, else <c>bgm_</c> and the stage's name. Boss fights have one per phase
	/// (<c>_1</c> is the first), their hard versions share the normal ones, and the hub has its own.
	/// </summary>
	public static string StageCue( He2Mount mount, StageRow stage )
	{
		if ( stage is null ) return null;
		var names = new[] { stage.Bgm, $"bgm_{stage.Name}", $"bgm_{stage.Name}_1", $"bgm_{stage.ResourceCode}", $"bgm_{stage.ResourceCode}_1", stage.HasAttr( "whitespace" ) ? "bgm_whitespace" : null };
		return names.FirstOrDefault( n => n is not null && He2Audio.Find( mount, n ).IsValid );
	}

	internal static void Forget( He2Mount mount )
	{
		if ( current.IsValid() && current.Mount == mount ) current = null;
	}
}
