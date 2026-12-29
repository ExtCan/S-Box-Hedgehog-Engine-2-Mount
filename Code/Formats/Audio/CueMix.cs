namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;

/// <summary>16-bit PCM ready for an audio engine. A looping clip plays to <see cref="LoopEnd"/>, then goes on from <see cref="LoopStart"/>.</summary>
public sealed class CueClip
{
	public short[] Samples { get; internal set; }
	public int Channels { get; internal set; }
	public int SampleRate { get; internal set; }

	/// <summary>Sample frames; LoopStart is -1 when the clip doesn't loop.</summary>
	public int LoopStart { get; internal set; } = -1;
	public int LoopEnd { get; internal set; }

	/// <summary>True when the samples are the decoded wave itself; false when they were mixed, resampled or downmixed.</summary>
	public bool Exact { get; internal set; }

	public int SampleCount => Samples.Length / Channels;
	public double Duration => (double)SampleCount / SampleRate;
	public bool Loops => LoopStart >= 0;

	/// <summary>The samples as little-endian bytes.</summary>
	public byte[] ToBytes()
	{
		var bytes = new byte[Samples.Length * 2];
		for ( int i = 0; i < Samples.Length; i++ )
		{
			bytes[i * 2] = (byte)Samples[i];
			bytes[i * 2 + 1] = (byte)(Samples[i] >> 8);
		}
		return bytes;
	}
}

/// <summary>Speaker gains of the game's sound runtime on a stereo output (left at -30 degrees, right at +30).</summary>
public static class CuePan
{
	/// <summary>
	/// Gains of a mono wave at an angle (command 11; negative = left): constant power between the two speakers it lies
	/// between, going round the back outside +-30 degrees. Straight ahead is -3 dB on each.
	/// </summary>
	public static (float Left, float Right) Mono( float degrees )
	{
		degrees %= 360;
		if ( degrees < -30 ) degrees += 360;
		// 0 at the left speaker, 1 at the right one, then back to the left one behind the listener.
		float t = degrees <= 30 ? (degrees + 30) / 60 : 1 + (degrees - 30) / 300;
		return (MathF.Abs( MathF.Cos( t * MathF.PI / 2 ) ), MathF.Abs( MathF.Sin( t * MathF.PI / 2 ) ));
	}

	/// <summary>
	/// Folds more than two channels down to left and right: the centre and the surrounds at -3 dB, no LFE. The order is
	/// the HCA one: L R C LFE Ls Rs (5.1), L R C Ls Rs (5.0), L R Ls Rs (4.0), L R C (3.0).
	/// </summary>
	public static (float Left, float Right) Fold( int channel, int channels )
	{
		const float Side = 0.70710678f;
		if ( channel == 0 ) return (1, 0);
		if ( channel == 1 ) return (0, 1);
		bool centre = channels is 3 or 5 or 6 or 8;
		if ( centre && channel == 2 ) return (Side, Side);
		if ( channels is 6 or 8 && channel == 3 ) return (0, 0);
		int surround = channel - (channels is 6 or 8 ? 4 : centre ? 3 : 2);
		return surround % 2 == 0 ? (Side, 0) : (0, Side);
	}

	/// <summary>A mono wave at an angle, as interleaved stereo.</summary>
	public static short[] Place( short[] mono, float degrees )
	{
		var (left, right) = Mono( degrees );
		var stereo = new short[mono.Length * 2];
		for ( int i = 0; i < mono.Length; i++ )
		{
			stereo[i * 2] = CueMix.ToPcm( mono[i] * left );
			stereo[i * 2 + 1] = CueMix.ToPcm( mono[i] * right );
		}
		return stereo;
	}

	/// <summary>Interleaved samples of any channel count as interleaved stereo; one and two channels come back untouched.</summary>
	public static short[] ToStereo( short[] samples, int channels )
	{
		if ( channels <= 2 ) return samples;
		int frames = samples.Length / channels;
		var stereo = new short[frames * 2];
		FoldInto( samples, channels, stereo, frames );
		return stereo;
	}

