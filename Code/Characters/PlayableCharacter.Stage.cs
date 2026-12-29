using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// What objects of a stage do to him.
public sealed partial class PlayableCharacter : IStageActor
{
	/// <summary>As it is at this moment: what he met just before this in the same step may have thrown him.</summary>
	Vector3 IStageActor.Velocity => motion is null ? Speed : MotionSpace.Units( motion.Velocity );
	bool IStageActor.Riding => State is MoveState.Grind or MoveState.Ride or MoveState.RailHop;
	StagePath IStageActor.Rail => State == MoveState.Grind ? (motion.RidingPath as RidePath)?.Path : null;

	/// <summary>Objects may belong to another machine than the player: whatever they do is done where he moves.</summary>
	void IStageActor.Launch( StageLaunch launch )
	{
		if ( IsProxy ) LaunchOwner( launch.Velocity, launch.From ?? default, launch.From.HasValue, launch.NoControl, launch.KeepDistance, launch.KeepTime, launch.Grounded, launch.Route );
		else Throw( launch );
	}

	[Rpc.Owner]
	void LaunchOwner( Vector3 velocity, Vector3 from, bool hasFrom, float noControl, float keepDistance, float keepTime, bool grounded, bool route ) =>
		Throw( new StageLaunch { Velocity = velocity, From = hasFrom ? from : null, NoControl = noControl, KeepDistance = keepDistance, KeepTime = keepTime, Grounded = grounded, Route = route } );

	void Throw( StageLaunch launch ) => motion?.Launch( new MotionLaunch
	{
		Velocity = MotionSpace.Metres( launch.Velocity ),
		From = launch.From is { } from ? MotionSpace.Metres( from ) : null,
		NoControl = launch.NoControl,
		KeepDistance = launch.KeepDistance / He2Space.Scale,
		KeepTime = launch.KeepTime,
		Grounded = launch.Grounded,
		Route = launch.Route,
	} );

	bool IStageActor.Hang( IHandhold from, Vector3 velocity, string pose )
	{
		if ( from is not Component { IsValid: true } thing ) return false;
		if ( IsProxy ) HangOwner( thing.GameObject, velocity, pose );
		else HangHere( thing.GameObject, velocity, pose );
		return true;
	}

	[Rpc.Owner]
	void HangOwner( GameObject from, Vector3 velocity, string pose ) => HangHere( from, velocity, pose );

	/// <summary>He is wherever his hand has to be for the hold, whatever the pose does with it.</summary>
	void HangHere( GameObject from, Vector3 velocity, string pose )
	{
		if ( motion is null || !animator.IsValid() || !Body.IsValid() || from?.GetComponent<IHandhold>() is not { } hold ) return;
		HangsFrom = from;
		var grip = hold.Grip;
		var reach = Body.WorldRotation.Inverse * (animator.Bone( Hand ).Position - Body.WorldPosition);
		// The bones are those of the last picture. Put here since then, or after a long one, his hand is still where he was.
		if ( reach.Length > 2.5f * He2Space.Scale ) reach = Vector3.Up * 1.3f * He2Space.Scale;
		// Not everybody has the pose: those fly along as if something had thrown them.
		if ( animator.Player?.Machine is { } machine && machine.FindState( pose ) is null ) pose = "SPRING_JUMP";
		motion.Hang( MotionSpace.Metres( grip.Position - grip.Rotation * reach ), MotionSpace.Axes( grip.Rotation.Forward ), MotionSpace.Axes( grip.Rotation.Up ), MotionSpace.Metres( velocity ), pose );
	}

	void IStageActor.Ride( StagePath path, float distance, float speed )
	{
		if ( IsProxy ) RideOwner( path, distance, speed );
		else RideOwnerHere( path, distance, speed );
	}

	[Rpc.Owner]
	void RideOwner( StagePath path, float distance, float speed ) => RideOwnerHere( path, distance, speed );

	void RideOwnerHere( StagePath path, float distance, float speed ) =>
		motion?.Ride( world.Line( path ), distance / He2Space.Scale, speed / He2Space.Scale, path.Kind == StagePathKind.Grind );

	void IStageActor.Collect( StageItem item, int amount )
	{
		if ( IsProxy ) CollectOwner( (int)item, amount );
		else Take( item, amount );
	}

