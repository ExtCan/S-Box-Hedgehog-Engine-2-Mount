using System;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>
/// The effects and sounds that marks on an animator's clips start, kept by the game's rule: each belongs to the state whose
/// clip asked for it. Another mark may end it; if none does, it ends once the machine has blended over to another state. It
/// always ends gently, so what its own files let fade out still does. Main thread.
/// </summary>
/// <param name="animator">Whose clips; hand its <see cref="HedgehogAnimator.Happened"/> on to <see cref="Heard"/>.</param>
/// <param name="sets">The effect list of its machine.</param>
/// <param name="show">Starts an entry of that list.</param>
/// <param name="say">Starts a sound.</param>
sealed class ClipEffects( HedgehogAnimator animator, Func<EffdbFile> sets, Func<EffdbEmitter, HedgehogEffect> show, Func<string, CuePlayback> say )
{
	sealed class Running
	{
		public string State;
		public int Layer, Slot;
		/// <summary>Goes on until something ends it.</summary>
		public bool Lasts;
		public EffdbEmitter Entry; // null for a sound
		public HedgehogEffect Effect;
		public CuePlayback Sound;
		/// <summary>Seconds until the state that followed has taken over; negative while its own state plays.</summary>
		public float Left = -1;

		public bool Alive => Entry is null ? Sound.IsValid() : Effect.IsValid() && Effect.IsPlaying;

		public void Stop()
		{
			Sound?.Stop();
			if ( Effect.IsValid() ) Effect.Stop();
		}
	}

	readonly List<Running> running = new();

	/// <summary>Something happened on the clips.</summary>
	public void Heard( MotionEvent e )
	{
		// Every mark of the game's machines for an effect or a sound is a moment, none is a window.
		if ( e.Kind != MotionEventKind.Hit || e.Trigger is not { } mark || animator.Player is not { Machine: { } machine } player ) return;
		if ( (mark.Effect is null && mark.Sound is null) || machine.FindState( e.State ) is not { } state ) return;
		bool sound = mark.Effect is null;
		int slot = sound ? mark.Sound.Slot : mark.Effect.Slot, layer = Math.Clamp( state.DefaultLayerIndex, 0, player.LayerCount - 1 );
		var own = running.Find( r => r.Layer == layer && r.State == e.State && r.Slot == slot && r.Entry is null == sound );
		if ( mark.Effect?.Mode == EffectTriggerMode.End || mark.Sound?.Mode == SoundTriggerMode.End )
		{
			if ( own is null ) return;
			// What was started only once ends by itself.
			if ( own.Lasts ) own.Stop();
			running.Remove( own );
			return;
		}
		// A clip that comes round again leaves what it keeps going alone, even when nothing of it is left to see.
		if ( own is not null && (sound ? mark.Sound.Mode == SoundTriggerMode.Loop : mark.Effect.Mode == EffectTriggerMode.Loop) ) return;

		var entry = sound ? null : AnimTriggers.ResolveEffect( sets(), machine.FindClip( e.Clip ), mark );
		if ( !sound && entry is null ) return;
		bool lasts = sound ? mark.Sound.Mode != SoundTriggerMode.OneShot : mark.Effect.Mode != EffectTriggerMode.OneShot;
		if ( lasts && running.Find( r => r.Layer == layer && r.State != e.State && r.Lasts && r.Entry is null == sound && r.Alive
			&& (sound || r.Entry.EffectName == entry.EffectName && r.Entry.BoneName == entry.BoneName) ) is { } same )
		{
			// The state before had the same going: it goes on without a break.
			(same.State, same.Slot, same.Entry, same.Left) = (e.State, slot, entry, -1);
			if ( entry is not null ) same.Effect.Reseat( He2Effects.OffsetOf( entry ), He2Effects.FollowOf( entry ) );
			return;
		}
		running.Add( new Running
		{
			State = e.State, Layer = layer, Slot = slot, Lasts = lasts, Entry = entry,
			Effect = sound ? null : show( entry ), Sound = sound ? say( mark.Sound.Cue ) : null,
		} );
	}

	/// <summary>Ends what belongs to a state that is over. Every frame, with the seconds that passed for the one who moves.</summary>
	public void Step( float seconds )
	{
		for ( int i = running.Count - 1; i >= 0; i-- )
		{
			var one = running[i];
			if ( one.Lasts || one.Alive )
			{
				var now = animator.IsValid() ? animator.Player?.PlayingOf( one.Layer ) : null;
				if ( now == one.State )
				{
					one.Left = -1;
					continue;
				}
				one.Left = one.Left < 0 ? BlendOf( one.State, now ) : one.Left - seconds;
				if ( one.Left > 0 ) continue;
				one.Stop();
			}
			running.RemoveAt( i );
		}
	}

	/// <summary>Ends all of it.</summary>
	public void Stop()
	{
		foreach ( var one in running ) one.Stop();
		running.Clear();
	}

	/// <summary>Seconds the machine takes to blend from one state over to another.</summary>
	float BlendOf( string from, string to )
	{
		if ( animator is not { IsValid: true, Player.Machine: { } machine } || machine.FindState( from ) is not { } old || machine.FindState( to ) is not { } next ) return 0;
		var how = old.EndTransition.HasTarget && old.EndTransition.TargetStateIndex == next.Index ? old.EndTransition : machine.FindTransition( old.Index, next.Index );
		if ( how.Type is AsmTransitionType.Immediate or AsmTransitionType.WaitFrom ) return 0;
		return machine.VariableName( how.TimeVariableIndex ) is { } variable && animator.Get( variable ) is > 0 and var set ? set : how.Time;
	}
}
