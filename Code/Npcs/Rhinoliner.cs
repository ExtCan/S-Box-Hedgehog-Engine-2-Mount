using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The Rhinoliner rides on the rails of a stage, jumps between them and drops bombs behind it. Where there is no rail it
/// drives on the ground and rushes at whoever it sees.
/// </summary>
[Title( "Rhinoliner" ), Category( "Hedgehog Engine 2" ), Icon( "train" )]
public sealed class Rhinoliner : HedgehogEnemy
{
	/// <summary>Degrees per second on the ground. Not in the game's files.</summary>
	const float Turning = 120;
	bool woken;

	protected override IEnumerator Live()
	{
		// It is put down beside its rail.
		StagePath rail = null;
		float along = 0;
		foreach ( var path in Scene.GetAllComponents<StagePath>() )
			if ( path.Kind == StagePathKind.Grind && path.Nearest( WorldPosition, 4 * M, out along ) ) { rail = path; break; }
		if ( rail is not null ) yield return Ride( rail, along );
		while ( true ) yield return Drive();
	}

	IEnumerator Ride( StagePath rail, float along )
	{
		Mover.Flies = true;
		Post = rail.At( along );
		int way = Vector3.Dot( rail.At( along ).Forward, WorldRotation.Forward ) < 0 ? -1 : 1;
		int action = 0;
		float speed = P.Number( "initializedSpeed" ), most = P.Number( "initializedMaxSpeed" ), gain = P.Number( "initializedAccleration" );
		if ( P.Flag( "isWaitStart" ) )
		{
			Show( "idle_loop" );
			var place = rail.At( along );
			WorldPosition = place.Position;
			while ( !Target.IsValid() && !woken ) yield return null;
			yield return PlayOut( "move_dash_start", 2 );
		}
		TimeUntil next = 1.5f;
		while ( rail.IsValid() )
		{
			speed = MathF.Min( most, speed + gain * Time.Delta );
			along += way * speed * M * Time.Delta;
			if ( rail.Closed ) along = (along % rail.Length + rail.Length) % rail.Length;
			else if ( along < 0 || along > rail.Length )
			{
				// The end of the line: over to the next one if its settings name it, back where that is allowed, or off.
				if ( NextJump( ref action ) is { } goal ) { yield return Leap( goal, speed ); yield return Board( goal ); yield break; }
				if ( P.Flag( "isUTurn" ) )
				{
					along = Math.Clamp( along, 0, rail.Length );
					yield return PlayOut( "turn", 2 );
					(way, speed) = (-way, P.Number( "initializedSpeed" ));
					continue;
				}
				Hidden = true;
				yield return Wait( 1 );
				if ( Marker.IsValid() ) Marker.Gone();
				GameObject.Destroy();
				yield break;
			}
			var at = rail.At( along );
			WorldTransform = new Transform( at.Position, Rotation.LookAt( at.Forward * way, at.Up ) );
			if ( Motion.State is not "attack_cannon" ) Show( speed > 25 ? "move_dash_loop" : "move_loop" );
			HitAround( Middle, Size.x + 0.3f * M, "zako_enemy_attack" );
			if ( next )
			{
				// Its list of things to do, one after the other. The game ties them to places we don't know.
				next = 2;
				switch ( ActionOf( action ) )
				{
					case "Attack": Drop(); action++; break;
					case "ChangeSpeed": most = P.Number( $"actionParametors[{action}].accelerationParam.speed", most ); speed = MathF.Min( speed, most ); gain = P.Number( $"actionParametors[{action}].accelerationParam.accel", gain ); action++; break;
					case "None": action = 0; break;
				}
			}
			yield return null;
		}
	}

	string ActionOf( int action ) => P.Text( $"actionParametors[{action}].actionType", "None" );

