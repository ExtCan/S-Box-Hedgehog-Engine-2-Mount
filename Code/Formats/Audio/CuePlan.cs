namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// A node of a <see cref="CuePlan"/>. Times are milliseconds from the moment the cue is played.
/// <para>
/// <see cref="RepeatPeriodMs"/> / <see cref="RepeatCount"/> come from track loops (events 1201/1199): the node starts again
/// every period, <see cref="RepeatCount"/> more times (-1 = until the cue is stopped). <see cref="StopAtMs"/> comes from
/// a track end event (4000): the node's voices stop then (with their envelope release). Both are also copied down to
/// every voice below the node, so a voice alone tells the runtime when to start, restart and stop it.
/// </para>
/// </summary>
public abstract class CuePlanNode
{
	public int StartMs { get; internal set; }
	public int RepeatPeriodMs { get; internal set; }
	public int RepeatCount { get; internal set; }
	public int StopAtMs { get; internal set; } = -1;
}

/// <summary>
/// A choice point or a set of layers: a Sequence (or a Synth with several items). The runtime picks tracks by
/// <see cref="Type"/> each time the node plays (see <see cref="CuePlan.Evaluate"/>): all of them for
/// <see cref="AcbSequenceType.Polyphonic"/>, one for the other types.
/// </summary>
public sealed class CuePlanSequence : CuePlanNode
{
	/// <summary>The sequence row (null when this node is a multi-item synth).</summary>
	public AcbSequence Source { get; internal set; }

	/// <summary>The multi-item synth this node stands for, or null.</summary>
	public AcbSynth SynthSource { get; internal set; }

	public AcbSequenceType Type { get; internal set; }
	public IReadOnlyList<CuePlanTrack> Tracks { get; internal set; }

	/// <summary>Per-track weights for random picks (empty = equal).</summary>
	public IReadOnlyList<int> Weights { get; internal set; }

	/// <summary>Combo-sequential only: restart at the first track when not re-triggered within this time (command 94), or 0 if unset.</summary>
	public int ComboTimeMs => Source?.Parameters.ComboTimeMs ?? 0;

	/// <summary>Chance in percent that the sequence plays at all (command 43); 100 = always.</summary>
	public int PlayChance => Source?.Parameters.PlayChance ?? 100;

	/// <summary>Key of this node's selection state (sequential counter, last random pick): the sheet plus the row.</summary>
	internal (AcbCueSheet, int) StateKey;
}

/// <summary>One track of a <see cref="CuePlanSequence"/>: items that start together (each at its own time).</summary>
public sealed class CuePlanTrack
{
	/// <summary>The track row (null for an item of a multi-item synth).</summary>
	public AcbTrack Source { get; internal set; }

	/// <summary>Command 33 on the track: its voices are silent (kept so the structure and timing stay complete).</summary>
	public bool Muted { get; internal set; }

	/// <summary>Chance in percent that the track plays at all (command 43); 100 = always.</summary>
	public int PlayChance => Source?.Parameters.PlayChance ?? 100;

	/// <summary><see cref="CuePlanVoice"/>s and nested <see cref="CuePlanSequence"/>s.</summary>
	public IReadOnlyList<CuePlanNode> Items { get; internal set; }
}

/// <summary>
/// A random volume or pitch set by one node of a voice's path. The node draws once per play, so the voices below it
/// that start together share the result.
/// </summary>
public sealed class CuePlanRandom
{
	/// <summary>The volume the range is around, and the range (command 148).</summary>
	public float Volume { get; internal set; }
	public float VolumeRange { get; internal set; }

	/// <summary>Random pitch range either way, in cents (commands 8 and 60).</summary>
	public int PitchRange { get; internal set; }

	/// <summary>Volume factor on top of the voice's <see cref="CuePlanVoice.Volume"/>: the result stays in 0 .. max( volume, 1 ).</summary>
	public float DrawVolume( Random random )
	{
		if ( VolumeRange <= 0 || Volume <= 0 ) return 1;
		float low = Math.Max( Volume - VolumeRange, 0 ), high = Math.Min( Volume + VolumeRange, Math.Max( Volume, 1 ) );
		return (low + (float)random.NextDouble() * (high - low)) / Volume;
	}

	public float DrawPitchCents( Random random ) => PitchRange > 0 ? ((float)random.NextDouble() * 2 - 1) * PitchRange : 0;
}

/// <summary>A time-driven curve on a voice's path (see <see cref="AcbAisac.IsTimed"/>) and the stretch of the cue it belongs to.</summary>
public sealed class CuePlanTimed
{
	public AcbAisac Aisac { get; internal set; }

	/// <summary>When its time starts to count, in milliseconds of the cue.</summary>
	public double StartMs { get; internal set; }

	/// <summary>How long it applies: a block of music has its own curves. Infinity for all others.</summary>
	public double LengthMs { get; internal set; } = double.PositiveInfinity;

	/// <summary>It starts over with every round of an endless block.</summary>
	public bool Repeats { get; internal set; }

	/// <summary>Its volume factor and pitch this long after the cue began.</summary>
	public (float Volume, float PitchCents) At( double cueMs )
	{
		double ms = cueMs - StartMs;
		if ( Repeats && ms > 0 ) ms %= LengthMs;
		return ms < 0 || ms >= LengthMs ? (1, 0) : (Aisac.VolumeAt( (float)ms ), Aisac.PitchAt( (float)ms ));
	}
}

/// <summary>
/// A leaf of a <see cref="CuePlan"/>: one waveform with every parameter of its path (Sequence → Track → Synth, through
/// nested sequences and inside links) already combined:
/// volume factors multiply, pitches (cents) add, pan angles add, bus send levels multiply per bus, the outermost level
/// that sets a category / 3D distances / pan type wins, the innermost envelope stage wins, and a muted track mutes it.
/// <see cref="Gain"/> and <see cref="PitchRatio"/> are what to play it with (times the game's category volume).
/// </summary>
public sealed class CuePlanVoice : CuePlanNode
{
	public AcbCueSheet Sheet { get; internal set; }
	public AcbWaveform Waveform { get; internal set; }

	public int WaveformIndex => Waveform.Index;
	public AcbStreaming Streaming => Waveform.Streaming;

