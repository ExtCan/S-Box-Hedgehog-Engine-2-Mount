namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;

/// <summary>Where a waveform's bytes are (WaveformTable.Streaming).</summary>
public enum AcbStreaming
{
	/// <summary>In the .acb's embedded AFS2 (AwbFile) at MemoryAwbId.</summary>
	Memory = 0,
	/// <summary>In the external .awb of port StreamAwbPortNo at StreamAwbId.</summary>
	Stream = 1,
	/// <summary>Head (HCA header + 5 frames) in memory for instant start, the complete stream in the external .awb.</summary>
	Prefetch = 2,
}

/// <summary>What a cue (or a synth item) points at. SxSG cues are all <see cref="Sequence"/>.</summary>
public enum AcbReferenceType
{
	None = 0, Waveform = 1, Synth = 2, Sequence = 3, Track = 4, OutsideLink = 5, InsideLinkSynth = 6,
	InsideLinkSequence = 7, BlockSequence = 8, InsideLinkBlockSequence = 9, EventCue = 10, SoundGenerator = 11,
}

/// <summary>How a sequence (or a multi-item synth) picks its tracks each time it plays.</summary>
public enum AcbSequenceType
{
	/// <summary>Every track at once (layers).</summary>
	Polyphonic = 0,
	/// <summary>One track per play, in order, wrapping around.</summary>
	Sequential = 1,
	/// <summary>One track per play, walking a random permutation.</summary>
	Shuffle = 2,
	/// <summary>One track per play, weighted by the sequence's weights.</summary>
	Random = 3,
	/// <summary>Like <see cref="Random"/> but never the track played last time [U: history depth 1 assumed].</summary>
	RandomNoRepeat = 4,
	/// <summary>Chosen by a game variable (unused in SxSG).</summary>
	SwitchGameVariable = 5,
	/// <summary>Like <see cref="Sequential"/>, back to the first track when not re-triggered soon enough [U: combo time].</summary>
	ComboSequential = 6,
	/// <summary>Chosen by a selector label (unused in SxSG).</summary>
	SwitchSelector = 7,
	/// <summary>Track transition driven by a selector (unused in SxSG).</summary>
	TrackTransitionBySelector = 8,
}

/// <summary>A CueTable row. <see cref="Length"/> is in milliseconds; 0xFFFFFFFF marks a cue that plays until stopped.</summary>
public sealed class AcbCue
{
	public int Index { get; internal set; }

	/// <summary>From CueNameTable; null for a cue without a name.</summary>
	public string Name { get; internal set; }

	public uint Id { get; internal set; }
	public AcbReferenceType ReferenceType { get; internal set; }
	public int ReferenceIndex { get; internal set; }
	public uint Length { get; internal set; }
	public string UserData { get; internal set; }
	public int NumRelatedWaveforms { get; internal set; }

	public bool IsInfinite => Length == 0xFFFFFFFF;

	public override string ToString() => $"cue #{Index} {Name} (id {Id}, {ReferenceType} {ReferenceIndex}, {(IsInfinite ? "infinite" : Length + " ms")})";
}

/// <summary>A WaveformTable row with its loop from WaveformExtensionDataTable.</summary>
public sealed class AcbWaveform
{
	public int Index { get; internal set; }

	/// <summary>0 ADX, 1 PCM, 2 HCA, 6 HCA-MX, ...; 2 for every SxSG waveform.</summary>
	public int EncodeType { get; internal set; }

	public AcbStreaming Streaming { get; internal set; }
	public int MemoryAwbId { get; internal set; }
	public int StreamAwbId { get; internal set; }
	public int StreamAwbPort { get; internal set; }
	public int Channels { get; internal set; }
	public int SampleRate { get; internal set; }

	/// <summary>
	/// NumSamples: sample frames a channel. Equal to the HCA's sample count for 4199 of 4230 SxSG waves; for the other 31
	/// (looping) waves it is the loop end, and the HCA holds a tail after it that is never played.
	/// </summary>
	public int SampleCount { get; internal set; }

	/// <summary>Raw LoopFlag: 1 one-shot, 2 looping in SxSG.</summary>
	public int LoopFlag { get; internal set; }

	/// <summary>Loop in sample frames, end exclusive, from WaveformExtensionData; -1 when not given.</summary>
	public int LoopStart { get; internal set; } = -1;
	public int LoopEnd { get; internal set; } = -1;

