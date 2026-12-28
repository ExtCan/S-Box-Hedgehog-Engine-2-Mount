using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;
using HedgehogEngine2.Formats.AnimGraph;
using ClipEvent = HedgehogEngine2.Formats.AnimGraph.MotionEvent;
using ClipEventKind = HedgehogEngine2.Formats.AnimGraph.MotionEventKind;

namespace HedgehogEngine2;

// What is heard and seen of his moves: the marks on his animations, and the sets the game starts from code.
public sealed partial class PlayableCharacter
{
	/// <summary>What the ground under him is made of; footsteps and dust depend on it.</summary>
	[Sync] public CollisionMaterial Underfoot { get; set; }

	readonly Dictionary<(HedgehogAnimator, int), HedgehogEffect> loops = new();
	readonly Dictionary<(HedgehogAnimator, int), CuePlayback> humming = new();
	readonly List<HedgehogEffect> trail = new();
	string trailing;

	internal PacArchive Home => Character.LastIndexOf( '/' ) is var cut and > 0 ? Host?.Library.Get( Character[..cut] ) : null;

	void Listen( HedgehogAnimator from ) => from.Happened += e => Marked( from, e );

	/// <summary>A mark on the running clip: dust, sparks, a footstep.</summary>
	void Marked( HedgehogAnimator from, ClipEvent e )
	{
		if ( Application.IsHeadless || e.Trigger is not { } trigger || Host is not { } host ) return;
		bool leaves = e.Kind == ClipEventKind.Leave;
		if ( trigger.Effect is { } effect )
		{
			var slot = (from, effect.Slot);
			if ( effect.Mode != EffectTriggerMode.OneShot && loops.Remove( slot, out var old ) && old.IsValid() ) old.Stop();
			if ( leaves || effect.Mode == EffectTriggerMode.End || from == rolling && !Rolled ) return;
			if ( AnimTriggers.ResolveEffect( Sets( from ), from.Player?.Machine.FindClip( e.Clip ), trigger ) is not { } entry ) return;
			var made = Emit( from.Renderer, entry );
			if ( effect.Mode != EffectTriggerMode.OneShot ) loops[slot] = made;
		}
		else if ( trigger.Sound is { } sound )
		{
			var slot = (from, sound.Slot);
			if ( sound.Mode == SoundTriggerMode.Loop && humming.Remove( slot, out var old ) ) old?.Stop();
			if ( leaves ) return;
			var made = He2Audio.PlayOn( host, OnGround( sound.Cue, "_dirt", Steps( Underfoot ).Sound, c => He2Audio.Find( host, c, Home ).Sheet is not null ), Body, default, 1, Home );
			if ( sound.Mode == SoundTriggerMode.Loop ) humming[slot] = made;
		}
	}

	EffdbFile Sets( HedgehogAnimator from ) => NpcFiles.Effects( Host, Home, from == rolling ? NameOf( Character ) + "_spin" : NameOf( Character ) );

	static string NameOf( string path ) => path[(path.LastIndexOf( '/' ) + 1)..];

	HedgehogEffect Emit( SkinnedModelRenderer body, EffdbEmitter entry )
	{
		var name = OnGround( entry.EffectName, "_ge01", Steps( Underfoot ).Effect, n => He2Effects.Exists( Host, Home, n ) );
		if ( name == entry.EffectName ) return He2Effects.Play( body, Host, Home, entry );
		return He2Effects.PlayOnBone( body, entry.BoneName, Host, Home, name );
	}

	/// <summary>The name for the ground he is on, if the game has one, else the one for earth.</summary>
	static string OnGround( string name, string plain, string other, Func<string, bool> exists ) =>
		other is not null && name is not null && name.EndsWith( plain, StringComparison.Ordinal ) && name[..^plain.Length] + other is var fitting && exists( fitting ) ? fitting : name;

	/// <summary>The game's table of endings by material.</summary>
	static (string Effect, string Sound) Steps( CollisionMaterial ground ) => ground.ToString().ToUpperInvariant().Replace( "_", "" ) switch
	{
		"STONE" or "FLOWER0" => ("_st01", "_conc"),
		"WOOD" => (null, "_wood"),
		"GRASS" => ("_gr01", "_gras"),
		"IRON" => ("_mt01", "_mtlp"),
		"SAND" => ("_sa01", "_sand"),
		"GLASS" => ("_gl01", "_glass"),
		"SNOW" => ("_sn01", "_snow"),
		"WATER" or "MUDWATER" => ("_wt01", "_watr"),
		"FLOWER1" => ("_fw02", "_flower"),
		"FLOWER2" => ("_fw03", "_flower"),
		"DEADLEAVES" => ("_gr03", "_gras"),
		"WIREMESH" => (null, "_wire"),
		"DRYGRASS" => ("_gr02", "_gras"),
		"RELIC" => (null, "_relic"),
		"GIANT" => (null, "_giant"),
		"WET1" or "WET2" or "WET3" or "WET4" => ("_we01", null),
		_ => default,
	};

