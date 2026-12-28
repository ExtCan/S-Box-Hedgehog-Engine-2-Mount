namespace HedgehogEngine2;

// Usings after the namespace line, so that vectors and quaternions are those of System.Numerics.
using System;
using System.IO;
using System.Numerics;
using HedgehogEngine2.Formats.Animation;
using HedgehogEngine2.Formats.AnimGraph;

/// <summary>
/// Puts a clip that was made on one character's body onto another's. A clip holds where each bone sits on its parent, so on
/// a body with other proportions it pulls face, quills and feet out of shape. Here arms, legs, spine and fingers point where
/// they point in the clip; the head with everything on it and the feet are turned by as much as the clip turns them from how
/// they are at rest; every bone keeps its own length, and the hips are as high as the legs carry them.
/// </summary>
sealed class ClipFitter
{
	readonly SkeletonPxd from, to;
	readonly int[] trackOf; // for each bone of the body it was made on, the clip's track
	readonly int[] twin;    // for each bone of the body it is for, the one of that name on the other
	readonly Quaternion[] turn; // what brings the twin's axes to the bone's own
	readonly int hips;
	readonly (int Here, int There, float Height, float HeightThere)[] feet;
	readonly float legs; // length of these legs for a metre of the others

	/// <param name="tracks">The skeleton the clip is named after: it says which bone each track is.</param>
	/// <param name="madeOn">The body the clip was made on.</param>
	/// <param name="rig">The body it is for.</param>
	public ClipFitter( SkeletonPxd tracks, SkeletonPxd madeOn, MotionRig rig )
	{
		(from, to) = (madeOn, rig.Skeleton);
		trackOf = Array.ConvertAll( from.Names, tracks.IndexOf );
		twin = Array.ConvertAll( to.Names, from.IndexOf );
		BoneTransform[] there = from.ModelBindPose(), here = to.ModelBindPose();
		var ownShape = rig.Subtrees( ["Head", "Foot_L", "Foot_R", "Socks_L", "Socks_R"] );
		turn = new Quaternion[to.BoneCount];
		for ( int i = 0; i < turn.Length; i++ )
			turn[i] = twin[i] >= 0 && ownShape[i] ? Quaternion.Conjugate( there[twin[i]].Rotation ) * here[i].Rotation : Quaternion.Identity;
		hips = to.IndexOf( "Hips" );
		feet = [.. new[] { "Foot_L", "Foot_R" }.Select( n => (Here: to.IndexOf( n ), There: from.IndexOf( n )) ).Where( f => f.Here >= 0 && f.There >= 0 )
			.Select( f => (f.Here, f.There, here[f.Here].Position.Y, there[f.There].Position.Y) )];
		static float Leg( SkeletonPxd s ) => s.IndexOf( "Calf_L" ) is int calf and >= 0 && s.IndexOf( "Foot_L" ) is int foot and >= 0 ? s.BindPose[calf].Position.Length() + s.BindPose[foot].Position.Length() : 1;
		legs = Leg( to ) / Leg( from );
	}

	/// <summary>True when two bodies are alike in every bone they share: clips fit both as they are.</summary>
	public static bool Alike( SkeletonPxd a, SkeletonPxd b )
	{
		for ( int i = 0; i < a.BoneCount; i++ )
		{
			if ( b.IndexOf( a.Names[i] ) is not (int j and >= 0) ) continue;
			var (p, q) = (a.BindPose[i], b.BindPose[j]);
			if ( Vector3.Distance( p.Position, q.Position ) > 0.003f || MathF.Abs( Quaternion.Dot( p.Rotation, q.Rotation ) ) < 0.9999f ) return false;
		}
		return true;
	}

	/// <summary>The clip for the other body. Takes some milliseconds.</summary>
	public AnimationPxd Fit( AnimationPxd clip )
	{
		var sampler = new AnimationSampler( clip );
		var read = new BoneTransform[clip.TrackCount];
		var local = new BoneTransform[from.BoneCount];
		var there = new BoneTransform[from.BoneCount];
		var here = new BoneTransform[to.BoneCount];
		var frames = new BoneTransform[clip.FrameCount][];
		var travel = clip.HasRootMotion ? new BoneTransform[clip.FrameCount][] : null;
		for ( int f = 0; f < frames.Length; f++ )
		{
			float at = clip.SampleRate > 0 ? f / clip.SampleRate : 0;
			sampler.Sample( at, read );
			for ( int i = 0; i < local.Length; i++ ) local[i] = trackOf[i] >= 0 && trackOf[i] < read.Length ? read[trackOf[i]] : from.BindPose[i];
			Pose.LocalToModel( from.Parents, local, there );
			frames[f] = Dress( local, there, here );
			if ( travel is null ) continue;
			var root = sampler.SampleRoot( at );
			travel[f] = [new BoneTransform( root.Position * legs, root.Rotation, root.Scale )];
		}
		return Write( clip, frames, travel );
	}

