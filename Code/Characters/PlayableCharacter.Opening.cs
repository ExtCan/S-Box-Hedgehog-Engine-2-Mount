using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// How a stage begins with him: standing, running out by himself or falling in. Only then it is the player's turn.
public sealed partial class PlayableCharacter
{
	/// <summary>Seconds he still runs out by himself, which way and how fast.</summary>
	float runsOut, outSpeed;
	Vector3 outWay;

	/// <summary>Seconds nobody can steer his fall yet. Landing ends it.</summary>
	float fallsIn;

	/// <summary>Seconds of steering in which the picture may still be the one of the opening although it is the player's turn.</summary>
	float handover;

	/// <summary>He has got through the opening once and has no checkpoint yet: when he falls, the stage begins again.</summary>
	bool begun, passed;

	/// <summary>
	/// Whoever becomes him where a stage lets players in begins where the game does: standing, running or in the air. The
	/// place he came from stays his checkpoint, because some starts have no ground and need something else to go right.
	/// </summary>
	void Begin( StageInfo stage )
	{
		const float Near = 20 * He2Space.Scale;
		if ( Scene.GetAllComponents<SpawnPoint>().Any( s => s.WorldPosition.Distance( WorldPosition ) < Near ) ) Start( stage );
	}

	bool Start( StageInfo stage )
	{
		if ( !stage.HasStart || stage.StartType is not ("STAND" or "RUNNING" or "FALL") ) return false;
		outWay = stage.Start.Rotation.Forward;
		StageClock.WakeNear( Scene, stage.Start.Position );
		motion.Teleport( MotionSpace.Metres( stage.Start.Position ), MotionSpace.Axes( outWay ) );
		Controller.EyeAngles = outWay.EulerAngles.WithRoll( 0 );
		bool runs = stage.StartType == "RUNNING" && stage.StartSpeed > 0;
		(runsOut, outSpeed, fallsIn, handover) = (runs ? stage.StartTime : 0, stage.StartSpeed, runs || stage.StartType == "STAND" ? 0 : stage.StartLock, 1);
		if ( runs ) SetOut();
		return true;
	}

	void SetOut()
	{
		motion.Launch( new MotionLaunch { Velocity = MotionSpace.Metres( outWay * outSpeed ), Grounded = true } );
		setOut = Time.Now;
	}

	/// <summary>
	/// When the stage last set him going, and how long he may be in the air from that: some starts are a little above the road.
	/// </summary>
	float setOut = float.NegativeInfinity;
	const float SetsDown = 0.3f;

	/// <summary>
	/// What he does by himself while a stage begins, or null when it is the player's turn. The game's shots of that show him
	/// from the front or from the side, so whoever steered by them would run off the road; they end when he is handed over.
	/// </summary>
	MotionInput? Opening()
	{
		if ( runsOut <= 0 && fallsIn <= 0 ) return null;
		var own = new MotionInput { View = MotionSpace.Axes( seen.Forward ) };
		if ( runsOut > 0 )
		{
			// Something of the stage has taken him: a rail, a spring, an enemy.
			if ( State is not (MoveState.Stand or MoveState.Run or MoveState.Fall) && !(State == MoveState.Launched && Time.Now - setOut < SetsDown) ) return End();
			if ( motion.Grounded && Speed.Length < outSpeed ) SetOut();
			return own with { Stick = MotionSpace.Axes( outWay.WithZ( 0 ).Normal ) };
		}
		return motion.Grounded || State != MoveState.Fall ? End() : own;

		MotionInput? End()
		{
			(runsOut, fallsIn) = (0, 0);
			return null;
		}
	}

	/// <summary>Lets the time of an opening pass.</summary>
	void Open( float dt )
	{
		(runsOut, fallsIn) = (MathF.Max( runsOut - dt, 0 ), MathF.Max( fallsIn - dt, 0 ));
		if ( runsOut > 0 || fallsIn > 0 || handover <= 0 ) return;
		begun |= motion.Grounded || State is MoveState.Grind or MoveState.Ride or MoveState.Launched or MoveState.Hang;
		// A rail or an eagle may carry him another way than he looked at the start: that is the way on then.
		if ( State is MoveState.Grind or MoveState.Ride or MoveState.Launched or MoveState.Hang && Speed.WithZ( 0 ).Length > He2Space.Scale ) outWay = Speed.WithZ( 0 ).Normal;
		// Where the stage runs him along, or a line holds him, he can't go astray.
		if ( stick.LengthSquared < 0.0025f || runway.IsValid() || mode == Kit.SideView ) return;
		// On a rail, or thrown, he goes where that takes him, and the stage's shots of it may well look back at him.
		if ( State is MoveState.Grind or MoveState.Ride or MoveState.Launched or MoveState.Hang )
		{
			handover = 0;
			return;
		}
		handover -= dt;
		// A shot that still looks back at him would turn forward into back.
		if ( Vector3.Dot( seen.Forward.WithZ( 0 ).Normal, outWay.WithZ( 0 ).Normal ) > -0.2f || StageCameras.Director( GameObject ) is not { Winner: { } shot } eyes ) return;
		eyes.Switch( shot.Source.Id, false );
		LookAhead( outWay.EulerAngles.yaw );
	}
}
