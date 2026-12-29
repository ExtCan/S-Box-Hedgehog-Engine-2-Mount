using System;
using HedgehogEngine2.Formats.Animation;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>Turns a pose of the game's skeleton into the bones of a model.</summary>
sealed class He2Pose
{
	readonly int[] parents, joints; // parent bone, bone of the skeleton
	readonly Transform[] rest;      // place on the parent while the model stands still

	public int Count => parents.Length;
	public int ParentOf( int bone ) => parents[bone];

	/// <summary>True when the skeleton moves at least one of the model's bones.</summary>
	public bool Fits => joints.Any( j => j >= 0 );

	/// <param name="skeleton">The game's skeleton.</param>
	/// <param name="bones">The model's bones in order, placed in model space, each after its parent.</param>
	public He2Pose( SkeletonPxd skeleton, IReadOnlyList<(string Name, int Parent, Transform Place)> bones )
	{
		parents = bones.Select( b => b.Parent ).ToArray();
		joints = bones.Select( b => skeleton.IndexOf( b.Name ) ).ToArray();
		rest = bones.Select( b => b.Parent < 0 ? b.Place : bones[b.Parent].Place.ToLocal( b.Place ) ).ToArray();
	}

	/// <summary>
	/// Model-space bones in s&amp;box units from the skeleton's model-space pose. Bones the skeleton lacks keep their place on
	/// their parent.
	/// </summary>
	public void Fill( ReadOnlySpan<BoneTransform> skeleton, Transform[] bones )
	{
		for ( int i = 0; i < bones.Length; i++ )
		{
			int joint = joints[i], parent = parents[i];
			if ( joint >= 0 ) bones[i] = new Transform( He2Space.Position( skeleton[joint].Position ), He2Space.Rotation( skeleton[joint].Rotation ), OneScale( skeleton[joint].Scale ) );
			else bones[i] = parent < 0 ? rest[i] : bones[parent].ToWorld( rest[i] );
		}
	}

	/// <summary>
	/// The engine scales a bone evenly, the game along each axis. Where a clip stretches a limb the joints are already moved
	/// apart, so its thickness is what is left to get right: the middle one of the three factors. Clips hide parts by scaling
	/// them to nothing or beyond all measure.
	/// </summary>
	static float OneScale( System.Numerics.Vector3 s )
	{
		float middle = MathF.Max( MathF.Min( s.X, s.Y ), MathF.Min( MathF.Max( s.X, s.Y ), s.Z ) );
		return middle is > 0.001f and < 10000 ? middle : 0.001f;
	}
}

/// <summary>How someone stands when nothing happens: the clip for it in the model, and where the bones are when it begins, in model space.</summary>
sealed record RestingPose( string Clip, IReadOnlyDictionary<string, Transform> Bones );

/// <summary>
/// The idle clip stored in the model itself, for renderers without <see cref="HedgehogAnimator"/>: switch their anim graph off
/// and choose it as their sequence. All other clips are played by the animator. A model that several kinds of enemy share has
/// the idle clip of each.
/// </summary>
sealed class He2StockClip
{
	const int FrameRate = 30, MaxFrames = 150;

	readonly List<(string Name, float Rate, List<Transform[]> Frames)> clips = new();

	/// <summary>The idle clip of a model, or null when it has none.</summary>
	public static He2StockClip Of( He2Mount mount, Formats.PacEntry entry, He2Geometry geometry )
	{
		if ( geometry.Bones.Count < 2 ) return null;
		var index = new Dictionary<string, int>();
		foreach ( var bone in geometry.Bones ) index[bone.Name] = index.Count;
		var bones = geometry.Bones.Select( b => (b.Name, b.Parent is null ? -1 : index[b.Parent], new Transform( b.Position, b.Rotation )) ).ToList();

		var result = new He2StockClip();
		var (archive, model) = (entry.Archive.Key, entry.Name);
		foreach ( var kind in NpcCatalogue.All.Where( k => k.Game == mount.Ident && k.Archive.Equals( archive, StringComparison.OrdinalIgnoreCase ) && k.Model.Equals( model, StringComparison.OrdinalIgnoreCase ) ).DefaultIfEmpty() )
			if ( Resting( mount, archive, model, kind ) is var (source, clip) && result.clips.All( c => c.Name != NameOf( clip ) ) ) result.Add( mount, source, clip, bones );
		return result.clips.Count > 0 ? result : null;
	}

