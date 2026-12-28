namespace HedgehogEngine2.Formats.Animation;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.IO;
using System.Numerics;

/// <summary>How an .anm.pxd stores its tracks (the header's type byte).</summary>
public enum AnimationPxdCompression : byte
{
	/// <summary>Uncompressed sparse keys per channel (6 SxSG clips).</summary>
	Raw = 0,
	/// <summary>ACL 2.0 compressed_tracks (every other clip).</summary>
	Acl = 8,
}

/// <summary>
/// A skeletal animation clip, <c>.anm.pxd</c> (ResAnimationPxd): BINA v2 payload <c>NAXP</c> ("PXAN"), version 0x200.
/// Offsets below are from the BINA data start; pointers are u64 relative to it.
/// <code>
/// 0x00 char[4] "NAXP"   0x04 u32 version 0x200   0x08 u8 flags (bit 0 = additive)   0x09 u8 type (8 ACL, 0 raw)
/// 0x10 u64 -> AnimationData (always 0x18):
///      f32 duration (s) = (frameCount - 1) / rate, i32 frameCount, u32 trackCount (= skeleton bone count), u32 0,
///      u64 -> main tracks (ACL buffer, or raw track table), u64 -> root motion tracks (0 = none)
/// </code>
/// Tracks map to skeleton bones by index (<see cref="SkeletonPxd"/>); the clip's skeleton is found by name
/// (<c>&lt;skeleton&gt;@&lt;clip&gt;.anm.pxd</c>, or the same stem for objects). Looping is not stored here (the .asm
/// says it). Rates are 60, 30 or 24 Hz.
/// <para>
/// ACL clips (<see cref="AclTransformTracks"/>) are decoded at every key. Raw clips hold per track three channels
/// <c>{u64 count, u64 -&gt; u16 frames[count], u64 -&gt; float4 values[count]}</c> (position, rotation x/y/z/w, scale;
/// 72 bytes per track); keys are sparse integer frames, interpolated linearly (rotations: shortest-arc nlerp) and
/// sampled at every integer frame; an empty channel keeps identity / zero / one.
/// </para>
/// <para>
/// Root motion (optional) is a one-track buffer of the same kind and length giving the character root's translation
/// and rotation relative to the clip start (frame 0 = identity; the main track 0 "Reference" stays identity).
/// Additive clips (flag bit 0) hold deltas: untouched bones are identity / zero / one.
/// </para>
/// Frames are local TRS in HE2 space (metres, Y-up), sample-major: <c>Frames[frame * TrackCount + track]</c>.
/// </summary>
public sealed class AnimationPxd
{
	public const string Magic = "NAXP";
	public const uint SupportedVersion = 0x200;

	public uint Version { get; }
	public byte Flags { get; }
	/// <summary>Flag bit 0: frames are deltas to add to another pose (33 SxSG clips, named *_addStb / *_addAnm).</summary>
	public bool IsAdditive => (Flags & 1) != 0;
	public AnimationPxdCompression Compression { get; }

	/// <summary>Seconds, as stored: (FrameCount - 1) / SampleRate.</summary>
	public float Duration { get; }
	public int FrameCount { get; }
	public int TrackCount { get; }

	/// <summary>Frames per second: the ACL sample rate, or (FrameCount - 1) / Duration for raw clips (rounded to an integer within 0.001).</summary>
	public float SampleRate { get; }

	public bool HasRootMotion => RootTracks != null || RawRootTrack != null;

	/// <summary>The main ACL buffer (null for raw clips). Keeps a reference to the file bytes.</summary>
	public AclTransformTracks MainTracks { get; }

	/// <summary>The root motion ACL buffer (null if none or raw).</summary>
	public AclTransformTracks RootTracks { get; }

	/// <summary>Raw clips: the key table of every track (null for ACL clips).</summary>
	public PxdRawTrack[] RawTracks { get; }

	/// <summary>Raw clips: the root motion keys (null if none).</summary>
	public PxdRawTrack RawRootTrack { get; }

	/// <summary>Decoded local transforms, <c>[frame * TrackCount + track]</c>; null until <see cref="Decode"/> ran.</summary>
	public BoneTransform[] Frames => frames;

	/// <summary>Decoded root motion per frame (scale is one), or null (no root motion, or not decoded yet).</summary>
	public BoneTransform[] RootMotion => rootMotion;