	/// <summary>Row of WaveformExtensionDataTable, or -1.</summary>
	public int ExtensionIndex { get; internal set; } = -1;

	/// <summary>LoopFlag 2 [V for SxSG: equals "HCA has a loop chunk" on all 301 + 66 looping waves].</summary>
	public bool Loops => LoopFlag == 2;

	public bool IsHca => EncodeType is 2 or 6;
	public bool IsStreamed => Streaming != AcbStreaming.Memory;
	public double Duration => SampleRate > 0 ? (double)SampleCount / SampleRate : 0;

	public override string ToString() =>
		$"wave #{Index} {Streaming} id {(Streaming == AcbStreaming.Memory ? MemoryAwbId : StreamAwbId)}{(Streaming == AcbStreaming.Prefetch ? $"/mem {MemoryAwbId}" : "")} " +
		$"{Channels} ch {SampleRate} Hz {SampleCount} samples{(Loops ? $" loop {LoopStart}..{LoopEnd}" : "")}";
}

/// <summary>A SequenceTable row: tracks plus how to pick among them.</summary>
public sealed class AcbSequence
{
	public int Index { get; internal set; }
	public AcbSequenceType Type { get; internal set; }

	/// <summary>TrackTable rows (the first NumTracks of TrackIndex).</summary>
	public IReadOnlyList<int> Tracks { get; internal set; }

	/// <summary>TrackValues: per-track weights (percent) for the random types; empty means equal weights.</summary>
	public IReadOnlyList<int> Weights { get; internal set; }

	public AcbParameters Parameters { get; internal set; }

	/// <summary>AisacTable rows attached to this sequence.</summary>
	public IReadOnlyList<int> LocalAisacs { get; internal set; }

	/// <summary>Global (ACF) AISAC names this sequence follows, e.g. <c>switch_reverb</c>, <c>Aisac_slomo</c>.</summary>
	public IReadOnlyList<string> GlobalAisacs { get; internal set; }

	/// <summary>Actions run when this sequence is stopped (e.g. play the "stop" cue of a moving pillar).</summary>
	public IReadOnlyList<AcbAction> StopActions { get; internal set; }

	/// <summary>Actions run while this sequence plays, each at its <see cref="AcbAction.AtMs"/> (e.g. a dying enemy ends its own humming).</summary>
	public IReadOnlyList<AcbAction> Actions { get; internal set; }

	public int PlaybackRatio { get; internal set; }

	public override string ToString() => $"sequence #{Index} {Type} tracks [{string.Join( ", ", Tracks )}]";
}

/// <summary>What a block of music leads to when it has played.</summary>
public enum AcbBlockEnd
{
	/// <summary>The block after it, or the end of the music.</summary>
	Next = 0,
	/// <summary>Itself, <see cref="AcbBlock.Repeats"/> more times.</summary>
	Repeat = 1,
	/// <summary>The block <see cref="AcbBlock.Target"/>.</summary>
	Jump = 2,
}

/// <summary>
/// A BlockTable row: one stretch of a boss fight's music (intro, loop, second phase, ending). An endless block plays until
/// the game asks for another one, which then starts at the end of the present <see cref="Divisions">division</see>.
/// </summary>
public sealed class AcbBlock
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }
	public double LengthMs { get; internal set; }
	public AcbBlockEnd End { get; internal set; }

	/// <summary>-1 = endless.</summary>
	public int Repeats { get; internal set; }

	/// <summary>Position in the block sequence that a <see cref="AcbBlockEnd.Jump"/> leads to, or -1.</summary>
	public int Target { get; internal set; } = -1;

	/// <summary>Into how many equal parts the block is divided (bars, usually); 0 = it can only be left at its end.</summary>
	public int Divisions { get; internal set; }

	public IReadOnlyList<int> Tracks { get; internal set; }
	public IReadOnlyList<int> LocalAisacs { get; internal set; }

	public bool IsEndless => End == AcbBlockEnd.Repeat && Repeats < 0;

	public override string ToString() => $"block #{Index} {Name} {LengthMs:0.###} ms, then {End}{(End == AcbBlockEnd.Repeat ? $" x{Repeats}" : End == AcbBlockEnd.Jump ? $" {Target}" : "")}";
}

