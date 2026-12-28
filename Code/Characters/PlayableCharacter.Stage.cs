using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// What objects of a stage do to him.
public sealed partial class PlayableCharacter : IStageActor
{
	Vector3 IStageActor.Velocity => Speed;
	bool IStageActor.Riding => State is MoveState.Grind or MoveState.Ride or MoveState.RailHop;

	/// <summary>Objects may belong to another machine than the player: whatever they do is done where he moves.</summary>
	void IStageActor.Launch( StageLaunch launch )
	{
		if ( IsProxy ) LaunchOwner( launch.Velocity, launch.From ?? default, launch.From.HasValue, launch.NoControl, launch.KeepDistance, launch.KeepTime, launch.Grounded );
		else Throw( launch );
	}

	[Rpc.Owner]
	void LaunchOwner( Vector3 velocity, Vector3 from, bool hasFrom, float noControl, float keepDistance, float keepTime, bool grounded ) =>
		Throw( new StageLaunch { Velocity = velocity, From = hasFrom ? from : null, NoControl = noControl, KeepDistance = keepDistance, KeepTime = keepTime, Grounded = grounded } );

	void Throw( StageLaunch launch ) => motion?.Launch( new MotionLaunch
	{
		Velocity = MotionSpace.Metres( launch.Velocity ),
		From = launch.From is { } from ? MotionSpace.Metres( from ) : null,
		NoControl = launch.NoControl,
		KeepDistance = launch.KeepDistance / He2Space.Scale,
		KeepTime = launch.KeepTime,
		Grounded = launch.Grounded,
	} );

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
		if ( IsProxy ) CollectOwner( item, amount );
		else Take( item, amount );
	}

	[Rpc.Owner]
	void CollectOwner( StageItem item, int amount ) => Take( item, amount );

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

	/// <summary>Seconds he lies there before it goes on. Ours: the game leaves that to its menus.</summary>
	const float DeadTime = 2;

	/// <summary>Places of a stage that are deadly or hurt, and the end of him.</summary>
	void Suffer( Vector3 from, Vector3 to )
	{
		if ( State == MoveState.Dead )
		{
			// A stage goes on at its last checkpoint; anywhere else the player gets themselves back.
			if ( motion.StateTime < DeadTime ) return;
			if ( StageInfo.Of( Scene ) is not null ) Return();
			else Leave();
			return;
		}
		if ( StageInfo.Of( Scene ) is null ) return;
		if ( StageVolume.Hit( Scene, from, to, 0.3f * He2Space.Scale, StageVolumeKind.Death, out bool fell ).IsValid() || fell ) Return();
		else if ( !motion.Safe && StageVolume.Hit( Scene, from, to, 0.5f * He2Space.Scale, StageVolumeKind.Damage, out _ ).IsValid() ) HurtHere( to );
	}

	/// <summary>Back to the last checkpoint.</summary>
	void Return()
	{
		if ( motion is null ) return;
		motion.Respawn();
		Show();
		Put( MotionSpace.Units( motion.Position ), Up );
	}

	void IStageActor.Checkpoint( Transform place )
	{
		if ( IsProxy ) CheckpointOwner( place );
		else Remember( place );
	}

	[Rpc.Owner]
	void CheckpointOwner( Transform place ) => Remember( place );

	void Remember( Transform place ) => motion?.Checkpoint( MotionSpace.Metres( place.Position ), MotionSpace.Axes( place.Rotation.Forward ) );
}
