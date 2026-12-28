using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The G.U.N. Beetle hovers in its place or flies to and fro. One kind only watches, one shoots slow bullets, one wraps
/// itself in lightning now and then.
/// </summary>
[Title( "Beetle" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class Beetle : HedgehogEnemy
{
	bool Gun => P.Is( "beetleType", "GUNBEETLE" );
	bool Spark => P.Is( "beetleType", "SPARKBEETLE" );
	string Idle => Info.Idle;

	/// <summary>Lightning around it: a homing attack ends badly.</summary>
	[Sync, Change( nameof( BarrierChanged ) )] bool Barrier { get; set; }
	HedgehogEffect lightning;
	TimeUntil barrierTurn;

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		Hum = "enm_beetle_move";
		while ( true )
		{
			if ( Gun && Target.IsValid() ) yield return Shoot();
			else yield return Wander( P.Text( "moveParam.moveType" ), He2Space.Position( P.Vector( "moveParam.destOffset" ) ), P.Text( "moveParam.pathName" ), P.Number( "moveParam.moveSpeed" ), Turning, Idle, Idle );
			// Those without a gun only look at their enemy.
			if ( !Gun && Target.IsValid() ) yield return Stay( 0.5f, Turning );
		}
	}

	/// <summary>Degrees per second. Not in the game's files.</summary>
	const float Turning = 90;

	IEnumerator Shoot()
	{
		yield return Stay( 3, Turning, () => Off < 5 );
		Say( "enm_beetle_charge" );
		Motion.SetState( "ShotReady", true );
		yield return Stay( P.Number( "attackParam.prepareTime" ), Turning );
		var muzzle = Motion.Bone( "Eff_Muzzle" ).Position;
		Motion.SetState( "Shot", true );
		Fire( "bullet", muzzle, TargetAt - muzzle, Target );
		Say( "enm_beetle_shot" );
		yield return Stay( P.Number( "attackParam.attackInterval" ), Turning );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = P.Number( "attackParam.bulletSpeed" ), Trail = "ef_en_gunbeetle_bullet01", HitEffect = "ef_en_gunbeetle_bullet_hit01", HitSound = "enm_beetle_bullet_hit",
	};

	protected override void Think()
	{
		if ( Spark && !Stunned && barrierTurn )
		{
			bool always = P.Is( "barrierParam.deploymentType", "Always" );
			Barrier = always || !Barrier;
			barrierTurn = always ? float.MaxValue : P.Number( Barrier ? "barrierParam.barrierTime" : "barrierParam.barrierInterval" );
		}
		if ( Barrier ) HitAround( Middle, Size.x + 0.4f * M, "zako_enemy_attack" );
		base.Think();
	}

	CuePlayback crackle;

	protected override void OnDisabled()
	{
		crackle?.Stop();
		base.OnDisabled();
	}

	void BarrierChanged( bool was, bool now )
	{
		if ( Application.IsHeadless ) return;
		if ( lightning.IsValid() ) lightning.Stop();
		crackle?.Stop();
		crackle = now && Mount is not null ? He2Audio.PlayOn( Mount, "enm_beetle_barrier", GameObject, Vector3.Up * Size.z, 1, Home ) : null;
		lightning = now ? He2Effects.PlayOnBone( Renderer, "Hips", Mount, Home, "ef_en_monobeetle_spark_loop01" ) : null;
	}

	/// <summary>Attacks with the own body fail while the lightning is there. Shots don't.</summary>
	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Barrier && (e.DamageInfo.Tags.Contains( HomingTags.Homing ) || e.DamageInfo.Tags.Contains( HomingTags.Spin )) ) e.Cancelled = true;
		else base.OnDamaging( e );
	}

	protected override void Interrupted()
	{
		Barrier = false;
		barrierTurn = P.Number( "barrierParam.barrierInterval" );
	}

	protected override string DeadSound => "enm_beetle_dead";
}
