using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>The Egg Flyer: charges and then spits a row of bullets that go a certain way.</summary>
[Title( "Egg Flyer" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggFlyer : HedgehogEnemy
{
	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		Hum = "enm_eggflyer_move";
		float turn = P.Number( "rotationSpeed" );
		while ( true )
		{
			Show( "idle_loop" );
			yield return Stay( 0.2f, 0, () => Target.IsValid() );
			if ( !Target.IsValid() ) continue;
			Say( "enm_eggflyer_missile_charge" );
			yield return Stand( "attack_vulcan_charge_start", turn, P.Number( "prepareTime" ) );
			Show( "attack_vulcan_charge_loop" );
			yield return Stay( P.Number( "prepareTime" ), turn );
			Show( "attack_vulcan_loop" );
			for ( int i = 0; i < P.Whole( "bulletCount" ) && Target.IsValid(); i++ )
			{
				var from = Motion.Bone( "Eff_Muzzle" ).Position;
				Fire( "bullet", from, TargetAt - from, Target );
				Say( "enm_eggflyer_missile_shot" );
				yield return Stay( P.Number( "bulletInterval" ), turn );
			}
			yield return Stand( "attack_vulcan_end", 0, 2 );
			Show( "idle_search_loop" );
			yield return Stay( P.Number( "rechargeTime" ), turn );
		}
	}

	private protected override ShotKind Shot( string name )
	{
		float speed = MathF.Max( P.Number( "bulletSpeed" ), 0.1f );
		return new() { Speed = speed, Life = P.Number( "bulletLimitDistance" ) / speed, Trail = "ef_en_eggflyer_bullet01", TrailNose = Nose.X, HitEffect = "ef_en_eggflyer_bullet_hit01", HitSound = "enm_eggflyer_missile_hit" };
	}
}

/// <summary>The Cyclone: a top with blades. Slow it can be hit, fast it can't, and it hurts whoever touches it then.</summary>
[Title( "Cyclone" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class Twister : HedgehogEnemy
{
	[Sync] bool Fast { get; set; }

	/// <summary>In Sonic Frontiers it is the Cyclone: its states are in capitals, and its clips make its sounds.</summary>
	bool Cyclone => Info?.Game == FrontiersCatalogue.Game;
	string Named( string state ) => Cyclone ? state.ToUpperInvariant() : state;
	protected override string DeadSound => Cyclone ? "enm_twister_explosion" : base.DeadSound;

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		var type = P.Text( "rotateType" );
		while ( true )
		{
			if ( type != "OnlyNormal" ) yield return Spin( type == "OnlyHighSpeed" ? float.MaxValue : P.Number( "highSpeedTime" ) );
			if ( !Cyclone ) Hum = "enm_twister_rotate";
			yield return Drift( P.Number( "waitTime", 5 ), Info.Idle );
		}
	}

	IEnumerator Spin( float seconds )
	{
		yield return Stand( Named( "twist_start" ), 0, 2 );
		if ( !Cyclone ) Hum = "enm_twister_rotate_fast";
		Fast = true;
		yield return Drift( seconds, Named( "twist_loop" ) );
		Fast = false;
		yield return Stand( Named( "twist_end" ), 0, 2 );
	}

	int leg;

	/// <summary>Flies its way, whoever is there.</summary>
	IEnumerator Drift( float seconds, string state )
	{
		Show( state );
		float speed = P.Number( "moveSpeed" ) * M;
		var other = Post.PointToWorld( He2Space.Position( P.Vector( "twoPointOffset" ) ) );
		var path = P.Is( "moveType", "Path" ) ? StagePath.Find( Scene, P.Text( "pathName" ) ) : null;
		bool moves = path is not null || P.Is( "moveType", "TwoPoint" );
		for ( float t = 0; t < seconds; t += Time.Delta )
		{
			var goal = path is not null ? path.At( leg * M % MathF.Max( path.Length, M ) ).Position : leg % 2 == 0 ? other : Post.Position;
			var left = goal - WorldPosition;
			if ( moves && left.Length < 0.3f * M ) leg++;
			Mover.Move( moves ? left.Normal * MathF.Min( speed, left.Length / MathF.Max( Time.Delta, 0.001f ) ) : 0 );
			if ( Fast ) HitAround( Middle, C( Cyclone ? "damageColliderRadius" : "attackColliderRadius" ) * M, Cyclone ? "twister_rotate_attack" : "zako_enemy_attack" );
			yield return null;
		}
	}

	protected override bool Guarded => Fast;
	protected override void Interrupted() => Fast = false;
}

/// <summary>The Buzz Bomber: flies up to someone, stops, fires and goes away again.</summary>
[Title( "Buzz Bomber" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class Beeton : HedgehogEnemy
{
	const float Turning = 180;

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		Hum = "enm_beeton_fly";
		while ( true )
		{
			if ( !Target.IsValid() )
			{
				yield return Wander( "", 0, "", P.Number( "SerchMoveSpeed" ), Turning, "idle_fly_loop", "idle_fly_loop" );
				continue;
			}
			// Its mouth hangs below it: put down on a floor it would fire into the ground.
			yield return Rise( 1.5f );
			yield return Stand( "attack_start", Turning, 1.5f );
			Show( "attack_ready_loop" );
			Say( "enm_beeton_charge" );
			yield return Stay( 1, Turning );
			var from = Motion.Bone( "Eff_muzzle" ).Position;
			Motion.SetState( "attack_shot", true );
			Fire( "bullet", from, TargetAt - from, Target );
			Say( "enm_beeton_shot" );
			yield return Stand( "attack_end", Turning, 1 );
			Show( "attack_idle_loop" );
			yield return Stay( C( "shotInterval" ), Turning );
		}
	}

	private protected override ShotKind Shot( string name ) => new() { Speed = C( "shotSpeedFV" ), Trail = "ef_en_beetonfc_bullet01", HitEffect = "ef_en_beetonfc_bullet01_hit01", HitSound = "enm_beeton_bullet_hit" };
}

/// <summary>The Egg Pawn of the present: walks up to a distance and fires bursts with one hand or with both.</summary>
[Title( "Egg Pawn (Gun)" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggPawnGun : HedgehogEnemy
{
	const float Turning = 180;
	bool Both => P.Is( "shotType", "SHOT_BOTH_HANDS" );

	protected override IEnumerator Live()
	{
		if ( P.Flag( "isFallStart" ) ) yield return DropIn( 10, 20, "fall_loop", "fall_end", "enm_eggpawnfc_land" );
		var hand = Both ? "twohand" : "onehand";
		while ( true )
		{
			if ( !Target.IsValid() ) { yield return Wander( "", 0, "", 2, Turning, "idle_loop", "walk_loop" ); continue; }
			yield return Stand( $"attack_{hand}_ready_start", Turning, 1 );
			// Nearer, as far as it is allowed to leave its post.
			for ( float t = 0; t < 4 && Target.IsValid() && TargetDistance > P.Number( "approachLimit" ) && WorldPosition.Distance( Post.Position ) < P.Number( "moveDistance" ) * M; t += Time.Delta )
			{
				var way = Mover.Towards( Target.WorldPosition );
				TurnTo( way, Turning );
				Show( Both ? "attack_twohand_move_loop" : "walk_loop" );
				Mover.Move( way * 2 * M );
				yield return null;
			}
			Show( $"attack_{hand}_ready_loop" );
			Say( "enm_eggpawnfc_charge" );
			yield return Stay( Both ? 0.5f : C( "oneHandChargeTime" ), Turning );
			for ( int i = 0, n = (int)C( Both ? "shotContinuousShotNum" : "oneHandShotContinuousShotNum" ); i < n && Target.IsValid(); i++ )
			{
				Motion.SetState( $"attack_{hand}_shot_loop", !Both );
				var from = Motion.Bone( Both && i % 2 == 0 ? "Eff_muzzle_L" : "Eff_muzzle_R" ).Position;
				Fire( "bullet", from, TargetAt - from, Target );
				Say( Both ? "enm_eggpawnfc_gun" : "enm_eggpawnfc_shot" );
				yield return Stay( C( Both ? "shotInterval" : "oneHandShotInterval" ), Turning );
			}
			yield return Stand( Both ? "attack_twohand_end" : "attack_onehand_shot_end", Turning, 1.5f );
			if ( P.Flag( "shotCoolDown" ) ) yield return Stay( C( Both ? "shotCoolDownTime" : "oneHandShotCoolDownTime" ), Turning );
		}
	}

	// Forward and side view have bullets of their own.
	private protected override ShotKind Shot( string name )
	{
		string way = P.Flag( "isFV" ) ? "FV" : "SV";
		float speed = MathF.Max( 1, C( (Both ? "shotSpeed" : "oneHandShotSpeed") + way ) );
		int look = Both ? 1 : 2;
		return new() { Speed = speed, Life = C( (Both ? "bulletMaxDistance" : "oneHandBulletMaxDistance") + way ) / speed, Trail = $"ef_en_eggpawnfc_bullet0{look}", HitEffect = $"ef_en_eggpawnfc_bullet_hit0{look}", HitSound = Both ? "enm_eggpawnfc_gun_hit" : "enm_eggpawnfc_bullet_hit" };
	}

	protected override void Marked( string mark )
	{
		if ( !Application.IsHeadless && mark.StartsWith( "RUN_STEP" ) ) He2Audio.PlayAt( Mount, "enm_eggpawnfc_foot", WorldPosition, 1, Home );
	}
}

/// <summary>The Egg Tank: turns to someone and fires three shells.</summary>
[Title( "Egg Tank" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggTank : HedgehogEnemy
{
	/// <summary>Degrees per second. Not in the game's files.</summary>
	const float Turning = 60;

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() )
			{
				Show( "idle_loop" );
				yield return Stay( 0.3f );
				continue;
			}
			Show( "move_loop" );
			yield return Stay( 5, Turning, () => Off < 10 || !Target.IsValid() );
			for ( int i = 0; i < P.Whole( "bulletContinuousShellingNum" ) && Target.IsValid(); i++ )
			{
				Motion.SetState( "attack_loop", true );
				yield return Until( "SHOTBULLET", 0.3f );
				var from = Motion.Bone( "Eff_muzzle" ).Position;
				Fire( "shell", from, Rotation.LookAt( TargetAt - from ) * Rotation.FromPitch( -P.Number( "bulletFiringAngle" ) ).Forward, Target );
				Say( "enm_eggtank_cannon_shot" );
				yield return Stay( P.Number( "bulletShellingInterval" ), Turning );
			}
			Show( "idle_loop" );
			yield return Stay( P.Number( "bulletCoolDownTime" ), Turning );
		}
	}

	private protected override ShotKind Shot( string name )
	{
		float speed = MathF.Max( P.Number( "bulletSpeed" ), 1 );
		return new() { Attack = "eggtank_bullet", Speed = speed, Life = P.Number( "bulletMaxFlyingDistance" ) / speed, Model = Info.Extra.FirstOrDefault(), ModelNose = Nose.X, Trail = "ef_en_eggtankfc_bullet01", TrailNose = Nose.X, HitEffect = "ef_en_eggtankfc_bullet01_hit01", HitSound = "enm_eggtank_cannon_exp" };
	}

	protected override string DeadSound => "enm_eggtank_dead";
}

/// <summary>The Moto Bug: a robot on one wheel that rushes at someone, drifts round and comes again.</summary>
[Title( "Moto Bug" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class Motora : HedgehogEnemy
{
	const float Turning = 240;

	protected override IEnumerator Live()
	{
		while ( true )
		{
			float speed = P.Number( "Speed" ) * M;
			if ( !Target.IsValid() ) { yield return Wander( "", 0, "", P.Number( "Speed" ), Turning, "idle_loop", "move_loop" ); continue; }
			Say( "enm_motora_dash" );
			yield return Stand( "attack_move_start", Turning, 1.5f );
			Hum = "enm_motora_run";
			var hurt = new HashSet<GameObject>();
			for ( float t = 0; t < 3; t += Time.Delta )
			{
				if ( t < 0.5f ) TurnTo( TargetAt - WorldPosition, Turning );
				Show( "attack_move_loop" );
				Mover.Move( WorldRotation.Forward * speed );
				if ( HitAround( Middle, Size.x + 0.3f * M, "zako_enemy_attack", hurt ) || Mover.AtEdge || Mover.Blocked.IsValid() ) break;
				if ( Target.IsValid() && t > 0.5f && Vector3.Dot( TargetAt - WorldPosition, WorldRotation.Forward ) < -2 * M ) break;
				yield return null;
			}
			Say( "enm_motora_drift" );
			Show( "attack_drift_loop" );
			for ( float t = 0; t < 1; t += Time.Delta )
			{
				if ( Target.IsValid() ) TurnTo( TargetAt - WorldPosition, Turning );
				Mover.Move( WorldRotation.Right * speed * 0.4f * (1 - t) );
				yield return null;
			}
			Hum = "";
			Show( "idle_loop" );
			yield return Stay( 1, Turning );
		}
	}

	protected override string DeadSound => "enm_motora_dead";
}
