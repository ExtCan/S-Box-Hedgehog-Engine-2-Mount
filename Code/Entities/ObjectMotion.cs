using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Animation;

namespace HedgehogEngine2;

/// <summary>
/// Plays the motions of stage objects: springs that bounce, doors that open, fans that turn. An object's motions are named
/// after its model (<c>cmn_obj_spring</c>, <c>cmn_obj_trapspring_jump</c>), unlike those of characters, which
/// <see cref="HedgehogAnimator"/> plays. A few use an at sign (<c>w03_obj_eagle@hover_loop</c>).
/// </summary>
[Title( "Object Motion" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "animation" )]
public sealed class ObjectMotion : Component
{
	/// <summary>Name of the motion that plays, or empty.</summary>
	public string Clip { get; private set; } = "";

	/// <summary>Seconds into the motion.</summary>
	public float Seconds { get; private set; }

	SkinnedModelRenderer renderer;
	AnimationSampler sampler;
	He2Pose fit;
	int[] parents;
	BoneTransform[] local, skeleton;
	Transform[] pose;
	bool loops, backwards, resting;

	/// <summary>
	/// Plays a motion on every part of an object that has it. An empty name means the motion called like the model, anything
	/// else is what follows the model's name. False when no part has such a motion.
	/// </summary>
	public static bool Play( GameObject at, string motion = "", bool loop = false, bool back = false )
	{
		bool any = false;
		foreach ( var part in at.GetComponentsInChildren<ModelRenderer>( true ).ToArray() )
		{
			if ( part.Model is not { BoneCount: > 0 } model ) continue;
			var path = model.Name.Replace( '\\', '/' );
			int from = path.IndexOf( "://", StringComparison.Ordinal );
			var names = from < 0 ? [] : path[(from + 3)..].Split( '/' );
			if ( names.Length < 3 || He2Mount.Find( names[0] ) is not { Library: not null } mount ) continue;
			string archive = string.Join( '/', names[1..^1] ), name = names[^1].Split( '.' )[0].Replace( "springC_red", "springC" ).Replace( "springC_yellow", "springC" ), clip = motion == "" ? name : $"{name}_{motion}";
			if ( mount.Library.Get( archive ) is not { } home || Find() is not { } entry ) continue;
			Formats.PacEntry Find() => mount.Library.Resolve( home, clip, "anm.pxd" ) ?? (motion == "" ? null : mount.Library.Resolve( home, clip = $"{name}@{motion}", "anm.pxd" ));
			any = true;
			var player = part.GetComponent<ObjectMotion>( true );
			if ( !player.IsValid() )
			{
				player = part.AddComponent<ObjectMotion>();
				player.renderer = Skinned( part );
			}
			player.Start( mount, archive, name, clip, entry, loop, back );
		}
		return any;
	}

	/// <summary>Where a bone of an object's model is at this moment, in the world. Null when it has no such bone.</summary>
	public static Transform? Bone( GameObject at, string name )
	{
		foreach ( var part in at.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( part.Model?.Bones.GetBone( name ) is not { } bone ) continue;
			var moved = part.GetComponent<ObjectMotion>()?.pose;
			return part.WorldTransform.ToWorld( moved is not null && bone.Index < moved.Length ? moved[bone.Index] : part.Model.GetBoneTransform( bone.Index ) );
		}
		return null;
	}

	/// <summary>Bones only move on a skinned renderer; objects start with the plain one, which costs less.</summary>
	static SkinnedModelRenderer Skinned( ModelRenderer plain )
	{
		if ( plain is SkinnedModelRenderer already ) return already;
		var skinned = plain.AddComponent<SkinnedModelRenderer>( plain.Enabled );
		skinned.Model = plain.Model;
		skinned.Tint = plain.Tint;
		skinned.MaterialOverride = plain.MaterialOverride;
		skinned.RenderType = plain.RenderType;
		plain.Destroy();
		return skinned;
	}

	async void Start( He2Mount mount, string archive, string model, string clip, PacEntry entry, bool loop, bool back )
	{
		(loops, backwards) = (loop, back);
		if ( Clip == clip && sampler is not null )
		{
			(Seconds, resting) = (back ? sampler.Clip.Duration : 0, false);
			return;
		}
		(Clip, sampler) = (clip, null);
		try
		{
			var motions = mount.Motion;
			var (source, file) = await GameTask.RunInThreadAsync( () => motions.Find( archive, model, "none" ) is { } s ? (s, motions.Read( s, entry, clip ).File) : default );
			if ( !this.IsValid() || !renderer.IsValid() || Clip != clip || file is null ) return;
			var bones = renderer.Model.Bones.AllBones.OrderBy( b => b.Index ).Select( b => (b.Name, b.Parent?.Index ?? -1, renderer.Model.GetBoneTransform( b.Index )) ).ToList();
			fit = new He2Pose( source.Rig.Skeleton, bones );
			if ( !fit.Fits ) return;
			parents = source.Rig.Skeleton.Parents;
			(local, skeleton, pose) = (new BoneTransform[source.Rig.BoneCount], new BoneTransform[source.Rig.BoneCount], new Transform[bones.Count]);
			(Seconds, resting) = (backwards ? file.Duration : 0, false);
			sampler = new AnimationSampler( file );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{entry}: {e.Message}" );
		}
	}

	// An object that slept shows its last pose again.
	protected override void OnEnabled() => resting = false;

	protected override void OnUpdate()
	{
		if ( sampler is null || resting || !renderer.IsValid() || !renderer.SceneModel.IsValid() ) return;
		float length = sampler.Clip.Duration;
		sampler.Sample( Seconds.Clamp( 0, length ), local );
		Pose.LocalToModel( parents, local, skeleton );
		fit.Fill( skeleton, pose );
		for ( int i = 0; i < pose.Length; i++ ) renderer.SceneModel.SetBoneOverride( i, in pose[i] );

		// The last pose stays: a door that opened is open.
		if ( !loops && (backwards ? Seconds <= 0 : Seconds >= length) ) resting = true;
		Seconds += backwards ? -Time.Delta : Time.Delta;
		if ( loops && length > 0 ) Seconds = (Seconds % length + length) % length;
	}
}
