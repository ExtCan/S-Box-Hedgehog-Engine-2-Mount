namespace HedgehogEngine2;

/// <summary>
/// A pale, see-through picture of a character that stays for a moment where he vanished, in the pose he had. How long, and what
/// it looks like, is by eye: the game makes it in code that can't be read.
/// </summary>
[Title( "Hedgehog Ghost" ), Group( "Hedgehog Engine 2" ), Icon( "blur_on" )]
public sealed class HedgehogGhost : Component
{
	const float Life = 0.17f;
	static readonly Color Pale = new( 0.6f, 0.64f, 0.88f, 0.34f );

	static Material material;

	SkinnedModelRenderer drawn;
	Transform[] pose;
	RealTimeSince age;

	/// <summary>Leaves one behind where a body is right now.</summary>
	internal static void Leave( SkinnedModelRenderer body )
	{
		if ( !body.IsValid() || body.Model is not { BoneCount: > 0 } model || body.SceneModel is not { } seen || !seen.IsValid() ) return;
		var made = new GameObject( false, "Ghost" ) { WorldTransform = body.WorldTransform };
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var copy = made.AddComponent<SkinnedModelRenderer>();
		(copy.UseAnimGraph, copy.Model, copy.BodyGroups) = (false, model, body.BodyGroups);
		(copy.MaterialOverride, copy.Tint, copy.RenderType) = (Look(), Pale, ModelRenderer.ShadowRenderType.Off);
		var ghost = made.AddComponent<HedgehogGhost>();
		(ghost.drawn, ghost.pose) = (copy, new Transform[model.BoneCount]);
		for ( int i = 0; i < ghost.pose.Length; i++ ) ghost.pose[i] = seen.GetBoneLocalTransform( i );
		made.Enabled = true;
		ghost.Hold();
	}

	/// <summary>White, and lit like everything around.</summary>
	static Material Look()
	{
		if ( material.IsValid() ) return material;
		material = Material.Create( "hedgehog2_ghost", "shaders/hedgehog2.shader", false );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		foreach ( var (slot, texture) in He2Textures.Neutral ) material.Set( slot, texture );
		material.Set( "Normal3", material.GetTexture( "Normal2" ) );
		material.Set( "Glow2", material.GetTexture( "Glow" ) );
		return material;
	}

	void Hold()
	{
		if ( !drawn.IsValid() || !drawn.SceneModel.IsValid() ) return;
		for ( int i = 0; i < pose.Length; i++ ) drawn.SceneModel.SetBoneOverride( i, in pose[i] );
	}

	protected override void OnEnabled() => age = 0;

	protected override void OnUpdate()
	{
		if ( age > Life ) GameObject.Destroy();
		else Hold();
	}
}