	/// <summary>The same for a block of a stream; <paramref name="stereo"/> needs room for two samples a frame.</summary>
	public static void FoldInto( ReadOnlySpan<short> samples, int channels, Span<short> stereo, int frames )
	{
		Span<float> left = stackalloc float[channels], right = stackalloc float[channels];
		for ( int c = 0; c < channels; c++ ) (left[c], right[c]) = Fold( c, channels );
		for ( int i = 0; i < frames; i++ )
		{
			float l = 0, r = 0;
			for ( int c = 0; c < channels; c++ )
			{
				float s = samples[i * channels + c];
				l += s * left[c];
				r += s * right[c];
			}
			stereo[i * 2] = CueMix.ToPcm( l );
			stereo[i * 2 + 1] = CueMix.ToPcm( r );
		}
	}
}

/// <summary>
/// Renders a cue to one PCM clip, for places that want a plain sound file. One voice keeps its decoded samples and loop
/// points; layers are mixed with their relative volumes, start times and pans. The cue's overall volume is left out (a
/// clip is as loud as its loudest layer), and so are random volume and pitch: those belong to one play, see <see cref="CuePlan"/>.
/// Fades over time are in it, glides of the pitch are not.
/// </summary>
public static class CueMix
{
	/// <summary>How many different clips a cue has: the choices of its largest random or sequential node.</summary>
	public static int VariantCount( CuePlan plan ) => plan.Root == null ? 0 : Choices( plan.Root );

	static int Choices( CuePlanNode node )
	{
		if ( node is not CuePlanSequence s ) return 1;
		int most = s.Type == AcbSequenceType.Polyphonic ? 1 : s.Tracks.Count;
		foreach ( var t in s.Tracks )
			foreach ( var item in t.Items )
				most = Math.Max( most, Choices( item ) );
		return most;
	}

	/// <summary>The audible voices of one variant: every choice node takes track <paramref name="variant"/> (wrapped).</summary>
	public static List<CuePlanVoice> Voices( CuePlan plan, int variant )
	{
		var list = new List<CuePlanVoice>();
		if ( plan.Root != null ) Collect( plan.Root, variant, list );
		return list;
	}

	static void Collect( CuePlanNode node, int variant, List<CuePlanVoice> list )
	{
		if ( node is CuePlanVoice v )
		{
			if ( !v.Muted && v.Gain > 0 ) list.Add( v );
			return;
		}
		if ( node is not CuePlanSequence s || s.Tracks.Count == 0 ) return;
		if ( s.Type != AcbSequenceType.Polyphonic )
		{
			foreach ( var item in s.Tracks[variant % s.Tracks.Count].Items ) Collect( item, variant, list );
			return;
		}
		foreach ( var t in s.Tracks )
			foreach ( var item in t.Items )
				Collect( item, variant, list );
	}

	/// <summary>The clip of one variant, or null when nothing of it can be heard. Slow for music: call it on a worker.</summary>
	public static CueClip Render( CuePlan plan, int variant = 0, ulong key = 0 )
	{
		var voices = Voices( plan, variant );
		if ( voices.Count == 0 ) return null;
		if ( voices.Count == 1 && Simple( voices[0] ) ) return Single( voices[0], key );
		return Mix( voices, key );
	}

	static bool Simple( CuePlanVoice v ) => v.StartMs == 0 && v.SeekMs == 0 && v.StopAtMs < 0 && v.RepeatPeriodMs == 0
		&& (v.PanAngle == 0 || v.Channels > 1) && v.SampleRate * v.PitchRatio < 100000 && !Fades( v );

	static bool Fades( CuePlanVoice v )
	{
		foreach ( var t in v.Timed )
			foreach ( var g in t.Aisac.Graphs )
				if ( g.Type == AcbGraph.TypeVolume ) return true;
		return false;
	}

	/// <summary>When the last fade of a voice is over, in milliseconds after it starts. Those of an endless block go round with it.</summary>
	static double FadedMs( CuePlanVoice v )
	{
		double end = 0;
		foreach ( var t in v.Timed )
			foreach ( var g in t.Aisac.Graphs )
				if ( g.Type == AcbGraph.TypeVolume && g.Controls.Count > 0 && !t.Repeats ) end = Math.Max( end, t.StartMs + Math.Min( g.Controls[^1], t.LengthMs ) - v.StartMs );
		return end;
	}

	static CueClip Single( CuePlanVoice v, ulong key )
	{
		var wave = v.Decode( key, stopAtLoopEnd: true );
		return new CueClip
		{
			Samples = CuePan.ToStereo( wave.Samples, wave.Channels ),
			Channels = Math.Min( wave.Channels, 2 ),
			SampleRate = (int)MathF.Round( wave.SampleRate * v.PitchRatio ),
			LoopStart = wave.Loops ? wave.LoopStart : -1,
			LoopEnd = wave.Loops ? wave.LoopEnd : 0,
			Exact = wave.Channels <= 2,
		};
	}