/// <summary>A BlockSequenceTable row: music made of blocks. Unused in SxSG, all boss music in Sonic Frontiers.</summary>
public sealed class AcbBlockSequence
{
	public int Index { get; internal set; }

	/// <summary>TrackTable rows that play along with every block.</summary>
	public IReadOnlyList<int> Tracks { get; internal set; }

	public IReadOnlyList<AcbBlock> Blocks { get; internal set; }
	public AcbParameters Parameters { get; internal set; }
	public IReadOnlyList<int> LocalAisacs { get; internal set; }
	public IReadOnlyList<string> GlobalAisacs { get; internal set; }

	public override string ToString() => $"block sequence #{Index}, {Blocks.Count} blocks";
}

/// <summary>A TrackTable row: a timeline of events (noteOns, waits, loops) and the track's parameters.</summary>
public sealed class AcbTrack
{
	public int Index { get; internal set; }
	public IReadOnlyList<AcbCommand> Events { get; internal set; }
	public AcbParameters Parameters { get; internal set; }
	public IReadOnlyList<int> LocalAisacs { get; internal set; }
	public IReadOnlyList<string> GlobalAisacs { get; internal set; }

	public override string ToString() => $"track #{Index} [{AcbCommand.Format( Events )}]";
}

/// <summary>One entry of Synth.ReferenceItems: kind 1 waveform, 2 synth, 3 sequence, 7 inside link to a sequence.</summary>
public readonly struct AcbSynthItem
{
	public readonly int Kind;
	public readonly int Index;
	public AcbSynthItem( int kind, int index ) { Kind = kind; Index = index; }
	public override string ToString() => $"{Kind}:{Index}";
}

/// <summary>A SynthTable row: what a noteOn starts (normally one waveform).</summary>
public sealed class AcbSynth
{
	public int Index { get; internal set; }

	/// <summary>How items are picked when there are several (same numbering as <see cref="AcbSequenceType"/>); 0 in SxSG.</summary>
	public AcbSequenceType Type { get; internal set; }

	public IReadOnlyList<AcbSynthItem> Items { get; internal set; }
	public IReadOnlyList<int> Weights { get; internal set; }
	public AcbParameters Parameters { get; internal set; }
	public IReadOnlyList<int> LocalAisacs { get; internal set; }
	public IReadOnlyList<string> GlobalAisacs { get; internal set; }

	public override string ToString() => $"synth #{Index} items [{string.Join( ", ", Items )}]";
}

/// <summary>
/// A GraphTable row: a piecewise curve from a control value (0..1, or milliseconds for an <see cref="AcbAisac.IsTimed"/> one)
/// to a destination value. Type 1 = volume factor, 2 = pitch in cents, 42 = release in milliseconds; other types (3 and 4
/// band-pass limits, 7 to 14 bus sends, 36 priority) are kept but not interpreted.
/// </summary>
public sealed class AcbGraph
{
	public const int TypeVolume = 1;
	public const int TypePitch = 2;
	public const int TypeRelease = 42;

	public int Index { get; internal set; }
	public int Type { get; internal set; }
	public IReadOnlyList<float> Controls { get; internal set; }
	public IReadOnlyList<float> Destinations { get; internal set; }

	/// <summary>Curve id per point (100 everywhere in SxSG, evaluated as linear).</summary>
	public IReadOnlyList<int> Curves { get; internal set; }

	/// <summary>The destination at <paramref name="control"/>: linear between points, clamped outside them.</summary>
	public float Evaluate( float control )
	{
		int n = Math.Min( Controls.Count, Destinations.Count );
		if ( n == 0 ) return Type == TypeVolume ? 1 : 0;
		if ( control <= Controls[0] ) return Destinations[0];
		for ( int i = 1; i < n; i++ )
		{
			if ( control > Controls[i] ) continue;
			float x0 = Controls[i - 1], x1 = Controls[i];
			float t = x1 > x0 ? (control - x0) / (x1 - x0) : 1;
			return Destinations[i - 1] + (Destinations[i] - Destinations[i - 1]) * t;
		}
		return Destinations[n - 1];
	}