	/// <summary>The sets that last as long as something is going on.</summary>
	void ShowEffects()
	{
		if ( Application.IsHeadless ) return;
		EndSounds();
		var wanted = !Boosting ? null : Loose ? "air_dash_loop" : "dash_loop";
		if ( wanted == trailing ) return;
		foreach ( var old in trail ) if ( old.IsValid() ) old.Stop();
		trail.Clear();
		trailing = wanted;
		trail.AddRange( PlaySet( wanted ) );
	}

	/// <summary>Not on the ground.</summary>
	bool Loose => State is MoveState.Jump or MoveState.DoubleJump or MoveState.Fall or MoveState.AirBoost or MoveState.JumpDash or MoveState.Homing or MoveState.Bounce or MoveState.Stomp or MoveState.Launched or MoveState.WallJump or MoveState.WallLeave;

	/// <summary>One of the sets of effects the game starts from code.</summary>
	List<HedgehogEffect> PlaySet( string name )
	{
		var made = new List<HedgehogEffect>();
		if ( name is null || !animator.IsValid() ) return made;
		var full = $"trg_{NameOf( Character )}@{name}";
		if ( Sets( animator )?.EmitterSets.FirstOrDefault( s => s.ClipName == full ) is { } set )
			foreach ( var entry in set.Emitters )
				if ( Emit( animator.Renderer, entry ) is { } effect ) made.Add( effect );
		return made;
	}

	/// <summary>A sound of a move, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Say( string cue )
	{
		if ( Application.IsHeadless || Host is not { } host || !Body.IsValid() ) return;
		var made = He2Audio.PlayOn( host, cue, Body, default, 1, Home );
		if ( cue is not ("sd_boost_run" or "sd_spin" or "sd_sliding") ) return;
		if ( lasting.Remove( cue, out var old ) ) old.Sound?.Stop();
		lasting[cue] = (made, 0);
	}

	/// <summary>Cues without an end of their own; they last as long as the move they belong to.</summary>
	readonly Dictionary<string, (CuePlayback Sound, RealTimeSince Age)> lasting = new();

	void EndSounds()
	{
		foreach ( var (cue, (sound, age)) in lasting.ToArray() )
		{
			bool on = cue switch { "sd_boost_run" => Boosting, "sd_spin" => State == MoveState.Spin, _ => State is MoveState.Slide or MoveState.Slip or MoveState.WallCling };
			// The state arrives a moment after the sound.
			if ( on || age < 0.2f ) continue;
			sound?.Stop();
			lasting.Remove( cue );
		}
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Flash( string set )
	{
		if ( !Application.IsHeadless ) PlaySet( set );
	}

	void Silence()
	{
		foreach ( var effect in trail.Concat( loops.Values ) ) if ( effect.IsValid() ) effect.Stop();
		foreach ( var sound in humming.Values.Concat( lasting.Values.Select( l => l.Sound ) ) ) sound?.Stop();
		lasting.Clear();
		(trailing, animator, rolling) = (null, null, null);
		trail.Clear();
		loops.Clear();
		humming.Clear();
	}

	/// <summary>What happened in a step of the movement.</summary>
	void Hear( IReadOnlyList<Characters.MotionEvent> events )
	{
		foreach ( var e in events )
			switch ( e.Kind )
			{
				case Characters.MotionEventKind.Action:
					animator?.SetState( e.Name, true );
					break;
				case Characters.MotionEventKind.Sound:
					Say( e.Name );
					break;
				case Characters.MotionEventKind.Hit:
					Arrive( e.Target );
					break;
				case Characters.MotionEventKind.Spear:
					Throw( e.Target );
					break;
				case Characters.MotionEventKind.RingsLost:
					DropRings( e.Amount );
					break;
				case Characters.MotionEventKind.TimeStopped:
					HoldTime( true );
					break;
				case Characters.MotionEventKind.TimeResumed:
					HoldTime( false );
					break;
			}
	}
}
