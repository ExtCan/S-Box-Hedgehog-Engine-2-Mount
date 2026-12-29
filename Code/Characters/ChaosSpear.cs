using System;

namespace HedgehogEngine2;

/// <summary>A Chaos Spear on its way. Speed, turning and life are the game's.</summary>
sealed class ChaosSpear : Component
{
	const float M = He2Space.Scale;

	PlayableCharacter by;
	GameObject target;
	Vector3 point, velocity;
	float age;

	public static void Throw( PlayableCharacter by, Vector3 from, Vector3 direction, GameObject target, Vector3 point )
	{
		var rules = by.Numbers;
		if ( rules is null ) return;
		var go = new GameObject( by.Scene, true, "Chaos Spear" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( direction );
		var spear = go.AddComponent<ChaosSpear>();
		(spear.by, spear.target, spear.point, spear.velocity) = (by, target, point, direction * rules.Spear.Speed * M);
		if ( Application.IsHeadless ) return;
		// The spear lies along x in its file
		He2Effects.PlayOn( go, by.Host, by.Home, "ef_sd_cspear01", new Transform( Vector3.Zero, Nose.X.Ahead() ) );
		He2Effects.Play( by.Host, by.Home, "ef_sd_cspear01_shot01", go.WorldTransform );
	}

	protected override void OnUpdate()
	{
		if ( !by.IsValid() || by.Numbers?.Spear is not { } rules )
		{
			DestroyGameObject();
			return;
		}
		float dt = Time.Delta;
		age += dt;
		var aim = target.IsValid() ? target.WorldTransform.PointToWorld( point ) : WorldPosition + velocity;
		var way = velocity.Normal;
		float off = Vector3.GetAngle( way, aim - WorldPosition );
		if ( target.IsValid() && off > 0.01f ) way = Vector3.Slerp( way, (aim - WorldPosition).Normal, MathF.Min( 1, rules.HomingSpeed * dt / off ) ).Normal;
		velocity = way * MathF.Min( velocity.Length + rules.Accel * M * dt, rules.MaxSpeed * M );
		var next = WorldPosition + velocity * dt;
		var hit = Scene.Trace.Sphere( 0.2f * M, WorldPosition, next ).IgnoreGameObjectHierarchy( by.GameObject ).WithoutTags( "trigger", "debris", "ragdoll" ).UseHitboxes().Run();
		// A target without a solid body is hit where it was aimed at.
		bool there = target.IsValid() && aim.Distance( WorldPosition ) <= velocity.Length * dt + 0.3f * M;
		if ( !hit.Hit && !there && age < rules.Life )
		{
			WorldPosition = next;
			WorldRotation = Rotation.LookAt( velocity );
			return;
		}
		if ( hit.Hit || there )
		{
			var at = there ? aim : hit.HitPosition;
			var struck = there ? target : hit.GameObject;
			if ( !by.IsProxy && struck.IsValid() && struck.GetComponentInParent<IDamageable>() is Component victim ) by.Harm( victim.GameObject, HomingTags.Spear, at );
			if ( !Application.IsHeadless ) He2Effects.Play( by.Host, by.Home, "ef_sd_cspear01_hit01", new Transform( at, Rotation.LookAt( -way ) ) );
		}
		DestroyGameObject();
	}
}
