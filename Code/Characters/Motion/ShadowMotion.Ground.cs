namespace HedgehogEngine2.Characters;

using System;
using System.Numerics;
using static MotionMath;

public sealed partial class ShadowMotion
{
	/// <summary>How long the quick turn takes: the length of its clip, chr_shadow@brake_quickturn.</summary>
	public float QuickTurnTime { get; set; } = 0.4f;
	/// <summary>How long a step to the side takes: the length of its clips, chr_shadow@move_slide_l and _r.</summary>
	public float StepTime { get; set; } = 0.5f;

	float skateTimer, turnTime, turnSpeed, brakeForce, slideBrake, steer, steerSpeed;
	bool brakeFromBoost, brakeEnding;
	Vector3 turnFrom, turnTo;

	/// <summary>How much of the pull along the ground goes his way, metres per second squared.</summary>
	float SlopePull => ignoreSlope ? 0 : -Vector3.Dot( heading, WorldUp ) * SlopeGravity;

	/// <summary>Leaning over more than 100°: the ground is above him.</summary>
	bool Overhead => Vector3.Dot( groundNormal, WorldUp ) < MathF.Cos( 100 * ToRadians );

	/// <summary>Everything that can begin on the ground, besides running. True if something did.</summary>
	bool GroundMoves( float speed )
	{
		if ( rules.Frontiers is not null && FrontiersGroundMoves( speed ) ) return true;
		if ( Pressed( MotionButtons.Jump ) )
		{
			if ( side != 0 ) HopAside();
			else Jump();
			return true;
		}
		if ( StartBoost() ) return false;
		if ( Can( MotionAbilities.Slide ) && Pressed( MotionButtons.Stomp ) )
		{
			StartLow( speed );
			return true;
		}
		if ( State == MoveState.Stand && SidePath is null && rules.Frontiers is null && Can( MotionAbilities.QuickStep ) )
		{
			if ( Pressed( MotionButtons.StepLeft ) ) return StepAside( MotionButtons.StepLeft );
			if ( Pressed( MotionButtons.StepRight ) ) return StepAside( MotionButtons.StepRight );
		}
		if ( Can( MotionAbilities.Drift ) && Held( MotionButtons.Drift ) && speed > rules.Drift.EndSpeed && Wish() != Vector3.Zero )
		{
			(steer, steerSpeed) = (0, 0);
			Enter( MoveState.Drift, "DRIFT" );
			return true;
		}
		return false;
	}

	void StepStand( float dt )
	{
		if ( GroundMoves( 0 ) ) return;
		var wish = Wish();
		if ( wish != Vector3.Zero || Boosting )
		{
			// The first push already runs, whatever way he looks.
			heading = Unit( wish, heading );
			Velocity = heading * MathF.Max( Boosting ? Velocity.Length() : 0, rules.Frontiers is null ? rules.Jog.StartSpeed : 0 );
			skateTimer = 0;
			Enter( MoveState.Run, RunAction );
			StepRun( dt );
			return;
		}
		Velocity = Vector3.Zero;
		if ( !Upright )
		{
			Velocity = Unit( Flat( -WorldUp, groundNormal ), Vector3.Zero ) * rules.Slip.InitialSpeed;
			Enter( MoveState.Slip, "RUN_SLIP", "sd_sliding" );
			return;
		}
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
	}