	/// <summary>Id of the complete stream in its bank: MemoryAwbId for memory waves, StreamAwbId (external .awb) otherwise.</summary>
	public int AwbId => Waveform.Streaming == AcbStreaming.Memory ? Waveform.MemoryAwbId : Waveform.StreamAwbId;

	public int Channels => Waveform.Channels;
	public int SampleRate => Waveform.SampleRate;
	/// <summary>Sample frames a channel, of the whole <see cref="Chain"/> when there is one.</summary>
	public int SampleCount => Chain.Count == 0 ? Waveform.SampleCount : ChainStart( Chain.Count );

	/// <summary>
	/// Music made of blocks: every wave of its course, <see cref="Waveform"/> first, each to start on the exact sample the one
	/// before it ends at. Empty for all other voices. <see cref="OpenReader"/> and <see cref="Decode"/> give them as one wave.
	/// </summary>
	public IReadOnlyList<AcbWaveform> Chain { get; internal set; } = Array.Empty<AcbWaveform>();

	/// <summary>The last wave of the <see cref="Chain"/> plays again and again.</summary>
	public bool ChainLoops { get; internal set; }

	/// <summary>The waveform, or the end of the chain, loops [LoopStart, LoopEnd) (sample frames) until stopped.</summary>
	public bool Loops => Chain.Count == 0 ? Waveform.Loops : ChainLoops;
	public int LoopStart => Chain.Count == 0 ? Waveform.LoopStart : ChainLoops ? ChainStart( Chain.Count - 1 ) : -1;
	public int LoopEnd => Chain.Count == 0 ? Waveform.LoopEnd : ChainLoops ? SampleCount : -1;

	int ChainStart( int part )
	{
		int at = 0;
		for ( int i = 0; i < part; i++ ) at += Chain[i].SampleCount;
		return at;
	}

	/// <summary>Start position inside the waveform (from a track's start offset, event 997); 0 normally.</summary>
	public int SeekMs { get; internal set; }

	/// <summary>
	/// Product of the volume commands (146/148, 87 to 89) on the path, without the sheet volume or AISACs. A voice that goes to
	/// the centre speaker (16, 83, 84) has that level in it: on two speakers it sounds like a mono wave straight ahead.
	/// </summary>
	public float Volume { get; internal set; } = 1;

	/// <summary>Sum of the random volume ranges (148) on the path; <see cref="Randoms"/> has them one by one.</summary>
	public float VolumeRandomRange { get; internal set; }

	/// <summary>Product of the path's AISAC volume curves at their start control values (e.g. 0 for the second layer of bgm_title2select).</summary>
	public float AisacVolume { get; internal set; } = 1;

	/// <summary>The sheet's AcbVolume.</summary>
	public float SheetVolume => Sheet.Volume;

	/// <summary>Volume to play at: <see cref="Volume"/> x <see cref="AisacVolume"/> x <see cref="SheetVolume"/>.</summary>
	public float Gain => Volume * AisacVolume * SheetVolume;

	/// <summary>Sum of the pitch commands (5, 60) on the path, in cents.</summary>
	public int PitchCents { get; internal set; }

	/// <summary>Sum of the random pitch ranges (8, 60) on the path, in cents (see <see cref="SamplePitchCents"/>).</summary>
	public int PitchRandomCents { get; internal set; }

	/// <summary>Sum of the path's AISAC pitch curves at their start control values, in cents.</summary>
	public float AisacPitchCents { get; internal set; }

	/// <summary>Playback-rate factor for <see cref="PitchCents"/> + <see cref="AisacPitchCents"/>: 2^(cents / 1200).</summary>
	public float PitchRatio => MathF.Pow( 2, (PitchCents + AisacPitchCents) / 1200f );

	/// <summary>The random ranges on the path, outermost first; empty for most voices.</summary>
	public IReadOnlyList<CuePlanRandom> Randoms { get; internal set; } = Array.Empty<CuePlanRandom>();

	/// <summary>
	/// Pitch in cents for one play: base + AISAC + a random offset per <see cref="Randoms"/> entry, evenly spread over
	/// its range either way (as the game's runtime draws it).
	/// </summary>
	public float SamplePitchCents( Random random )
	{
		float cents = PitchCents + AisacPitchCents;
		foreach ( var r in Randoms ) cents += r.DrawPitchCents( random );
		return cents;
	}

	/// <summary>Playback-rate factor for <see cref="SamplePitchCents"/>.</summary>
	public float SamplePitchRatio( Random random ) => MathF.Pow( 2, SamplePitchCents( random ) / 1200f );

	/// <summary>Gain for one play: <see cref="Gain"/> with each <see cref="Randoms"/> entry's volume drawn.</summary>
	public float SampleGain( Random random )
	{
		float gain = Gain;
		foreach ( var r in Randoms ) gain *= r.DrawVolume( random );
		return gain;
	}

	/// <summary>
	/// The sound runtime's built-in distance attenuation: 1 up to the min distance, 0 from the max distance on,
	/// and e^(-2e x) between them, x being how far along the way from min to max the listener is.
	/// </summary>
	public static float DistanceGain( float distance, float min, float max )
	{
		if ( distance <= min ) return 1;
		if ( distance >= max ) return 0;
		return MathF.Exp( -2 * MathF.E * (distance - min) / (max - min) );
	}

	/// <summary>3D attenuation: full volume inside MinDistance, silent beyond MaxDistance (metres), see <see cref="DistanceGain"/>. Null when the cue sets none.</summary>
	public float? MinDistance { get; internal set; }
	public float? MaxDistance { get; internal set; }

	/// <summary>The control command 75 makes follow the distance; null when unset.</summary>
	internal int? NamedDistanceControl { get; set; }

	/// <summary>
	/// The control through which curves of a placed voice follow the distance to the listener (<see cref="DistanceControlAt"/>), -1 when
	/// none does; the distance leaves flat voices alone. With such a curve the sound runtime leaves its own attenuation
	/// (<see cref="DistanceGain"/>) out. Command 75 says which control it is, but many cues with a curve for the distance don't have it.
	/// The project's control called "distance" stands in for them: their curves would do nothing otherwise, so the game is taken to
	/// set it on its sound sources (unverified).
	/// </summary>
	public int DistanceControl( AcfConfig config )
	{
		int control = NamedDistanceControl ?? config?.ControlNamed( "distance" ) ?? -1;
		foreach ( var a in Aisacs ) if ( !a.IsTimed && a.ControlId == control ) return control;
		foreach ( string name in GlobalAisacs ) if ( config?.GlobalAisac( name ) is { IsTimed: false } a && a.ControlId == control ) return control;
		return -1;
	}

