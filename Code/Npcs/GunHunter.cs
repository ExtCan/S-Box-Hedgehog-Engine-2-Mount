using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The G.U.N. soldier robot: raises its cannon arm when it sees someone, turns to them on the spot and fires a slow bullet
/// when they are near enough.
/// </summary>
[Title( "Gun Hunter" ), Category( "Hedgehog Engine 2" ), Icon( "smart_toy" )]
public sealed class GunHunter : HedgehogEnemy
{
	bool appeared;

	/// <summary>Degrees the arm reaches to each side in the clips; it steps round for more. Not in the game's files.</summary>
	const float ArmReach = 45;

	protected override IEnumerator Live()
	{
		if ( !appeared )
		{
			appeared = true;
			if ( P.Is( "appearType", "APPEARTYPE_FALL" ) ) yield return DropIn( P.Number( "fallHeight" ), P.Number( "fallSpeed" ), "fall_loop", "land", "enm_gunhunter_land" );
			else if ( P.Is( "appearType", "APPEARTYPE_DOOMEYE" ) ) yield return RiseUp();
			else if ( P.Is( "appearType", "APPEARTYPE_CROUCH" ) )
			{
				Show( "idle_sit_loop" );
				while ( !Target.IsValid() ) { Mover.Move( 0 ); yield return null; }
				yield return Stand( "standup_combat" );
			}
		}
		while ( true )
		{
			if ( Target.IsValid() ) yield return Fight();
			Show( "idle_loop" );
			yield return Stay( 5, 0, () => Target.IsValid() );
			if ( !Target.IsValid() && P.Flag( "attackParam.playSeekAnimation" ) ) { Motion.SetState( "seek" ); yield return Stay( 4, 0, () => Target.IsValid() || Motion.State != "seek" ); }
		}
	}

	/// <summary>Comes out of a black hole a Doom's Eye opened in the ground.</summary>
	IEnumerator RiseUp()
	{
		var floor = WorldPosition;
		float height = P.Number( "upHeight" ), speed = P.Number( "upSpeed", 3 );
		Burst( "ef_en_gunhunter_gate01_loop", floor, WorldRotation );
		Show( "idle_summon_loop" );
		Say( "enm_gunhunter_appear" );
		for ( float up = -height; up < 0; up += speed * Time.Delta )
		{
			WorldPosition = floor + Vector3.Up * up * M;
			yield return null;
		}
		WorldPosition = floor;
	}

	IEnumerator Fight()
	{
		Say( "enm_gunhunter_ready1" );
		yield return Stand( "shot_ready_look_start" );
		while ( Target.IsValid() )
		{
			yield return Face();
			if ( !Target.IsValid() ) break;
			if ( TargetDistance > P.Number( "attackParam.attackDistance" ) || Senses.VisibleHostiles.Count == 0 )
			{
				Show( "shot_ready_loop" );
				yield return Stay( 0.2f );
				continue;
			}
			Say( "enm_gunhunter_charge" );
			for ( float t = 0; t < P.Number( "attackParam.attackChargeTime" ); t += Time.Delta )
			{
				Aim();
				Mover.Move( 0 );
				yield return null;
			}
			Aim();
			var muzzle = Motion.Bone( "Eff_Muzzle" ).Position;
			Motion.SetState( "shot", true );
			Fire( "bullet", muzzle, TargetAt - muzzle, Target );
			Say( "enm_gunhunter_shot" );
			for ( float t = 0; t < P.Number( "attackParam.attackInterval" ); t += Time.Delta )
			{
				Aim();
				Mover.Move( 0 );
				yield return null;
			}
		}
		yield return Stand( "shot_end" );
	}

	void Aim() => Motion.Set( "LR", Math.Clamp( -TurnTo( TargetAt - WorldPosition, 0 ) / ArmReach, -1, 1 ) );

	/// <summary>Steps round when the arm doesn't reach.</summary>
	IEnumerator Face()
	{
		float off = TurnTo( TargetAt - WorldPosition, 0 );
		if ( MathF.Abs( off ) < ArmReach ) { Aim(); yield break; }
		var state = MathF.Abs( off ) > 135 ? "turn_180" : off > 0 ? "turn_l" : "turn_r";
		Motion.Set( "LR", 0 );
		Motion.SetState( state, true );
		Say( "enm_gunhunter_trun" );
		yield return Until( "rotatable", 1 );
		// Round within what is left of the clip.
		float rate = MathF.Abs( off ) / 0.5f;
		yield return Stay( 3, rate, () => Off < 3 || Motion.State != state );
		yield return Stay( 2, rate, () => Motion.State != state );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = P.Number( "attackParam.bulletSpeed" ), Trail = "ef_en_gunhunter_bullet01", HitEffect = "ef_en_gunhunter_bullet_hit01", HitSound = "enm_gunhunter_bullet_hit", Radius = 0.3f,
	};
}