	void StepRun( float dt )
	{
		float speed = Velocity.Length();
		if ( GroundMoves( speed ) || rules.Frontiers is null && CatchRail() ) return;
		speed = Velocity.Length();

		// In a side view a fast run ignores slopes altogether, so loops can't stop it.
		if ( SidePath is null ) ignoreSlope = false;
		else if ( speed > rules.Speed.StartLoopSpeed ) ignoreSlope = true;
		else if ( speed < rules.Speed.EndLoopSpeed ) ignoreSlope = false;

		if ( Overhead && !Boosting && Control && speed < rules.Jog.WallBreakawaySpeed )
		{
			LeaveWall();
			return;
		}

		var wish = Wish();
		grazed.Age += dt;
		grazedBefore.Age += dt;
		// Going along it he no longer runs into it: he feels for it, or he would turn towards it again and again.
		if ( grazed.Age < 0.1f && world.Sweep( centre, centre - grazed.Normal * 0.1f, Radius, out var there ) && Vector3.Dot( there.Normal, grazed.Normal ) > 0.5f )
			grazed.Age = 0;
		if ( grazed.Age < 0.1f && Vector3.Dot( wish, grazed.Normal ) < 0 )
		{
			// Pushed at a wall he goes along it, up to 45 degrees at full speed, then the slower the straighter.
			var along = Flat( wish, grazed.Normal );
			float share = along.Length() / wish.Length();
			if ( share > AlongWall && !Cornered( along ) )
			{
				wish = share > 0.7f ? along / share : along;
				// A pillar or a door frame along the wall takes his speed, but he goes round it.
				speed = MathF.Max( speed, rules.Jog.StartSpeed * wish.Length() );
			}
		}
		if ( Control && speed >= rules.Turn.ThresholdSpeed && wish != Vector3.Zero && Vector3.Dot( groundNormal, WorldUp ) > 0
			&& (!Boosting || boostTime >= 0.2f) && Angle( heading, wish ) >= rules.Turn.ThresholdAngle * ToRadians )
		{
			StartBrake();
			return;
		}

		if ( !Control ) speed += SlopePull * dt;
		else if ( rules.Frontiers is not null ) speed = FrontiersRun( speed, wish, dt );
		else if ( (groundFlags & GroundFlags.Amoeba) != 0 && !Boosting ) speed = SlowWalk( speed, wish, dt );
		else if ( speed <= rules.Jog.SkatingStartSpeed ) speed = Jog( speed, wish, dt );
		else speed = Skate( speed, wish, dt );
		if ( (groundFlags & GroundFlags.Decelerate) != 0 ) speed = MathF.Min( speed, MathF.Min( rules.Jog.MaxSpeed, rules.LimitedSpeed ) );

		if ( speed <= 0.01f && wish == Vector3.Zero && !Boosting )
		{
			Velocity = Vector3.Zero;
			Enter( MoveState.Stand, stopping ? null : "STAND" );
			StepStand( dt );
			return;
		}
		Velocity = heading * Math.Clamp( speed, 0, rules.Speed.MaxSpeedOver );
		RunAside( Velocity.Length(), wish != Vector3.Zero || Boosting );
		MoveOnGround( dt );
		if ( !Grounded )
		{
			FallOff();
			return;
		}
		if ( !touchedWall ) return;
		TryWallRun( heading * speed );
		float left = Velocity.Length() / MathF.Max( speed, 1e-3f );
		if ( State != MoveState.Run || left < AlongWall || Cornered( Velocity ) ) return;
		// He turns along the wall, and at a flat angle a boost loses nothing (common.wallSlideSlowInBoost). Estimated: how
		// straight he may run into it, and that the stick then counts as pushed along it.
		heading = Vector3.Normalize( Velocity );
		if ( Boosting && left >= 0.7f ) Velocity = heading * speed;
	}

	/// <summary>Cosine of the angle to a wall up to which he goes along it instead of stopping: 70 degrees.</summary>
	const float AlongWall = 0.34f;

	/// <summary>The last two walls he has run into, as directions away from them, and how many seconds ago.</summary>
	(Vector3 Normal, float Age) grazed, grazedBefore;

	void Graze( Vector3 normal )
	{
		if ( Vector3.Dot( normal, grazed.Normal ) < 0.9f ) grazedBefore = grazed;
		grazed = (normal, 0);
	}

	/// <summary>
	/// Whether the way along one wall leads into the other, as where a pillar stands out of a wall. There he runs on the spot;
	/// following first one and then the other he would turn to and fro.
	/// </summary>
	bool Cornered( Vector3 way ) => grazedBefore.Age < 0.25f && Vector3.Dot( way, grazedBefore.Normal ) < -0.05f * way.Length();

	float TurnHeading( Vector3 wish, float degrees, float dt )
	{
		if ( wish == Vector3.Zero ) return 0;
		var to = Vector3.Normalize( wish );
		float angle = Angle( heading, to );
		heading = Turn( heading, to, degrees * ToRadians * dt, groundNormal );
		return angle;
	}

