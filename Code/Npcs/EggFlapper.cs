using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The Egg Flapper hovers in its place. Depending on its kind it does nothing else, fires a cannon, puts its spikes out and
/// in again, or has lightning strike the ground below it.
/// </summary>
[Title( "Egg Flapper" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggFlapper : HedgehogEnemy
{
	/// <summary>Degrees per second. Not in the game's files.</summary>
	const float Turning = 90;

	/// <summary>Spikes are out: whoever touches it is hurt, also with a homing attack.</summary>
	[Sync] bool Spikes { get; set; }
	TimeUntil nextStrike;

	string Way => P.Text( "actionType" );

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		Hum = "enm_eggflapper_move";
		while ( true )
		{
			if ( Way == "Cannon" && Target.IsValid() ) yield return Cannon();
			else if ( Way == "Thunder" && Target.IsValid() ) yield return Thunder();
			else if ( Way == "Needle" ) yield return Needles();
			else
			{
				yield return Wander( P.Text( "moveType" ), He2Space.Position( P.Vector( "moveOffset" ) ), P.Text( "pathName" ), P.Number( "moveSpeed" ), Turning, "IDLE", "MOVE" );
				if ( Target.IsValid() ) yield return Stay( 0.5f, P.Is( "orientationForMoveTypeFix", "Player" ) ? Turning : 0 );
			}
		}
	}

	IEnumerator Cannon()
	{
		yield return Stand( "LOOK", Turning, 1.5f );
		Say( "enm_eggflapper_missile_charge" );
		Motion.SetState( "ATTACK", true );
		yield return Stay( P.Number( "attackCannonReadyTime" ), Turning );
		var from = Motion.Bone( "Missile_eff" ).Position;
		Motion.SetState( "ATTACK_END", true );
		Fire( "missile", from, TargetAt - from, Target );
		Say( "enm_eggflapper_missile_shot" );
		yield return Stay( P.Number( "attackCannonCycleTime" ), Turning );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = P.Number( "attackCannonSpeed" ), Life = P.Number( "attackCannonLifeTime" ), Blast = P.Number( "attackCannonRadius" ), Model = Info.Extra.FirstOrDefault(), ModelNose = Nose.X,
		Trail = "ef_en_eggflappercan_missile01", TrailNose = Nose.X, HitEffect = "ef_en_eggflappercan_missile_hit01", HitSound = "enm_eggflapper_missile_hit",
	};

	IEnumerator Needles()
	{
		yield return Stay( P.Number( "attackNeedleOffTime" ), 0 );
		Say( "enm_eggflapper_thorn_out" );
		Spikes = true;
		yield return Stand( "ATTACK", 0, 1 );
		Show( "ATTACK_LOOP" );
		yield return Stay( P.Number( "attackNeedleOnTime" ) );
		Say( "enm_eggflapper_thorn_in" );
		Spikes = false;
		yield return Stand( "ATTACK_END", 0, 1 );
	}

	/// <summary>Lightning straight down, as far as the ground.</summary>
	IEnumerator Thunder()
	{
		Show( "ATTACK" );
		if ( nextStrike )
		{
			nextStrike = 1;
			Say( "enm_eggflapper_thunder" );
			Lightning();
		}
		var ground = Scene.Trace.Ray( Middle, Middle + Vector3.Down * 20 * M ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run().EndPosition;
		for ( var at = Middle; at.z > ground.z; at += Vector3.Down * M ) HitAround( at, 0.5f * M, "eggflapper_thunder" );
		yield return Stay( 0.2f );
		if ( !Target.IsValid() ) Show( "IDLE" );
	}

	/// <summary>Seconds a bolt is left on. Its effect has no end of its own.</summary>
	const float BoltTime = 0.6f;
	HedgehogEffect bolt;
	TimeUntil boltOver;

	[Rpc.Broadcast]
	void Lightning()
	{
		if ( Application.IsHeadless || Mount is null ) return;
		if ( bolt.IsValid() ) bolt.GameObject.Destroy();
		bolt = He2Effects.Play( Mount, Home, "ef_en_eggflappertnd_thunderbolt01", new Transform( Middle, WorldRotation ) );
		boltOver = BoltTime;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( bolt.IsValid() && boltOver ) bolt.GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( bolt.IsValid() ) bolt.GameObject.Destroy();
		base.OnDestroy();
	}

	protected override void Think()
	{
		if ( Spikes ) HitAround( Middle, Size.x + 0.3f * M, "eggflapper_needle" );
		base.Think();
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Spikes && (e.DamageInfo.Tags.Contains( HomingTags.Homing ) || e.DamageInfo.Tags.Contains( HomingTags.Spin )) ) e.Cancelled = true;
		else base.OnDamaging( e );
	}

	protected override void Interrupted() => Spikes = false;
	protected override string DeadSound => "enm_eggflapper_dead";
}
