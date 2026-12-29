namespace HedgehogEngine2.Characters;

using System;
using System.Collections.Generic;
using System.Numerics;
using static MotionMath;

public sealed partial class ShadowMotion
{
	/// <summary>How far the homing attack looks, and how far to the side (from the game's program).</summary>
	const float HomingReach = 25, HomingAngle = 60;
	/// <summary>Longest flight at a target, and how long he flies on when it is gone (from the game's program).</summary>
	const float HomingTime = 1, HomingLostTime = 0.3f, HomingStop = 0.1f;
	/// <summary>How long Shadow is gone before he comes at somebody he hits. Nobody in Sonic Frontiers does that.</summary>
	const float WarpTime = 0.1f;
	/// <summary>How far from the middle of his body an attack reaches: a little more than the body itself.</summary>
	public const float AttackReach = 0.75f;

	readonly List<MotionTarget> targets = new();

	float jumpForce, jumpAdd, jumpAddTime, airSpeed, stompAccel, dropped, wallEnergy, wallTime;
	Vector3 jumpAxis, wallNormal;
	MotionTarget homing;
	bool holding, weakBounce, ballShown, skims;
	int airPhase;

	/// <summary>What can begin in the air. True if something did.</summary>
	bool AirMoves( bool doubleJump )
	{
		if ( Pressed( MotionButtons.Attack ) )
		{
			if ( Can( MotionAbilities.HomingAttack ) && FindTarget( out homing ) )
			{
				Boosting = skims = false;
				Enter( MoveState.Homing, "JUMP_BALL", "sd_homing" );
				return true;
			}
			if ( !dashUsed && Can( MotionAbilities.AirDash ) && rules.Frontiers is null )
			{
				dashUsed = true;
				float ahead = Vector3.Dot( Flat( Velocity, WorldUp ), heading );
				Velocity = heading * MathF.Max( ahead, rules.JumpDash.Speed );
				Enter( MoveState.JumpDash, "JUMP_BALL", "sd_homing" );
				return true;
			}
		}
		if ( doubleJump && !doubleJumpUsed && Can( MotionAbilities.DoubleJump ) && Pressed( MotionButtons.Jump ) )
		{
			doubleJumpUsed = true;
			var level = Flat( Velocity, WorldUp );
			Velocity = level + WorldUp * rules.DoubleJump.InitialSpeed;
			(holding, ballShown) = (false, true);
			Enter( MoveState.DoubleJump, "JUMP_BALL", "sd_2ndjump" );
			return true;
		}
		if ( Can( MotionAbilities.Stomp ) && Pressed( MotionButtons.Stomp ) )
		{
			Boosting = false;
			stompAccel = rules.Stomp.InitialAccele;
			Velocity = -WorldUp * rules.Stomp.InitialSpeed;
			Enter( MoveState.Stomp, "STOMPING", "sd_stomping_start" );
			return true;
		}
		if ( !airBoostUsed && Can( MotionAbilities.AirBoost ) && BoostGauge > 0 && !burntOut && Pressed( MotionButtons.Boost ) )
		{
			airBoostUsed = true;
			BoostGauge = MathF.Max( BoostGauge - rules.Boost.InitialConsumptionAir, 0 );
			var wish = Wish();
			if ( wish != Vector3.Zero ) heading = Vector3.Normalize( wish );
			var level = Flat( Velocity, WorldUp );
			Boosting = boostFromAir = true;
			airSpeed = MathF.Max( level.Length(), AirBoostNumbers.StartHSpeed );
			Velocity = heading * airSpeed + WorldUp * MathF.Max( Rise( Velocity ), AirBoostNumbers.StartVSpeed );
			airPhase = 0;
			boostTime = boostSlow = 0;
			Enter( MoveState.AirBoost, "BOOST_AIR", "sd_airboost" );
			return true;
		}
		return false;
	}