	float Jog( float v, Vector3 wish, float dt )
	{
		var jog = rules.Jog;
		float pull = SlopePull, brake = jog.Brake;
		if ( wish == Vector3.Zero && !Boosting )
		{
			skateTimer = 0;
			return Overhead && pull > 0 ? v + pull * dt : MathF.Max( v - MathF.Max( brake - pull, 0 ) * dt, 0 );
		}
		float push = wish.Length();
		float angle = TurnHeading( wish, Mix( 2 * jog.StopSteeringSpeed, jog.SteeringSpeed, Math.Clamp( v / jog.MaxSpeed, 0, 1 ) ), dt );
		if ( Boosting ) return MathF.Min( v + (pull + (boostFromAir ? rules.Boost.LandingAccel : rules.Boost.Accel)) * dt, rules.Boost.MaxSpeed );

		bool straight = push > jog.SkatingStartInputLength && angle < MathF.Max( jog.SkatingStartInputAngle * ToRadians, 1e-3f );
		skateTimer = straight ? skateTimer + dt : 0;
		if ( straight && skateTimer > jog.SkatingStartInputTime )
		{
			float accel = v < jog.MaxSpeed ? jog.Accel : Mix( jog.Accel, jog.SkatingStartAccel, Between( v, jog.MaxSpeed, jog.SkatingStartSpeed ) );
			return MathF.Max( v + (accel + pull) * dt, 0 );
		}
		float target = push * (angle <= jog.BrakeSteeringAngle * ToRadians ? jog.MaxSpeed : jog.MinSpeed);
		return v > target ? MathF.Max( v - MathF.Max( brake - pull, 0 ) * dt, target ) : MathF.Min( v + MathF.Max( jog.Accel + pull, 0 ) * dt, target );
	}

	float Skate( float v, Vector3 wish, float dt )
	{
		var (jog, skate) = (rules.Jog, rules.Skate);
		float part = Between( v, jog.SkatingStartSpeed, skate.MaxSpeed ), pull = SlopePull, brake = Mix( jog.Brake, skate.Brake, part );
		if ( wish == Vector3.Zero && !Boosting ) return MathF.Max( v - MathF.Max( brake - pull, 0 ) * dt, 0 );

		float turn = v <= skate.MaxSpeed ? Mix( jog.SteeringSpeed, skate.SteeringSpeed, MathF.Pow( part, 0.25f ) )
			: Mix( skate.SteeringSpeed, skate.SteeringSpeed2, Between( v, skate.MaxSpeed, skate.OverSpeed ) );
		float angle = TurnHeading( wish, turn, dt ) / ToRadians;
		float top = Boosting ? rules.Boost.MaxSpeed : skate.MaxSpeed;
		if ( v < top )
		{
			float accel = Boosting ? boostFromAir ? rules.Boost.LandingAccel : rules.Boost.Accel : Mix( jog.SkatingStartAccel, skate.Accel, part );
			v = MathF.Min( v + (accel + pull) * dt, top );
		}
		else v = MathF.Max( v - MathF.Max( brake - pull, 0 ) * dt, top );
		if ( angle > skate.MinSteeringBrakeAngle )
			v -= Between( angle, skate.MinSteeringBrakeAngle, skate.MaxSteeringBrakeAngle ) * skate.SteeringBrake * dt;
		return MathF.Max( v, 0 );
	}

	float SlowWalk( float v, Vector3 wish, float dt )
	{
		var walk = rules.SlowWalk;
		TurnHeading( wish, walk.SteeringSpeed, dt );
		float target = wish == Vector3.Zero ? 0 : Mix( walk.MinSpeed, walk.MaxSpeed, wish.Length() );
		return Approach( v, target, (v > target ? walk.Brake : walk.Accel) * dt );
	}