	public bool IsDecoded => frames != null;

	readonly object gate = new();
	volatile BoneTransform[] frames;
	BoneTransform[] rootMotion;

	AnimationPxd( uint version, byte flags, AnimationPxdCompression compression, float duration, int frameCount, int trackCount,
		float sampleRate, AclTransformTracks main, AclTransformTracks root, PxdRawTrack[] rawTracks, PxdRawTrack rawRoot )
	{
		Version = version;
		Flags = flags;
		Compression = compression;
		Duration = duration;
		FrameCount = frameCount;
		TrackCount = trackCount;
		SampleRate = sampleRate;
		MainTracks = main;
		RootTracks = root;
		RawTracks = rawTracks;
		RawRootTrack = rawRoot;
	}

	/// <summary>True if the bytes are a BINA file whose payload starts with "NAXP".</summary>
	public static bool IsAnimation( byte[] data ) =>
		BinaFile.IsBina( data ) && data.Length >= 0x44 && data[0x40] == 'N' && data[0x41] == 'A' && data[0x42] == 'X' && data[0x43] == 'P';

	/// <summary>
	/// Parses the header and track tables (validating ACL headers, see <see cref="AclTransformTracks.Read"/>) and, if
	/// <paramref name="decode"/>, decodes every frame. With <paramref name="decode"/> false call <see cref="Decode"/> later.
	/// </summary>
	public static AnimationPxd Read( byte[] data, bool decode = true )
	{
		var bina = BinaFile.Read( data );
		if ( bina.Magic != Magic ) throw new InvalidDataException( $"not an .anm.pxd (payload magic '{bina.Magic}')" );
		var r = bina.Reader();
		int d = bina.DataStart;
		if ( d + 0x18 > data.Length ) throw new InvalidDataException( ".anm.pxd header is truncated" );
		uint version = r.U32( d + 4 );
		if ( version != SupportedVersion ) throw new NotSupportedException( $".anm.pxd version 0x{version:X} is not supported" );
		byte flags = r.U8( d + 8 );
		byte type = r.U8( d + 9 );

		int a = Pointer( r, d + 0x10, 0x20, "animation data" );
		float duration = r.F32( a );
		int frameCount = r.I32( a + 4 );
		uint trackCount = r.U32( a + 8 );
		if ( frameCount <= 0 || trackCount == 0 || trackCount > ushort.MaxValue )
			throw new InvalidDataException( $".anm.pxd has {frameCount} frames and {trackCount} tracks" );
		long mainPointer = r.I64( a + 16 ), rootPointer = r.I64( a + 24 );
		if ( mainPointer == 0 ) throw new InvalidDataException( ".anm.pxd has no track data" );

		if ( type == (byte)AnimationPxdCompression.Acl )
		{
			var main = AclTransformTracks.Read( data, Pointer( r, a + 16, 0x54, "main ACL buffer" ) );
			if ( main.TrackCount != trackCount || main.SampleCount != frameCount )
				throw new InvalidDataException( $"ACL buffer has {main.TrackCount} tracks x {main.SampleCount} samples, header says {trackCount} x {frameCount}" );
			AclTransformTracks root = null;
			if ( rootPointer != 0 )
			{
				root = AclTransformTracks.Read( data, Pointer( r, a + 24, 0x54, "root motion ACL buffer" ) );
				if ( root.TrackCount != 1 || root.SampleCount != frameCount )
					throw new InvalidDataException( $"root motion ACL buffer has {root.TrackCount} tracks x {root.SampleCount} samples" );
			}
			var clip = new AnimationPxd( version, flags, AnimationPxdCompression.Acl, duration, frameCount, (int)trackCount,
				main.SampleRate, main, root, null, null );
			if ( decode ) clip.Decode();
			return clip;
		}

		if ( type == (byte)AnimationPxdCompression.Raw )
		{
			int table = Pointer( r, a + 16, (int)trackCount * 72, "raw track table" );
			var tracks = new PxdRawTrack[trackCount];
			for ( int t = 0; t < tracks.Length; t++ ) tracks[t] = PxdRawTrack.Read( r, table + 72 * t );
			PxdRawTrack rawRoot = rootPointer != 0 ? PxdRawTrack.Read( r, Pointer( r, a + 24, 72, "raw root motion track" ) ) : null;
			float rate = 0;
			if ( frameCount > 1 && duration > 0 )
			{
				rate = (frameCount - 1) / duration;
				float rounded = MathF.Round( rate );
				if ( MathF.Abs( rate - rounded ) < 1e-3f ) rate = rounded;
			}
			var clip = new AnimationPxd( version, flags, AnimationPxdCompression.Raw, duration, frameCount, (int)trackCount,
				rate, null, null, tracks, rawRoot );
			if ( decode ) clip.Decode();
			return clip;
		}

		throw new NotSupportedException( $".anm.pxd type {type} is not supported (8 = ACL, 0 = raw keys)" );
	}

