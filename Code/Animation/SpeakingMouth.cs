using System;
using HedgehogEngine2.Formats.Animation;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>Lays the mouth of one clip over the pose of all others, so that someone can speak in the middle of anything.</summary>
sealed class SpeakingMouth( MotionLibrary library, MotionSource source )
{
	/// <summary>Seconds it takes to open and to close.</summary>
	const float Fade = 0.12f;

	readonly int[] bones = Bones( source.Rig.Skeleton );
	MotionClip clip;
	AnimationSampler sampler;
	BoneTransform[] tracks;
	float from, to, at, share;

	static int[] Bones( SkeletonPxd body )
	{
		var found = new List<int>();
		for ( int i = 0; i < body.BoneCount; i++ ) if ( body.Names[i].StartsWith( "Mouth" ) || found.Contains( body.Parents[i] ) ) found.Add( i );
		return found.ToArray();
	}

	/// <summary>Changes a pose. The clip goes round and round; with no name the mouth goes back to the pose's own. Any thread.</summary>
	public void Apply( string name, float seconds, BoneTransform[] pose )
	{
		bool speaks = !string.IsNullOrEmpty( name );
		if ( speaks && library.Clip( source, name ) is { File: { } file } found && found != clip )
		{
			(clip, sampler, tracks) = (found, new AnimationSampler( file ), new BoneTransform[file.TrackCount]);
			(from, to) = Speaking();
		}
		if ( sampler is null ) return;
		if ( share <= 0 ) at = from;
		share = share.Approach( speaks ? 1 : 0, seconds / Fade );
		if ( share <= 0 ) return;
		at += seconds;
		if ( at > to ) at = from + (at - from) % MathF.Max( to - from, 0.01f );
		sampler.Sample( at, tracks );
		foreach ( int i in bones )
			if ( TrackOf( i ) is >= 0 and var track ) pose[i] = Pose.Lerp( pose[i], tracks[track], share );
	}

	int TrackOf( int bone ) => clip.TrackOfBone is { } of ? of[bone] : bone;

	/// <summary>The seconds of the clip in which the mouth is open: in some it says a word or two in the middle.</summary>
	(float, float) Speaking()
	{
		const float Step = 1 / 30f;
		sampler.Sample( 0, tracks );
		var used = bones.Select( TrackOf ).Where( t => t >= 0 ).ToArray();
		var closed = used.Select( t => tracks[t].Rotation ).ToArray();
		var open = new List<float>();
		for ( float t = 0; t <= clip.File.Duration; t += Step )
		{
			sampler.Sample( t, tracks );
			open.Add( used.Select( ( track, i ) => 1 - MathF.Abs( System.Numerics.Quaternion.Dot( tracks[track].Rotation, closed[i] ) ) ).DefaultIfEmpty().Max() );
		}
		// This grows with the square of the angle: a third as wide as at the widest.
		float enough = open.Max() / 9;
		int first = open.FindIndex( o => o >= enough ), last = open.FindLastIndex( o => o >= enough );
		return last > first ? (first * Step, last * Step) : (0, clip.File.Duration);
	}
}