	/// <summary>One pose of the other body on this one, each bone relative to its parent.</summary>
	BoneTransform[] Dress( BoneTransform[] local, BoneTransform[] there, BoneTransform[] here )
	{
		var result = new BoneTransform[here.Length];
		for ( int i = 0; i < here.Length; i++ )
		{
			int parent = to.Parents[i], other = twin[i];
			var on = parent < 0 ? BoneTransform.Identity : here[parent];
			var rest = to.BindPose[i];
			var place = on.Position + Vector3.Transform( rest.Position, on.Rotation );
			var rotation = on.Rotation * rest.Rotation;
			var scale = rest.Scale;
			if ( other >= 0 )
			{
				// Clips also move joints apart: brows, jaws, stretched limbs.
				var shift = local[other].Position - from.BindPose[other].Position;
				if ( from.Parents[other] is int p and >= 0 ) shift = Vector3.Transform( shift, there[p].Rotation );
				place += i == hips ? shift * legs : shift;
				rotation = Pose.Normalize( there[other].Rotation * turn[i] );
				scale = local[other].Scale;
			}
			here[i] = new BoneTransform( place, rotation, scale );
			var back = Quaternion.Conjugate( on.Rotation );
			result[i] = new BoneTransform( Vector3.Transform( place - on.Position, back ), Pose.Normalize( back * rotation ), scale );
		}
		if ( hips < 0 || feet.Length == 0 ) return result;

		// Feet that stand still in the clip have to stand still here, and on the ground.
		var off = Vector3.Zero;
		foreach ( var (foot, other, height, heightThere) in feet )
		{
			var aim = there[other].Position * legs;
			aim.Y = height + (there[other].Position.Y - heightThere) * legs;
			off += (aim - here[foot].Position) / feet.Length;
		}
		var under = to.Parents[hips] < 0 ? Quaternion.Identity : here[to.Parents[hips]].Rotation;
		result[hips].Position += Vector3.Transform( off, Quaternion.Conjugate( under ) );
		return result;
	}

	/// <summary>Writes poses down the way the game stores clips without compression (see <see cref="AnimationPxd"/>) and reads them back.</summary>
	static AnimationPxd Write( AnimationPxd clip, BoneTransform[][] frames, BoneTransform[][] travel )
	{
		const int Payload = 0x40, Tables = 0x38, TrackSize = 72;
		int tracks = frames[0].Length, keysAt = Tables + (tracks + 1) * TrackSize;
		using var table = new MemoryStream();
		using var keys = new MemoryStream();
		using var t = new BinaryWriter( table );
		using var k = new BinaryWriter( keys );

		// A value that never changes takes one key.
		void Channel( Func<int, Vector4> value )
		{
			int count = 1;
			for ( int f = 1; f < frames.Length && count == 1; f++ ) if ( Vector4.DistanceSquared( value( f ), value( 0 ) ) > 1e-12f ) count = frames.Length;
			t.Write( (long)count );
			t.Write( keysAt + keys.Position );
			for ( int f = 0; f < count; f++ ) k.Write( (ushort)f );
			t.Write( keysAt + keys.Position );
			for ( int f = 0; f < count; f++ )
			{
				var v = value( f );
				k.Write( v.X );
				k.Write( v.Y );
				k.Write( v.Z );
				k.Write( v.W );
			}
		}
		void Track( BoneTransform[][] poses, int i )
		{
			Channel( f => new Vector4( poses[f][i].Position, 0 ) );
			Channel( f => new Vector4( poses[f][i].Rotation.X, poses[f][i].Rotation.Y, poses[f][i].Rotation.Z, poses[f][i].Rotation.W ) );
			Channel( f => new Vector4( poses[f][i].Scale, 0 ) );
		}
		for ( int i = 0; i < tracks; i++ ) Track( frames, i );
		if ( travel is not null ) Track( travel, 0 );
		else t.Write( new byte[TrackSize] );
		t.Flush();
		k.Flush();

		using var file = new MemoryStream();
		using var w = new BinaryWriter( file );
		void Text( string s ) { foreach ( char c in s ) w.Write( (byte)c ); }
		Text( "BINA210L" );
		w.Write( (long)(Payload + keysAt + keys.Length) );
		Text( "DATA" );
		w.Write( new byte[0x10] ); // no names and no list of pointers behind the data
		w.Write( (long)(Payload - 0x28) );
		w.Write( new byte[Payload - file.Position] );
		Text( "NAXP" );
		w.Write( AnimationPxd.SupportedVersion );
		w.Write( (long)clip.Flags ); // with type 0: not compressed
		w.Write( 0x18L );
		w.Write( clip.Duration );
		w.Write( clip.FrameCount );
		w.Write( (long)tracks );
		w.Write( (long)Tables );
		w.Write( travel is null ? 0L : Tables + tracks * TrackSize );
		w.Write( table.ToArray() );
		w.Write( keys.ToArray() );
		w.Flush();
		return AnimationPxd.Read( file.ToArray(), false );
	}
}