	/// <summary>Every row of a GraphTable (ACB or ACF); empty for null.</summary>
	public static AcbGraph[] ReadAll( CriUtfTable t )
	{
		var list = new AcbGraph[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
		{
			int type = (int)t.GetInt( r, "Type" );
			var controls = t.GetF32List( r, "Controls" );
			list[r] = new AcbGraph
			{
				Index = r,
				Type = type,
				Controls = controls,
				Destinations = Points( t, r, type, controls.Length ),
				Curves = t.GetU16List( r, "Curve" ),
			};
		}
		return list;
	}

	/// <summary>Older sheets (Sonic Frontiers) keep a point in 16 bits: levels in 1/10000, the rest (cents, milliseconds) as it is.</summary>
	static float[] Points( CriUtfTable t, int row, int type, int count )
	{
		if ( t.GetData( row, "Destinations" ).Size != count * 2 ) return t.GetF32List( row, "Destinations" );
		var raw = t.GetU16List( row, "Destinations" );
		var list = new float[count];
		bool level = type == TypeVolume || type is 3 or 4 or (>= 7 and <= 14);
		for ( int i = 0; i < count; i++ ) list[i] = level ? raw[i] / 10000f : (short)raw[i];
		return list;
	}

	public override string ToString()
	{
		var points = new List<string>();
		for ( int i = 0; i < Math.Min( Controls.Count, Destinations.Count ); i++ ) points.Add( $"{Controls[i]:0.###}->{Destinations[i]:0.###}" );
		string kind = Type switch { TypeVolume => "volume", TypePitch => "pitch", TypeRelease => "release", _ => "type " + Type };
		return $"{kind} [{string.Join( ", ", points )}]";
	}
}

/// <summary>An AISAC (AisacTable row, or a global one from the ACF): graphs driven by one control value.</summary>
public sealed class AcbAisac
{
	public int Index { get; internal set; }

	/// <summary>Global AISACs only: their name in the ACF (e.g. <c>Aisac_slomo</c>).</summary>
	public string Name { get; internal set; }

	public int Id { get; internal set; }
	public int Type { get; internal set; }
	public int ControlId { get; internal set; }

	/// <summary>Name of the control (AisacControlNameTable), e.g. <c>cross-fade</c>, <c>slo-mo</c>, <c>002</c>; null if unnamed.</summary>
	public string ControlName { get; internal set; }

	public float RandomRange { get; internal set; }
	public bool HasDefaultControl { get; internal set; }
	public float DefaultControl { get; internal set; }
	public IReadOnlyList<AcbGraph> Graphs { get; internal set; }

	/// <summary>GraphTypeIndexes, one per graph: for bus-send graphs (type 8) probably the bus slot (unverified); 0 everywhere in SxSG.</summary>
	public IReadOnlyList<int> GraphTypeIndexes { get; internal set; }

	/// <summary>The control is the time in milliseconds since the sound began, not something the game sets: a fade or a glide.</summary>
	public bool IsTimed => Type == 1;

	/// <summary>The control value when the game never sets it: the default if flagged, else 0.</summary>
	public float StartControl => HasDefaultControl ? DefaultControl : 0;

	/// <summary>A row of an AisacTable (ACB) or GlobalAisacTable (ACF), graphs resolved through <paramref name="graphs"/>.</summary>
	public static AcbAisac Read( CriUtfTable t, int row, IReadOnlyList<AcbGraph> graphs, IReadOnlyDictionary<int, string> controlNames )
	{
		var graphList = new List<AcbGraph>();
		foreach ( int g in t.GetU16List( row, "GraphIndexes" ) )
			if ( g < graphs.Count ) graphList.Add( graphs[g] );
		int control = (int)t.GetInt( row, "ControlId" );
		return new AcbAisac
		{
			Index = row,
			Id = (int)t.GetInt( row, "Id" ),
			Type = (int)t.GetInt( row, "Type" ),
			ControlId = control,
			ControlName = controlNames != null && controlNames.TryGetValue( control, out var n ) ? n : null,
			RandomRange = t.GetFloat( row, "RandomRange" ),
			HasDefaultControl = t.GetInt( row, "DefaultControlFlag" ) != 0,
			DefaultControl = t.GetFloat( row, "DefaultControl" ),
			Graphs = graphList,
			GraphTypeIndexes = t.GetU8List( row, "GraphTypeIndexes" ),
		};
	}

	/// <summary>Product of the volume graphs at <paramref name="control"/> (1 without any).</summary>
	public float VolumeAt( float control )
	{
		float v = 1;
		foreach ( var g in Graphs ) if ( g.Type == AcbGraph.TypeVolume ) v *= g.Evaluate( control );
		return v;
	}

