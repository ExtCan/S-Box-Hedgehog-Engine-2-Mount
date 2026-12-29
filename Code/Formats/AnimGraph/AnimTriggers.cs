namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;

/// <summary>What an asm clip trigger does, as far as the data says.</summary>
public enum AnimTriggerKind
{
	/// <summary>A code callback (FOOT, DWING, STATE_ACTION, QTE, SE, action, ...): type and payload are kept as strings.</summary>
	Other = 0,
	/// <summary><c>__EFFEXT</c>: start, stop or fire an effect from the character's .effdb.</summary>
	Effect = 1,
	/// <summary><c>__SOUND</c>: play a sound cue by name.</summary>
	Sound = 2,
}

/// <summary>Mode letter of an <c>__EFFEXT</c> payload [INF from usage].</summary>
public enum EffectTriggerMode
{
	/// <summary><c>o</c>: fire once.</summary>
	OneShot,
	/// <summary><c>s</c>: start a lasting effect in the payload's slot.</summary>
	Start,
	/// <summary><c>e</c>: end the effect started in the same slot (<c>s:a:b</c> pairs with <c>e:a:b</c>).</summary>
	End,
	/// <summary><c>l</c>: loop while the clip plays.</summary>
	Loop,
}

/// <summary>Mode letter of a <c>__SOUND</c> payload.</summary>
public enum SoundTriggerMode
{
	/// <summary><c>o</c>: play once.</summary>
	OneShot,
	/// <summary><c>l</c>: keep going while the state plays; does nothing if this state's slot still holds a sound.</summary>
	Loop,
	/// <summary><c>s</c>: like <see cref="Loop"/>, but starts anew every time (only in Sonic Frontiers).</summary>
	Start,
	/// <summary><c>e</c>: end the sound that the same state started in the same slot (only in Sonic Frontiers).</summary>
	End,
}

/// <summary>A decoded <c>__EFFEXT</c> payload <c>&lt;o|s|e|l&gt;:&lt;emitterIndex&gt;:&lt;slot&gt;</c>.</summary>
public sealed class EffectTrigger
{
	public EffectTriggerMode Mode { get; }
	public char ModeLetter { get; }
	/// <summary>Index into the emitters of the .effdb set named like the clip.</summary>
	public int EmitterIndex { get; }
	/// <summary>Handle pairing a start with its end.</summary>
	public int Slot { get; }

	public EffectTrigger( EffectTriggerMode mode, char letter, int emitterIndex, int slot )
	{
		Mode = mode;
		ModeLetter = letter;
		EmitterIndex = emitterIndex;
		Slot = slot;
	}

	public override string ToString() => $"{ModeLetter}:{EmitterIndex}:{Slot}";
}

/// <summary>A decoded <c>__SOUND</c> payload <c>&lt;o|l|s|e&gt;:&lt;slot&gt;:&lt;cue&gt;</c>.</summary>
public sealed class SoundTrigger
{
	public SoundTriggerMode Mode { get; }
	public char ModeLetter { get; }
	public int Slot { get; }
	/// <summary>Sound cue name (looked up in the character's ACB cue sheets), e.g. <c>sd_walk_dirt</c>.</summary>
	public string Cue { get; }

	public SoundTrigger( SoundTriggerMode mode, char letter, int slot, string cue )
	{
		Mode = mode;
		ModeLetter = letter;
		Slot = slot;
		Cue = cue;
	}

	public override string ToString() => $"{ModeLetter}:{Slot}:{Cue}";
}

/// <summary>
/// Decoding of asm clip trigger payloads and their resolution against the character's .effdb.
/// <para><c>__EFFEXT o:7:0</c> on clip <c>dash_center</c> of chr_shadow.asm means: emitter 7 of the effdb set named
/// <c>dash_center</c> (the clip name, not the resource name), here <c>ef_ft_walk_ge01</c> on <c>Toe_R</c>, fired once at
/// the trigger frame [V: all 935 <c>__EFFEXT</c> triggers of chr_shadow resolve].</para>
/// <para><c>__SOUND o:0:sd_walk_dirt</c> plays cue <c>sd_walk_dirt</c>. Other trigger types are code callbacks whose
/// meaning lives in the executable; they stay as (type, payload) strings on <see cref="AsmTrigger"/>.</para>
/// </summary>
public static class AnimTriggers
{
	public const string EffectType = "__EFFEXT";
	public const string SoundType = "__SOUND";

