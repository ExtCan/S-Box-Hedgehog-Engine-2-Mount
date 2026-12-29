using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The Egg Gunner and the Egg Stinger: rockets for those far away, a burst of bullets for those who are near. Stands or
/// hovers.
/// </summary>
[Title( "Egg Gunner" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggGunner : HedgehogEnemy
{
	string Where => Mover.Flies ? "air" : "ground";

	/// <summary>Degrees per second it turns between the shots. Not in the game's files.</summary>
	const float Turning = 120;

	protected override IEnumerator Live()
	{
		Mover.Flies = P.Flag( "appearParam.appearAir" );
		if ( P.Is( "appearParam.appearType", "APPEARTYPE_FALL" ) && !appeared )
		{
			appeared = true;
			Mover.Flies = false;
			yield return DropIn( P.Number( "appearParam.fallHeight" ), 20, "fall_loop", "fall_end", "enm_egggunner_land" );
		}
		while ( true )
		{
			Hum = Mover.Flies ? "enm_egggunner_fly" : "";
			if ( !Target.IsValid() )
			{
				yield return Wander( P.Text( "moveParam.moveType" ), He2Space.Position( P.Vector( "moveParam.twoPointOffset" ) ), P.Text( "moveParam.pathName" ), P.Number( "moveParam.speed" ), Turning, $"idle_{Where}_loop", $"move_{Where}_loop" );
				continue;
			}
			if ( InRange( "rocketParam" ) ) yield return Attack( "rocketParam", "rocket", "Eff_Muzzle_R", "enm_egggunner_missile_shot" );
			else if ( InRange( "vulcanParam" ) ) yield return Attack( "vulcanParam", "vulcan", "Eff_Muzzle_L", "enm_egggunner_vulcan_shot" );
			else
			{
				Show( $"idle_{Where}_loop" );
				yield return Stay( 0.2f, Turning );
			}
		}
	}
	bool appeared;

	bool InRange( string block ) => P.Number( block + ".attackMaxDistance" ) > 0 && TargetDistance <= P.Number( block + ".attackMaxDistance" ) && TargetDistance >= P.Number( block + ".attackMinDistance" );

	IEnumerator Attack( string block, string name, string muzzle, string cue )
	{
		var state = $"attack_{name}_{Where}";
		// Steps round to its enemy first.
		if ( Off > 45 && !Mover.Flies )
		{
			var turn = Off > 135 ? $"turn_{name}_180" : $"turn_{name}_90_{(TurnTo( TargetAt - WorldPosition, 0 ) > 0 ? "l" : "r")}";
			Motion.SetState( turn, true );
			yield return Stay( 2, Off / 0.6f, () => Motion.Finished && Off < 5 );
		}
		if ( name == "rocket" ) Say( "enm_egggunner_charge" );
		yield return Stand( state + "_start", Turning, 1.5f );
		Show( state + "_ready_loop" );
		yield return Stay( P.Number( block + ".waitTime" ), Turning );
		yield return Stay( 2, Turning, () => Off < P.Number( block + ".maxDegree", 15 ) );
		for ( int i = 0; i < P.Whole( block + ".num" ) && Target.IsValid(); i++ )
		{
			var from = Motion.Bone( muzzle ).Position;
			if ( Has( state ) ) Motion.SetState( state, true );
			Fire( name, from, TargetAt - from, Target );
			// The rocket's flash belongs to its motion
			if ( name == "vulcan" ) Burst( $"ef_en_{Info.Short}_vlc_shot01", from, Rotation.LookAt( TargetAt - from ) * Nose.X.Ahead() );
			Say( cue );
			yield return Stay( P.Number( block + ".rapidFireIntervalTime" ), Turning );
		}
		yield return Stand( state + "_end", 0, 2 );
		Show( $"idle_{Where}_loop" );
		yield return Stay( P.Number( block + ".intervalTime" ), Turning );
	}

	private protected override ShotKind Shot( string name )
	{
		if ( name == "vulcan" ) return new()
		{
			Speed = P.Number( "vulcanParam.speed" ), Life = P.Number( "vulcanParam.lifeTime" ), Trail = $"ef_en_{Info.Short}_vlc_bullet01", TrailNose = Nose.MinusX, HitEffect = $"ef_en_{Info.Short}_vlc_bullet_hit01", HitSound = "enm_egggunner_vulcan_hit",
		};
		var guide = $"guidedRocketParams[{P.Text( "rocketParam.guideStrength" ) switch { "MIDDLE" => 1, "HIGH" => 2, _ => 0 }}]";
		return new()
		{
			Speed = Config.Number( guide + ".speed", 5 ), Life = Config.Number( guide + ".lifeTime", 10 ), Seek = Config.Number( guide + ".searchDistance" ), Cone = Config.Number( guide + ".horzLimitDegree" ),
			Turn = Config.Number( guide + ".horzLimitDegree" ), Model = Info.Extra.FirstOrDefault(), ModelNose = Info.Short == "eggstinger" ? Nose.X : Nose.Z, Trail = $"ef_en_{Info.Short}_rkt_rocket01", HitEffect = $"ef_en_{Info.Short}_rkt_rocket_hit01", HitSound = "enm_egggunner_missile_hit",
		};
	}

	protected override IEnumerator StayStunned( float seconds )
	{
		// It has these states twice, for the ground and for the air.
		Say( "enm_common_stun" );
		yield return Stand( $"damage_stun_{Where}_start", 0, 2 );
		Show( $"damage_stun_{Where}_loop" );
		yield return Stay( seconds );
		yield return Stand( $"damage_stun_{Where}_end", 0, 3 );
		Recovered();
	}

	protected override string DeadSound => "enm_egggunner_dead";
}