	/// <summary>The release its curve asks for at <paramref name="control"/>, in milliseconds, or null without one.</summary>
	public int? ReleaseAt( float control )
	{
		foreach ( var g in Graphs ) if ( g.Type == AcbGraph.TypeRelease ) return (int)g.Evaluate( control );
		return null;
	}

	/// <summary>Sum of the pitch graphs (cents) at <paramref name="control"/>.</summary>
	public float PitchAt( float control )
	{
		float p = 0;
		foreach ( var g in Graphs ) if ( g.Type == AcbGraph.TypePitch ) p += g.Evaluate( control );
		return p;
	}

	public override string ToString() =>
		$"aisac #{Index}{(Name != null ? " " + Name : "")} {(IsTimed ? "over time" : $"control {ControlId}{(ControlName != null ? " '" + ControlName + "'" : "")}")}: {string.Join( "; ", Graphs )}";
}

/// <summary>
/// What a sequence does to another cue. A StopAction row runs when the owning sequence stops, e.g.
/// <c>obj_z03_movingpillar_move</c> plays <c>obj_z03_movingpillar_stop</c>. Older sheets (Sonic Frontiers) have tracks of
/// actions instead, which run while the sequence plays, e.g. <c>sys_menu_decide</c> cuts off <c>sys_menu_cursor</c>.
/// </summary>
public sealed class AcbAction
{
	public const int Start = 7100, Stop = 7101, Fade = 7110;

	/// <summary>7100 start, 7101 stop, 7110 fade to <see cref="Level"/>; 7102 (on two ambience cues of Sonic Frontiers) is unknown.</summary>
	public int ActionType { get; internal set; }

	/// <summary>When it runs, in milliseconds after the sequence began (tracks of actions only).</summary>
	public int AtMs { get; internal set; }

	/// <summary>7110: how long the fade takes and the volume factor it ends at.</summary>
	public int FadeMs { get; internal set; }
	public float Level { get; internal set; } = 1;

	/// <summary>1 = cue.</summary>
	public int TargetType { get; internal set; }

	public string TargetName { get; internal set; }
	public uint TargetId { get; internal set; }

	/// <summary>Sheet of the target when <see cref="TargetScope"/> is not 0 (0 = this sheet).</summary>
	public string TargetAcbName { get; internal set; }

	public int TargetScope { get; internal set; }
	public int TargetTrackNo { get; internal set; }

	public bool IsStartCue => ActionType == Start && TargetType == 1;

	public override string ToString() => $"action {ActionType}{(AtMs > 0 ? $" at {AtMs} ms" : "")}{(ActionType == Fade ? $" to {Level:0.##} over {FadeMs} ms" : "")} on {TargetType}:{TargetName} (id {TargetId}{(string.IsNullOrEmpty( TargetAcbName ) ? "" : " in " + TargetAcbName)})";
}

/// <summary>An AcfReferenceTable row: an ACF object the sheet uses. Type 3 category (Id), 4 global AISAC, 5 AISAC control, 9 DSP bus.</summary>
public sealed class AcbAcfReference
{
	public int Type { get; internal set; }
	public string Name { get; internal set; }
	public string Name2 { get; internal set; }
	public uint Id { get; internal set; }

	public override string ToString() => $"{Type}:{Name}{(Id != 0xFFFFFFFF ? " id " + Id : "")}";
}

/// <summary>One external stream bank of a sheet (StreamAwbHash row = port).</summary>
public sealed class AcbStreamAwb
{
	public int Port { get; internal set; }

	/// <summary>StreamAwbHash.Name: the .awb is <c>&lt;Name&gt;.awb</c> in the .acb's folder.</summary>
	public string Name { get; internal set; }

	/// <summary>16-byte hash stored with the name (not checked).</summary>
	public byte[] Hash { get; internal set; }

	/// <summary>The .awb path relative to the data root (whether or not it exists).</summary>
	public string Path { get; internal set; }

	/// <summary>The .acb's copy of the .awb's AFS2 header (StreamAwbAfs2Header), or null.</summary>
	public byte[] HeaderCopy { get; internal set; }

	/// <summary>The opened bank (table of contents only), or null when the file is missing.</summary>
	public Afs2Archive Archive { get; internal set; }

	public override string ToString() => $"port {Port}: {Path}{(Archive == null ? " (missing)" : $" ({Archive.Count} files)")}";
}
