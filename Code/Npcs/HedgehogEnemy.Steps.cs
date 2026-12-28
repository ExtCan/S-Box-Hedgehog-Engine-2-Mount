using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>Steps most enemies are made of.</summary>
public abstract partial class HedgehogEnemy
{
	/// <summary>Flies or stands still for a while and turns to its enemy with this many degrees per second.</summary>
	protected IEnumerator Stay( float seconds, float turn = 0, Func<bool> until = null )
	{
		for ( float t = 0; t < seconds && until?.Invoke() != true; t += Time.Delta )
		{
			if ( turn > 0 && Target.IsValid() ) TurnTo( TargetAt - WorldPosition, turn );
			Mover.Move( 0 );
			yield return null;
		}
	}

	/// <summary>Plays a state to its end without going anywhere.</summary>
	protected IEnumerator Stand( string state, float turn = 0, float atMost = 5 )
	{
		var play = PlayOut( state, atMost );
		while ( play.MoveNext() )
		{
			if ( turn > 0 && Target.IsValid() ) TurnTo( TargetAt - WorldPosition, turn );
			Mover.Move( 0 );
			yield return null;
		}
	}

	/// <summary>How far its enemy is from straight ahead, degrees.</summary>
	protected float Off => MathF.Abs( TurnTo( TargetAt - WorldPosition, 0 ) );

	/// <summary>Goes somewhere until it is there or someone comes in sight.</summary>
	protected IEnumerator GoTo( Vector3 goal, float speed, float turn, string walk, float pace = 1 )
	{
		for ( float t = 0; t < 60 && !Target.IsValid(); t += Time.Delta )
		{
			var left = goal - WorldPosition;
			if ( !Mover.Flies ) left = left.WithZ( 0 );
			if ( left.Length < 0.3f * M ) break;
			var way = Mover.Towards( goal );
			bool facing = way.WithZ( 0 ).Length < 0.2f || MathF.Abs( TurnTo( way, turn ) ) < 30;
			Show( walk );
			Motion.Speed = pace;
			Mover.Move( !facing ? 0 : Mover.Flies ? way * MathF.Min( speed, left.Length / MathF.Max( Time.Delta, 0.001f ) ) : WorldRotation.Forward * speed );
			if ( Mover.AtEdge || Mover.Blocked.IsValid() && t > 1 && Mover.Velocity.Length < speed * 0.1f ) break;
			yield return null;
		}
		Motion.Speed = 1;
	}

	int leg;

	/// <summary>
	/// What it does while nobody is there: walks between its two points or along its path if its settings say so, otherwise
	/// goes back to its post and stands there. Returns after each stretch.
	/// </summary>
	protected IEnumerator Wander( string type, Vector3 offset, string pathName, float speed, float turn, string idle, string walk, float pace = 1 )
	{
		speed *= M;
		if ( type.StartsWith( "TWO", StringComparison.OrdinalIgnoreCase ) || type.Equals( "Offset", StringComparison.OrdinalIgnoreCase ) )
		{
			yield return GoTo( leg % 2 == 0 ? Post.PointToWorld( offset ) : Post.Position, speed, turn, walk, pace );
			if ( !Target.IsValid() ) leg++;
			yield break;
		}
		if ( type.Equals( "PATH", StringComparison.OrdinalIgnoreCase ) && StagePath.Find( Scene, pathName ) is { } path )
		{
			// Two metres at a time; there and back on a path that isn't closed.
			float at = leg * 2 * M, length = MathF.Max( path.Length, M );
			at = path.Closed ? at % length : at % (length * 2) is var there && there > length ? length * 2 - there : there;
			yield return GoTo( path.At( at ).Position, speed, turn, walk, pace );
			if ( !Target.IsValid() ) leg++;
			yield break;
		}
		if ( ((Post.Position - WorldPosition) with { z = Mover.Flies ? Post.Position.z - WorldPosition.z : 0 }).Length > M ) yield return GoTo( Post.Position, speed, turn, walk, pace );
		Show( idle );
		while ( !Target.IsValid() && MathF.Abs( TurnTo( Post.Rotation.Forward, turn ) ) > 1 ) { Mover.Move( 0 ); yield return null; }
		yield return Stay( 4, 0, () => Target.IsValid() );
	}

	/// <summary>Flies up until the ground is this many metres below.</summary>
	protected IEnumerator Rise( float metres )
	{
		for ( float t = 0; t < 3; t += Time.Delta )
		{
			var under = Scene.Trace.Ray( WorldPosition + Vector3.Up * M, WorldPosition + Vector3.Down * metres * M ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
			if ( !under.Hit ) yield break;
			Mover.Move( Vector3.Up * 3 * M );
			yield return null;
		}
	}

	/// <summary>Comes down from above.</summary>
	protected IEnumerator DropIn( float height, float speed, string loop, string land, string cue )
	{
		WorldPosition += Vector3.Up * height * M;
		Mover.Drop( speed * M, true );
		Show( loop );
		for ( float t = 0; t < 10 && !Mover.OnGround; t += Time.Delta ) { Mover.Move( 0 ); yield return null; }
		if ( cue is not null ) Say( cue );
		yield return Stand( land );
	}
}