	void Jump( string action = "JUMP_START" )
	{
		var level = groundNormal;
		float speed = Velocity.Length();
		bool grounded = Grounded;
		if ( grounded && speed > rules.Speed.ThresholdStopSpeed )
		{
			// The faster he runs, the more a jump leads away from the slope instead of straight up.
			float top = Boosting ? rules.Boost.MaxSpeed : rules.Skate.MaxSpeed;
			jumpAxis = Turn( WorldUp, level, Angle( WorldUp, level ) * Math.Clamp( speed / top, 0, 1 ), Vector3.UnitX );
		}
		else jumpAxis = WorldUp;
		bool low = grounded && (groundFlags & GroundFlags.LocalJump) != 0;
		(jumpForce, jumpAdd, jumpAddTime) = low ? (rules.LocalJump.Force, rules.LocalJump.AddForce, rules.LocalJump.AddForceTime)
			: (rules.Jump.Force, rules.Jump.AddForce, rules.Jump.AddForceTime);

		if ( grounded ) LeaveGround( groundVelocity );
		if ( Rise( Velocity ) < 0 && !grounded ) Velocity = Flat( Velocity, WorldUp );
		// Only what goes along the new way is kept: a slope adds nothing to the height.
		Velocity = Flat( Velocity, jumpAxis ) + jumpAxis * jumpForce;
		LimitRise();
		(holding, ballShown) = (true, false);
		Enter( MoveState.Jump, action, "sd_jump" );
	}

	void LimitRise()
	{
		if ( Rise( Velocity ) > rules.AirRun.LimitUpSpeed ) Velocity = Flat( Velocity, WorldUp ) + WorldUp * rules.AirRun.LimitUpSpeed;
	}

	void Pull( float gravity, float dt ) => Velocity = Pulled( Velocity, gravity * dt );

	/// <summary>A velocity after gravity has worked on it, never faster down than the fastest fall.</summary>
	Vector3 Pulled( Vector3 v, float by )
	{
		v -= WorldUp * by;
		return Rise( v ) < -rules.Speed.MaxFallSpeed ? Flat( v, WorldUp ) + WorldUp * -rules.Speed.MaxFallSpeed : v;
	}

