using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// Plays the game's cues the way its designers set them up: layers, random and sequential choices, volumes, pitches, 3D
/// distances, limits and releases all come from the cue sheet. A cue is named like the game names it (<c>sd_homing_hit</c>),
/// or as <c>sheet/cue</c> where the sheet matters. Call everything from the main thread; a cue that doesn't exist or decides
/// not to play this time gives null.
/// </summary>
public static class He2Audio
{
	/// <summary>
	/// Control ids of the game's shared curves (see <see cref="SetControl"/>). The indoor one only drives a curve that isn't
	/// applied yet, what it does being unconfirmed, so setting it changes nothing.
	/// </summary>
	public const int SlowMotionControl = 1, IndoorReverbControl = 3;

	static readonly List<CuePlayback> active = new();
	static readonly Dictionary<int, float> controls = new();
	static readonly Random random = new();
	static CuePlanState choices = new();
	static bool looping;

	/// <summary>Cues that are loading or playing right now.</summary>
	public static IReadOnlyList<CuePlayback> Active => active;

	/// <summary>Finds a cue. <paramref name="near"/> prefers the base game's or the DLC's version, whichever that archive belongs to.</summary>
	public static AcbCueRef Find( He2Mount mount, string cue, PacArchive near = null )
	{
		if ( mount?.Sounds is not { } library || string.IsNullOrWhiteSpace( cue ) ) return default;
		int slash = cue.LastIndexOf( '/' );
		if ( slash > 0 )
		{
			var sheet = library.GetSheet( cue[..slash] );
			var found = sheet?.FindCue( cue[(slash + 1)..] );
			return found is null ? default : new AcbCueRef( sheet, found );
		}
		if ( near is not null )
		{
			bool dlc = near.Path.Contains( "dlc", StringComparison.OrdinalIgnoreCase );
			foreach ( var option in library.FindAllCues( cue ) )
				if ( option.Sheet.IsDlc == dlc && (option.Sheet.Language is null || option.Sheet.Language == library.Language) ) return option;
		}
		return library.FindCue( cue );
	}

	/// <summary>Plays a cue that has no place in the world: music, menus, voice lines.</summary>
	public static CuePlayback Play( He2Mount mount, string cue, float volume = 1, float fadeIn = 0 ) =>
		Start( mount, Find( mount, cue ), new CuePlace(), volume, fadeIn );

	/// <summary>Plays a cue at a position. Cues the game plays flat (voices, music) stay flat.</summary>
	public static CuePlayback PlayAt( He2Mount mount, string cue, Vector3 position, float volume = 1, PacArchive near = null ) =>
		Start( mount, Find( mount, cue, near ), new CuePlace { Placed = true, Offset = position }, volume, 0 );

	/// <summary>Plays a cue on an object: it moves along, and stops when the object goes away.</summary>
	public static CuePlayback PlayOn( He2Mount mount, string cue, GameObject target, Vector3 offset = default, float volume = 1, PacArchive near = null ) =>
		target.IsValid() ? Start( mount, Find( mount, cue, near ), new CuePlace { Placed = true, Target = target, Offset = offset }, volume, 0 ) : null;

	/// <summary>Reads and decodes a cue's waves ahead of time, so its first play starts at once. Streamed waves are left out.</summary>
	public static async Task Preload( He2Mount mount, params string[] cues )
	{
		if ( Application.IsHeadless ) return;
		foreach ( var name in cues )
		{
			var cue = Find( mount, name );
			if ( !cue.IsValid ) continue;
			foreach ( var voice in cue.Sheet.GetPlan( cue.Cue ).Voices )
				if ( !voice.Muted && !CueWaves.IsStreamed( voice ) ) await CueWaves.Get( mount, voice );
		}
	}

	/// <summary>Stops every cue, each with its own release. The cues some play at their end don't start.</summary>
	public static void StopAll()
	{
		foreach ( var play in active.ToArray() ) play.Stop( -1, endCues: false );
	}