	/// <summary>Where that control stands this far from the listener: 0 up to the min distance, 1 from the max distance on.</summary>
	public float DistanceControlAt( float distance )
	{
		float min = MinDistance ?? 0, max = MaxDistance ?? 0;
		return distance <= min ? 0 : distance >= max ? 1 : (distance - min) / (max - min);
	}

	/// <summary>70: 0 flat, 1 and 2 placed in the world; null when unset (music, voices, menus, also many effects: flat, and no distance counts).</summary>
	public int? PanType { get; internal set; }

	/// <summary>True when the cue is positional (pan type 1 or 2).</summary>
	public bool Is3D => PanType is 1 or 2;

	/// <summary>Sum of the pan angles (11) on the path, degrees; ∓29.9 on the halves of stereo pairs made of two mono waves [U: negative = left].</summary>
	public float PanAngle { get; internal set; }

	/// <summary>ACF category id (65) and its name as the sheet references it ("se", "bgm", "voice"...); -1 / null when unset.</summary>
	public int Category { get; internal set; } = -1;
	public string CategoryName { get; internal set; }

	/// <summary>All its categories by id, the one above first (see <see cref="AcbParameters.Categories"/>).</summary>
	public IReadOnlyList<int> Categories { get; internal set; } = Array.Empty<int>();

	/// <summary>True when one of <see cref="Categories"/> has this name.</summary>
	public bool IsInCategory( string name )
	{
		foreach ( int id in Categories ) if ( Sheet.CategoryName( id ) == name ) return true;
		return false;
	}

	/// <summary>Bus sends per bus, levels multiplied along the path; MasterOut is the dry level [U: combination rule].</summary>
	public IReadOnlyList<AcbBusSend> BusSends { get; internal set; } = Array.Empty<AcbBusSend>();

	public AcbEnvelope Envelope { get; internal set; }

	/// <summary>A track on the path is muted (33): don't play it.</summary>
	public bool Muted { get; internal set; }

	/// <summary>Local AISACs on the path, for runtime control (control id → value); their start values are folded into AisacVolume / AisacPitchCents.</summary>
	public IReadOnlyList<AcbAisac> Aisacs { get; internal set; } = Array.Empty<AcbAisac>();

	/// <summary>Those of <see cref="Aisacs"/> that run by themselves: fades and glides. Not in AisacVolume / AisacPitchCents, see <see cref="EvaluateAisacs"/>.</summary>
	public IReadOnlyList<CuePlanTimed> Timed { get; internal set; } = Array.Empty<CuePlanTimed>();

	/// <summary>Global (ACF) AISAC names on the path (switch_reverb, Aisac_slomo, rolloff_dummy).</summary>
	public IReadOnlyList<string> GlobalAisacs { get; internal set; } = Array.Empty<string>();

	/// <summary>The synth whose noteOn started this voice (null when a cue points at a waveform directly).</summary>
	public AcbSynth Synth { get; internal set; }

	/// <summary>Reached through an inside link (synth item kind 7) to another sequence of the sheet.</summary>
	public bool ViaInsideLink { get; internal set; }

	/// <summary>Where the voice came from, e.g. "seq 4 > track 7 > synth 8 > link seq 5 > track 13 > synth 9 > wave 8".</summary>
	public string PathDescription { get; internal set; }

	/// <summary>Bus send level for a bus name, or <paramref name="fallback"/> when the path sets none.</summary>
	public float SendLevel( string bus, float fallback )
	{
		foreach ( var s in BusSends ) if ( string.Equals( s.Bus, bus, StringComparison.OrdinalIgnoreCase ) ) return s.Level;
		return fallback;
	}

	/// <summary>AISAC volume and pitch for live control values (null = the control's start value), <paramref name="cueMs"/> after the cue began.</summary>
	public (float Volume, float PitchCents) EvaluateAisacs( Func<int, float?> control, double cueMs = 0 )
	{
		var (volume, pitch) = TimedAt( cueMs );
		foreach ( var a in Aisacs )
		{
			if ( a.IsTimed ) continue;
			float x = control?.Invoke( a.ControlId ) ?? a.StartControl;
			volume *= a.VolumeAt( x );
			pitch += a.PitchAt( x );
		}
		return (volume, pitch);
	}

	/// <summary>What the <see cref="Timed"/> curves are at, <paramref name="cueMs"/> after the cue began.</summary>
	public (float Volume, float PitchCents) TimedAt( double cueMs )
	{
		float volume = 1, pitch = 0;
		foreach ( var t in Timed )
		{
			var (v, p) = t.At( cueMs );
			volume *= v;
			pitch += p;
		}
		return (volume, pitch);
	}

	/// <summary>The voice's samples a little at a time, read and decoded with the game's key (0 = not encrypted).</summary>
	public IPcmReader OpenReader( ulong key = 0 )
	{
		HcaPcmReader Open( AcbWaveform w ) => new( Sheet.ReadWaveform( w.Index ), key, Sheet.SubkeyOf( w.Index ) );
		if ( Chain.Count == 0 ) return Open( Waveform );
		var waves = new HcaPcmReader[Chain.Count];
		for ( int i = 0; i < waves.Length; i++ ) waves[i] = Open( Chain[i] );
		return new CueChainReader( waves, ChainLoops );
	}

	/// <summary>All samples of the voice (see <see cref="AcbCueSheet.DecodeWaveform"/>).</summary>
	public HcaAudio Decode( ulong key = 0, bool stopAtLoopEnd = false )
	{
		if ( Chain.Count == 0 ) return Sheet.DecodeWaveform( WaveformIndex, key, stopAtLoopEnd );
		var reader = OpenReader( key );
		var samples = new short[reader.SampleCount * reader.Channels];
		reader.Read( samples );
		return new HcaAudio( samples, reader.Channels, reader.SampleRate, reader.Loops, reader.LoopStart, reader.LoopEnd );
	}

