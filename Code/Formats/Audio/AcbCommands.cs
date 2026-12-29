namespace HedgehogEngine2.Formats;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// One entry of an ACB command list: <c>{ u16 code (BE), u8 size, u8 data[size] }</c>, data big-endian. Command lists
/// hold per-node parameters (SequenceCommand, TrackCommand, SynthCommand tables) and track timelines (TrackEvent table).
/// </summary>
public readonly struct AcbCommand
{
	public readonly ushort Code;
	readonly byte[] payload;

	public AcbCommand( ushort code, byte[] payload )
	{
		Code = code;
		this.payload = payload ?? Array.Empty<byte>();
	}

	public int Size => payload.Length;
	public ReadOnlySpan<byte> Payload => payload;

	public int U8( int at = 0 ) => at < payload.Length ? payload[at] : 0;
	public int U16( int at = 0 ) => at + 2 <= payload.Length ? BinaryPrimitives.ReadUInt16BigEndian( payload.AsSpan( at ) ) : 0;
	public int S16( int at = 0 ) => at + 2 <= payload.Length ? BinaryPrimitives.ReadInt16BigEndian( payload.AsSpan( at ) ) : 0;
	public uint U32( int at = 0 ) => at + 4 <= payload.Length ? BinaryPrimitives.ReadUInt32BigEndian( payload.AsSpan( at ) ) : 0;
	public float F32( int at = 0 ) => at + 4 <= payload.Length ? BitConverter.UInt32BitsToSingle( BinaryPrimitives.ReadUInt32BigEndian( payload.AsSpan( at ) ) ) : 0;

	public override string ToString()
	{
		var sb = new StringBuilder();
		sb.Append( Code ).Append( ':' );
		foreach ( byte b in payload ) sb.Append( b.ToString( "x2" ) );
		return sb.ToString();
	}

	/// <summary>Parses a whole command blob (to its end, as vgmstream does; a list's terminator is code 0 with size 0).</summary>
	public static AcbCommand[] ParseList( ReadOnlySpan<byte> blob )
	{
		if ( blob.Length < 3 ) return Array.Empty<AcbCommand>();
		var list = new List<AcbCommand>();
		int p = 0;
		while ( p + 3 <= blob.Length )
		{
			ushort code = BinaryPrimitives.ReadUInt16BigEndian( blob[p..] );
			int size = blob[p + 2];
			if ( p + 3 + size > blob.Length ) break; // a truncated entry ends the list
			list.Add( new AcbCommand( code, blob.Slice( p + 3, size ).ToArray() ) );
			p += 3 + size;
		}
		return list.ToArray();
	}

	public static string Format( IReadOnlyList<AcbCommand> list )
	{
		var sb = new StringBuilder();
		foreach ( var c in list )
		{
			if ( sb.Length > 0 ) sb.Append( ' ' );
			sb.Append( c.ToString() );
		}
		return sb.ToString();
	}
}

