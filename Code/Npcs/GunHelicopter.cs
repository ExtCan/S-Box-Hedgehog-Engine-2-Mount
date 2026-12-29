using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>The helicopters of G.U.N.: fly along a path or hover at a distance and fire rockets.</summary>
[Title( "G.U.N. Helicopter" ), Category( "Hedgehog Engine 2" ), Icon( "flight" )]
public sealed class GunHelicopter : HedgehogEnemy
{
	/// <summary>Degrees per second. Not in the game's files.</summary>
	const float Turning = 60;
	bool woken;
	internal void Wake() => woken = true;

	/// <summary>All rockets of this part of the game burst with this one. The two effects named after its own rocket are its flame, and burn for ever.</summary>
	const string Explosion = "ef_com_missile_exp01";

	/// <summary>Nothing in the files says how far it sees, so: as far as its rockets go.</summary>
	protected override float UsualSight => Math.Clamp( Speed * P.Number( "attackCannonLifeTime", 2 ), 30, 60 );
	float Speed => P.Number( "attackCannonSpeed", 20 );

	protected override string DeadEffect => Explosion;
	protected override string DeadSound => "enm_common_dead";
	protected override float FlyTime => P.Number( "blowOffTime", 2 );

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		bool attacksOnTheWay = P.Flag( "isAttackWhileMoving" );
		if ( StagePath.Find( Scene, P.Text( "pathName" ) ) is { } path && !P.Is( "moveType", "Fixed" ) )
		{
			Show( Idle );
			bool hides = Marker.IsValid() && P.Is( "eventDrivenType", "HideToMove" );
			Hidden = hides;
			while ( hides && !woken ) yield return null;
			Hidden = false;
			TimeUntil shot = P.Number( "attackCannonReadyTime" );
			for ( float along = 0; path.IsValid() && along < path.Length; along += P.Number( "moveSpeed" ) * M * Time.Delta )
			{
				var at = path.At( along );
				WorldPosition = at.Position;
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( at.Forward.WithZ( 0 ) ) * Rotation.FromPitch( 10 ), Time.Delta * 3 );
				if ( attacksOnTheWay && shot && Target.IsValid() ) { shot = MathF.Max( P.Number( "attackCannonCycleTime" ), 0.5f ); Launch(); }
				yield return null;
			}
			if ( Marker.IsValid() ) { Marker.Gone(); GameObject.Destroy(); yield break; }
			Post = WorldTransform;
		}
		while ( true )
		{
			Show( Idle );
			if ( !Target.IsValid() ) { yield return Stay( 0.3f ); continue; }
			yield return Hover( MathF.Max( P.Number( "attackCannonReadyTime" ), 1 ) );
			if ( Target.IsValid() ) Launch();
			yield return Hover( MathF.Max( P.Number( "attackCannonCycleTime" ), 1 ) );
		}
	}

	string Idle => Has( Info.Idle ) ? Info.Idle : Motion.State;

	/// <summary>Keeps its distance, a little above whoever it hunts.</summary>
	IEnumerator Hover( float seconds )
	{
		for ( float t = 0; t < seconds && Target.IsValid(); t += Time.Delta )
		{
			TurnTo( TargetAt - WorldPosition, Turning );
			var to = (Target.WorldPosition - WorldPosition).WithZ( 0 );
			var wish = to.Normal * Math.Clamp( to.Length / M - 22, -8, 8 ) + Vector3.Up * Math.Clamp( (Target.WorldPosition.z - WorldPosition.z) / M + 7, -5, 5 );
			Mover.Move( wish * M );
			yield return null;
		}
	}

	int tube;
	void Launch()
	{
		var from = Motion.Bone( tube++ % 2 == 0 ? "Missile_A_L" : "Missile_A_R" ).Position;
		var way = TargetAt - from;
		Fire( "rocket", from, way, Target );
		Burst( $"ef_en_{Info.Short}_missile01_shot01", from, Rotation.LookAt( way ) * Nose.X.Ahead() );
		Say( "enm_egggunner_missile_shot" );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = Speed, Life = MathF.Max( P.Number( "attackCannonLifeTime" ), 40 / MathF.Max( P.Number( "attackCannonSpeed" ), 1 ) ), Blast = P.Number( "attackCannonRadius" ), Model = Info.Extra.FirstOrDefault(), ModelNose = Nose.X,
		Trail = $"ef_en_{Info.Short}_missile01", HitEffect = Explosion, HitSound = "enm_egggunner_missile_hit",
	};
}