	/// <summary>
	/// Sets one of the game's shared controls for every cue that listens to it, 0..1. Only its volume and pitch curves are
	/// applied. <see cref="SlowMotionControl"/> lowers both on the effects marked for it, as while time is stopped.
	/// </summary>
	public static void SetControl( int id, float value ) => controls[id] = value;

	internal static float? Control( int id ) => controls.TryGetValue( id, out float value ) ? value : null;

	internal static CuePlayback Start( He2Mount mount, AcbCueRef cue, CuePlace place, float volume, float fadeIn, bool music = false )
	{
		// A server without sound has no streams to write to and nobody to hear anything
		if ( !cue.IsValid || Application.IsHeadless ) return null;
		var plan = cue.Sheet.GetPlan( cue.Cue );
		var voices = plan.Evaluate( choices, random, RealTime.NowDouble );
		if ( voices.Count == 0 && plan.Actions.Count == 0 ) return null; // some cues play nothing and only act on others
		MakeRoom( plan );
		var play = new CuePlayback( mount, plan, voices, place, random, volume, fadeIn, music );
		active.Add( play );
		play.Begin();
		if ( !looping ) Loop();
		return play;
	}

	/// <summary>What a cue does to another one: starts, stops or fades it.</summary>
	internal static void Act( CuePlayback by, AcbAction action, CuePlace place )
	{
		if ( by.Mount.Sounds?.TargetOf( by.Plan.Sheet, action ) is not { IsValid: true } target ) return;
		if ( action.ActionType == AcbAction.Start )
		{
			Start( by.Mount, target, place, by.Volume, 0 );
			return;
		}
		foreach ( var play in active.Where( p => p.Plan.Cue == target.Cue ).ToArray() )
		{
			if ( action.ActionType == AcbAction.Stop ) play.Stop();
			else if ( action.ActionType == AcbAction.Fade ) play.FadeTo( action.Level, action.FadeMs / 1000f );
		}
	}

	/// <summary>Keeps to the sheet's limits: one line of a gameplay voice sheet at a time, and a cap on some groups of effects. The oldest play ends.</summary>
	static void MakeRoom( CuePlan plan )
	{
		int sheetLimit = plan.Sheet.NumCueLimit, limit = sheetLimit > 0 ? sheetLimit : plan.Parameters.CueLimit;
		if ( limit <= 0 ) return;
		var same = active.Where( p => !p.Stopping && p.Plan.Sheet == plan.Sheet
			&& (sheetLimit > 0 || p.Plan.Parameters.CueLimitGroup == plan.Parameters.CueLimitGroup) ).ToArray();
		for ( int i = 0; i <= same.Length - limit; i++ ) same[i].Stop();
	}

	/// <summary>Drives every playing cue once a frame; runs only while there are any.</summary>
	static async void Loop()
	{
		looping = true;
		try
		{
			while ( active.Count > 0 )
			{
				double now = RealTime.NowDouble;
				foreach ( var play in active.ToArray() )
				{
					try { play.Update( now ); }
					catch ( Exception e ) { Log.Warning( e, $"Cue {play.Name}: {e.Message}" ); play.Drop(); }
				}
				active.RemoveAll( p => !p.IsValid );
				if ( active.Count == 0 ) break;
				await GameTask.DelayRealtime( 1 );
				await GameTask.MainThread();
			}
		}
		catch ( TaskCanceledException ) { } // the session ended
		finally
		{
			looping = false;
			foreach ( var play in active.ToArray() ) play.Drop();
			active.Clear();
		}
	}

	internal static void Shutdown( He2Mount mount )
	{
		He2Music.Forget( mount );
		foreach ( var play in active.Where( p => p.Mount == mount ).ToArray() ) play.Drop();
		active.RemoveAll( p => !p.IsValid );
		CueWaves.Clear();
		choices = new CuePlanState();
		controls.Clear();
	}
}

/// <summary>Where a cue plays: nowhere in particular, at a position, or on an object.</summary>
struct CuePlace
{
	public bool Placed;
	public GameObject Target;
	public Vector3 Offset; // the position itself without a target
}