/// <summary>
/// Command codes this reader interprets. Names from vgmstream / XV2 ACE where known. What a command does was checked
/// against the game's own sound runtime, except where it says unverified.
/// </summary>
public static class AcbCommandCode
{
	// Parameters (Sequence / Track / Synth command lists).
	public const int Pitch = 5;              // s16 cents, additive along the path
	public const int PitchRandom = 8;        // u16 cents, random offset of up to this much either way
	public const int StartDelay = 9;         // u16 ms (Sonic Frontiers only)
	public const int PanAngle = 11;          // s16, 0.1 degree
	public const int PanVolume = 16;         // u16 / 10000: what the placed sound sends to the speakers around the listener
	public const int Mute = 33;              // u8
	public const int EnvelopeAttack = 36;    // u16 ms, u16 curve (unverified)
	public const int EnvelopeHold = 37;      // u32 ms (unverified)
	public const int EnvelopeDecay = 38;     // u16 ms, u16 curve (unverified)
	public const int EnvelopeSustain = 39;   // u16 level / 10000 (unverified)
	public const int EnvelopeRelease = 40;   // u16 ms, u16 curve [V vs CSB eg_rel]
	public const int PlayChance = 43;        // u8 percent: the sequence or track only plays this often (50 on Shadow's action voices)
	public const int PitchWithRandom = 60;   // s16 cents, u16 random range cents (equivalent to 5 + 8)
	public const int Category = 65;          // u32 ACF category ids, the main one first [V]
	public const int MinDistance = 68;       // f32
	public const int MaxDistance = 69;       // f32
	public const int PanType = 70;           // u8: 0 flat, 1 placed in the world, 2 placed when it plays somewhere there
	public const int DistanceControl = 75;   // u16: the AISAC control that follows the distance to the listener, 0xFFFF = none
	public const int CueLimit = 79;          // u16 count, u16 limit group of the sheet, u8 kind: at most count plays of the group at once
	public const int CentreLevel = 83;       // u16 / 10000: what goes to the centre speaker on top; 84 on tracks
	public const int CentreLevelTrack = 84;
	public const int VolumePercent = 87;     // u16 percent. 87 to 89 are how sheets before 146 and 148 (Sonic Frontiers) say it
	public const int VolumeRandomPercent = 88; // u16 percent: somewhere between that much less and the full volume
	public const int VolumeWithRandomPercent = 89; // u16 percent, u16 random range either way
	public const int ComboTime = 94;         // u32 ms, then 10 zero bytes: only on the one combo-sequential sequence (sd_multi_lock, 1000) (unverified)
	public const int BusSend = 111;          // u16 StringValue index, u16 level / 10000 [V]
	public const int Retrigger = 120;        // u16 ms: the cue doesn't start again this soon after its last start
	public const int MaxPitchHint = 121;     // s16 cents: precomputed maximum pitch; never applied
	public const int Volume = 146;           // f32 linear
	public const int VolumeWithRandom = 148; // f32 volume, f32 random range either way

	// Timeline (TrackEvent command lists).
	public const int End = 0;
	public const int StartOffset = 997;      // u32 ms the track's timeline starts at, u16 [D: _enm_mecha_foot Length]
	public const int LoopEnd = 1199;         // u16 loop id, ... jump back to the matching 1201
	public const int LoopStart = 1201;       // u16 loop id, u16 count (0xFFFF = infinite)
	public const int NoteOff = 1000;         // stop the track's voices (vgmstream name; in no sheet of either game)
	public const int NoteOn = 2000;          // u16 kind (2 synth, 3 sequence), u16 index [V]
	public const int Wait = 2001;            // u32 ms
	public const int NoteOnWithNo = 2003;    // u16 kind, u16 index, ... (vgmstream name; one track of Sonic Frontiers, none in SxSG)
	public const int NoteOnWithDuration = 2004; // u16 kind, u16 index, u32 ms (vgmstream name; in no sheet of either game)
	public const int WaitDetail = 2005;      // u16 after every 2001 (0/150/190); does not count in Cue.Length (unverified)
	public const int TrackEnd = 4000;        // stops the voices this track started [D: _enm_mecha_foot Length]
	public const int BlockEnd = 4050;        // the block of music this track belongs to is over
}

/// <summary>An ACB bus send (command 111): a DSP bus of the ACF (by name) and a level in 0..1.</summary>
public sealed class AcbBusSend
{
	/// <summary>Row of the sheet's StringValueTable naming the bus.</summary>
	public int StringIndex { get; }

	/// <summary>Bus name (<c>MasterOut</c>, <c>BUS1</c>..<c>BUS7</c> in SxSG), or null if the index has no string.</summary>
	public string Bus { get; }

	public float Level { get; }

	public AcbBusSend( int stringIndex, string bus, float level )
	{
		StringIndex = stringIndex;
		Bus = bus;
		Level = level;
	}