	public override string ToString()
	{
		var sb = new StringBuilder();
		sb.Append( $"wave {WaveformIndex} ({Streaming} id {AwbId}, {Channels} ch {SampleRate} Hz {SampleCount} smp{(Loops ? $", loop {LoopStart}..{LoopEnd}" : "")})" );
		sb.Append( $" at {StartMs} ms" );
		if ( SeekMs != 0 ) sb.Append( $" seek {SeekMs} ms" );
		if ( RepeatPeriodMs != 0 ) sb.Append( $" every {RepeatPeriodMs} ms x{(RepeatCount < 0 ? "inf" : RepeatCount.ToString())}" );
		if ( StopAtMs >= 0 ) sb.Append( $" stop at {StopAtMs} ms" );
		sb.Append( $" gain {Gain:0.####} (vol {Volume:0.####}{(AisacVolume != 1 ? $" aisac {AisacVolume:0.###}" : "")} sheet {SheetVolume:0.###})" );
		if ( VolumeRandomRange != 0 ) sb.Append( $" volrnd +-{VolumeRandomRange:0.###}" );
		if ( PitchCents != 0 || AisacPitchCents != 0 ) sb.Append( $" pitch {PitchCents}{(AisacPitchCents != 0 ? $"+{AisacPitchCents:0.#}" : "")} c (x{PitchRatio:0.####})" );
		if ( PitchRandomCents != 0 ) sb.Append( $" pitchrnd +-{PitchRandomCents} c" );
		if ( MinDistance != null || MaxDistance != null ) sb.Append( $" dist {MinDistance}..{MaxDistance}" );
		if ( PanType != null ) sb.Append( $" pantype {PanType}" );
		if ( PanAngle != 0 ) sb.Append( $" pan {PanAngle:0.#} deg" );
		if ( Category >= 0 ) sb.Append( $" cat {Category}:{CategoryName}" );
		if ( BusSends.Count > 0 ) sb.Append( $" sends [{string.Join( " ", BusSends )}]" );
		if ( Envelope != null ) sb.Append( $" env [{Envelope}]" );
		if ( Aisacs.Count > 0 ) sb.Append( $" aisacs {Aisacs.Count}" );
		if ( Timed.Count > 0 ) sb.Append( $" ({Timed.Count} over time)" );
		if ( Chain.Count > 0 ) sb.Append( $" chain of {Chain.Count} waves{(ChainLoops ? ", the last endless" : "")}" );
		if ( GlobalAisacs.Count > 0 ) sb.Append( $" global [{string.Join( ",", GlobalAisacs )}]" );
		if ( Muted ) sb.Append( " MUTED" );
		return sb.ToString();
	}
}

/// <summary>
/// The playback structure of one cue, as data a runtime can evaluate without s&amp;box knowledge of CRI:
/// <see cref="Root"/> is a tree of <see cref="CuePlanSequence"/> (layers or choices) → <see cref="CuePlanTrack"/> →
/// items (<see cref="CuePlanVoice"/> leaves or nested sequences). <see cref="Voices"/> lists every leaf (all
/// branches), e.g. to preload. <see cref="Evaluate"/> makes the picks for one play and returns the voices to start.
/// <para>
/// Timeline rules applied while building (track events): 2001 waits move a time cursor, 2000 noteOn starts a synth
/// (kind 2) or a sequence (kind 3) at the cursor, 1201/1199 loop the events between them (repeat period = the waits
/// inside), 997 starts the timeline late (items before it start immediately, seeking into the wave), 4000 stops the
/// track's voices at the cursor, 0 ends the list.
/// </para>
/// </summary>
public sealed class CuePlan
{
	public const int MaxDepth = 8;

	public AcbCueSheet Sheet { get; }
	public AcbCue Cue { get; }
	public string Name => Cue.Name;

	/// <summary>Plays until stopped (Cue.Length 0xFFFFFFFF): ambience beds, BGM, re-triggering loops.</summary>
	public bool IsInfinite => Cue.IsInfinite;

	/// <summary>Cue.Length in milliseconds (the longest track: waits + waveform), when not infinite.</summary>
	public uint LengthMs => Cue.Length;

	/// <summary>Null when the cue plays nothing (7 empty cues in SxSG, e.g. <c>bgm_ev0510</c>).</summary>
	public CuePlanNode Root { get; }

	public IReadOnlyList<CuePlanVoice> Voices => voices;

	/// <summary>Stop actions of the cue's sequence: on Stop, run these (7100 on a cue = play that cue).</summary>
	public IReadOnlyList<AcbAction> StopActions { get; }

	/// <summary>What the cue does to other cues while it plays, each at its time. A few cues play nothing and only do this.</summary>
	public IReadOnlyList<AcbAction> Actions { get; }

	/// <summary>The blocks of music made of them (<see cref="AcbCueSheet.GetPlan(AcbCue, int)"/> can start at any), empty for other cues.</summary>
	public IReadOnlyList<AcbBlock> Blocks { get; }

	/// <summary>Things the builder could not represent exactly (unsupported reference kinds, recursion).</summary>
	public IReadOnlyList<string> Warnings => warnings;

	/// <summary>The cue-level parameters (of the root sequence), e.g. the category or 3D distances for the whole cue.</summary>
	public AcbParameters Parameters { get; }

	public bool IsEmpty => voices.Count == 0;

	/// <summary>One voice sheet cue at a time (Header NumCueLimit 1 on the gameplay voice sheets) [U: last-come wins assumed].</summary>
	public bool LimitOnePerSheet => Sheet.NumCueLimit == 1;

	readonly List<CuePlanVoice> voices = new();
	readonly List<string> warnings = new();

	CuePlan( AcbCueSheet sheet, AcbCue cue, int block )
	{
		Sheet = sheet;
		Cue = cue;
		var root = Context.Root( sheet );
		switch ( cue.ReferenceType )
		{
			case AcbReferenceType.Sequence:
				if ( cue.ReferenceIndex < sheet.Sequences.Count )
				{
					var seq = sheet.Sequences[cue.ReferenceIndex];
					Parameters = seq.Parameters;
					StopActions = seq.StopActions;
					Actions = seq.Actions;
				}
				Root = BuildSequence( cue.ReferenceIndex, root, 0 );
				break;
			case AcbReferenceType.Synth:
				Root = BuildSynth( cue.ReferenceIndex, root, 0 );
				break;
			case AcbReferenceType.Waveform:
				Root = BuildVoice( cue.ReferenceIndex, root, 0 );
				break;
			case AcbReferenceType.BlockSequence when cue.ReferenceIndex < sheet.BlockSequences.Count:
			{
				var music = sheet.BlockSequences[cue.ReferenceIndex];
				Parameters = music.Parameters;
				Blocks = music.Blocks;
				Root = BuildBlocks( music, root, block );
				break;
			}
			default:
				warnings.Add( $"cue reference type {cue.ReferenceType} is not supported" );
				break;
		}
		Parameters ??= AcbParameters.Empty;
		StopActions ??= Array.Empty<AcbAction>();
		Actions ??= Array.Empty<AcbAction>();
		Blocks ??= Array.Empty<AcbBlock>();
		if ( Root is CuePlanSequence s && s.Tracks.Count == 0 ) Root = null; // an empty cue
	}

	/// <summary>Builds the plan of a cue (use <see cref="AcbCueSheet.GetPlan(AcbCue, int)"/> for the cached one).</summary>
	public static CuePlan Build( AcbCueSheet sheet, AcbCue cue, int block = 0 ) => new( sheet, cue, block );

	// ------------------------------------------------------------------------------------------------ building

	/// <summary>The parameters accumulated from the root down to a node.</summary>
	sealed class Context
	{
		public AcbCueSheet Sheet;
		public float Volume = 1, VolumeRandom;
		public int Pitch, PitchRandom;
		public List<CuePlanRandom> Randoms = new();
		public float PanAngle, PanVolume = 1;
		public float? Centre;
		public float? MinDistance, MaxDistance;
		public int? PanType, DistanceControl;
		public IReadOnlyList<int> Categories = Array.Empty<int>();
		public List<AcbBusSend> Sends = new();
		public AcbEnvelope Envelope;
		public bool Muted;
		public List<AcbAisac> Aisacs = new();
		public List<CuePlanTimed> Timed = new();
		public double TimedLength = double.PositiveInfinity; // of the block of music the path is in
		public bool TimedRepeats;
		public List<string> GlobalAisacs = new();
		public string Path = "";
		public AcbSynth Synth;
		public bool ViaLink;
		public int Depth;
		public List<int> SequencePath = new();

		public static Context Root( AcbCueSheet sheet ) => new() { Sheet = sheet };

		/// <param name="time">When the node starts: the time its own curves count from.</param>
		public Context With( string label, AcbParameters p, IReadOnlyList<int> localAisacs, IReadOnlyList<string> globalAisacs, double time = 0 )
		{
			// A field-by-field copy (MemberwiseClone is not on the s&box whitelist).
			var c = new Context
			{
				Sheet = Sheet,
				Volume = Volume,
				VolumeRandom = VolumeRandom,
				Pitch = Pitch,
				PitchRandom = PitchRandom,
				Randoms = new List<CuePlanRandom>( Randoms ),
				PanAngle = PanAngle,
				PanVolume = PanVolume,
				Centre = Centre,
				MinDistance = MinDistance,
				MaxDistance = MaxDistance,
				PanType = PanType,
				DistanceControl = DistanceControl,
				Categories = Categories,
				Sends = new List<AcbBusSend>( Sends ),
				Envelope = Envelope,
				Muted = Muted,
				Aisacs = new List<AcbAisac>( Aisacs ),
				Timed = new List<CuePlanTimed>( Timed ),
				TimedLength = TimedLength,
				TimedRepeats = TimedRepeats,
				GlobalAisacs = new List<string>( GlobalAisacs ),
				Path = Path.Length > 0 ? Path + " > " + label : label,
				Synth = Synth,
				ViaLink = ViaLink,
				Depth = Depth,
				SequencePath = new List<int>( SequencePath ),
			};
			if ( p != null )
			{
				if ( p.Volume != null ) c.Volume *= p.Volume.Value;
				c.VolumeRandom += p.VolumeRandomRange;
				c.Pitch += p.PitchCents;
				c.PitchRandom += p.PitchRandomCents;
				if ( p.VolumeRandomRange > 0 || p.PitchRandomCents > 0 )
					c.Randoms.Add( new CuePlanRandom { Volume = p.Volume ?? 1, VolumeRange = p.VolumeRandomRange, PitchRange = p.PitchRandomCents } );
				if ( p.PanAngle != null ) c.PanAngle += p.PanAngle.Value;
				if ( p.PanVolume != null ) c.PanVolume *= p.PanVolume.Value;
				if ( p.CentreLevel != null ) c.Centre = (c.Centre ?? 1) * p.CentreLevel.Value;
				c.MinDistance ??= p.MinDistance;
				c.MaxDistance ??= p.MaxDistance;
				c.PanType ??= p.PanType;
				c.DistanceControl ??= p.DistanceControl + Sheet.FirstControl;
				if ( c.Categories.Count == 0 ) c.Categories = p.Categories;
				foreach ( var send in p.BusSends )
				{
					int at = c.Sends.FindIndex( s => s.StringIndex == send.StringIndex );
					if ( at < 0 ) c.Sends.Add( send );
					else c.Sends[at] = new AcbBusSend( send.StringIndex, send.Bus, c.Sends[at].Level * send.Level );
				}
				c.Envelope = AcbEnvelope.Merge( c.Envelope, p.Envelope );
				c.Muted |= p.Muted;
			}
			if ( localAisacs != null ) c.AddAisacs( localAisacs, time );
			if ( globalAisacs != null )
				foreach ( var g in globalAisacs )
					if ( !c.GlobalAisacs.Contains( g ) ) c.GlobalAisacs.Add( g );
			return c;
		}

		public void AddAisacs( IReadOnlyList<int> rows, double time )
		{
			foreach ( int row in rows )
			{
				if ( row >= Sheet.Aisacs.Count ) continue;
				var a = Sheet.Aisacs[row];
				Aisacs.Add( a );
				if ( a.IsTimed ) Timed.Add( new CuePlanTimed { Aisac = a, StartMs = time, LengthMs = TimedLength, Repeats = TimedRepeats } );
			}
		}
	}

	CuePlanNode BuildSequence( int index, Context ctx, int time )
	{
		if ( index < 0 || index >= Sheet.Sequences.Count ) { warnings.Add( $"{ctx.Path}: sequence {index} does not exist" ); return null; }
		if ( ctx.Depth >= MaxDepth || ctx.SequencePath.Contains( index ) ) { warnings.Add( $"{ctx.Path}: sequence {index} recurses; not followed" ); return null; }
		var seq = Sheet.Sequences[index];
		var c = ctx.With( "seq " + index, seq.Parameters, seq.LocalAisacs, seq.GlobalAisacs, time );
		c.Depth++;
		c.SequencePath.Add( index );
		var tracks = new List<CuePlanTrack>();
		foreach ( int t in seq.Tracks )
		{
			if ( t < 0 || t >= Sheet.Tracks.Count ) { warnings.Add( $"{c.Path}: track {t} does not exist" ); continue; }
			tracks.Add( BuildTrack( Sheet.Tracks[t], c, time ) );
		}
		if ( seq.Type is AcbSequenceType.SwitchGameVariable or AcbSequenceType.SwitchSelector or AcbSequenceType.TrackTransitionBySelector )
			warnings.Add( $"{c.Path}: {seq.Type} needs game variables/selectors; the first track is played" );
		return new CuePlanSequence
		{
			Source = seq,
			Type = seq.Type,
			Tracks = tracks,
			Weights = seq.Weights,
			StartMs = time,
			StateKey = (Sheet, index),
		};
	}

	/// <summary>
	/// The course of music made of blocks while the game never asks for another one: from block <paramref name="first"/> to
	/// the first endless one. The waves that fill the blocks become one voice, a <see cref="CuePlanVoice.Chain"/>; what else a
	/// block plays stays a voice of its own and ends with the block.
	/// </summary>
	CuePlanNode BuildBlocks( AcbBlockSequence music, Context ctx, int first )
	{
		const double Close = 3; // times are rounded: a wave can miss its block's start or end by this many milliseconds
		var c = ctx.With( "blocks " + music.Index, music.Parameters, music.LocalAisacs, music.GlobalAisacs );
		var tracks = new List<CuePlanTrack>();
		foreach ( int t in music.Tracks ) if ( t < Sheet.Tracks.Count ) tracks.Add( BuildTrack( Sheet.Tracks[t], c, 0 ) );

		var chain = new List<AcbWaveform>();
		var timed = new List<CuePlanTimed>();
		var passed = new List<int>();
		CuePlanVoice main = null;
		double time = 0;
		for ( int at = first; at >= 0 && at < music.Blocks.Count; )
		{
			if ( passed.Contains( at ) ) { warnings.Add( $"{c.Path}: the blocks go round without an endless one; played once" ); break; }
			passed.Add( at );
			var block = music.Blocks[at];
			int start = (int)Math.Round( time );
			var inside = c.With( "block " + block.Index, null, null, null );
			inside.TimedLength = block.LengthMs;
			inside.TimedRepeats = block.IsEndless;
			inside.AddAisacs( block.LocalAisacs, time );
			bool chained = false;
			foreach ( int t in block.Tracks )
			{
				if ( t >= Sheet.Tracks.Count ) { warnings.Add( $"{inside.Path}: track {t} does not exist" ); continue; }
				var track = BuildTrack( Sheet.Tracks[t], inside, start );
				var others = new List<CuePlanNode>();
				foreach ( var item in track.Items )
				{
					if ( !chained && chain.Count == passed.Count - 1 && item is CuePlanVoice v && v.StartMs - start < Close && v.SeekMs == 0 && !v.Muted
						&& Math.Abs( v.Waveform.Duration * 1000 - block.LengthMs ) < Close
						&& (main == null || v.Channels == main.Channels && v.SampleRate == main.SampleRate) )
					{
						chained = true;
						chain.Add( v.Waveform );
						foreach ( var curve in v.Timed ) if ( !timed.Contains( curve ) ) timed.Add( curve );
						if ( main == null ) { main = v; others.Add( v ); }
						else voices.Remove( v );
						continue;
					}
					if ( item.StartMs > time + block.LengthMs - Close ) { Walk( item, n => { if ( n is CuePlanVoice late ) voices.Remove( late ); } ); continue; }
					if ( block.IsEndless ) SetRepeat( item, (int)Math.Round( block.LengthMs ), -1 );
					else SetStop( item, start + (int)Math.Round( block.LengthMs ) );
					others.Add( item );
				}
				tracks.Add( new CuePlanTrack { Source = track.Source, Muted = track.Muted, Items = others } );
			}
			if ( !chained && (block.IsEndless || passed.Count > 1) ) warnings.Add( $"{inside.Path}: no wave fills the block; it isn't joined on the exact sample" );
			if ( block.IsEndless ) break;
			time += block.LengthMs;
			at = block.End == AcbBlockEnd.Jump ? block.Target : at + 1;
		}
		if ( main != null )
		{
			main.Chain = chain;
			main.ChainLoops = chain.Count == passed.Count && music.Blocks[passed[^1]].IsEndless;
			main.Timed = timed;
		}
		return new CuePlanSequence { Type = AcbSequenceType.Polyphonic, Tracks = tracks, Weights = Array.Empty<int>(), StateKey = (Sheet, int.MinValue + music.Index) };
	}

	CuePlanTrack BuildTrack( AcbTrack track, Context ctx, int baseTime )
	{
		var c = ctx.With( "track " + track.Index, track.Parameters, track.LocalAisacs, track.GlobalAisacs, baseTime );
		var items = new List<CuePlanNode>();
		var loops = new List<(int Id, int Count, int FirstItem, int Time)>();
		int cursor = 0, offset = 0;

		int At( int t ) => baseTime + Math.Max( 0, t - offset );

		foreach ( var e in track.Events )
		{
			bool end = false;
			switch ( e.Code )
			{
				case AcbCommandCode.Wait:
					cursor += (int)Math.Min( e.U32(), int.MaxValue / 4 );
					break;
				case AcbCommandCode.StartOffset:
					offset = (int)Math.Min( e.U32(), int.MaxValue / 4 );
					break;
				case AcbCommandCode.NoteOn:
				case AcbCommandCode.NoteOnWithNo:
				case AcbCommandCode.NoteOnWithDuration:
				{
					int kind = e.U16(), index = e.U16( 2 );
					CuePlanNode node = kind switch
					{
						2 => BuildSynth( index, c, At( cursor ) ),
						3 => BuildSequence( index, c.With( "noteOn seq " + index, null, null, null ), At( cursor ) ),
						_ => null,
					};
					if ( kind is not (2 or 3) ) warnings.Add( $"{c.Path}: noteOn of kind {kind} is not supported" );
					if ( node == null ) break;
					if ( offset > cursor ) SetSeek( node, offset - cursor );
					if ( e.Code == AcbCommandCode.NoteOnWithDuration && e.Size >= 8 ) SetStop( node, At( cursor ) + (int)e.U32( 4 ) );
					items.Add( node );
					break;
				}
				case AcbCommandCode.LoopStart:
					loops.Add( (e.U16(), e.U16( 2 ), items.Count, cursor) );
					break;
				case AcbCommandCode.LoopEnd:
				{
					int id = e.U16(), at = loops.FindLastIndex( l => l.Id == id );
					if ( at < 0 ) { warnings.Add( $"{c.Path}: loop end {id} without a start" ); break; }
					var loop = loops[at];
					loops.RemoveRange( at, loops.Count - at );
					int period = cursor - loop.Time;
					int count = loop.Count == 0xFFFF ? -1 : loop.Count;
					if ( period <= 0 ) { warnings.Add( $"{c.Path}: loop {id} has no length; played once" ); break; }
					for ( int i = loop.FirstItem; i < items.Count; i++ ) SetRepeat( items[i], period, count );
					if ( count < 0 ) end = true; // nothing after an endless loop is reached
					else cursor += period * count;
					break;
				}
				case AcbCommandCode.TrackEnd:
				case AcbCommandCode.NoteOff:
					foreach ( var item in items ) SetStop( item, At( cursor ) );
					break;
				case AcbCommandCode.End:
					end = true;
					break;
			}
			if ( end ) break;
		}
		if ( loops.Count > 0 ) warnings.Add( $"{c.Path}: loop start without an end" );
		if ( c.Muted ) foreach ( var item in items ) SetMuted( item );
		return new CuePlanTrack { Source = track, Muted = track.Parameters.Muted, Items = items };
	}

	CuePlanNode BuildSynth( int index, Context ctx, int time )
	{
		if ( index < 0 || index >= Sheet.Synths.Count ) { warnings.Add( $"{ctx.Path}: synth {index} does not exist" ); return null; }
		if ( ctx.Depth >= MaxDepth ) { warnings.Add( $"{ctx.Path}: synth {index} nested too deep; not followed" ); return null; }
		var synth = Sheet.Synths[index];
		time += synth.Parameters.StartDelayMs;
		var c = ctx.With( "synth " + index, synth.Parameters, synth.LocalAisacs, synth.GlobalAisacs, time );
		c.Depth++;
		c.Synth = synth;
		if ( synth.Items.Count == 1 ) return BuildItem( synth.Items[0], c, time );

		// Several items (none in SxSG): a choice or layer node over them, picked like a sequence's tracks.
		var tracks = new List<CuePlanTrack>();
		foreach ( var item in synth.Items )
		{
			var node = BuildItem( item, c, time );
			tracks.Add( new CuePlanTrack { Items = node != null ? new[] { node } : Array.Empty<CuePlanNode>() } );
		}
		return new CuePlanSequence
		{
			SynthSource = synth,
			Type = synth.Type,
			Tracks = tracks,
			Weights = synth.Weights,
			StartMs = time,
			StateKey = (Sheet, -1 - index),
		};
	}

	CuePlanNode BuildItem( AcbSynthItem item, Context c, int time )
	{
		switch ( item.Kind )
		{
			case 1: return BuildVoice( item.Index, c, time );
			case 2: return BuildSynth( item.Index, c, time );
			case 3: return BuildSequence( item.Index, c, time );
			case 7:
			{
				// Inside link to another sequence of the sheet; its parameters are taken to stack on the linking path's (unverified).
				var link = c.With( "link", null, null, null );
				link.ViaLink = true;
				return BuildSequence( item.Index, link, time );
			}
			default:
				warnings.Add( $"{c.Path}: synth item kind {item.Kind} is not supported" );
				return null;
		}
	}

	CuePlanVoice BuildVoice( int index, Context c, int time )
	{
		if ( index < 0 || index >= Sheet.Waveforms.Count ) { warnings.Add( $"{c.Path}: waveform {index} does not exist" ); return null; }
		float aisacVolume = 1, aisacPitch = 0;
		var envelope = c.Envelope;
		foreach ( var a in c.Aisacs )
		{
			if ( a.ReleaseAt( a.StartControl ) is int release ) envelope = AcbEnvelope.Merge( envelope, new AcbEnvelope { ReleaseMs = release } );
			if ( a.IsTimed ) continue;
			aisacVolume *= a.VolumeAt( a.StartControl );
			aisacPitch += a.PitchAt( a.StartControl );
		}
		int category = c.Categories.Count > 0 ? c.Categories[0] : -1;
		var voice = new CuePlanVoice
		{
			Sheet = Sheet,
			Waveform = Sheet.Waveforms[index],
			StartMs = time,
			Volume = c.Volume * (c.PanVolume + (c.Centre ?? 0)),
			VolumeRandomRange = c.VolumeRandom,
			AisacVolume = aisacVolume,
			PitchCents = c.Pitch,
			PitchRandomCents = c.PitchRandom,
			Randoms = c.Randoms.ToArray(),
			AisacPitchCents = aisacPitch,
			MinDistance = c.MinDistance,
			MaxDistance = c.MaxDistance,
			PanType = c.PanType,
			NamedDistanceControl = c.DistanceControl,
			PanAngle = c.PanAngle,
			Category = category,
			CategoryName = category >= 0 ? Sheet.CategoryName( category ) : null,
			Categories = c.Categories,
			BusSends = c.Sends.ToArray(),
			Envelope = envelope,
			Muted = c.Muted,
			Aisacs = c.Aisacs.ToArray(),
			Timed = c.Timed.ToArray(),
			GlobalAisacs = c.GlobalAisacs.ToArray(),
			Synth = c.Synth,
			ViaInsideLink = c.ViaLink,
			PathDescription = c.Path.Length > 0 ? c.Path + " > wave " + index : "wave " + index,
		};
		voices.Add( voice );
		return voice;
	}

	// Timing set on a node applies to every voice below it that doesn't have its own.
	static void Walk( CuePlanNode node, Action<CuePlanNode> action )
	{
		action( node );
		if ( node is CuePlanSequence s )
			foreach ( var t in s.Tracks )
				foreach ( var item in t.Items )
					Walk( item, action );
	}

	static void SetRepeat( CuePlanNode node, int period, int count ) => Walk( node, n =>
	{
		if ( n.RepeatPeriodMs != 0 ) return;
		n.RepeatPeriodMs = period;
		n.RepeatCount = count;
	} );

	static void SetStop( CuePlanNode node, int at ) => Walk( node, n =>
	{
		if ( n.StopAtMs < 0 || at < n.StopAtMs ) n.StopAtMs = at;
	} );

	static void SetSeek( CuePlanNode node, int ms ) => Walk( node, n =>
	{
		if ( n is CuePlanVoice v ) v.SeekMs += ms;
	} );

	static void SetMuted( CuePlanNode node ) => Walk( node, n =>
	{
		if ( n is CuePlanVoice v ) v.Muted = true;
	} );

	// ------------------------------------------------------------------------------------------------ evaluation

	/// <summary>
	/// One play of the cue: walks <see cref="Root"/>, picks tracks of each sequence by its type (state kept in
	/// <paramref name="state"/> per sheet and sequence row, as CRI keeps it per sequence) and returns the voices to start,
	/// muted ones left out; nothing when the cue's play chance (command 43) says no this time. <paramref name="timeSeconds"/> is the caller's clock, used by combo-sequential sequences.
	/// </summary>
	public List<CuePlanVoice> Evaluate( CuePlanState state, Random random, double timeSeconds = 0 )
	{
		var result = new List<CuePlanVoice>();
		if ( Root != null ) Collect( Root, state ?? new CuePlanState(), random ?? new Random(), timeSeconds, result );
		return result;
	}

	static void Collect( CuePlanNode node, CuePlanState state, Random random, double time, List<CuePlanVoice> result )
	{
		if ( node is CuePlanVoice v )
		{
			if ( !v.Muted ) result.Add( v );
			return;
		}
		if ( node is not CuePlanSequence s || s.Tracks.Count == 0 ) return;
		bool Plays( int chance ) => chance >= 100 || chance > (int)(random.NextDouble() * 100); // the runtime's own test
		if ( !Plays( s.PlayChance ) ) return;
		if ( s.Type == AcbSequenceType.Polyphonic )
		{
			foreach ( var t in s.Tracks )
				if ( Plays( t.PlayChance ) )
					foreach ( var item in t.Items )
						Collect( item, state, random, time, result );
			return;
		}
		var pick = s.Tracks[state.Pick( s, random, time )];
		if ( !Plays( pick.PlayChance ) ) return;
		foreach ( var item in pick.Items )
			Collect( item, state, random, time, result );
	}
}

/// <summary>
/// Selection state for <see cref="CuePlan.Evaluate"/>: per sequence, the sequential counter, the last random pick and
/// the shuffle order. Keep one per game session (CRI keeps one per cue sheet). Thread-safe.
/// </summary>
public sealed class CuePlanState
{
	/// <summary>Combo time for combo-sequential sequences without command 94 (none in SxSG).</summary>
	public double ComboSeconds { get; set; } = 1.0;

	sealed class Entry
	{
		public int Next;
		public int Last = -1;
		public int[] Order;
		public double LastTime = double.NegativeInfinity;
	}

	readonly Dictionary<(AcbCueSheet, int), Entry> entries = new();

	public void Reset()
	{
		lock ( entries ) entries.Clear();
	}

	internal int Pick( CuePlanSequence s, Random random, double time )
	{
		int n = s.Tracks.Count;
		if ( n <= 1 ) return 0;
		lock ( entries )
		{
			if ( !entries.TryGetValue( s.StateKey, out var e ) ) entries[s.StateKey] = e = new Entry();
			int pick;
			switch ( s.Type )
			{
				case AcbSequenceType.Sequential:
					pick = e.Next % n;
					e.Next = pick + 1;
					break;
				case AcbSequenceType.ComboSequential:
					if ( time - e.LastTime > (s.ComboTimeMs > 0 ? s.ComboTimeMs / 1000.0 : ComboSeconds) ) e.Next = 0;
					pick = e.Next % n;
					e.Next = pick + 1;
					break;
				case AcbSequenceType.Shuffle:
					if ( e.Order == null || e.Order.Length != n || e.Next >= n )
					{
						e.Order = new int[n];
						for ( int i = 0; i < n; i++ ) e.Order[i] = i;
						for ( int i = n - 1; i > 0; i-- ) { int j = random.Next( i + 1 ); (e.Order[i], e.Order[j]) = (e.Order[j], e.Order[i]); }
						if ( e.Order[0] == e.Last ) (e.Order[0], e.Order[n - 1]) = (e.Order[n - 1], e.Order[0]);
						e.Next = 0;
					}
					pick = e.Order[e.Next++];
					break;
				case AcbSequenceType.Random:
					pick = Weighted( s, random, -1 );
					break;
				case AcbSequenceType.RandomNoRepeat:
					pick = Weighted( s, random, e.Last );
					break;
				default:
					pick = 0; // switch types need game variables
					break;
			}
			e.Last = pick;
			e.LastTime = time;
			return pick;
		}
	}

	static int Weighted( CuePlanSequence s, Random random, int exclude )
	{
		int n = s.Tracks.Count;
		bool useWeights = s.Weights.Count >= n;
		long total = 0;
		for ( int i = 0; i < n; i++ )
			if ( i != exclude ) total += useWeights ? Math.Max( s.Weights[i], 0 ) : 1;
		if ( total <= 0 )
		{
			// No usable weights: equal chances among the allowed tracks.
			int pick = random.Next( exclude >= 0 ? n - 1 : n );
			return exclude >= 0 && pick >= exclude ? pick + 1 : pick;
		}
		long r = (long)(random.NextDouble() * total);
		for ( int i = 0; i < n; i++ )
		{
			if ( i == exclude ) continue;
			long w = useWeights ? Math.Max( s.Weights[i], 0 ) : 1;
			if ( r < w ) return i;
			r -= w;
		}
		for ( int i = n - 1; i >= 0; i-- ) if ( i != exclude ) return i;
		return 0;
	}
}
