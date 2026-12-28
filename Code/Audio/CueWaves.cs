using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// The decoded waves of cues that have played. The engine keeps every sound file it is given until it closes, so each wave
/// is made once, and long ones are streamed instead (<see cref="CueStream"/>).
/// </summary>
static class CueWaves
{
	static readonly Dictionary<string, Task<SoundFile>> files = new();

	/// <summary>The game streams these from disk too: music, cutscene sound, long lines.</summary>
	public static bool IsStreamed( CuePlanVoice voice ) => voice.Streaming != AcbStreaming.Memory;

	/// <summary>A mono wave set to one side (the halves of a stereo recording); the pan is baked in.</summary>
	public static bool IsPanned( CuePlanVoice voice ) => voice.Channels == 1 && voice.PanAngle != 0;

	/// <summary>The sound file of a voice's wave. Main thread only.</summary>
	public static Task<SoundFile> Get( He2Mount mount, CuePlanVoice voice )
	{
		// The sheet's path: two sheets may share a file name
		var name = $"he2/{mount.Ident}/{voice.Sheet.Path}/{voice.WaveformIndex}";
		if ( IsPanned( voice ) ) name += $"/{MathF.Round( voice.PanAngle * 10 )}";
		if ( files.TryGetValue( name, out var task ) && !task.IsFaulted && !task.IsCanceled ) return task;
		return files[name] = Load( name, voice, mount.Sounds.Key );
	}

	static async Task<SoundFile> Load( string name, CuePlanVoice voice, ulong key )
	{
		HcaAudio wave = null;
		var pcm = await GameTask.RunInThreadAsync( () =>
		{
			wave = voice.Sheet.DecodeWaveform( voice.WaveformIndex, key, stopAtLoopEnd: true );
			if ( wave.Channels == 1 && !IsPanned( voice ) || wave.Channels == 2 ) return wave.ToPcm16Bytes();
			return new CueClip { Samples = wave.Channels == 1 ? CuePan.Place( wave.Samples, voice.PanAngle ) : CuePan.ToStereo( wave.Samples, wave.Channels ) }.ToBytes();
		} );
		await GameTask.MainThread();
		return CueSounds.Create( name, pcm, wave.Channels > 1 || IsPanned( voice ) ? 2 : 1, wave.SampleRate, wave.Loops ? wave.LoopStart : -1, wave.Loops ? wave.LoopEnd : 0 );
	}

	public static void Clear() => files.Clear();
}

/// <summary>
/// A long wave played from its encoded bytes: a worker decodes a little ahead of the engine, and goes back to the loop's
/// start on the exact sample. Holds the encoded file in memory (a tenth of the PCM), nothing is left when it ends.
/// </summary>
sealed class CueStream
{
	/// <summary>Seconds kept decoded ahead. Decoding doesn't wait for frames, so this only has to cover a busy machine.</summary>
	const float Buffer = 0.75f;

	readonly HcaPcmReader reader;
	readonly int channels;
	SoundStream stream;
	SoundHandle handle;
	bool closed, done;

	CueStream( HcaPcmReader reader )
	{
		this.reader = reader;
		channels = Math.Min( reader.Channels, 2 );
	}

	public static async Task<CueStream> Open( CuePlanVoice voice, ulong key )
	{
		short[] first = null;
		var stream = await GameTask.RunInThreadAsync( () =>
		{
			var reader = new HcaPcmReader( voice.Sheet.ReadWaveform( voice.WaveformIndex ), key, voice.Sheet.SubkeyOf( voice.WaveformIndex ) );
			if ( voice.SeekMs > 0 ) reader.Seek( (int)(voice.SeekMs / 1000.0 * reader.SampleRate) );
			var s = new CueStream( reader );
			first = s.Decode( (int)(reader.SampleRate * Buffer) );
			return s;
		} );
		await GameTask.MainThread();
		stream.stream = new SoundStream( stream.reader.SampleRate, stream.channels );
		stream.stream.WriteData( first );
		return stream;
	}

	/// <summary>The next frames, going round the loop; shorter at the wave's end.</summary>
	short[] Decode( int frames )
	{
		var output = new short[frames * channels];
		var raw = reader.Channels > 2 ? new short[4096 * reader.Channels] : null;
		int at = 0;
		while ( at < frames )
		{
			int end = reader.Loops ? reader.LoopEnd : -1, got;
			if ( raw is null ) got = reader.Read( output.AsSpan( at * channels ), end );
			else
			{
				got = reader.Read( raw.AsSpan( 0, Math.Min( 4096, frames - at ) * reader.Channels ), end );
				CuePan.FoldInto( raw, reader.Channels, output.AsSpan( at * channels ), got );
			}
			at += got;
			if ( got > 0 ) continue;
			if ( !reader.Loops ) { done = true; break; }
			reader.Seek( reader.LoopStart );
		}
		return at == frames ? output : output[..(at * channels)];
	}

	public SoundHandle Play( float volume, float pitch )
	{
		handle = stream.Play( volume, pitch );
		_ = GameTask.RunInThreadAsync( Feed );
		return handle;
	}

	async Task Feed()
	{
		try
		{
			while ( !closed && !done && handle.IsValid() )
			{
				int missing = (int)(reader.SampleRate * Buffer) - stream.QueuedSampleCount;
				if ( missing >= reader.SampleRate / 50 ) stream.WriteData( Decode( missing ) );
				await GameTask.DelayRealtime( 20 );
			}
			if ( done ) stream.Close(); // the handle ends when the rest has played
			while ( !closed && handle.IsValid() ) await GameTask.DelayRealtime( 100 );
		}
		catch ( TaskCanceledException ) { }
		catch ( Exception e ) { Log.Warning( e, $"Streaming a wave failed: {e.Message}" ); }
		await GameTask.MainThread();
		stream.Dispose();
	}

	public void Close()
	{
		bool started = handle is not null;
		closed = true;
		if ( !started ) stream?.Dispose();
	}
}