	public override string ToString() => $"{Bus ?? "#" + StringIndex}={Level:0.###}";
}

/// <summary>
/// Envelope (commands 36..40), times in milliseconds. Null members were not set at that level. The release is what
/// a stop fades over; the attack is a fade-in. Curve ids are stored as found (100 everywhere in SxSG, probably linear).
/// </summary>
public sealed class AcbEnvelope
{
	public int? AttackMs { get; internal set; }
	public int? AttackCurve { get; internal set; }
	public int? HoldMs { get; internal set; }
	public int? DecayMs { get; internal set; }
	public int? DecayCurve { get; internal set; }
	public float? SustainLevel { get; internal set; }
	public int? ReleaseMs { get; internal set; }
	public int? ReleaseCurve { get; internal set; }

	/// <summary>How long after the start the gain stops changing.</summary>
	public int SettleMs => (AttackMs ?? 0) + (SustainLevel is null or 1 ? 0 : (HoldMs ?? 0) + (DecayMs ?? 0));

	/// <summary>Gain this long after the start: up over the attack, held, then down to the sustain level over the decay (straight lines).</summary>
	public float GainAt( double ms )
	{
		double attack = AttackMs ?? 0, hold = HoldMs ?? 0, decay = DecayMs ?? 0;
		float sustain = SustainLevel ?? 1;
		if ( ms < attack ) return (float)(ms / attack);
		ms -= attack + hold;
		if ( ms <= 0 || sustain == 1 ) return 1;
		return ms >= decay ? sustain : 1 - (1 - sustain) * (float)(ms / decay);
	}

	/// <summary>Stage by stage, the inner level's value where it has one, else the outer one.</summary>
	public static AcbEnvelope Merge( AcbEnvelope outer, AcbEnvelope inner )
	{
		if ( outer == null ) return inner;
		if ( inner == null ) return outer;
		return new AcbEnvelope
		{
			AttackMs = inner.AttackMs ?? outer.AttackMs,
			AttackCurve = inner.AttackCurve ?? outer.AttackCurve,
			HoldMs = inner.HoldMs ?? outer.HoldMs,
			DecayMs = inner.DecayMs ?? outer.DecayMs,
			DecayCurve = inner.DecayCurve ?? outer.DecayCurve,
			SustainLevel = inner.SustainLevel ?? outer.SustainLevel,
			ReleaseMs = inner.ReleaseMs ?? outer.ReleaseMs,
			ReleaseCurve = inner.ReleaseCurve ?? outer.ReleaseCurve,
		};
	}

	public override string ToString()
	{
		var parts = new List<string>();
		if ( AttackMs != null ) parts.Add( $"attack {AttackMs} ms" );
		if ( HoldMs != null ) parts.Add( $"hold {HoldMs} ms" );
		if ( DecayMs != null ) parts.Add( $"decay {DecayMs} ms" );
		if ( SustainLevel != null ) parts.Add( $"sustain {SustainLevel:0.###}" );
		if ( ReleaseMs != null ) parts.Add( $"release {ReleaseMs} ms" );
		return string.Join( ", ", parts );
	}
}

/// <summary>
/// The playback parameters one command list sets (one Sequence, Track or Synth). Unset values are null / empty; the
/// raw list stays available in <see cref="Commands"/> for codes not interpreted here: 14 (how directional a panned sound is), 31, 32 and
/// 64 (filters), 12, 61 and 62 (random pans), 74 (how strong the Doppler effect is), 78 and 128 (controls that follow the direction to
/// the listener), 85 and 86 (level of the bass speaker), and 34, 72, 81, 82, 93, 108, 117, 122 and the 2005 timeline detail, whose
/// meanings are unknown.
/// </summary>
public sealed class AcbParameters
{
	public static readonly AcbParameters Empty = new( Array.Empty<AcbCommand>(), null );

	public IReadOnlyList<AcbCommand> Commands { get; }