	static int Pointer( DataReader r, int field, int size, string what )
	{
		long pointer = r.I64( field );
		long at = r.Base + pointer;
		if ( pointer <= 0 || at + size > r.Length ) throw new InvalidDataException( $".anm.pxd {what} pointer 0x{pointer:X} is outside the file" );
		return (int)at;
	}

	/// <summary>Decodes every frame (and the root motion) once; later calls return at once. Thread-safe.</summary>
	public void Decode()
	{
		if ( frames != null ) return;
		lock ( gate )
		{
			if ( frames != null ) return;
			BoneTransform[] main, root = null;
			if ( MainTracks != null )
			{
				main = MainTracks.Decode();
				if ( RootTracks != null ) root = RootTracks.Decode();
			}
			else
			{
				main = new BoneTransform[(long)FrameCount * TrackCount];
				for ( int t = 0; t < RawTracks.Length; t++ )
					for ( int f = 0; f < FrameCount; f++ ) main[f * TrackCount + t] = RawTracks[t].Sample( f );
				if ( RawRootTrack != null )
				{
					root = new BoneTransform[FrameCount];
					for ( int f = 0; f < FrameCount; f++ ) root[f] = RawRootTrack.Sample( f );
				}
			}
			rootMotion = root;
			frames = main;
		}
	}

	/// <summary>Drops the decoded arrays (the clip can be decoded again).</summary>
	public void ReleaseFrames()
	{
		lock ( gate )
		{
			frames = null;
			rootMotion = null;
		}
	}

	/// <summary>The local transform of one track at one key frame (decodes on first use).</summary>
	public BoneTransform GetLocal( int frame, int track )
	{
		Decode();
		if ( (uint)frame >= (uint)FrameCount || (uint)track >= (uint)TrackCount ) throw new ArgumentOutOfRangeException( nameof( frame ) );
		return frames[frame * TrackCount + track];
	}

	/// <summary>All tracks of one key frame (decodes on first use).</summary>
	public ReadOnlySpan<BoneTransform> GetFrame( int frame )
	{
		Decode();
		if ( (uint)frame >= (uint)FrameCount ) throw new ArgumentOutOfRangeException( nameof( frame ) );
		return frames.AsSpan( frame * TrackCount, TrackCount );
	}

	/// <summary>
	/// The key frames around <paramref name="seconds"/> (clamped to [0, Duration]) and the blend factor between them,
	/// as ACL computes them: position = time * rate, frame0 = floor, frame1 = frame0 + 1 (clamped to the last frame).
	/// </summary>
	public void FindFrames( float seconds, out int frame0, out int frame1, out float alpha )
	{
		float position = SampleRate > 0 ? Math.Clamp( seconds, 0, Duration ) * SampleRate : 0;
		frame0 = Math.Min( (int)position, FrameCount - 1 );
		frame1 = Math.Min( frame0 + 1, FrameCount - 1 );
		alpha = frame1 > frame0 ? Math.Clamp( position - frame0, 0, 1 ) : 0;
	}

	/// <summary>
	/// The pose at any time (seconds, clamped to the clip), blending the two nearest key frames like ACL (vectors linear,
	/// rotations shortest-arc nlerp). <paramref name="pose"/> receives <see cref="TrackCount"/> local transforms.
	/// </summary>
	public void Sample( float seconds, Span<BoneTransform> pose )
	{
		Decode();
		if ( pose.Length < TrackCount ) throw new ArgumentException( "pose span is shorter than the track count" );
		FindFrames( seconds, out int f0, out int f1, out float alpha );
		int a = f0 * TrackCount, b = f1 * TrackCount;
		for ( int t = 0; t < TrackCount; t++ )
			pose[t] = alpha > 0 ? Pose.Lerp( frames[a + t], frames[b + t], alpha ) : frames[a + t];
	}