	void FallOff()
	{
		Grounded = false;
		if ( Boosting ) boostFromAir = true;
		Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>Too slow for a ceiling: he pushes himself off it.</summary>
	void LeaveWall()
	{
		Velocity += groundNormal * 2.5f;
		LeaveGround( Vector3.Zero );
		Enter( MoveState.WallLeave, "WALL_LEAVE" );
	}

	void StartBrake()
	{
		var brake = rules.Brake;
		(brakeFromBoost, brakeEnding) = (Boosting, false);
		brakeForce = Boosting ? brake.ForceLandBoost : brake.ForceLand;
		EndBoost();
		Velocity = heading * MathF.Min( Velocity.Length() * brake.InitialSpeedRatio, brake.MaxSpeed );
		Enter( MoveState.Brake, brakeFromBoost ? "BRAKE_BOOST" : "BRAKE_NORMAL", "sd_brake_small" );
	}

	void StepBrake( float dt )
	{
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		if ( StartBoost() )
		{
			Enter( MoveState.Run, RunAction );
			StepRun( dt );
			return;
		}
		// Below the end speed, on a slope a little earlier, he stops short.
		bool shadow = rules.Frontiers is null;
		float end = rules.Brake.EndSpeed * (shadow ? MathF.Max( Vector3.Dot( groundNormal, WorldUp ), 0 ) : 1);
		float speed = MathF.Max( Velocity.Length() - (brakeEnding && shadow ? 3 : 1) * brakeForce * dt, 0 );
		if ( speed < end )
		{
			var wish = Wish();
			// Shadow runs on at once with the stick pushed, and as slow as that he is round in no time. Sonic has a move for it.
			if ( !shadow && wish != Vector3.Zero && Angle( heading, wish ) >= rules.Turn.ThresholdAngle * ToRadians )
			{
				(turnFrom, turnTo, turnTime) = (heading, Vector3.Normalize( wish ), 0);
				Velocity = heading * speed;
				turnSpeed = speed;
				Enter( MoveState.QuickTurn, "QUICK_TURN" );
				return;
			}
			if ( wish != Vector3.Zero )
			{
				Velocity = heading * speed;
				BackToGround();
				return;
			}
			if ( !brakeEnding ) Tell( MotionEventKind.Action, brakeFromBoost ? "BRAKE_BOOST_END" : "BRAKE_NORMAL_END" );
			brakeEnding = true;
		}
		Velocity = heading * speed;
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
		else if ( speed <= 0 ) Enter( MoveState.Stand );
	}

	void StepQuickTurn( float dt )
	{
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		turnTime = MathF.Min( turnTime + dt, QuickTurnTime );
		float t = turnTime / QuickTurnTime, left = 1 - t;
		// Speed fades in an S curve while he turns around quickly at first and slowly at the end.
		float fade = left < 0.5f ? 4 * left * left * left : 1 - 4 * t * t * t;
		Velocity = turnFrom * (turnSpeed * fade);
		var way = turnFrom;
		MoveOnGround( dt );
		if ( !Grounded )
		{
			FallOff();
			return;
		}
		heading = Unit( Flat( Rotate( way, groundNormal, Angle( turnFrom, turnTo ) * (1 - left * left * left)
			* (Vector3.Dot( Vector3.Cross( turnFrom, turnTo ), groundNormal ) < 0 ? -1 : 1) ), groundNormal ), turnTo );
		if ( t < 1 ) return;
		heading = Unit( Flat( turnTo, groundNormal ), heading );
		bool on = Wish() != Vector3.Zero;
		Velocity = on ? heading * rules.Turn.TurnAfterSpeed : Vector3.Zero;
		Enter( on ? MoveState.Run : MoveState.Stand, on ? RunAction : "STAND" );
	}

	/// <summary>Slide or squat, for Sonic also a roll: which one depends on the speed and the slope.</summary>
	void StartLow( float speed )
	{
		EndBoost();
		if ( rules.Frontiers is null && State != MoveState.Stand )
		{
			// Shadow slides whenever he runs. Slower than a slide he starts it where the stick points.
			if ( speed < rules.Slide.MinSpeed && Wish() is var wish && wish != Vector3.Zero && SidePath is null ) heading = Vector3.Normalize( wish );
		}
		else if ( speed <= rules.Slide.EndSpeed )
		{
			Enter( MoveState.Squat, "SQUAT" );
			return;
		}
		bool rolls = rules.Frontiers is not null && Rise( heading ) < 0 && Vector3.Dot( groundNormal, WorldUp ) <= MathF.Cos( rules.Spin.StartSlopeAngle * ToRadians );
		if ( rolls && speed >= rules.Spin.StartSpeed )
		{
			Enter( MoveState.Spin, "JUMP_BALL", "sd_spin" );
			return;
		}
		slideBrake = 0;
		Velocity = heading * MathF.Max( speed, rules.Slide.MinSpeed );
		Enter( MoveState.Slide, "SLIDING_LOOP", "sd_sliding" );
	}

	void StepSquat( float dt )
	{
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		if ( !Held( MotionButtons.Stomp ) || StartBoost() )
		{
			Tell( MotionEventKind.Action, "SQUAT_END" );
			BackToGround();
			return;
		}
		Velocity = heading * MathF.Max( Velocity.Length() - rules.Speed.DeceleSquat * dt, 0 );
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
	}

	void StepSlide( float dt )
	{
		var slide = rules.Slide;
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		if ( StartBoost() )
		{
			Enter( MoveState.Run, RunAction );
			return;
		}
		float speed = Velocity.Length();
		var wish = Wish();
		if ( wish != Vector3.Zero )
		{
			// The faster he is, the harder he turns, and hardest with the stick to the side.
			float ahead = MathF.Max( Vector3.Dot( heading, Vector3.Normalize( wish ) ), 0 );
			float turn = slide.BaseRotateForce * MathF.Min( slide.BaseRotateForceSpeed / MathF.Max( speed, 0.01f ), 1 ) * MathF.Max( ahead * slide.FrontRotateRatio, 1 - ahead );
			TurnHeading( wish, MathF.Min( turn, slide.MaxRotateForce ), dt );
		}
		bool downhill = Rise( heading ) < 0 && Vector3.Dot( groundNormal, WorldUp ) < MathF.Cos( slide.MovableMaxSlope * ToRadians );
		// The slope pulls both ways. The brake grows from the start, but is only felt after a moment.
		speed -= Rise( heading ) * slide.GravitySize * dt;
		slideBrake = downhill ? 0 : MathF.Min( slideBrake + (Held( MotionButtons.Stomp ) ? slide.DeceleJerkContinue : slide.DeceleJerk) * dt, slide.DeceleForceMax );
		if ( StateTime > slide.MinContinueTime ) speed -= slideBrake * dt;
		Velocity = heading * Math.Clamp( speed, 0, rules.Speed.MaxSpeedOver );
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
		else if ( Velocity.Length() <= slide.EndSpeed )
		{
			if ( Held( MotionButtons.Stomp ) ) Enter( MoveState.Squat, "SQUAT_LOOP" );
			else BackToGround();
		}
	}

	/// <summary>Losing his footing on ground too steep to stand on.</summary>
	void StepSlip( float dt )
	{
		var slip = rules.Slip;
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		if ( Upright )
		{
			float speed = MathF.Max( Velocity.Length() - slip.BrakeForce * dt, 0 );
			Velocity = Unit( Velocity, heading ) * speed;
			if ( StateTime > slip.MinSlipTime && speed < slip.EndSpeedFront )
			{
				BackToGround();
				return;
			}
		}
		else
		{
			Velocity += Flat( -WorldUp, groundNormal ) * slip.GravitySize * dt;
			if ( Velocity.Length() > slip.MaxSpeed ) Velocity = Vector3.Normalize( Velocity ) * slip.MaxSpeed;
		}
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
	}

	void StepSpin( float dt )
	{
		var spin = rules.Spin;
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		if ( StartBoost() )
		{
			Enter( MoveState.Run, RunAction );
			return;
		}
		var wish = Wish();
		bool level = Vector3.Dot( groundNormal, WorldUp ) >= MathF.Cos( spin.EndSlopeAngle * ToRadians );
		bool back = wish != Vector3.Zero && Angle( wish, -heading ) < spin.StickAngle * ToRadians;
		if ( back || level ) Velocity = heading * MathF.Max( Velocity.Length() - (back ? spin.ForceBrake : spin.Brake) * dt, 0 );
		if ( !back )
		{
			if ( SidePath is null ) TurnHeading( wish, rules.Slide.BaseRotateForce * rules.Slide.BaseRotateForceSpeed / MathF.Max( Velocity.Length(), rules.Slide.BaseRotateForceSpeed ), dt );
			Velocity = heading * Velocity.Length();
		}
		if ( !level ) Velocity += Flat( -WorldUp, groundNormal ) * AirGravity * dt;
		float speed = Velocity.Length();
		if ( speed > spin.MaxSpeed ) Velocity *= spin.MaxSpeed / speed;
		if ( speed > spin.EndSpeed ) heading = Velocity / speed;
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
		else if ( speed < spin.EndSpeed || !Held( MotionButtons.Stomp ) && speed < rules.Slide.EndSpeed ) BackToGround();
	}

	/// <summary>1 if a shoulder button takes him to his left, -1 to his right: for one who comes towards the camera it is the other way round.</summary>
	int SideOf( MotionButtons button ) => (button == MotionButtons.StepLeft ? 1 : -1) * (Vector3.Dot( input.View, heading ) < 0 ? -1 : 1);

	/// <summary>From standing: one push to the side, braking until the clip is over.</summary>
	bool StepAside( MotionButtons button )
	{
		int way = SideOf( button );
		Velocity = Vector3.Cross( groundNormal, heading ) * (way * rules.Step.Speed);
		Enter( MoveState.Step, way > 0 ? "SLIDE_LEFT" : "SLIDE_RIGHT", "sd_quick_step" );
		return true;
	}

	void StepSideStep( float dt )
	{
		if ( rules.Frontiers is not null )
		{
			StepFrontiersStep( dt );
			return;
		}
		if ( StartBoost() )
		{
			Enter( MoveState.Run, RunAction );
			return;
		}
		Velocity = Unit( Velocity, Vector3.Zero ) * MathF.Max( Velocity.Length() - rules.Step.BrakeForce * dt, 0 );
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
		else if ( StateTime >= StepTime ) Enter( MoveState.Stand, "STAND" );
	}

	/// <summary>The shoulder button that takes him aside while he runs, and where to: 1 is his left.</summary>
	MotionButtons shoulder;
	int side;
	/// <summary>How fast he goes aside. Not a part of his velocity: he neither turns nor gets faster by it.</summary>
	Vector3 beside;

	/// <summary>Running with a shoulder button held he goes on the way he looks and to the side as well, by a share of his speed.</summary>
	void RunAside( float speed, bool pushing )
	{
		var asked = !pushing || !Can( MotionAbilities.QuickStep ) || speed <= rules.Shift.StartSpeed || SidePath is not null || (groundFlags & GroundFlags.Amoeba) != 0 ? MotionButtons.None
			: Held( MotionButtons.StepLeft ) ? MotionButtons.StepLeft : Held( MotionButtons.StepRight ) ? MotionButtons.StepRight : MotionButtons.None;
		if ( asked != shoulder )
		{
			// Settled when the button goes down: he may turn towards the camera while he holds it.
			var letter = side > 0 ? "L" : "R";
			(shoulder, side) = (asked, asked == MotionButtons.None ? 0 : SideOf( asked ));
			if ( side == 0 )
			{
				Tell( MotionEventKind.Action, $"SHIFT_{letter}_END" );
				Tell( MotionEventKind.Sound, "sd_shift_move_end" );
			}
			else
			{
				Tell( MotionEventKind.Action, side > 0 ? "SHIFT_L_START" : "SHIFT_R_START" );
				Tell( MotionEventKind.Sound, "sd_shift_move_start" );
			}
		}
		beside = Vector3.Cross( groundNormal, heading ) * (side * speed * rules.Shift.Rate);
	}

	/// <summary>A jump out of that is a low one that goes on to the side.</summary>
	void HopAside()
	{
		string action = side > 0 ? "SHIFT_JUMP_L" : "SHIFT_JUMP_R";
		LeaveGround( groundVelocity );
		Velocity += WorldUp * rules.Shift.JumpSpeed;
		LimitRise();
		Enter( MoveState.Fall, action, "sd_jump" );
	}

	/// <summary>How far a drift is steered, from -1 for all the way left to 1 for right. His clips for it lean with this.</summary>
	public float DriftLean => rules.Drift.MaxSteerAngle > 0 ? -steer / rules.Drift.MaxSteerAngle : 0;

	void StepDrift( float dt )
	{
		var drift = rules.Drift;
		if ( Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		StartBoost();
		var wish = Wish();
		float turn = wish.Length() > 0.2f ? Angle( heading, wish ) * MathF.Sign( Vector3.Dot( Vector3.Cross( heading, wish ), groundNormal ) ) / ToRadians : 0;
		if ( MathF.Abs( turn ) > 10 )
			steerSpeed = Math.Clamp( steerSpeed + MathF.Sign( turn ) * drift.SteerAccel * dt, -drift.MaxSteerSpeed, drift.MaxSteerSpeed );
		else
		{
			// Back to straight, without swinging over.
			steerSpeed = -MathF.Sign( steer ) * MathF.Min( MathF.Min( MathF.Abs( steerSpeed ) + drift.NeutralSteerAccel * dt, drift.MaxNeutralSteerSpeed ), MathF.Abs( steer ) / dt );
		}
		steer = Math.Clamp( steer + steerSpeed * dt, -drift.MaxSteerAngle, drift.MaxSteerAngle );
		float part = MathF.Abs( steer ) / drift.MaxSteerAngle;
		float target = Boosting ? Mix( drift.MaxBoostSpeed, drift.MinBoostSpeed, part ) : Mix( drift.MaxSpeed, drift.MinSpeed, part );
		float speed = Velocity.Length();
		speed = Approach( speed, target, (speed < target ? drift.Accel : drift.Brake) * dt );
		heading = Unit( Rotate( heading, groundNormal, steer / drift.MaxSteerAngle * drift.MaxRotateSpeed * ToRadians * dt ), heading );
		Velocity = heading * speed;
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
		else if ( !Held( MotionButtons.Drift ) || Velocity.Length() < drift.EndSpeed ) BackToGround();
	}
}