	/// <summary>How a character or enemy stands with its idle clip, or null when it has none. Any thread.</summary>
	public static RestingPose Of( He2Mount mount, NpcKind kind )
	{
		if ( Resting( mount, kind.Archive, kind.Model, kind ) is not var (source, name) || Read( mount, source, name ) is not { } clip ) return null;
		var bones = new Dictionary<string, Transform>();
		var pose = At( source, clip, new AnimationSampler( clip.File ), 0 );
		// Those a clip hides are shrunk to nothing.
		for ( int i = 0; i < pose.Length; i++ ) if ( pose[i].Scale.Length() > 0.01f ) bones[source.Rig.Skeleton.Names[i]] = He2Space.Transform( pose[i].Position, pose[i].Rotation );
		return new RestingPose( NameOf( name ), bones );
	}

	static string NameOf( string clip ) => clip.Split( '@' )[1];

	/// <summary>The clip a model stands about with. Characters and enemies may have it from somebody else, and name a state instead of a clip.</summary>
	static (MotionSource Source, string Clip)? Resting( He2Mount mount, string archive, string model, NpcKind kind )
	{
		var library = mount.Motion;
		if ( library.Find( archive, model, kind is null ? "none" : kind.Machine, kind?.Skeleton ) is not { } source ) return null;
		string name = null;
		// Of a state that leans to either side the middle one.
		if ( kind is not null && source.Machine?.FindState( kind.Idle ) is { } state && source.Machine.StateClips( state ) is { Count: > 0 } played ) name = source.Machine.Clips[played[(played.Count - 1) / 2]].ResourceName;
		else if ( kind is not null && library.Has( source, kind.Idle ) ) name = kind.Idle;
		name ??= IdleClips.Resting( library.ClipNames( source ) );
		if ( name is null ) return null;
		return (source, name.Contains( '@' ) ? name : $"{source.SkeletonName}@{name}");
	}

	void Add( He2Mount mount, MotionSource source, string name, List<(string, int, Transform)> bones )
	{
		if ( Read( mount, source, name ) is not { } made ) return;
		var clip = made.File;
		var fit = new He2Pose( source.Rig.Skeleton, bones );
		if ( !fit.Fits ) return;
		int count = Math.Clamp( (int)MathF.Round( clip.Duration * FrameRate ), 1, MaxFrames );
		// A long clip gets fewer frames a second, never a shorter pass: it loops.
		float rate = clip.Duration > 0 ? count / clip.Duration : FrameRate;
		var sampler = new AnimationSampler( clip );
		var frames = new List<Transform[]>();
		for ( int f = 0; f <= count; f++ )
		{
			var placed = new Transform[fit.Count];
			fit.Fill( At( source, made, sampler, f / rate ), placed );
			var relative = new Transform[fit.Count];
			for ( int i = 0; i < placed.Length; i++ ) relative[i] = fit.ParentOf( i ) < 0 ? placed[i] : placed[fit.ParentOf( i )].ToLocal( placed[i] );
			frames.Add( relative );
		}
		clips.Add( (NameOf( name ), rate, frames) );
	}

	static MotionClip Read( He2Mount mount, MotionSource source, string name ) =>
		mount.Library.Resolve( source.Home, name, "anm.pxd" ) is { } file && mount.Motion.Read( source, file, name ) is { File: not null } clip ? clip : null;

	/// <summary>The skeleton's bones in model space at a moment of a clip.</summary>
	static BoneTransform[] At( MotionSource source, MotionClip clip, AnimationSampler sampler, float seconds )
	{
		var body = source.Rig.Skeleton;
		var tracks = new BoneTransform[clip.File.TrackCount];
		sampler.Sample( seconds, tracks );
		var local = clip.TrackOfBone is { } of ? [.. of.Select( ( track, bone ) => track >= 0 ? tracks[track] : body.BindPose[bone] )] : tracks;
		return Pose.LocalToModel( body, local );
	}

	public void AddTo( ModelBuilder builder )
	{
		foreach ( var (name, rate, frames) in clips )
		{
			var animation = builder.AddAnimation( name, rate ).WithLooping();
			foreach ( var frame in frames ) animation.AddFrame( frame.AsSpan() );
		}
	}
}