	[Rpc.Owner]
	void CollectOwner( int item, int amount ) => Take( (StageItem)item, amount );

	void Take( StageItem item, int amount )
	{
		if ( item == StageItem.Ring ) motion?.AddRings( amount );
	}

	bool IStageActor.Damage( GameObject source )
	{
		if ( !IsProxy ) return HurtHere( source.WorldPosition );
		HurtOwner( source.WorldPosition );
		return true;
	}

	[Rpc.Owner]
	void HurtOwner( Vector3 from ) => HurtHere( from );

	void IStageActor.Fall()
	{
		if ( IsProxy ) FallOwner();
		else Return();
	}

	[Rpc.Owner]
	void FallOwner() => Return();

	// ---------------------------------------------------------------- stretches a stage steers

	StagePath runway, bend;
	float runSpeed, runWidth;
	MotionButtons banned;

	/// <summary>Runs on by himself along a path; the stick only moves him to its sides.</summary>
	bool IStageActor.Autorun( StagePath path, float speed, float width )
	{
		if ( IsProxy ) AutorunOwner( path, speed, width );
		else (runway, runSpeed, runWidth) = (path, speed, width);
		return true;
	}

	[Rpc.Owner]
	void AutorunOwner( StagePath path, float speed, float width ) => (runway, runSpeed, runWidth) = (path, speed, width);

	void IStageActor.Assist( StagePath path )
	{
		if ( IsProxy ) AssistOwner( path );
		else bend = path;
	}

	[Rpc.Owner]
	void AssistOwner( StagePath path ) => bend = path;

	void IStageActor.Allow( string move, bool allowed )
	{
		if ( IsProxy ) AllowOwner( move, allowed );
		else Ban( move, allowed );
	}

	[Rpc.Owner]
	void AllowOwner( string move, bool allowed ) => Ban( move, allowed );

	/// <summary>The keys of a move the stage names. Moves without a key of their own, such as wall running, can't be held back.</summary>
	void Ban( string move, bool allowed )
	{
		bool Named( string part ) => move?.Contains( part, StringComparison.OrdinalIgnoreCase ) == true;
		var button = Named( "TimeStop" ) ? MotionButtons.ChaosControl : Named( "Boost" ) ? MotionButtons.Boost : Named( "Homing" ) ? MotionButtons.Attack
			: Named( "Spear" ) ? MotionButtons.ChaosSpear : Named( "Stomp" ) || Named( "Slid" ) ? MotionButtons.Stomp : Named( "Step" ) ? MotionButtons.StepLeft | MotionButtons.StepRight
			: Named( "Drift" ) ? MotionButtons.Drift : Named( "Jump" ) ? MotionButtons.Jump : MotionButtons.None;
		banned = allowed ? banned & ~button : banned | button;
	}

	bool IStageActor.WantsJump => !IsProxy && (pressed & MotionButtons.Jump) != 0;
	bool IStageActor.WantsAttack => !IsProxy && (pressed & MotionButtons.Attack) != 0;

	/// <summary>Where the stage wants him to go, given where the player steers: a direction in the world and how hard.</summary>
	(Vector3 Way, float Push) Steered( Vector3 way, float push )
	{
		const float M = He2Space.Scale;
		if ( runway.IsValid() && runway.Nearest( Middle, 50 * M, out float at ) )
		{
			if ( !runway.Closed && at >= runway.Length - M ) runway = null;
			else
			{
				// A point a little ahead on the path, moved to the side as far as the stick says.
				var there = runway.At( at + MathF.Max( 4 * M, Speed.Length * 0.2f ) );
				var side = Vector3.Cross( there.Up, there.Forward ).Normal;
				way = (there.Position + side * (stick.y * runWidth) - Feet).Normal;
				if ( runSpeed > 0 && motion.Grounded && Speed.Length < runSpeed )
					motion.Launch( new MotionLaunch { Velocity = MotionSpace.Metres( there.Forward * runSpeed ), Grounded = true } );
				return (way, 1);
			}
		}
		// A bend taken forwards turns him along, so that it needn't be steered by hand.
		if ( push > 0 && bend.IsValid() && bend.Nearest( Middle, 50 * M, out float along ) )
		{
			var ahead = bend.At( along + MathF.Max( 4 * M, Speed.Length * 0.2f ) ).Forward;
			if ( Vector3.Dot( way, ahead ) > 0.3f ) way = (way + ahead * 2).Normal;
		}
		return (way, push);
	}

