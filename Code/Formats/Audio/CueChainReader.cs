namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;

/// <summary>Interleaved 16-bit samples a little at a time, from one wave (<see cref="HcaPcmReader"/>) or from several in a row (<see cref="CueChainReader"/>).</summary>
public interface IPcmReader
{
	int Channels { get; }
	int SampleRate { get; }

	/// <summary>Sample frames in all.</summary>
	int SampleCount { get; }

	/// <summary>Loop in sample frames, end exclusive; -1 without one.</summary>
	bool Loops { get; }
	int LoopStart { get; }
	int LoopEnd { get; }

	/// <summary>Moves the read position (sample frames).</summary>
	void Seek( int sampleFrame );

	/// <summary>Fills <paramref name="output"/>, stopping at <paramref name="end"/> (-1 = the last sample); returns the sample frames written, 0 at the end.</summary>
	int Read( Span<short> output, int end = -1 );
}

/// <summary>
/// Waves that follow each other on the exact sample, read as if they were one: the intro and the loop of music made of
/// blocks (see <see cref="AcbBlock"/>). When the last one is endless, the whole of it is the loop.
/// </summary>
public sealed class CueChainReader : IPcmReader
{
	readonly IReadOnlyList<HcaPcmReader> waves;
	readonly int[] starts;

	public int Channels => waves[0].Channels;
	public int SampleRate => waves[0].SampleRate;
	public int SampleCount => starts[^1];
	public bool Loops { get; }
	public int LoopStart => Loops ? starts[^2] : -1;
	public int LoopEnd => Loops ? SampleCount : -1;
	public int Position { get; private set; }

	public CueChainReader( IReadOnlyList<HcaPcmReader> waves, bool loops )
	{
		this.waves = waves;
		Loops = loops;
		starts = new int[waves.Count + 1];
		for ( int i = 0; i < waves.Count; i++ )
		{
			if ( waves[i].Channels != Channels || waves[i].SampleRate != SampleRate ) throw new ArgumentException( "Chained waves need the same channels and sample rate." );
			starts[i + 1] = starts[i] + waves[i].SampleCount;
		}
	}

	public void Seek( int sampleFrame ) => Position = Math.Clamp( sampleFrame, 0, SampleCount );

	public int Read( Span<short> output, int end = -1 )
	{
		int stop = end < 0 ? SampleCount : Math.Min( end, SampleCount ), done = 0;
		for ( int i = 0; i < waves.Count; i++ )
		{
			int last = Math.Min( stop, starts[i + 1] );
			if ( Position < starts[i] || Position >= last ) continue;
			if ( waves[i].Position != Position - starts[i] ) waves[i].Seek( Position - starts[i] );
			int got = waves[i].Read( output[(done * Channels)..], last - starts[i] );
			done += got;
			Position += got;
			if ( Position < last ) break; // the output is full
		}
		return done;
	}
}
