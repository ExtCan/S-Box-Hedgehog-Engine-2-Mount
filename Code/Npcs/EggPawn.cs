using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The Egg Pawn: runs at its enemy with its fists or a spear, or fires a slow missile from a bazooka. Without one in sight it
/// stands, walks to and fro or follows a path.
/// </summary>
[Title( "Egg Pawn" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggPawn : HedgehogEnemy
{
	bool Lance => P.Is( "pawnType", "LANCE" );
	bool Cannon => P.Is( "pawnType", "CANNON" );
	float TurnSpeed => P.Number( "rotationSpeed" );

	protected override IEnumerator Live()
	{
		if ( P.Is( "appearType", "FALL" ) && !appeared ) yield return DropIn( P.Number( "fallHeight" ), P.Number( "fallSpeed" ), "fall_loop", "fall_end", "enm_eggpawn_land" );
		appeared = true;
		if ( P.Flag( "doesSleep" ) && !awake )
		{
			Show( "sleep_loop" );
			while ( !Target.IsValid() ) { Mover.Move( 0 ); yield return null; }
			awake = true;
			yield return PlayOut( "standup" );
		}
		while ( true )
		{
			if ( Target.IsValid() ) yield return Fight();
			else yield return Patrol();
		}
	}
	bool appeared, awake;

	IEnumerator Patrol()
	{
		float speed = P.Number( "movementParams.moveSpeed" );
		yield return Wander( P.Text( "movementParams.moveType" ), He2Space.Position( P.Vector( "movementParams.destOffset" ) ), P.Text( "movementParams.pathName" ),
			speed, TurnSpeed, "idle_loop", "walk_loop", speed / MathF.Max( Config.Number( Config.Ending( "moveAnimBaseVelocity" ), 2 ), 0.1f ) );
		if ( Target.IsValid() || Motion.State == "walk_loop" ) yield break;
		// Looks round from time to time.
		Motion.SetState( "seek", true );
		yield return null;
		yield return Stay( 10, 0, () => Target.IsValid() || Motion.Finished );
	}

	// ---------------------------------------------------------------- someone there

	bool noticed;

	IEnumerator Fight()
	{
		if ( !noticed )
		{
			noticed = true;
			Motion.SetState( "look_01", true );
			yield return Ready( P.Number( "prepareAttackTime" ) );
		}
		while ( Target.IsValid() )
		{
			if ( Cannon ) yield return Shoot();
			else yield return Charge();
			yield return Ready( P.Number( Cannon ? "canonAttackParam.attackInterval" : "meleeAttackParam.attackInterval" ), true );
		}
		noticed = false;
	}

	/// <summary>Turns to its enemy, and for at least some time.</summary>
	IEnumerator Ready( float seconds, bool idles = false )
	{
		for ( float t = 0; t < seconds || Target.IsValid() && MathF.Abs( TurnTo( TargetAt - WorldPosition, 0 ) ) > 5; t += Time.Delta )
		{
			TurnTo( TargetAt - WorldPosition, TurnSpeed );
			if ( idles || Motion.Finished ) Show( "idle_loop" );
			Mover.Move( 0 );
			yield return null;
		}
	}

	IEnumerator Charge()
	{
		float speed = P.Number( "meleeAttackParam.attackSpeed" ) * M, baseSpeed = Config.Number( Config.Ending( Lance ? "attackAnimBaseVelocityLance" : "attackAnimBaseVelocity" ), 6 ) * M;
		var hurt = new HashSet<GameObject>();
		Say( Lance ? "enm_eggpawn_spear_start" : "enm_eggpawn_arm_start" );
		Motion.SetState( "attack_tackle_start", true );
		float turning = Config.Number( Config.Ending( "prevAttackRotateTime" ) );
		for ( float t = 0; t < 3 && !Passed( "start_move" ) && !Motion.Finished; t += Time.Delta )
		{
			if ( t < turning ) TurnTo( TargetAt - WorldPosition, TurnSpeed );
			Mover.Move( 0 );
			yield return null;
		}
		Say( Lance ? "enm_eggpawn_spear_attack" : "enm_eggpawn_arm_attack" );
		for ( float t = 0; t < P.Number( "meleeAttackParam.attackTime" ); t += Time.Delta )
		{
			if ( Motion.State != "attack_tackle_loop" && Motion.Finished ) Show( "attack_tackle_loop" );
			Motion.Speed = Motion.State == "attack_tackle_loop" ? speed / baseSpeed : 1;
			Mover.Move( WorldRotation.Forward * speed );
			if ( Strike( hurt ) )
			{
				Motion.Speed = 1;
				Say( Lance ? "enm_eggpawn_spear_end" : "enm_eggpawn_arm_end" );
				yield return Stand( "attack_success" );
				yield break;
			}
			if ( Mover.AtEdge )
			{
				Motion.Speed = 1;
				yield return Stand( "attack_criff_stop" );
				yield break;
			}
			if ( Mover.Blocked.IsValid() && Vector3.Dot( Mover.BlockedNormal, WorldRotation.Forward ) < -0.7f )
			{
				// Ran into a wall: lies there for a moment.
				Motion.Speed = 1;
				yield return Stand( "attack_tackle_collide_start" );
				Show( "attack_tackle_collide_loop" );
				for ( float down = 0; down < 1; down += Time.Delta ) { Mover.Move( 0 ); yield return null; }
				yield return Stand( "attack_tackle_collide_end" );
				yield break;
			}
			// It passed its enemy: brakes.
			if ( t > 0.5f && Target.IsValid() && Vector3.Dot( TargetAt - WorldPosition, WorldRotation.Forward ) < -M ) break;
			yield return null;
		}
		Motion.Speed = 1;
		Motion.SetState( "attack_tackle_end", true );
		yield return null;
		for ( float rest = speed; !Motion.Finished && Motion.State == "attack_tackle_end"; )
		{
			if ( Passed( "end_move" ) ) rest = 0;
			Mover.Move( WorldRotation.Forward * rest * MathF.Max( 0, 1 - Motion.Progress * 2 ) );
			Strike( hurt );
			yield return null;
		}
	}

	/// <summary>Its body hits whoever is in the way, the lance reaches further.</summary>
	bool Strike( HashSet<GameObject> already )
	{
		float reach = Size.x + Config.Number( Config.Ending( "touchCollisionRadiusOffset" ) ) * M;
		bool any = HitAround( Middle, reach + 2, "zako_enemy_attack", already );
		if ( !Lance ) return any;
		// An upright capsule in the space of the lance, which points down in it.
		var part = Config.Ending( (P.Flag( "isSV" ) ? "lanceCollisionParamSV" : "lanceCollisionParam") + ".collisionRadius" ).Replace( ".collisionRadius", "" );
		float radius = Config.Number( part + ".collisionRadius" ), length = Config.Number( part + ".collisionHeight" );
		var middle = Config.Vector( part + ".collisionPosOffset" );
		for ( float at = -length / 2; radius > 0 && at <= length / 2; at += radius )
			any |= HitAround( WeaponPlace.PointToWorld( He2Space.Position( middle + new System.Numerics.Vector3( 0, at, 0 ) ) ), radius * M, "zako_enemy_attack", already );
		return any;
	}

	// ---------------------------------------------------------------- cannon

	IEnumerator Shoot()
	{
		Say( "enm_eggpawn_cannon_start" );
		Motion.SetState( "shot_ready_start", true );
		float ready = P.Number( "canonAttackParam.prepareTime" );
		bool charged = false;
		for ( float t = 0; t < ready || !Motion.Finished && Motion.State == "shot_ready_start"; t += Time.Delta )
		{
			float left = TurnTo( TargetAt - WorldPosition, TurnSpeed );
			Motion.Set( "DirX", Math.Clamp( -left / 45, -1, 1 ) );
			if ( Motion.Finished ) Show( "shot_ready_loop" );
			if ( !charged ) { charged = true; Say( "enm_eggpawn_cannon_charge" ); }
			Mover.Move( 0 );
			yield return null;
		}
		var muzzle = WeaponPoint( "missile_eff" );
		Fire( "missile", muzzle, TargetAt - muzzle, Target );
		Say( "enm_eggpawn_cannon_shot" );
		yield return Stand( "shot" );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Attack = "eggpawn_bullet", Speed = P.Number( "canonAttackParam.bulletSpeed" ), Model = "enemy/eggpawn/enm_eggpawn_cannon_missile.vmdl", ModelNose = Nose.X,
		Trail = "ef_en_eggpawn_missile01", HitEffect = "ef_en_eggpawn_missile_hit01", HitSound = "enm_eggpawn_cannon_hit", Radius = 0.25f,
	};

	protected override void Interrupted() => Motion.Speed = 1;

	protected override void Marked( string mark )
	{
		if ( Application.IsHeadless ) return;
		if ( mark == "foot" ) He2Audio.PlayAt( Mount, "enm_eggpawn_foot", WorldPosition, 1, Home );
		else if ( mark == "brake" ) He2Audio.PlayAt( Mount, "enm_eggpawn_brake", WorldPosition, 1, Home );
	}
}