	/// <summary>Linear volume factor (146, or the base of 148; 87 to 89 in older sheets).</summary>
	public float? Volume { get; }

	/// <summary>Random volume range either way (second value of 148 and 89), 0 when unset.</summary>
	public float VolumeRandomRange { get; }

	/// <summary>Pitch in cents (5, plus the base of 60), 0 when unset.</summary>
	public int PitchCents { get; }

	/// <summary>Random pitch range either way in cents (8, plus the range of 60), 0 when unset.</summary>
	public int PitchRandomCents { get; }

	/// <summary>3D pan angle in degrees (11; -29.9 / +29.9 on stereo pairs built from two mono waves).</summary>
	public float? PanAngle { get; }

	/// <summary>16, null = unset (1). Sonic Frontiers' voice lines set 0 and have a <see cref="CentreLevel"/> instead: they come from the centre speaker only.</summary>
	public float? PanVolume { get; }

	/// <summary>83 and 84, null = unset (0).</summary>
	public float? CentreLevel { get; }

	/// <summary>70: 0 flat (also when unset), 1 placed in the world, 2 placed when the cue plays somewhere there, else flat.</summary>
	public int? PanType { get; }

	/// <summary>3D attenuation distances (68, 69); metres in HE2 units (unverified).</summary>
	public float? MinDistance { get; }
	public float? MaxDistance { get; }

	/// <summary>75, null = unset. Counted from <see cref="AcbCueSheet.FirstControl"/>; see <see cref="CuePlanVoice.DistanceControl"/>.</summary>
	public int? DistanceControl { get; }

	/// <summary>
	/// ACF category ids (65), the main one first; SxSG: bgm 0, se 1, voice 2, event 3, se_slo 4, se2 5, system_se 6, system_se1 11.
	/// Sonic Frontiers gives most cues a second, narrower one (<c>se</c> and <c>system_se</c>).
	/// </summary>
	public IReadOnlyList<int> Categories { get; }

	public IReadOnlyList<AcbBusSend> BusSends { get; }

	/// <summary>33: the layer is silent (it still counts in the cue's length).</summary>
	public bool Muted { get; }

	public AcbEnvelope Envelope { get; }

	/// <summary>43: chance in percent that the sequence or track plays at all, null = always.</summary>
	public int? PlayChance { get; }

	/// <summary>9: the synth starts this much after its noteOn.</summary>
	public int StartDelayMs { get; }

	/// <summary>120: a second start of the cue this soon after the first does nothing; a few milliseconds on most cues, so that two in one frame don't add up.</summary>
	public int RetriggerMs { get; }

	/// <summary>79: at most this many plays of <see cref="CueLimitGroup"/> (an id inside the sheet) at once; 0 = no limit.</summary>
	public int CueLimit { get; }
	public int CueLimitGroup { get; } = -1;

	/// <summary>94: how long a combo-sequential sequence waits for the next trigger before restarting at its first track (unverified).</summary>
	public int? ComboTimeMs { get; }

	/// <summary>121: the authoring tool's maximum-pitch hint (sum of pitches + 2 x random ranges + AISAC maxima). Informational; never apply it.</summary>
	public int? MaxPitchHint { get; }

	public bool IsEmpty => Commands.Count == 0;