	/// <summary>One voice of a mix, in output samples.</summary>
	sealed class Layer
	{
		public CuePlanVoice Voice;
		public short[] Samples;
		public int Channels, Frames, LoopStart, LoopEnd;
		public bool Loops;
		public double Step;         // source frames per output frame
		public double Seek;         // source frame the voice starts at
		public double Start, Stop;  // output frames; Stop = infinity when nothing ends it
		public double Period;       // output frames between repeats, 0 = none
		public double Fade;         // output frames until the envelope and the fades stay put
		public bool Fades;
		public int Repeats;         // extra plays, -1 = endless
		public float Left, Right;
		public double Length => Loops ? double.PositiveInfinity : (Frames - Seek) / Step;
		public bool Endless => double.IsPositiveInfinity( Stop ) && (Loops || Repeats < 0);
		public double End => Math.Min( Stop, Start + Period * Math.Max( Repeats, 0 ) + Length );

		/// <summary>From where on the layer repeats itself exactly every <see cref="LoopLength"/>.</summary>
		public double Settled => Start + Math.Max( Fade, Loops ? Math.Max( 0, LoopStart - Seek ) / Step : Length );
		public double LoopLength => Loops ? (LoopEnd - LoopStart) / Step : Period;
	}

	static CueClip Mix( List<CuePlanVoice> voices, ulong key )
	{
		int rate = 0;
		float loudest = 0;
		foreach ( var v in voices )
		{
			rate = Math.Max( rate, v.SampleRate );
			loudest = Math.Max( loudest, v.Gain );
		}

		var layers = new List<Layer>();
		bool stereo = false, endless = false;
		foreach ( var v in voices )
		{
			var wave = v.Decode( key, stopAtLoopEnd: true );
			var (left, right) = wave.Channels == 1 ? CuePan.Mono( v.PanAngle ) : (1f, 1f);
			float gain = v.Gain / loudest;
			var layer = new Layer
			{
				Voice = v,
				Samples = CuePan.ToStereo( wave.Samples, wave.Channels ),
				Channels = Math.Min( wave.Channels, 2 ),
				Frames = wave.SampleCount,
				Loops = wave.Loops,
				LoopStart = wave.LoopStart,
				LoopEnd = wave.LoopEnd,
				Step = wave.SampleRate * (double)v.PitchRatio / rate,
				Seek = v.SeekMs / 1000.0 * wave.SampleRate,
				Start = v.StartMs / 1000.0 * rate,
				Stop = v.StopAtMs >= 0 ? v.StopAtMs / 1000.0 * rate : double.PositiveInfinity,
				Period = v.RepeatPeriodMs / 1000.0 * rate,
				Fade = Math.Max( wave.Loops ? v.Envelope?.SettleMs ?? 0 : 0, FadedMs( v ) ) / 1000.0 * rate,
				Fades = Fades( v ),
				Repeats = v.RepeatPeriodMs > 0 ? v.RepeatCount : 0,
				Left = left * gain,
				Right = right * gain,
			};
			layers.Add( layer );
			stereo |= wave.Channels > 1 || v.PanAngle != 0;
			endless |= layer.Endless;
		}
		if ( !stereo ) foreach ( var l in layers ) l.Left = l.Right = l.Voice.Gain / loudest; // a mono clip has no speakers yet

		// An endless mix repeats the longest loop, once everything that plays only once is over. Shorter loops that don't
		// fit into it a whole number of times are blended over the seam.
		int seam = rate / 20, loopStart = -1, total;
		double loop = 0;
		if ( endless )
		{
			double settled = 0;
			foreach ( var l in layers )
			{
				settled = Math.Max( settled, l.Endless ? l.Settled : l.End );
				if ( l.Endless ) loop = Math.Max( loop, l.LoopLength );
			}
			loop = Math.Round( loop );
			seam = (int)Math.Min( seam, loop / 4 );
			loopStart = (int)Math.Ceiling( settled );
			foreach ( var l in layers ) if ( !Fits( l, loop ) ) { loopStart += seam; break; }
			total = loopStart + (int)loop;
		}
		else
		{
			double end = 0;
			foreach ( var l in layers ) end = Math.Max( end, l.End );
			total = (int)Math.Ceiling( end );
		}

		int channels = stereo ? 2 : 1;
		var mix = new float[(long)total * channels];
		foreach ( var l in layers )
		{
			Add( l, mix, channels, 0, total, 0, endless && !Fits( l, loop ) ? (total - seam, seam, false) : (total, 0, false) );
			if ( endless && !Fits( l, loop ) ) Add( l, mix, channels, total - seam, total, -loop, (total - seam, seam, true) );
		}

		float peak = 0;
		foreach ( float s in mix ) peak = Math.Max( peak, Math.Abs( s ) );
		float scale = peak > 32767 ? 32767 / peak : 1;
		var samples = new short[mix.Length];
		for ( int i = 0; i < mix.Length; i++ ) samples[i] = ToPcm( mix[i] * scale );
		return new CueClip { Samples = samples, Channels = channels, SampleRate = rate, LoopStart = loopStart, LoopEnd = endless ? total : 0 };
	}