	/// <summary>The root motion at any time (relative to the clip start), or identity when the clip has none.</summary>
	public BoneTransform SampleRootMotion( float seconds )
	{
		Decode();
		if ( rootMotion == null ) return BoneTransform.Identity;
		FindFrames( seconds, out int f0, out int f1, out float alpha );
		return alpha > 0 ? Pose.Lerp( rootMotion[f0], rootMotion[f1], alpha ) : rootMotion[f0];
	}
}

/// <summary>
/// Plays a clip straight from its compressed file: decodes the one or two key frames around the time asked for and keeps
/// them for the next call. Costs a few microseconds a frame and no memory per clip beyond the file itself. One sampler
/// belongs to one thread at a time; samplers of the same clip are independent.
/// </summary>
public sealed class AnimationSampler
{
	readonly AnimationPxd clip;
	readonly AclTransformTracks.SampleReader main, root;
	BoneTransform[] key0, key1;
	readonly BoneTransform[] one = new BoneTransform[1];
	int frame0 = -1, frame1 = -1;

	public AnimationPxd Clip => clip;

	public AnimationSampler( AnimationPxd clip )
	{
		this.clip = clip;
		key0 = new BoneTransform[clip.TrackCount];
		key1 = new BoneTransform[clip.TrackCount];
		if ( clip.MainTracks != null ) main = new AclTransformTracks.SampleReader( clip.MainTracks );
		if ( clip.RootTracks != null ) root = new AclTransformTracks.SampleReader( clip.RootTracks );
	}

	/// <summary>The pose at any time, as <see cref="AnimationPxd.Sample"/> gives it.</summary>
	public void Sample( float seconds, Span<BoneTransform> pose )
	{
		if ( pose.Length < clip.TrackCount ) throw new ArgumentException( "pose span is shorter than the track count" );
		clip.FindFrames( seconds, out int f0, out int f1, out float alpha );
		if ( f0 != frame0 )
		{
			if ( f0 == frame1 )
			{
				(key0, key1) = (key1, key0);
				(frame0, frame1) = (frame1, frame0);
			}
			else
			{
				Read( f0, key0 );
				frame0 = f0;
			}
		}
		if ( !(alpha > 0) )
		{
			key0.AsSpan().CopyTo( pose );
			return;
		}
		if ( f1 != frame1 )
		{
			Read( f1, key1 );
			frame1 = f1;
		}
		for ( int t = 0; t < key0.Length; t++ ) pose[t] = Pose.Lerp( key0[t], key1[t], alpha );
	}

	void Read( int frame, BoneTransform[] key )
	{
		if ( main != null ) main.Read( frame, key );
		else for ( int t = 0; t < key.Length; t++ ) key[t] = clip.RawTracks[t].Sample( frame );
	}

	/// <summary>The root motion at any time, relative to the clip's start (identity when the clip has none).</summary>
	public BoneTransform SampleRoot( float seconds )
	{
		if ( !clip.HasRootMotion ) return BoneTransform.Identity;
		clip.FindFrames( seconds, out int f0, out int f1, out float alpha );
		var a = ReadRoot( f0 );
		return alpha > 0 ? Pose.Lerp( a, ReadRoot( f1 ), alpha ) : a;
	}

	BoneTransform ReadRoot( int frame )
	{
		if ( root == null ) return clip.RawRootTrack.Sample( frame );
		root.Read( frame, one );
		return one[0];
	}
}

/// <summary>
/// One track of an uncompressed (type 0) .anm.pxd: sparse keys per channel at integer frames. Each channel is
/// <c>{u64 count, u64 -&gt; u16 frames[count], u64 -&gt; float4 values[count]}</c> (24 bytes; position, rotation, scale).
/// </summary>
public sealed class PxdRawTrack
{
	public ushort[] PositionFrames { get; }
	public Vector3[] Positions { get; }
	public ushort[] RotationFrames { get; }
	public Quaternion[] Rotations { get; }
	public ushort[] ScaleFrames { get; }
	public Vector3[] Scales { get; }

	PxdRawTrack( ushort[] positionFrames, Vector3[] positions, ushort[] rotationFrames, Quaternion[] rotations, ushort[] scaleFrames, Vector3[] scales )
	{
		PositionFrames = positionFrames;
		Positions = positions;
		RotationFrames = rotationFrames;
		Rotations = rotations;
		ScaleFrames = scaleFrames;
		Scales = scales;
	}

