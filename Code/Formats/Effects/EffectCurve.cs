namespace HedgehogEngine2.Formats.Effects;

using System;
using System.Numerics;

public enum CurveInterpolation : ushort { Constant, Linear, Hermite }

/// <summary>One key. Tangents are per frame; the jitter is a random share of the value or, for colours, a random offset.</summary>
public readonly record struct CurveKey( int Frame, CurveInterpolation Interpolation, float InTangent, float OutTangent, float Value, float Jitter );

/// <summary>The keys of one component (x, y, z or r, g, b) of a curve.</summary>
public sealed class CurveTrack
{
	/// <summary>Component this track drives.</summary>
	public int Index;
	/// <summary>Non-zero when the keys carry jitter.</summary>
	public int RandomFlag;
	public CurveKey[] Keys;

	/// <summary>Value at a frame: before the first key and after the last one the curve holds.</summary>
	public float Evaluate( float frame, uint seed, bool additive )
	{
		int last = Keys.Length - 1;
		if ( last == 0 || frame <= Keys[0].Frame ) return KeyValue( 0, seed, additive );
		if ( frame >= Keys[last].Frame ) return KeyValue( last, seed, additive );

		int low = 0, high = last;
		while ( high - low > 1 )
		{
			int middle = (low + high) / 2;
			if ( Keys[middle].Frame <= frame ) low = middle;
			else high = middle;
		}

		ref readonly var left = ref Keys[low];
		float a = KeyValue( low, seed, additive );
		if ( left.Interpolation == CurveInterpolation.Constant ) return a;
		float b = KeyValue( high, seed, additive );
		float span = Keys[high].Frame - left.Frame;
		if ( span <= 0 ) return b;
		float t = (frame - left.Frame) / span;
		if ( left.Interpolation == CurveInterpolation.Linear ) return a + (b - a) * t;

		float t2 = t * t, t3 = t2 * t;
		return a * (2 * t3 - 3 * t2 + 1) + b * (3 * t2 - 2 * t3)
			+ left.OutTangent * span * (t3 - 2 * t2 + t) + Keys[high].InTangent * span * (t3 - t2);
	}

	float KeyValue( int key, uint seed, bool additive )
	{
		ref readonly var k = ref Keys[key];
		if ( k.Jitter == 0 || (RandomFlag & 1) != 0 || EffectCurve.IsPicked( k.Jitter ) ) return k.Value;
		return k.Value + (additive ? 1 : k.Value) * k.Jitter * (2 * EffectRandom.Hash( seed, (uint)key ) - 1);
	}
}

/// <summary>An animated value of a particle effect: up to four tracks keyed in frames of 1/60 second.</summary>
public sealed class EffectCurve
{
	/// <summary>Runs on the age of the emitter instead of the age of the particle.</summary>
	public bool UseEmitterTime;
	public int Unknown1;
	public int LoopType;
	/// <summary>Stretches the curve over the life of the particle.</summary>
	public bool FitToLifetime;
	public int LoopCount;
	public int FrameCount;
	public CurveTrack[] Tracks;

	/// <summary>The frame to read after this many seconds. A curve that doesn't loop holds its last frame.</summary>
	public float Frame( float seconds, float lifetime )
	{
		if ( LoopCount == 0 || FrameCount <= 0 ) return 0;
		float frame = FitToLifetime && lifetime > 0 ? seconds / lifetime * FrameCount * Math.Max( LoopCount, 1 ) : seconds * 60;
		int loop = (int)(frame / FrameCount);
		if ( LoopCount > 0 && loop >= LoopCount ) return LoopType == 1 && LoopCount % 2 == 0 ? 0 : FrameCount;
		frame -= loop * FrameCount;
		return LoopType == 1 && loop % 2 == 1 ? FrameCount - frame : frame;
	}

	/// <summary>
	/// Value of a component, or <paramref name="otherwise"/> where the curve has none. <paramref name="seed"/> picks the random
	/// share of each key; <paramref name="additive"/> says whether that share is an offset or a part of the value.
	/// </summary>
	public float Evaluate( int component, float frame, uint seed, float otherwise, bool additive = false )
	{
		foreach ( var track in Tracks )
			if ( track.Index == component ) return track.Keys.Length == 0 ? otherwise : track.Evaluate( frame, seed, additive );
		return otherwise;
	}

	/// <summary>True for the jitter (-392.15295) that marks a value as taken from the effect's list of random colours.</summary>
	public static bool IsPicked( float jitter ) => jitter < -100;
}

/// <summary>Random numbers of the effects: a stream per effect, and a hash for values that must stay the same over a particle's life.</summary>
public struct EffectRandom( uint seed )
{
	uint state = seed * 2654435761u | 1;

	public uint Bits()
	{
		state ^= state << 13;
		state ^= state >> 17;
		state ^= state << 5;
		return state;
	}

	/// <summary>0 up to but not including 1.</summary>
	public float Next() => (Bits() >> 8) * (1f / 16777216);

	/// <summary>-1 to 1.</summary>
	public float Signed() => Next() * 2 - 1;

	public Vector3 Direction()
	{
		float z = Signed(), angle = Next() * MathF.Tau, r = MathF.Sqrt( Math.Max( 0, 1 - z * z ) );
		return new Vector3( r * MathF.Cos( angle ), z, r * MathF.Sin( angle ) );
	}

	/// <summary>The same number for the same pair every time.</summary>
	public static float Hash( uint seed, uint index )
	{
		uint h = seed + index * 0x9E3779B9u;
		h = (h ^ h >> 16) * 0x85EBCA6Bu;
		h = (h ^ h >> 13) * 0xC2B2AE35u;
		return ((h ^ h >> 16) >> 8) * (1f / 16777216);
	}
}
