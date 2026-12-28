using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// Ladders. None of his stages has one, but his machine holds all the moves of a climber: leaps from grip to grip, up and down,
// and hanging in between. How far and how fast each of them goes is in its clip.
public sealed partial class PlayableCharacter
{
	/// <summary>How near the ladder is that he takes hold of, units: a little more than the ball he runs into things with.</summary>
	const float Grasp = (ShadowMotion.Radius + 0.1f) * He2Space.Scale;
	/// <summary>How far above his middle his upper hand is while he hangs there, units, as his clips have it.</summary>
	const float Grip = 0.48f * He2Space.Scale;

	Collider ladder;
	bool climbing, letGo, leftUp;
	Vector3 climbed;

	/// <summary>
	/// One step on a ladder, once he has pushed towards it, until he lets go or comes to one of its ends. False when there is
	/// nothing to climb.
	/// </summary>
	bool Climb( float dt )
	{
		var was = ladder;
		ladder = animator.IsValid() ? Ladder() : null;
		// One he has jumped off doesn't catch him again before he is away from it.
		letGo &= ladder.IsValid();
		bool rests = climbing && (animator.Finished || animator.State is "CLIMBING_IDLE_L" or "CLIMBING_IDLE_R");
		// How much of it is above his middle.
		float left = (ladder ?? was) is { IsValid: true } near ? near.GetWorldBounds().Maxs.z - Middle.z : 0;
		if ( climbing && !ladder.IsValid() )
		{
			// Past its upper end the leap goes on over the edge.
			if ( left < 0 ) motion.Vault( (left + FeetBelow) / He2Space.Scale + 0.1f, MotionSpace.Axes( -Up ) );
			return climbing = false;
		}
		if ( !ladder.IsValid() || letGo ) return false;
		var (up, ahead) = Along( ladder );
		if ( !climbing )
		{
			if ( Boosting || State is not (MoveState.Stand or MoveState.Run or MoveState.Jump or MoveState.DoubleJump or MoveState.Fall or MoveState.WallJump) ) return false;
			if ( left < Grip || Vector3.Dot( MotionSpace.Direction( Aim() ), ahead ) < 0.7f ) return false;
			(climbing, leftUp, climbed) = (true, false, default);
			animator.SetState( "CLIMBING_START", true );
			rests = false;
		}
		// Hurt or thrown while he hangs there.
		else if ( motion.State is not (MoveState.Stand or MoveState.Fall) ) return climbing = false;

		var taps = tapped;
		tapped = MotionButtons.None;
		if ( (taps & (MotionButtons.Jump | MotionButtons.Stomp)) != 0 )
		{
			if ( (taps & MotionButtons.Jump) != 0 ) motion.KickOff( MotionSpace.Axes( -ahead ) );
			letGo = true;
			return climbing = false;
		}
		if ( rests )
		{
			string hand = leftUp ? "L" : "R";
			// He doesn't stay where his upper hand finds no rung.
			bool ends = left < Grip && stick.x > -0.05f;
			if ( MathF.Abs( stick.x ) < 0.05f && !ends ) animator.SetState( "CLIMBING_IDLE_" + hand );
			else
			{
				animator.SetState( stick.x > 0 || ends ? $"CLIMBING_{hand}_UP" : $"CLIMBING_DOWN_{hand}", true );
				leftUp = !leftUp;
			}
		}
		float move = Vector3.Dot( climbed, up );
		climbed = default;
		var middle = Middle;
		if ( move != 0 && Scene.Trace.Sphere( 8, middle, middle + up * (move + MathF.Sign( move ) * FeetBelow) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run() is { Hit: true } end )
		{
			// The ground under the ladder, or something in his way up.
			if ( move < 0 )
			{
				StandAt( MotionSpace.Metres( end.HitPosition ), MotionSpace.Axes( ahead ) );
				return climbing = false;
			}
			move = 0;
		}
		// His hands and feet are on the plane of the rungs.
		var centre = ladder.GetWorldBounds().Center;
		middle = centre + up * (Vector3.Dot( middle - centre, up ) + move) - ahead * FeetBelow;
		StandAt( MotionSpace.Metres( middle - Vector3.Up * FeetBelow ), MotionSpace.Axes( ahead ) );
		(Up, Facing, Speed) = (-ahead, up, up * move / dt);
		wanted = middle - Vector3.Up * OldBody.Low;
		return true;
	}

	/// <summary>
	/// The ladder in front of him. The engine marks them with a tag on a trigger, and looks for them no further than the
	/// player's body reaches, which here is much smaller than he is.
	/// </summary>
	Collider Ladder() =>
		Scene.Trace.Sphere( Grasp, Middle, Middle + Vector3.Up ).HitTriggersOnly().WithTag( "ladder" ).Run() is { Hit: true } hit ? hit.Collider : null;

	/// <summary>Which way a ladder goes up and which way one looks at it from here: through its thinner side.</summary>
	(Vector3 Up, Vector3 Ahead) Along( Collider ladder )
	{
		var size = ladder.LocalBounds.Size * ladder.WorldScale;
		var ahead = MathF.Abs( size.x ) <= MathF.Abs( size.y ) ? ladder.WorldRotation.Forward : ladder.WorldRotation.Left;
		return (ladder.WorldRotation.Up, Vector3.Dot( ladder.GetWorldBounds().Center - Middle, ahead ) < 0 ? -ahead : ahead);
	}
}