	/// <summary>Seconds he lies there before it goes on. Ours: the game leaves that to its menus.</summary>
	const float DeadTime = 2;

	/// <summary>When he passed his last checkpoint.</summary>
	float passedAt;

	/// <summary>Seconds he has been falling.</summary>
	float falling;

	/// <summary>Whether he has fallen for longer than the stage allows: some have hardly anything deadly below them.</summary>
	bool FallsTooLong( StageInfo stage, Vector3 from, Vector3 to )
	{
		bool held = motion.Grounded || State is MoveState.Grind or MoveState.RailHop or MoveState.Ride or MoveState.Launched or MoveState.Hang or MoveState.WallRun or MoveState.WallCling;
		float rise = Vector3.Dot( to - from, MotionSpace.Direction( motion.WorldUp ) );
		if ( held || rise > 0 ) falling = 0;
		else if ( rise < 0 ) falling += Time.Delta;
		return stage.DeathFallTime > 0 && falling > stage.DeathFallTime;
	}

	/// <summary>Places of a stage that are deadly or hurt, and the end of him.</summary>
	void Suffer( Vector3 from, Vector3 to )
	{
		if ( State == MoveState.Dead )
		{
			// A stage goes on at its last checkpoint, and so does any other map where a player has set one up; elsewhere the
			// player gets themselves back.
			if ( motion.StateTime < DeadTime ) return;
			if ( passed || StageInfo.Of( Scene ) is not null ) Return( fell: false );
			else Leave();
			return;
		}
		if ( StageInfo.Of( Scene ) is not { } stage ) return;
		if ( StageVolume.Hit( Scene, from, to, 0.3f * He2Space.Scale, StageVolumeKind.Death, out bool fell ).IsValid() || fell || FallsTooLong( stage, from, to ) ) Return();
		else if ( !motion.Safe && StageVolume.Hit( Scene, from, to, 0.5f * He2Space.Scale, StageVolumeKind.Damage, out _ ).IsValid() ) HurtHere( to );
	}

	/// <summary>Where a fall leads while he is in a part of the stage that has its own place for it.</summary>
	Transform? fallsLead;

	void IStageActor.FallsLead( Transform? place )
	{
		if ( IsProxy ) FallsLeadOwner( place ?? default, place.HasValue );
		else fallsLead = place;
	}

	[Rpc.Owner]
	void FallsLeadOwner( Transform place, bool there ) => fallsLead = there ? place : null;

	/// <summary>Back to the last checkpoint, or after a fall to where it leads here.</summary>
	void Return( bool fell = true )
	{
		if ( motion is null ) return;
		// What happened since his checkpoint has not happened: the eagle that carried him waits again, rings and enemies are back.
		// He has no rings then either.
		if ( StageEvents.Get( Scene ).Restart( passedAt ) )
		{
			float gauge = motion.BoostGauge;
			motion.AddRings( -motion.Rings );
			motion.BoostGauge = gauge;
		}
		// What held him there is behind him now.
		(runway, bend, banned, falling) = (null, null, MotionButtons.None, 0);
		motion.Respawn();
		var foot = fell ? fallsLead : null;
		if ( foot is { } there ) motion.Teleport( MotionSpace.Metres( there.Position ), MotionSpace.Axes( there.Rotation.Forward ) );
		StageClock.WakeNear( Scene, MotionSpace.Units( motion.Position ) );
		runsOut = fallsIn = handover = 0;
		if ( begun && !passed && foot is null && StageInfo.Of( Scene ) is { } stage ) Start( stage );
		Show();
		Put( MotionSpace.Units( motion.Position ), Up );
		LookAhead( Facing.EulerAngles.yaw );
	}

	void IStageActor.Checkpoint( Transform place )
	{
		if ( IsProxy ) CheckpointOwner( place );
		else Remember( place );
	}

	[Rpc.Owner]
	void CheckpointOwner( Transform place ) => Remember( place );

	void Remember( Transform place )
	{
		passed = true;
		passedAt = Time.Now;
		motion?.Checkpoint( MotionSpace.Metres( place.Position ), MotionSpace.Axes( place.Rotation.Forward ) );
	}
}