	/// <summary>True when a layer is back at the same sample after one round of the mix's loop.</summary>
	static bool Fits( Layer l, double loop )
	{
		if ( !l.Endless ) return true;
		double times = loop / l.LoopLength;
		return Math.Abs( times - Math.Round( times ) ) * l.LoopLength < 0.51;
	}

	/// <summary>Adds output frames [from, to) of a layer, read <paramref name="shift"/> frames away, faded out or in over the seam.</summary>
	static void Add( Layer l, float[] mix, int channels, int from, int to, double shift, (int At, int Length, bool In) fade )
	{
		int plays = l.Repeats < 0 ? int.MaxValue : l.Repeats + 1;
		int last = (int)Math.Min( to, l.Stop - shift );
		int release = Math.Max( l.Voice.Envelope?.ReleaseMs ?? 0, 5 );
		var envelope = l.Voice.Envelope;
		double perMs = 1000 * l.Step / l.Voice.SampleRate / l.Voice.PitchRatio; // output frames to ms
		for ( int play = 0; play < plays; play++ )
		{
			double start = l.Start + play * l.Period - shift;
			if ( start >= to ) break;
			for ( int i = Math.Max( from, (int)Math.Ceiling( start ) ); i < last; i++ )
			{
				double age = i - start;
				if ( age >= l.Length ) break;
				double at = l.Seek + age * l.Step;
				if ( l.Loops && at >= l.LoopEnd ) at = l.LoopStart + (at - l.LoopStart) % (l.LoopEnd - l.LoopStart);
				float gain = envelope?.GainAt( age * perMs ) ?? 1;
				if ( l.Fades ) gain *= l.Voice.TimedAt( (i + shift) * perMs ).Volume;
				if ( !double.IsPositiveInfinity( l.Stop ) ) gain *= (float)Math.Min( 1, (l.Stop - shift - i) * perMs / release ); // ends at its stop time, not in a click
				if ( fade.Length > 0 && i >= fade.At )
				{
					float t = (i - fade.At + 0.5f) / fade.Length * MathF.PI / 2;
					gain *= fade.In ? MathF.Sin( t ) : MathF.Cos( t );
				}
				if ( channels == 1 ) mix[i] += Read( l, at, 0 ) * gain * l.Left;
				else
				{
					mix[i * 2] += Read( l, at, 0 ) * gain * l.Left;
					mix[i * 2 + 1] += Read( l, at, l.Channels - 1 ) * gain * l.Right;
				}
			}
			if ( l.Period <= 0 ) break;
		}
	}

	/// <summary>The sample at a fractional position (cubic through four neighbours; exact on whole positions).</summary>
	static float Read( Layer l, double at, int channel )
	{
		int i = (int)at;
		float t = (float)(at - i);
		float b = Sample( l, i, channel );
		if ( t < 1e-6f ) return b;
		float a = Sample( l, i - 1, channel ), c = Sample( l, i + 1, channel ), d = Sample( l, i + 2, channel );
		return b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
	}

	static float Sample( Layer l, int i, int channel )
	{
		if ( l.Loops && i >= l.LoopEnd ) i = l.LoopStart + (i - l.LoopStart) % (l.LoopEnd - l.LoopStart);
		return i < 0 || i >= l.Frames ? 0 : l.Samples[i * l.Channels + channel];
	}

	internal static short ToPcm( float s ) => (short)Math.Clamp( (int)MathF.Round( s ), short.MinValue, short.MaxValue );
}
