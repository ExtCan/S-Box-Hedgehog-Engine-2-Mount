using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// What he says while he moves. The game numbers his lines, and every move asks for one of them each time; how often it is
// really heard, and in which of several takes, is up to the cue.
public sealed partial class PlayableCharacter
{
	/// <summary>For players on other machines: the game plays his lines flat, so out here they need an end somewhere.</summary>
	const float Earshot = 20 * He2Space.Scale;

	float filled = float.MaxValue;

	/// <summary>The lines that go with what happened in a step of the movement.</summary>
	void Speak( IReadOnlyList<MotionEvent> events )
	{
		foreach ( var e in events )
			if ( (Kit.Lines is null ? LineOf( e ) : Kit.LineOf( e )) is >= 0 and var line ) SayLine( line );
		// He notices that his Chaos gauge is full, but not one that was so from the beginning.
		float gauge = motion.ChaosGauge, most = motion.Rules.TimeStop.GaugeMax;
		if ( Kit.Chaos && gauge >= most && filled < most ) SayLine( 14 );
		filled = gauge;
	}

	/// <summary>The number of the line of a move, or -1 for one he makes in silence.</summary>
	static int LineOf( MotionEvent e ) => (e.Kind, e.Name) switch
	{
		(MotionEventKind.Sound, "sd_jump") => 0,
		(MotionEventKind.Sound, "sd_2ndjump") => 1,
		(MotionEventKind.Sound, "sd_homing") => 2,
		(MotionEventKind.Action, "DAMAGE") => 5,
		(MotionEventKind.Action, "DEAD") => 6,
		(MotionEventKind.Action, "SLIDING_LOOP") => 8,
		(MotionEventKind.Sound, "sd_stomping_start") => 9,
		(MotionEventKind.Action, "WALLJUMP") => 10,
		(MotionEventKind.Sound, "sd_boost_fail") => 11,
		(MotionEventKind.Sound, "sd_chaos_spear_fire" or "sd_multi_spear_fire") => 13,
		(MotionEventKind.TimeStopped, _) => 15,
		(MotionEventKind.Sound, "sd_shift_move_start") => 17,
		_ => -1,
	};

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SayLine( int line )
	{
		if ( Application.IsHeadless || Host is not { } host || !Body.IsValid() || (Kit.Lines is null ? BankOf( host, $"vo_sd_{5 * line:000}" ) : Own( host, $"sa{line}" )) is not { } cue ) return;
		float loud = IsProxy && Scene.Camera.IsValid() ? 1 - Scene.Camera.WorldPosition.Distance( WorldPosition ) / Earshot : 1;
		if ( loud > 0 ) He2Audio.PlayOn( host, cue, Body, default, loud );
	}

	/// <summary>
	/// A line with the bank it is in. The Shadow of the film has recordings of his own under the same names; who comes without
	/// any, as Terios does, speaks with the voice of the game itself.
	/// </summary>
	string BankOf( He2Mount host, string cue )
	{
		var all = host.Sounds?.FindAllCues( cue ) ?? [];
		var addOn = string.Join( '/', Character.Split( '/' ).Take( 2 ) ) + "/";
		var from = all.FirstOrDefault( c => c.Sheet.Path.StartsWith( addOn, StringComparison.OrdinalIgnoreCase ) );
		if ( !from.IsValid && all.Count > 0 ) from = all[0];
		return from.IsValid ? $"{from.Sheet.Path}/{cue}" : null;
	}
}