	internal static PxdRawTrack Read( DataReader r, int at )
	{
		int positionFrames = Channel( r, at, out int positionCount, out int positionValues );
		int rotationFrames = Channel( r, at + 24, out int rotationCount, out int rotationValues );
		int scaleFrames = Channel( r, at + 48, out int scaleCount, out int scaleValues );
		var pf = new ushort[positionCount];
		var pv = new Vector3[positionCount];
		for ( int i = 0; i < positionCount; i++ ) { pf[i] = r.U16( positionFrames + 2 * i ); pv[i] = r.Vec3( positionValues + 16 * i ); }
		var rf = new ushort[rotationCount];
		var rv = new Quaternion[rotationCount];
		for ( int i = 0; i < rotationCount; i++ ) { rf[i] = r.U16( rotationFrames + 2 * i ); rv[i] = r.Quat( rotationValues + 16 * i ); }
		var sf = new ushort[scaleCount];
		var sv = new Vector3[scaleCount];
		for ( int i = 0; i < scaleCount; i++ ) { sf[i] = r.U16( scaleFrames + 2 * i ); sv[i] = r.Vec3( scaleValues + 16 * i ); }
		return new PxdRawTrack( pf, pv, rf, rv, sf, sv );
	}

	static int Channel( DataReader r, int at, out int count, out int values )
	{
		ulong n = r.U64( at );
		if ( n > ushort.MaxValue + 1UL ) throw new InvalidDataException( $"raw .anm.pxd channel has {n} keys" );
		count = (int)n;
		values = 0;
		if ( count == 0 ) return 0;
		long frames = r.Base + r.I64( at + 8 ), valueAt = r.Base + r.I64( at + 16 );
		if ( frames <= r.Base || frames + 2L * count > r.Length || valueAt <= r.Base || valueAt + 16L * count > r.Length )
			throw new InvalidDataException( "raw .anm.pxd key arrays are outside the file" );
		values = (int)valueAt;
		return (int)frames;
	}

	/// <summary>
	/// The local transform at an integer frame: before the first key the first value, after the last key the last
	/// value, in between linear interpolation (rotations: shortest-arc nlerp, normalised); empty channels give identity
	/// rotation, zero translation, unit scale.
	/// </summary>
	public BoneTransform Sample( int frame ) =>
		new( SampleVector( PositionFrames, Positions, frame, Vector3.Zero ), SampleRotation( frame ),
			SampleVector( ScaleFrames, Scales, frame, Vector3.One ) );

	static Vector3 SampleVector( ushort[] frames, Vector3[] values, int frame, Vector3 fallback )
	{
		if ( frames.Length == 0 ) return fallback;
		if ( frame <= frames[0] ) return values[0];
		if ( frame >= frames[^1] ) return values[^1];
		int lo = Bracket( frames, frame );
		var a = values[lo];
		var b = values[lo + 1];
		float t = (frame - frames[lo]) / (float)(frames[lo + 1] - frames[lo]);
		return new Vector3( a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t );
	}

	Quaternion SampleRotation( int frame )
	{
		var frames = RotationFrames;
		if ( frames.Length == 0 ) return Quaternion.Identity;
		if ( frame <= frames[0] ) return Rotations[0];
		if ( frame >= frames[^1] ) return Rotations[^1];
		int lo = Bracket( frames, frame );
		var a = Rotations[lo];
		var b = Rotations[lo + 1];
		if ( a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W < 0 ) b = new Quaternion( -b.X, -b.Y, -b.Z, -b.W );
		float t = (frame - frames[lo]) / (float)(frames[lo + 1] - frames[lo]);
		var q = new Quaternion( a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t );
		float length = MathF.Sqrt( q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W );
		if ( !(length > 0) ) return Quaternion.Identity;
		return new Quaternion( q.X / length, q.Y / length, q.Z / length, q.W / length );
	}

	/// <summary>Index lo with frames[lo] &lt;= frame &lt; frames[lo + 1] (binary search; frame is strictly inside the key range).</summary>
	static int Bracket( ushort[] frames, int frame )
	{
		int lo = 0, hi = frames.Length - 1;
		while ( hi - lo > 1 )
		{
			int mid = (lo + hi) >> 1;
			if ( frames[mid] <= frame ) lo = mid;
			else hi = mid;
		}
		return lo;
	}
}