	/// <summary>Parses <c>&lt;o|s|e|l&gt;:&lt;emitterIndex&gt;:&lt;slot&gt;</c> (decimal, non-negative); false for anything else.</summary>
	public static bool TryParseEffect( string payload, out EffectTrigger effect )
	{
		effect = null;
		if ( payload == null || payload.Length < 5 || payload[1] != ':' ) return false;
		EffectTriggerMode mode;
		switch ( payload[0] )
		{
			case 'o': mode = EffectTriggerMode.OneShot; break;
			case 's': mode = EffectTriggerMode.Start; break;
			case 'e': mode = EffectTriggerMode.End; break;
			case 'l': mode = EffectTriggerMode.Loop; break;
			default: return false;
		}
		int colon = payload.IndexOf( ':', 2 );
		if ( colon < 0 ) return false;
		if ( !TryParseNumber( payload, 2, colon, out int emitter ) ) return false;
		if ( !TryParseNumber( payload, colon + 1, payload.Length, out int slot ) ) return false;
		effect = new EffectTrigger( mode, payload[0], emitter, slot );
		return true;
	}

	/// <summary>Parses <c>&lt;o|l|s|e&gt;:&lt;slot&gt;:&lt;cue&gt;</c> (the cue is the non-empty rest); false for anything else.</summary>
	public static bool TryParseSound( string payload, out SoundTrigger sound )
	{
		sound = null;
		if ( payload == null || payload.Length < 5 || payload[1] != ':' ) return false;
		SoundTriggerMode mode;
		switch ( payload[0] )
		{
			case 'o': mode = SoundTriggerMode.OneShot; break;
			case 'l': mode = SoundTriggerMode.Loop; break;
			case 's': mode = SoundTriggerMode.Start; break;
			case 'e': mode = SoundTriggerMode.End; break;
			default: return false;
		}
		int colon = payload.IndexOf( ':', 2 );
		if ( colon < 0 || colon + 1 >= payload.Length ) return false;
		if ( !TryParseNumber( payload, 2, colon, out int slot ) ) return false;
		sound = new SoundTrigger( mode, payload[0], slot, payload.Substring( colon + 1 ) );
		return true;
	}

	static bool TryParseNumber( string text, int start, int end, out int value )
	{
		value = 0;
		if ( end <= start || end - start > 6 ) return false;
		for ( int i = start; i < end; i++ )
		{
			char c = text[i];
			if ( c < '0' || c > '9' ) return false;
			value = value * 10 + (c - '0');
		}
		return true;
	}

	/// <summary>Fills <see cref="AsmTrigger.Kind"/>, <see cref="AsmTrigger.Effect"/> and <see cref="AsmTrigger.Sound"/> from type and payload.</summary>
	internal static void Decode( AsmTrigger trigger )
	{
		trigger.Kind = AnimTriggerKind.Other;
		if ( trigger.TriggerType == EffectType && TryParseEffect( trigger.Name, out var effect ) )
		{
			trigger.Kind = AnimTriggerKind.Effect;
			trigger.Effect = effect;
		}
		else if ( trigger.TriggerType == SoundType && TryParseSound( trigger.Name, out var sound ) )
		{
			trigger.Kind = AnimTriggerKind.Sound;
			trigger.Sound = sound;
		}
	}

	/// <summary>
	/// The emitter an <c>__EFFEXT</c> trigger of <paramref name="clip"/> fires: emitter
	/// <see cref="EffectTrigger.EmitterIndex"/> of the set named <see cref="AsmClip.Name"/> in <paramref name="effdb"/>.
	/// Null if the trigger is not an effect, the effdb is null, or the set or emitter is missing.
	/// </summary>
	public static EffdbEmitter ResolveEffect( EffdbFile effdb, AsmClip clip, AsmTrigger trigger )
	{
		if ( effdb == null || clip == null || trigger?.Effect == null ) return null;
		return effdb.FindEmitter( clip.Name, trigger.Effect.EmitterIndex );
	}

	/// <summary>The distinct sound cue names a clip's <c>__SOUND</c> triggers play, in trigger order.</summary>
	public static List<string> SoundCues( AsmClip clip )
	{
		var cues = new List<string>();
		foreach ( var trigger in clip.Triggers )
			if ( trigger.Sound != null && !cues.Contains( trigger.Sound.Cue ) ) cues.Add( trigger.Sound.Cue );
		return cues;
	}
}