	/// <param name="strings">The sheet's StringValueTable (bus names), or null.</param>
	public AcbParameters( IReadOnlyList<AcbCommand> commands, IReadOnlyList<string> strings )
	{
		Commands = commands;
		var categories = new List<int>();
		var sends = new List<AcbBusSend>();
		int? attack = null, attackCurve = null, hold = null, decay = null, decayCurve = null, release = null, releaseCurve = null;
		float? sustain = null, volume = null;
		foreach ( var c in commands )
		{
			switch ( c.Code )
			{
				case AcbCommandCode.Volume: volume = (volume ?? 1) * c.F32(); break;
				case AcbCommandCode.VolumeWithRandom: volume = (volume ?? 1) * c.F32(); VolumeRandomRange += c.F32( 4 ); break;
				case AcbCommandCode.VolumePercent: volume = (volume ?? 1) * c.U16() / 100f; break;
				case AcbCommandCode.VolumeRandomPercent: volume ??= 1; VolumeRandomRange += c.U16() / 100f; break;
				case AcbCommandCode.VolumeWithRandomPercent: volume = (volume ?? 1) * c.U16() / 100f; VolumeRandomRange += c.U16( 2 ) / 100f; break;
				case AcbCommandCode.Pitch: PitchCents += c.S16(); break;
				case AcbCommandCode.PitchRandom: PitchRandomCents += c.U16(); break;
				case AcbCommandCode.PitchWithRandom: PitchCents += c.S16(); PitchRandomCents += c.U16( 2 ); break;
				case AcbCommandCode.PanAngle: PanAngle = (PanAngle ?? 0) + c.S16() / 10f; break;
				case AcbCommandCode.PanVolume: PanVolume = c.U16() / 10000f; break;
				case AcbCommandCode.CentreLevel:
				case AcbCommandCode.CentreLevelTrack: CentreLevel = c.U16() / 10000f; break;
				case AcbCommandCode.PanType: PanType = c.U8(); break;
				case AcbCommandCode.MinDistance: MinDistance = c.F32(); break;
				case AcbCommandCode.MaxDistance: MaxDistance = c.F32(); break;
				case AcbCommandCode.DistanceControl: DistanceControl = c.U16() == 0xFFFF ? null : c.U16(); break;
				case AcbCommandCode.Category: for ( int at = 0; at + 4 <= c.Size; at += 4 ) categories.Add( (int)c.U32( at ) ); break;
				case AcbCommandCode.Mute: Muted |= c.U8() != 0; break;
				case AcbCommandCode.PlayChance: PlayChance = c.U8(); break;
				case AcbCommandCode.StartDelay: StartDelayMs = c.U16(); break;
				case AcbCommandCode.Retrigger: RetriggerMs = c.U16(); break;
				case AcbCommandCode.CueLimit: CueLimit = c.U16(); CueLimitGroup = c.U16( 2 ); break;
				case AcbCommandCode.MaxPitchHint: MaxPitchHint = c.S16(); break;
				case AcbCommandCode.ComboTime: ComboTimeMs = (int)c.U32(); break;
				case AcbCommandCode.BusSend:
				{
					int index = c.U16();
					string bus = strings != null && index < strings.Count ? strings[index] : null;
					sends.Add( new AcbBusSend( index, bus, c.U16( 2 ) / 10000f ) );
					break;
				}
				case AcbCommandCode.EnvelopeAttack: attack = c.U16(); attackCurve = c.U16( 2 ); break;
				case AcbCommandCode.EnvelopeHold: hold = (int)c.U32(); break;
				case AcbCommandCode.EnvelopeDecay: decay = c.U16(); decayCurve = c.U16( 2 ); break;
				case AcbCommandCode.EnvelopeSustain: sustain = c.U16() / 10000f; break;
				case AcbCommandCode.EnvelopeRelease: release = c.U16(); releaseCurve = c.U16( 2 ); break;
			}
		}
		Volume = volume;
		Categories = categories.Count > 0 ? categories : Array.Empty<int>();
		BusSends = sends.Count > 0 ? sends : Array.Empty<AcbBusSend>();
		if ( attack != null || hold != null || decay != null || sustain != null || release != null )
		{
			Envelope = new AcbEnvelope
			{
				AttackMs = attack, AttackCurve = attackCurve, HoldMs = hold, DecayMs = decay, DecayCurve = decayCurve,
				SustainLevel = sustain, ReleaseMs = release, ReleaseCurve = releaseCurve,
			};
		}
	}

	public override string ToString() => AcbCommand.Format( Commands );
}
