using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The Egg Guardian: big and slow. Shoots its fists at those far away, one after the other, and sweeps those in reach with
/// bullets while it waits for new ones.
/// </summary>
[Title( "Egg Guardian" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class EggGuardian : HedgehogEnemy
{
	float Turning => C( "rotateSpeed" );
	protected override float Patience => P.Number( "eyesightLostDelayTime" );

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() )
			{
				Show( "IDLE" );
				yield return Stay( 6, 0, () => Target.IsValid() );
				if ( !Target.IsValid() ) yield return Stand( "SEEK" );
				continue;
			}
			yield return Face();
			if ( TargetDistance > C( "vulcanRange" ) ) yield return Fists();
			else yield return Sweep();
		}
	}

	IEnumerator Face()
	{
		if ( Off < 30 ) yield break;
		float off = TurnTo( TargetAt - WorldPosition, 0 );
		Say( "enm_eggguardian_turn" );
		Motion.SetState( MathF.Abs( off ) > 135 ? "TURN_180" : off > 0 ? "TURN_L090" : "TURN_R090", true );
		yield return Stay( 2, Turning, () => Motion.Finished && Off < 5 );
	}

	IEnumerator Fists()
	{
		Say( "enm_eggguardian_rocket_ready" );
		yield return Stand( "BS_ROCKETHAND_READY_START", Turning, 2 );
		yield return Stay( C( "startShootRocketPunchWaitTime" ), Turning );
		foreach ( var side in new[] { "R", "L" } )
		{
			Motion.SetState( $"BS_ROCKETHAND_{side}", true );
			yield return Until( $"{side}_HAND_SHOT", 0.5f );
			var from = Motion.Bone( $"ForeArm_{side}" ).Position;
			Fire( side, from, TargetAt - from, Target );
			Say( "enm_eggguardian_rocket_shot" );
			yield return Stay( 1.2f, Turning );
		}
		yield return Stay( C( "revivalArmsWaitTime" ) );
		Say( "enm_eggguardian_rocket_appear" );
		yield return Stand( "REVIVAL_HAND" );
	}

	IEnumerator Sweep()
	{
		yield return Stand( "VULCAN_READY_START", Turning, 2 );
		yield return Stay( C( "readyVulcanWaitTime" ), Turning );
		Show( "VULCAN_LOOP" );
		Hum = "enm_eggguardian_vulcan_rotate";
		TimeUntil next = 0;
		// One sweep takes about two seconds; the file only says that it is one.
		for ( float t = 0; t < 2 && Target.IsValid(); t += Time.Delta )
		{
			TurnTo( TargetAt - WorldPosition, Turning * C( "vulcanRotateSpeedRate" ) );
			if ( next )
			{
				next = C( "vulcanIntervalTime" );
				// Both arms at once, each the way it points.
				foreach ( var side in new[] { "R", "L" } )
				{
					var muzzle = Motion.Bone( $"ForeArm_{side}" ).Position;
					Fire( "bullet", muzzle, muzzle - Motion.Bone( $"UpperArm_{side}" ).Position, null );
				}
				Say( "enm_eggguardian_vulcan_shot" );
			}
			Mover.Move( 0 );
			yield return null;
		}
		Hum = "";
		yield return Stand( "VULCAN_END", 0, 2 );
		yield return Stay( C( "startShootVulcanWaitTime" ), Turning );
	}

	private protected override ShotKind Shot( string name ) => name == "bullet"
		? new() { Speed = C( "vulcanSpeed" ), Life = C( "vulcanRange" ) / MathF.Max( C( "vulcanSpeed" ), 1 ), Radius = C( "vulcanRadius" ) / 2, Trail = "ef_en_eggguardian_bullet01", TrailNose = Nose.X, HitEffect = "ef_en_eggguardian_bullet_hit01", HitSound = "enm_eggguardian_vulcan_hit" }
		: new()
		{
			Speed = C( "rocketPunchSpeed" ), Life = C( "rocketPunchLifeTime" ), Turn = C( "rocketPunchHomingAngularSpeed" ), TurnTime = C( "rocketPunchHomingOnTime" ), Radius = 0.6f, Model = Info.Extra.FirstOrDefault( m => m.Contains( name == "L" ? "punch_l" : "punch_r" ) ),
			// As they are on its stretched out arms
			ModelNose = name == "L" ? Nose.X : Nose.MinusX,
			Trail = "ef_en_eggguardian_rockethand01", TrailNose = Nose.X, HitEffect = "ef_en_eggguardian_rockethand_hit01", HitSound = "enm_eggguardian_rocket_exp",
		};

	protected override void Interrupted() => Hum = "";
}