	/// <summary>Where the next jump of its list goes to.</summary>
	Vector3? NextJump( ref int action )
	{
		for ( ; ActionOf( action ) != "None"; action++ )
		{
			if ( ActionOf( action ) != "Jump" ) continue;
			var path = $"actionParametors[{action++}].pathParam.";
			if ( P.Is( path + "targetType", "ToObject" ) ) return P.Ids( path + "toObjectID" ).Select( id => StageEvents.Get( Scene ).Find( id ) ).FirstOrDefault( o => o.IsValid() )?.WorldPosition;
			return WorldTransform.PointToWorld( He2Space.Position( P.Vector( path + "distPosition" ) ) );
		}
		return null;
	}

	IEnumerator Board( Vector3 at )
	{
		foreach ( var path in Scene.GetAllComponents<StagePath>() )
			if ( path.Kind == StagePathKind.Grind && path.Nearest( at, 4 * M, out float along ) ) { yield return Ride( path, along ); yield break; }
		Mover.Flies = false;
	}

	IEnumerator Leap( Vector3 goal, float speed )
	{
		Say( "enm_rhinoliner_jump" );
		Motion.SetState( "jump_start", true );
		var from = WorldPosition;
		float seconds = MathF.Max( 0.4f, from.Distance( goal ) / M / MathF.Max( speed, 10 ) );
		float height = StageRules.Current.Gravity * seconds * seconds / 8;
		for ( float t = 0; t < seconds; t += Time.Delta )
		{
			float part = t / seconds;
			WorldPosition = Vector3.Lerp( from, goal, part ) + Vector3.Up * height * 4 * part * (1 - part);
			TurnTo( goal - from, 360 );
			yield return null;
		}
		WorldPosition = goal;
		Motion.SetState( "jump_end", true );
	}

	/// <summary>A bomb out of its cannon, backwards.</summary>
	void Drop()
	{
		Motion.SetState( "attack_cannon", true );
		Fire( "bomb", Motion.Bone( "Eff_Muzzle" ).Position, -WorldRotation.Forward + Vector3.Up * 0.5f, null );
		Say( "enm_rhinoliner_bomb_shot" );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = 8, Life = 3, Radius = 0.7f, Falls = true, Blast = 2.5f, Model = Info.Extra.FirstOrDefault(), Trail = "ef_en_rhinoliner_bomb01", HitSound = "enm_rhinoliner_bomb_exp",
	};

	IEnumerator Drive()
	{
		float speed = P.Number( "initializedSpeed", 20 );
		if ( !Target.IsValid() ) { yield return Wander( "", 0, "", speed * 0.3f, Turning, "idle_loop", "move_loop" ); yield break; }
		for ( float t = 0; t < 2 && Target.IsValid() && Off > 5; t += Time.Delta ) { TurnTo( TargetAt - WorldPosition, Turning ); Show( "idle_loop" ); Mover.Move( 0 ); yield return null; }
		yield return Stand( "move_dash_start", Turning * 0.5f, 2 );
		Show( "move_dash_loop" );
		var hurt = new HashSet<GameObject>();
		for ( float t = 0; t < 2.5f; t += Time.Delta )
		{
			speed = MathF.Min( P.Number( "initializedMaxSpeed", 30 ), speed + P.Number( "initializedAccleration", 10 ) * Time.Delta );
			Mover.Move( WorldRotation.Forward * speed * M );
			HitAround( Middle, Size.x + 0.4f * M, "zako_enemy_attack", hurt );
			if ( Mover.AtEdge || Mover.Blocked.IsValid() && !hurt.Contains( EnemyHits.Victim( Mover.Blocked ) ) ) break;
			if ( Target.IsValid() && Vector3.Dot( TargetAt - WorldPosition, WorldRotation.Forward ) < -4 * M ) break;
			yield return null;
		}
		if ( Target.IsValid() && TargetDistance < 20 ) { Drop(); yield return Stay( 1 ); }
		yield return Stand( "turn", 0, 2 );
	}

	/// <summary>The stage told it to start.</summary>
	internal void Wake() => woken = true;

	protected override float FlyTime => 0.8f;

	/// <summary>In a stage it waits for its signal. On its own it has to see somebody; how far is not in the game's files.</summary>
	protected override float UsualSight => Marker.IsValid() ? 0 : 30;
}
