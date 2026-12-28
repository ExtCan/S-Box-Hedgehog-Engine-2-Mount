using System;
using HedgehogEngine2.Formats.Animation;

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

/// <summary>
/// One idle clip stored in the model itself, for renderers without <see cref="HedgehogAnimator"/>: switch their anim graph off
/// and choose it as their sequence. All other clips are played by the animator.
/// </summary>
sealed class He2StockClip
{
	const int FrameRate = 30, MaxFrames = 150;

	string name;
	float rate;
	readonly List<Transform[]> frames = new();

	/// <summary>The idle clip of a model, or null when it has none.</summary>
	public static He2StockClip Of( He2Mount mount, Formats.PacEntry entry, He2Geometry geometry )
	{
		if ( geometry.Bones.Count < 2 ) return null;
		var library = mount.Motion;
		if ( library.Find( entry.Archive.Key, entry.Name, "none" ) is not { } source ) return null;
		if ( IdleClips.Resting( library.ClipNames( source ) ) is not { } name ) return null;
		name = $"{source.SkeletonName}@{name}";
		if ( mount.Library.Resolve( source.Home, name, "anm.pxd" ) is not { } file || library.Read( source, file, name ).File is not { } clip ) return null;

		var index = new Dictionary<string, int>();
		foreach ( var bone in geometry.Bones ) index[bone.Name] = index.Count;
		var fit = new He2Pose( source.Rig.Skeleton, geometry.Bones.Select( b => (b.Name, b.Parent is null ? -1 : index[b.Parent], new Transform( b.Position, b.Rotation )) ).ToList() );
		if ( !fit.Fits ) return null;

		var result = new He2StockClip { name = name.Split( '@' )[1] };
		int count = Math.Clamp( (int)MathF.Round( clip.Duration * FrameRate ), 1, MaxFrames );
		// A long clip gets fewer frames a second, never a shorter pass: it loops.
		result.rate = clip.Duration > 0 ? count / clip.Duration : FrameRate;
		var sampler = new AnimationSampler( clip );
		var local = new BoneTransform[clip.TrackCount];
		var model = new BoneTransform[clip.TrackCount];
		for ( int f = 0; f <= count; f++ )
		{
			sampler.Sample( f / result.rate, local );
			Pose.LocalToModel( source.Rig.Skeleton.Parents, local, model );
			var bones = new Transform[fit.Count];
			fit.Fill( model, bones );
			var relative = new Transform[fit.Count];
			for ( int i = 0; i < bones.Length; i++ ) relative[i] = fit.ParentOf( i ) < 0 ? bones[i] : bones[fit.ParentOf( i )].ToLocal( bones[i] );
			result.frames.Add( relative );
		}
		return result;
	}

	public void AddTo( ModelBuilder builder )
	{
		var animation = builder.AddAnimation( name, rate ).WithLooping();
		foreach ( var frame in frames ) animation.AddFrame( frame.AsSpan() );
	}
}