	void StepJump( float dt )
	{
		bool may = State == MoveState.Jump && StateTime >= rules.Jump.DisableDoubleJumpTime;
		if ( AirMoves( may ) ) return;
		if ( State == MoveState.Jump )
		{
			// Holding the button makes it higher, but every jump gets the first tenth of a second.
			if ( !Held( MotionButtons.Jump ) && (rules.Frontiers is { } f ? StateTime < f.LongPressTime : StateTime > 0.1f) ) holding = false;
			if ( holding && StateTime <= jumpAddTime + dt * 0.5f ) Velocity += jumpAxis * jumpAdd * dt;
		}
		Pull( rules.Jump.GravitySize, dt );
		LimitRise();
		AirRun( dt );
		if ( !ballShown && StateTime >= rules.Jump.PreActionTime )
		{
			ballShown = true;
			Tell( MotionEventKind.Action, "JUMP_BALL" );
		}
		if ( MoveInAir( dt, UpTurnJump ) ) BackToGround( "LANDING" );
		else if ( !TouchWallOrRail() && Rise( Velocity ) <= rules.Fall.ThresholdVertSpeed ) Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>Steering in a jump.</summary>
	void AirRun( float dt )
	{
		if ( rules.Frontiers is not null )
		{
			FrontiersJumpRun( dt );
			return;
		}
		if ( !Control ) return;
		var air = rules.AirRun;
		var level = Flat( Velocity, WorldUp );
		float v = level.Length();
		var way = Unit( level, heading );
		var wish = Wish();
		float push = wish.Length(), brake = air.Brake + air.Damper * v;
		if ( push > 0 )
		{
			var to = wish / push;
			float angle = Angle( way, to ) / ToRadians;
			brake += Mix( air.MinStickBrake, air.MaxStickBrake, Between( angle, air.MinStickBrakeAngle, air.MaxStickBrakeAngle ) );
			if ( push >= 0.3f && angle > 135 && v > air.MinStickSpeed )
			{
				// Against the flight: brake first. He turns around once he is slow.
				level += wish * brake * dt;
				if ( Vector3.Dot( level, way ) < 0 ) level = to * air.MinStickSpeed;
				if ( SidePath is not null ) heading = to;
			}
			else
			{
				if ( v > air.Speed ) v = MathF.Max( v - brake * dt, air.Speed );
				else if ( v < air.MinSpeed ) v = Math.Clamp( v + air.Accel * dt, air.MinStickSpeed, air.MinSpeed );
				float turn = Mix( air.SteeringSpeed1, air.SteeringSpeed2, Between( v, air.StartSteeringSpeed, air.EndSteeringSpeed ) );
				if ( SidePath is not null ) way = to;
				way = Turn( way, to, turn * ToRadians * dt, WorldUp );
				level = way * v;
				heading = way;
			}
		}
		else
		{
			// A boost keeps the ordinary speed of a jump by itself.
			level = way * MathF.Max( v - brake * dt, Boosting ? MathF.Min( air.Speed, v ) : 0 );
		}
		Velocity = level + WorldUp * Rise( Velocity );
	}

	/// <summary>How fast the way of a fall turns to the stick, radians per second.</summary>
	const float FlightTurn = MathF.PI / 2;

	/// <summary>A fall that began in the throw of a spring: steered gently, and looking like that throw as long as he still goes up.</summary>
	bool gentle, rising;
	/// <summary>There is nothing to land on for him yet.</summary>
	bool aloft;

	void StepFall( float dt )
	{
		// Ground he can't stand on never becomes ground; when he hangs on it going nowhere, he can at least jump off.
		if ( (sinceGround <= rules.Fall.TolerateJumpTime || propped > 0.4f) && Pressed( MotionButtons.Jump ) )
		{
			propped = 0;
			Jump();
			return;
		}
		if ( AirMoves( true ) ) return;
		if ( gentle ) SimpleRun( dt, rules.SpringFall );
		else FallRun( dt );
		Pull( AirGravity, dt );
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else
		{
			propped = Velocity.LengthSquared() < 1 ? propped + dt : 0;
			if ( TouchWallOrRail() || !rising || Rise( Velocity ) > 0 ) return;
			(rising, main) = (false, "FALL");
			Tell( MotionEventKind.Action, main );
		}
	}

	/// <summary>Steering in a fall: slower than in a jump.</summary>
	void FallRun( float dt )
	{
		if ( rules.Frontiers is not null )
		{
			FrontiersFallRun( dt );
			return;
		}
		if ( !Control ) return;
		var fall = rules.Fall;
		var level = Flat( Velocity, WorldUp );
		float v = level.Length(), top = rules.Speed.MaxAirSpeed;
		var wish = Wish();
		float target = wish.Length() * top;
		var way = Unit( level, heading );
		v = v < target ? MathF.Min( v + fall.AcceleForce * dt, target )
			: MathF.Max( v - (v > top ? fall.OverSpeedDeceleForce : fall.DeceleForce) * dt, target );
		if ( wish != Vector3.Zero )
		{
			// He turns quickly to where the stick points, the flight itself comes round more slowly.
			var to = Vector3.Normalize( wish );
			way = SidePath is not null ? to : Turn( way, to, FlightTurn * dt, WorldUp );
			heading = SidePath is not null ? to : Turn( heading, to, fall.RotationForce * ToRadians * dt, WorldUp );
		}
		Velocity = way * MathF.Min( v, rules.Speed.MaxSpeedOver ) + WorldUp * Rise( Velocity );
	}

	void StepWallLeave( float dt )
	{
		Pull( AirGravity, dt );
		if ( StateTime > 0.25f && AirMoves( true ) ) return;
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else if ( StateTime >= 1 ) Enter( MoveState.Fall, "FALL" );
	}

	void StepAirBoost( float dt )
	{
		var air = AirBoostNumbers;
		if ( StateTime > air.MinKeepTime && AirMoves( true ) ) return;
		if ( airPhase == 0 && StateTime > (Held( MotionButtons.Boost ) ? air.MaxKeepTime : air.MinKeepTime) + dt * 0.5f ) airPhase = 1;
		var wish = Wish();
		if ( wish.Length() > 0.2f ) heading = Turn( heading, Vector3.Normalize( wish ), air.SteeringSpeed * ToRadians * dt, WorldUp );
		if ( airPhase > 0 )
		{
			airSpeed = MathF.Max( airSpeed - (air.StartHSpeed - air.MinHSpeed) / air.BrakeTime * dt, air.MinHSpeed );
			if ( airPhase == 1 && airSpeed <= air.MinHSpeed ) (airPhase, dropped) = (2, StateTime);
			Pull( AirGravity * air.GravityRate, dt );
		}
		Velocity = heading * airSpeed + WorldUp * Rise( Velocity );
		if ( MoveInAir( dt ) )
		{
			BackToGround( "LANDING" );
			return;
		}
		if ( touchedWall ) airSpeed = MathF.Max( Vector3.Dot( Flat( Velocity, WorldUp ), heading ), 0 );
		if ( TouchWallOrRail() ) return;
		if ( airPhase == 2 && StateTime >= dropped + air.FinishTime || StateTime >= air.MaxTime
			|| rules.Frontiers is not null && airPhase > 0 && !Held( MotionButtons.Boost ) ) Enter( MoveState.Fall, "FALL" );
	}

	void StepJumpDash( float dt )
	{
		var dash = rules.JumpDash;
		if ( StateTime > dash.KeepVelocityTime + dt * 0.5f )
		{
			if ( AirMoves( true ) ) return;
			var level = Flat( Velocity, WorldUp );
			float v = level.Length(), top = rules.Speed.MaxAirSpeed;
			// Then he is caught in the air: most of the speed goes within a few frames.
			if ( dash.Damper > 0 ) Velocity -= level * MathF.Min( dash.Damper * dt, 1 );
			else if ( v > top ) Velocity = heading * MathF.Max( v - (dash.Speed - top) / dash.BrakeTime * dt, top ) + WorldUp * Rise( Velocity );
			Pull( AirGravity, dt );
		}
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else if ( !TouchWallOrRail() && StateTime >= dash.KeepVelocityTime + dash.BrakeTime ) Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>The target straight ahead and near, with nothing in between.</summary>
	bool FindTarget( out MotionTarget best ) => FindTarget( HomingReach, HomingAngle, null, out best );

	bool FindTarget( float reach, float width, List<MotionTarget> taken, out MotionTarget best )
	{
		best = default;
		targets.Clear();
		world.Targets( centre, reach, targets );
		float most = float.MinValue;
		foreach ( var target in targets )
		{
			var way = target.Position - centre;
			float far = way.Length();
			if ( far > reach || far < 0.01f || taken is not null && taken.Exists( t => Equals( t.Id, target.Id ) ) ) continue;
			float appeal;
			if ( rules.Frontiers is null )
			{
				if ( !CanAim( target.Position, way / far, width ) ) continue;
				appeal = Appeal( way, far );
			}
			else
			{
				// Estimated for Sonic: a cone round his front, near ones and those straight ahead first.
				float angle = Angle( heading, way ) / ToRadians;
				if ( angle > width ) continue;
				appeal = -far * (1 + angle / width);
			}
			if ( appeal <= most || world.Hides( centre, target ) ) continue;
			(best, most) = (target, appeal);
		}
		return most > float.MinValue;
	}

	/// <summary>
	/// What Shadow can aim for: anything in the picture that isn't too steep above him, wherever he looks.
	/// In a side view only what lies on the side the stick points to, and at most 1.5 m beside his line.
	/// </summary>
	bool CanAim( Vector3 position, Vector3 way, float steep )
	{
		if ( Rise( way ) > MathF.Sin( steep * ToRadians ) || !world.InPicture( position ) ) return false;
		if ( SidePath is null ) return true;
		var place = SidePath.At( SidePath.Nearest( position ) );
		var front = Vector3.Dot( Wish(), heading ) < 0 ? -heading : heading;
		return Vector3.Dot( way, front ) > 0 && MathF.Abs( Vector3.Dot( position - place.Position, Unit( Vector3.Cross( place.Up, place.Forward ), Vector3.Zero ) ) ) <= 1.5f;
	}

	/// <summary>
	/// How the game ranks them: a fifth less for every full 6 m, and up to a fifth more the straighter he looks at it.
	/// The last bit only settles which of two equals is nearer.
	/// </summary>
	float Appeal( Vector3 way, float far )
	{
		var level = Flat( way, WorldUp );
		float angle = level.Length() > 0.001f ? Angle( Flat( heading, WorldUp ), level ) / ToRadians : 0;
		return 1 - 0.2f * MathF.Floor( MathF.Min( far / 30, 1 ) * 5 ) + 0.2f * (1 - Between( angle, 5, 90 )) - far * 0.0001f;
	}

	/// <summary>The target the attack button would go for right now, for the marker on the screen.</summary>
	public bool TryGetTarget( out MotionTarget target )
	{
		target = default;
		return !Grounded && Control && State is not (MoveState.Homing or MoveState.Grind or MoveState.Ride or MoveState.Damage or MoveState.Dead) && FindTarget( out target );
	}

	void StepHoming( float dt )
	{
		if ( homing.Id is not null )
		{
			// Follow it as long as it is there.
			targets.Clear();
			world.Targets( centre, HomingReach * 2, targets );
			int at = targets.FindIndex( t => Equals( t.Id, homing.Id ) );
			if ( at >= 0 ) homing = targets[at];
			else (homing.Id, dropped) = (null, StateTime);
		}
		if ( AtTarget() )
		{
			HitTarget();
			return;
		}
		// Things that catch him, such as springs, he reaches as a ball and at once.
		if ( rules.Frontiers is null && homing.Id is not null && !homing.TakesOver && StateTime < WarpTime )
		{
			Velocity = Vector3.Zero;
			return;
		}
		float speed = rules.Homing.Speed;
		if ( homing.Id is null )
		{
			if ( StateTime > dropped + (rules.Frontiers is null ? HomingLostTime : SonicHomingLostTime) )
			{
				Enter( MoveState.Fall, "FALL" );
				return;
			}
		}
		else
		{
			var way = homing.Position - centre;
			float far = way.Length();
			var level = Flat( way, WorldUp );
			if ( level.LengthSquared() > 0.01f ) heading = Vector3.Normalize( level );
			Velocity = Unit( skims ? Flat( way, groundNormal ) : way, heading ) * speed;
			if ( far <= speed * dt + HomingStop )
			{
				centre += Unit( way, heading ) * MathF.Max( far - HomingStop, 0 );
				HitTarget();
				return;
			}
		}
		bool landed = MoveInAir( dt );
		float most = rules.Frontiers is null ? HomingTime : SonicHomingTime;
		if ( AtTarget() || homing.Id is not null && (landed || touchedWall) && Vector3.Distance( homing.Position, centre ) < Radius * 2 ) HitTarget();
		// Somebody low is reached along the ground before them. Estimated: what the game does there isn't readable.
		else if ( landed && homing.Id is not null && StateTime < most ) (skims, Grounded) = (true, false);
		else if ( landed ) BackToGround( "LANDING" );
		else if ( StateTime >= most ) Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>
	/// Touching its body is the hit: he never gets to the middle of a wide one, and one that runs at him is there early. What
	/// throws him itself, such as a spring, he has to reach.
	/// </summary>
	bool AtTarget() => homing.Id is not null && !homing.TakesOver && world.Touches( centre, AttackReach, homing );

	void HitTarget()
	{
		moved = true;
		Grounded = false;
		RefreshAir();
		weakBounce = homing.Weak;
		var rule = rules.Homing;
		// The game also turns the way back by a random angle of up to 20°. Left out, so that the same input gives the same result.
		Velocity = homing.TakesOver ? Vector3.Zero
			: heading * (weakBounce ? rule.WeakHorzSpeed : rule.BounceHorzSpeed) + WorldUp * (weakBounce ? rule.WeakVertSpeed : rule.BounceVertSpeed);
		Enter( MoveState.Bounce, homing.TakesOver ? null : "ATTACK_BOUNCE" );
		events.Add( new() { Kind = MotionEventKind.Hit, Target = homing } );
	}

	void StepBounce( float dt )
	{
		float wait = weakBounce ? rules.Homing.WeakAttackDownTime : rules.Homing.AttackDownTime;
		float stompWait = weakBounce ? rules.Homing.WeakAttackDownTimeForStomp : rules.Homing.AttackDownTimeForStomp;
		// Presses that come too early stay in the queue for a moment and are lost after that.
		if ( StateTime >= (Held( MotionButtons.Stomp ) ? stompWait : wait) && AirMoves( true ) ) return;
		SimpleRun( dt, rules.Rebound );
		Pull( AirGravity, dt );
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else if ( !TouchWallOrRail() && StateTime >= rules.Homing.BounceTime ) Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>The plain steering after a bounce or a spring: along the stick up to a low speed, the rest fades.</summary>
	void SimpleRun( float dt, ShadowRules.ReboundRules rule )
	{
		if ( rules.Frontiers is not null )
		{
			FrontiersFallRun( dt );
			return;
		}
		if ( !Control ) return;
		var wish = Wish();
		if ( wish == Vector3.Zero ) return;
		var to = Vector3.Normalize( wish );
		var level = Flat( Velocity, WorldUp );
		float along = Vector3.Dot( level, to ), target = rule.MaxParallelSpeed * wish.Length();
		var aside = level - to * along;
		along = Approach( along, target, (along < target ? rule.ParallelAccel : rule.ParallelBrake) * dt );
		Velocity = to * along + aside * MathF.Exp( -rule.HorzDamper * dt ) + WorldUp * Rise( Velocity );
		heading = Turn( heading, to, rule.TurnSpeed * ToRadians * dt, WorldUp );
	}

	void StepStomp( float dt )
	{
		var stomp = rules.Stomp;
		stompAccel = MathF.Min( stompAccel + stomp.Jerk * dt, stomp.MaxAccele );
		Velocity = -WorldUp * MathF.Min( -Rise( Velocity ) + stompAccel * dt, stomp.MaxFallSpeed );
		if ( !MoveInAir( dt ) ) return;
		Velocity = Vector3.Zero;
		if ( !Upright )
		{
			BackToGround();
			return;
		}
		Enter( MoveState.StompLand, "STOMPING_END", "sd_stomping_land" );
	}

	void StepStompLand( float dt )
	{
		if ( rules.Frontiers is not null && BounceJump() ) return;
		if ( StateTime > rules.Stomp.LandingCancelTime )
		{
			if ( GroundMoves( 0 ) ) return;
			if ( Wish() != Vector3.Zero || Boosting || StateTime > 0.5f )
			{
				Enter( MoveState.Stand );
				StepStand( dt );
				return;
			}
		}
		Velocity = Vector3.Zero;
		MoveOnGround( dt );
		if ( !Grounded ) FallOff();
	}

	/// <summary>Rails catch who comes down on them, and marked walls hold who flies into them.</summary>
	bool TouchWallOrRail()
	{
		if ( CatchRail() ) return true;
		if ( touchedWall && steepTime >= rules.Slip.FallToSlipTime && TooSteep( wall ) )
		{
			Land( wall );
			Enter( MoveState.Slip, "RUN_SLIP", "sd_sliding" );
			return true;
		}
		if ( !Can( MotionAbilities.WallJump ) || (rules.Frontiers is null ? pressTime < WallPress : !touchedWall || !JumpWall( wall )) ) return false;
		if ( rules.Frontiers is { Player: not FrontiersPlayer.Sonic } ) return false;
		wallNormal = Unit( Flat( wall.Normal, WorldUp ), wall.Normal );
		heading = -wallNormal;
		Velocity = Vector3.Zero;
		RefreshAir();
		Enter( MoveState.WallCling, "WALLJUMP_LOOP" );
		return true;
	}

	/// <summary>How long Shadow has to press against a wall until he hangs on it, and how long he has.</summary>
	const float WallPress = 0.2f;
	float pressTime;

	/// <summary>A wall marked for jumping off and upright enough, for Shadow within 10 degrees.</summary>
	bool JumpWall( in SurfaceHit hit ) => (hit.Flags & GroundFlags.WallJump) != 0 && MathF.Abs( Rise( hit.Normal ) ) <= (rules.Frontiers is null ? 0.1736f : 0.5f);

	/// <summary>Whether he presses against such a wall: with the stick nearly straight at it, or let go.</summary>
	bool PressesWall()
	{
		if ( Grounded || State == MoveState.WallCling || !JumpWall( wall ) ) return false;
		// It has stopped him, so he no longer runs into it: he feels for it.
		if ( !touchedWall && !(pressTime > 0 && world.Sweep( centre, centre - wall.Normal * 0.1f, Radius, out var there ) && Vector3.Dot( there.Normal, wall.Normal ) > 0.9f) ) return false;
		var stick = Wish();
		return stick.Length() <= 0.1f || Vector3.Dot( stick, wall.Normal ) <= -0.866f * stick.Length();
	}

	/// <summary>Hanging on a wall: still at first, then slipping down.</summary>
	void StepWallCling( float dt )
	{
		var rule = rules.WallJump;
		if ( StateTime >= rule.MinTime && Pressed( MotionButtons.Jump ) )
		{
			KickOff();
			return;
		}
		if ( StateTime >= rule.StopTime ) Velocity = -WorldUp * MathF.Min( -Rise( Velocity ) + rule.GravitySize * dt, rule.MaxDownSpeed );
		if ( MoveInAir( dt ) )
		{
			BackToGround( "LANDING" );
			return;
		}
		bool still = world.Sweep( centre, centre - wallNormal * 0.3f, Radius, out var hit ) && (hit.Flags & GroundFlags.WallJump) != 0;
		bool low = world.Sweep( centre, centre - WorldUp * rule.FallGroundDistance, Radius * 0.9f, out _ );
		if ( !still || low || StateTime >= rule.MaxTime ) Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>Off a ladder the way he leaves a wall.</summary>
	public void KickOff( Vector3 away )
	{
		wallNormal = away;
		KickOff();
	}

	/// <summary>Up over an edge that is this much higher than his feet, and on at a jog.</summary>
	public void Vault( float height, Vector3 ahead )
	{
		Grounded = false;
		heading = Unit( Flat( ahead, WorldUp ), heading );
		Velocity = WorldUp * MathF.Sqrt( 2 * AirGravity * MathF.Max( height, 0 ) ) + heading * rules.Jog.StartSpeed;
		Enter( MoveState.Fall, "FALL" );
	}

	void KickOff()
	{
		heading = Unit( Flat( wallNormal, WorldUp ), heading );
		Velocity = WorldUp * rules.WallJump.UpForce + wallNormal * rules.WallJump.FrontForce;
		up = WorldUp;
		Grounded = false;
		// Sonic Frontiers has that clip for jumps between two walls. Off one he has run up he goes as a ball.
		bool ran = rules.Frontiers is not null && State == MoveState.WallRun;
		Enter( MoveState.WallJump, ran ? "JUMP_BALL" : "WALLJUMP", ran ? "sn_climb_jump" : null );
	}

	void StepWallJump( float dt )
	{
		if ( StateTime > rules.WallJump.ImpulseTime )
		{
			Enter( MoveState.Fall, "FALL" );
			StepFall( dt );
			return;
		}
		Pull( AirGravity, dt );
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else TouchWallOrRail();
	}

	/// <summary>Running into a wall made for it: the speed he had goes on up the wall.</summary>
	void TryWallRun( Vector3 before )
	{
		if ( (wall.Flags & GroundFlags.Parkour) == 0 || StateTime < rules.WallRun.StartTime || MathF.Abs( Rise( wall.Normal ) ) > 0.5f ) return;
		float into = -Vector3.Dot( before, wall.Normal );
		if ( into < rules.WallRun.MinAccessSpeed || before.Length() < rules.WallRun.MinAccessSpeed ) return;
		var above = Unit( Flat( WorldUp, wall.Normal ), WorldUp );
		Velocity = before + wall.Normal * into + above * into;
		float speed = Velocity.Length();
		if ( speed > rules.WallRun.BoostSpeed ) Velocity *= rules.WallRun.BoostSpeed / speed;
		Grounded = false;
		wallNormal = wall.Normal;
		(wallEnergy, wallTime) = (1, 0);
		heading = Unit( Velocity, above );
		Enter( MoveState.WallRun, Boosting ? "WALL_DASH" : "WALL_RUNNING" );
	}

	/// <summary>Along a wall until his strength runs out: slowly sideways, faster straight up.</summary>
	void StepWallRun( float dt )
	{
		var rule = rules.WallRun;
		if ( Pressed( MotionButtons.Jump ) )
		{
			KickOff();
			return;
		}
		wallTime += dt;
		var above = Unit( Flat( WorldUp, wallNormal ), WorldUp );
		float speed = Velocity.Length();
		// Forward on the stick is up the wall.
		var stick = Flat( input.Stick, WorldUp );
		float into = -Vector3.Dot( stick, wallNormal );
		var wish = stick + wallNormal * into + above * into;
		if ( wish.Length() > 0.2f )
			heading = Turn( heading, Vector3.Normalize( wish ), Mix( rule.SteeringSpeed1, rule.SteeringSpeed2,
				Between( speed, rule.StartSteeringSpeed, rule.EndSteeringSpeed ) ) * ToRadians * dt, wallNormal );
		heading = Unit( Flat( heading, wallNormal ), above );
		float climb = MathF.Asin( Math.Clamp( Vector3.Dot( heading, WorldUp ), -1, 1 ) ) / ToRadians;
		wallEnergy -= (rule.UseEnergySpeedBase + rule.UseEnergySpeedVal * Math.Clamp( climb / rule.UseEnergyAngle, 0, 1 )) * dt;
		if ( wallEnergy > 0 && (wish != Vector3.Zero || Boosting) )
		{
			float target = Boosting ? rule.BoostSpeed : rule.WalkSpeed;
			speed = Approach( speed, target, (speed < target ? rule.Accel : rule.Gravity) * dt );
		}
		else speed = MathF.Max( speed - rule.Brake * dt, 0 );
		Velocity = heading * speed;
		if ( speed < rule.FallSpeed )
		{
			heading = Unit( Flat( -wallNormal, WorldUp ), Vector3.UnitZ );
			Enter( MoveState.Fall, "FALL" );
			return;
		}
		var before = Velocity;
		if ( MoveInAir( dt, UpTurn ) )
		{
			BackToGround( "LANDING" );
			return;
		}
		TurnUp( wallNormal, UpTurn * 2 * dt );
		if ( world.Sweep( centre, centre - wallNormal * (Skin + SnapDown), Radius, out var hit ) && MathF.Abs( Rise( hit.Normal ) ) < 0.5f )
		{
			centre -= wallNormal * MathF.Max( hit.Fraction * (Skin + SnapDown) - Skin, 0 );
			Velocity = Carry( before, wallNormal, hit.Normal );
			heading = Carry( heading, wallNormal, hit.Normal );
			wallNormal = hit.Normal;
			return;
		}
		// Past the edge of the wall: over the top, or off its side.
		heading = Unit( Flat( before, WorldUp ), Unit( Flat( -wallNormal, WorldUp ), Vector3.UnitZ ) );
		if ( Rise( before ) > 0 ) Velocity = before + Unit( Flat( -wallNormal, WorldUp ), Vector3.Zero ) * rules.Jog.StartSpeed;
		Enter( MoveState.Fall, "FALL" );
	}
}
