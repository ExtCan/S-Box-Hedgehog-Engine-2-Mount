namespace HedgehogEngine2.Characters;

using System;
using System.Numerics;
using static MotionMath;

// What the players of Sonic Frontiers do in another way than Shadow. In use while the rules have a Frontiers part; every
// move that isn't here is the shared one with that game's numbers.
public sealed partial class ShadowMotion
{
	/// <summary>Sonic Boom, which also winds up the Spin Dash. Shadow's Chaos Spears are on the same key.</summary>
	public const MotionButtons SonicBoom = MotionButtons.ChaosSpear;

	// All from the game's program.
	/// <summary>Longest flight at a target, and how long he flies on when it is gone.</summary>
	const float SonicHomingTime = 1.5f, SonicHomingLostTime = 0.1f;
	/// <summary>Stomp has to be held this long after a landing to bounce back up.</summary>
	const float BounceWait = 0.08f;
	/// <summary>Steering after bounces and springs: how fast he gets up to speed, slows down, loses what is above his top speed, and turns.</summary>
	const float ThrownAccele = 4, ThrownDecele = 20, ThrownOver = 40, ThrownTurn = 60;
	/// <summary>Without the stick he keeps his footing on steep ground for this long.</summary>
	const float SteepFooting = 0.1f;
	/// <summary>How quickly winding up a Spin Dash stops him, per second: practically at once.</summary>
	const float ChargeStop = 60;
	/// <summary>From this angle on the stick points against the way he flies, if it is out at least this far.</summary>
	const float AgainstAngle = 135, AgainstStick = 0.3f;
	/// <summary>The stick has to be let go for this long before he stops running. Faster than this share of a full run he skids, on ground this steep he braces himself.</summary>
	const float LetGoTime = 0.05f, SkidSpeed = 0.9f, SkidSlope = 20;
	/// <summary>He only flips off a slope he runs straight up or down; so far, in degrees, he may lean to the side there.</summary>
	const float FlipLean = 15;
	/// <summary>Faster than this he only slips when he runs up the slope, at most this many degrees off the straight way.</summary>
	const float SlipSpeed = 10, SlipWay = 30;
	/// <summary>A shoulder button counts once it is let go or was held this long: both of them together are a parry.</summary>
	const float StepWait = 0.15f;
	/// <summary>How long a hop to the side takes and when it stops him: the length of its clip and the place marked in it, for all four of them.</summary>
	const float SideHopTime = 0.4f, SideHopStopTime = 23 / 60f;

	/// <summary>The push or brake he feels at the moment, metres per second squared.</summary>
	float thrust;
	float airTop, idle, spinAir;
	bool burntOut, chargeOnLanding, jumpFromSpin, stopping;
	/// <summary>A step out of a run: how far it still goes, and how fast; to his right it is negative. No speed for a hop from standing.</summary>
	float stepLeft, stepSide;
	MotionButtons shoulders, letGo;

	/// <summary>A boost with all the Rings he can hold is a faster one.</summary>
	public bool PowerBoosting => Boosting && rules.Frontiers is { } frontiers && Rings >= frontiers.RingCapacity;

	ShadowRules.AirBoostRules AirBoostNumbers => PowerBoosting ? rules.Frontiers.PowerAirBoost : rules.AirBoost;

	FrontiersRules.Pace Pace => PowerBoosting ? rules.Frontiers.PowerBoost : Boosting ? rules.Frontiers.Boost : rules.Frontiers.Walk;

	/// <summary>The same thing under the name Sonic Frontiers has for it, or null where it has none.</summary>
	string FrontiersName( string name ) => name switch
	{
		// They boost within the clips they run by, only Tails has others for it.
		"RUNNING" or "BOOST" => rules.Frontiers.Player != FrontiersPlayer.Tails ? "RUNNING" : Boosting ? "TAILS_BOOST" : "TAILS_RUN",
		"BRAKE_NORMAL" or "BRAKE_BOOST" => "BRAKE_NEUTRAL",
		"BRAKE_NORMAL_END" or "BRAKE_BOOST_END" => "STAND",
		"RUN_SLIP" when heading.Y <= 0 => "RUN_SLIP_FRONT",
		"STOMPING_START" when rules.Frontiers.Player == FrontiersPlayer.Sonic => "STOMPING",
		"SLIDE_LEFT" => "SIDESTEP_LEFT",
		"SLIDE_RIGHT" => "SIDESTEP_RIGHT",
		// There is a mirrored one as well; what decides between them isn't known.
		"WALLJUMP_LOOP" => "WALLSTICK_L",
		// With all Rings the three others have another move, and Knuckles' sounds like Sonic's.
		"sd_boost_run" or "sd_airboost" => !PowerBoosting || rules.Frontiers.Player is FrontiersPlayer.Amy or FrontiersPlayer.Tails ? "sn_boost_run" : "sn_powerboost",
		// There is none for a boost that fails, and the steps have theirs in the clip.
		"sd_boost_fail" or "sd_quick_step" => null,
		"ef_sd_boost01" => "ef_so_boost_impact_fv01",
		_ when name.StartsWith( "sd_", StringComparison.Ordinal ) => "sn_" + name[3..],
		_ => name,
	};

	/// <summary>What follows once an animation is over. Amy, Knuckles and Tails begin a stomp with another one, which leads nowhere by itself.</summary>
	string FrontiersOnward( string next ) => State == MoveState.Stomp ? "STOMPING" : State == MoveState.Run && stopping ? "STAND" : FrontiersName( next );

	/// <summary>Sounds this game starts together with an animation, where Shadow's come from the clip.</summary>
	static string FrontiersSound( string action ) => action switch
	{
		"QUICK_TURN" => "sn_quick_turn",
		"DRIFT" => "sn_drift",
		"GRIND" => "sn_rail_glind",
		_ => null,
	};

	/// <summary>The gauge drains while he boosts and fills up by itself while he doesn't, on the ground and in the air.</summary>
	void StepFrontiersBoost( float dt )
	{
		var f = rules.Frontiers;
		idle = Grounded && Wish() == Vector3.Zero ? idle + dt : 0;
		if ( !Boosting )
		{
			BoostGauge = MathF.Min( BoostGauge + f.GaugeRecovery * dt, BoostGaugeMax );
			if ( BoostGauge >= f.GaugeReignite * BoostGaugeMax ) burntOut = false;
			return;
		}
		BoostGauge = MathF.Max( BoostGauge - rules.Boost.ConsumptionSpeed * dt, 0 );
		boostTime += dt;
		burntOut = BoostGauge <= 0;
		// A Spin Dash uses the gauge too, but goes by its own button and looks after its end itself.
		if ( State == MoveState.SpinDash ) return;
		// Estimated: when exactly being too slow ends a boost. The speed is the game's, the rest is as for Shadow.
		float speed = Velocity.Length();
		bool stuck = Grounded && sinceLanding > 0.2f && speed < rules.Boost.EndSpeed && speed <= boostSpeed;
		boostSpeed = speed;
		if ( burntOut || stuck || (held & MotionButtons.Boost) == 0 ) EndBoost();
	}

	/// <summary>Where Shadow has his Chaos powers. The Spin Dash can begin nearly anywhere: crouching, boosting, or in the air with nothing near to attack.</summary>
	void StepFrontiersPowers()
	{
		const MotionButtons Shoulders = MotionButtons.StepLeft | MotionButtons.StepRight;
		letGo = shoulders & ~held;
		shoulders = held & Shoulders;
		if ( !Control || burntOut || pressAge[7] > rules.Common.PriorityInputTime ) return;
		bool may = Grounded
			? State is MoveState.Stand or MoveState.Run or MoveState.Squat or MoveState.Slide or MoveState.Spin or MoveState.StompLand && (Held( MotionButtons.Stomp ) || Boosting)
			: State is MoveState.Jump or MoveState.DoubleJump or MoveState.Fall or MoveState.Bounce or MoveState.AirBoost && !FindTarget( out _ );
		if ( !may || !Pressed( SonicBoom ) ) return;
		// Off the ground, or without Stomp held, there is nothing to let go of: he is off as soon as he stands.
		chargeOnLanding = !Grounded || !Held( MotionButtons.Stomp );
		Boosting = false;
		Enter( MoveState.SpinCharge, "JUMP_BALL", "sn_spinboost_charge" );
	}

	/// <summary>What only these players do on the ground. True if something began.</summary>
	bool FrontiersGroundMoves( float speed )
	{
		if ( SidePath is not null ) return false;
		if ( StepsAside( MotionButtons.StepLeft, speed ) || StepsAside( MotionButtons.StepRight, speed ) ) return true;
		if ( State != MoveState.Run ) return false;
		LetGoOfStick( speed );
		if ( groundNormal.Y >= MathF.Cos( rules.Common.LandingMaxSlope * ToRadians ) ) return false;
		// They run on anything as long as the stick is held, except on slopes that give no footing. Without it they slip on
		// slopes and drop off walls.
		bool wall = groundNormal.Y < MathF.Cos( rules.Common.SlidingMaxSlope * ToRadians ), loose = !wall && (groundFlags & GroundFlags.NotStand) != 0;
		if ( !loose && idle < SteepFooting ) return false;
		var f = rules.Frontiers;
		if ( !wall && speed >= f.FlipFrom && Wish() != Vector3.Zero
			&& MathF.Abs( Unit( Vector3.Cross( groundNormal, heading ), Vector3.Zero ).Y ) <= MathF.Sin( FlipLean * ToRadians ) )
		{
			LeaveGround( Vector3.Zero );
			float back = f.FlipAngle * ToRadians;
			Velocity = (WorldUp * MathF.Cos( back ) - Unit( Flat( heading, WorldUp ), heading ) * MathF.Sin( back )) * MathF.Min( speed, f.FlipMost );
			Enter( MoveState.Fall, "ATTACK_BOUNCE" );
			return true;
		}
		if ( !wall )
		{
			if ( speed > SlipSpeed && Vector3.Dot( heading, Unit( Flat( WorldUp, groundNormal ), heading ) ) < MathF.Cos( SlipWay * ToRadians ) ) return false;
			Enter( MoveState.Slip, "RUN_SLIP", "sd_sliding" );
			return true;
		}
		LeaveGround( Vector3.Zero );
		Enter( MoveState.Fall, "FALL" );
		return true;
	}

	/// <summary>Slow, he hops aside and stands. In a run he shifts over at once and runs on, the further the faster he is.</summary>
	bool StepsAside( MotionButtons button, float speed )
	{
		bool asked = (letGo & button) != 0 || (shoulders & button) != 0 && pressAge[BitOperations.TrailingZeroCount( (int)button )] >= StepWait;
		if ( !asked || !Control ) return false;
		var f = rules.Frontiers;
		stepSide = 0;
		if ( speed < f.StepNeedsSpeed ) return StepAside( button );
		(stepSide, stepLeft) = (SideOf( button ) * f.StepSpeed, Mix( f.StepLeast, f.StepMost, Between( speed, f.StepFrom, f.StepTo ) ));
		Enter( MoveState.Step, stepSide > 0 ? "QUICKSTEP_LEFT" : "QUICKSTEP_RIGHT" );
		return true;
	}

	void StepFrontiersStep( float dt )
	{
		if ( stepSide == 0 )
		{
			Velocity = StateTime < SideHopStopTime ? Unit( Velocity, Vector3.Zero ) * MathF.Max( Velocity.Length() - rules.Step.BrakeForce * dt, 0 ) : Vector3.Zero;
			MoveOnGround( dt );
			if ( !Grounded ) FallOff();
			else if ( StateTime >= SideHopTime ) BackToGround();
			return;
		}
		float speed = MathF.Max( Vector3.Dot( Velocity, heading ), 0 );
		// The last bit only goes as far as is left.
		float aside = MathF.Min( MathF.Abs( stepSide ), stepLeft / dt );
		stepLeft -= aside * dt;
		Velocity = heading * speed + Vector3.Cross( groundNormal, heading ) * (aside * MathF.Sign( stepSide ));
		MoveOnGround( dt );
		Velocity = heading * MathF.Min( speed, MathF.Max( Vector3.Dot( Velocity, heading ), 0 ) );
		if ( !Grounded ) FallOff();
		else if ( stepLeft <= 1e-4f || touchedWall ) BackToGround();
	}

	/// <summary>Without the stick he looks like stopping at once, though he slides on for a while.</summary>
	void LetGoOfStick( float speed )
	{
		bool stops = !Boosting && idle >= LetGoTime;
		if ( stops == stopping ) return;
		stopping = stops;
		if ( !stops ) Tell( MotionEventKind.Action, RunAction );
		else if ( groundNormal.Y < MathF.Cos( SkidSlope * ToRadians ) ) Tell( MotionEventKind.Action, "BRAKE_SLOPE" );
		else if ( speed < rules.Frontiers.FullRun * SkidSpeed ) Tell( MotionEventKind.Action, "STAND" );
		else
		{
			Tell( MotionEventKind.Action, "BRAKE_NEUTRAL" );
			Tell( MotionEventKind.Sound, "sn_neutral_brake" );
		}
	}

	float FrontiersRun( float v, Vector3 wish, float dt )
	{
		var f = rules.Frontiers;
		var pace = Pace;
		float before = v, stick = wish.Length();
		v = Press( v, wish, pace, f.Stop, dt );
		// The first push gives a speed of its own, much less with the stick only a little out.
		if ( stick > 0 ) v = MathF.Max( v, pace.Speed.Min );
		if ( !Boosting ) v = MathF.Max( v, pace.Speed.Initial * stick * stick * stick );
		else if ( boostTime <= 0 ) v = MathF.Max( v, pace.Speed.Initial );
		TurnRound( before, v, wish, pace, dt );
		v += Downhill( AirGravity, f.SlopeDecele, f.SlopeAccele ) * dt;
		return stick == 0 && !Boosting && v < rules.Speed.ThresholdStopSpeed ? 0 : v;
	}

	/// <summary>The next speed on the ground. The push leads to what the stick asks for, less than that in a sharp turn.</summary>
	float Press( float v, Vector3 wish, in FrontiersRules.Pace pace, in FrontiersRules.Force stop, float dt )
	{
		float stick = wish.Length(), aim, jerk;
		if ( stick > 0 )
		{
			float goal = Boosting ? pace.Speed.Max : Mix( pace.Speed.Min, pace.Speed.Max, MathF.Pow( stick, rules.Frontiers.StickCurve ) );
			goal = MathF.Min( goal, Mix( pace.Speed.Max, pace.Speed.MinTurn, Between( Angle( heading, wish ) / ToRadians, pace.TurnFrom, pace.TurnTo ) ) );
			if ( v < goal )
			{
				aim = pace.Accele.Most * stick * stick * stick * (1 - Between( v, goal - pace.Accele.Range, goal ));
				jerk = thrust <= 0 ? pace.Accele.JerkMax : pace.Accele.JerkMin;
			}
			else
			{
				aim = -pace.Decele.Most * Between( v, goal, goal + pace.Decele.Range );
				jerk = thrust > 0 ? pace.Decele.JerkMax : pace.Decele.JerkMin;
			}
		}
		else
		{
			aim = -stop.Most * Math.Clamp( v / stop.Range, 0, 1 );
			jerk = thrust > 0 ? stop.JerkMax : stop.JerkMin;
		}
		thrust = Approach( thrust, aim, jerk * dt );
		return MathF.Max( v + thrust * dt, 0 );
	}

	/// <summary>Turns him towards the stick: the harder, the slower he is and the further it points to the side.</summary>
	void TurnRound( float before, float v, Vector3 wish, in FrontiersRules.Pace pace, float dt )
	{
		if ( wish == Vector3.Zero ) return;
		var f = rules.Frontiers;
		float ahead = Vector3.Dot( heading, Vector3.Normalize( wish ) );
		float share = MathF.Max( 1 - ahead, f.FrontTurn * ahead );
		if ( !f.TurnBySide ) share = MathF.Max( share, Between( v, pace.Speed.Min, pace.Speed.Max ) );
		float turn = pace.Turn * MathF.Min( f.TurnBaseSpeed / MathF.Max( before, 0.01f ), 1 ) * share
			- Math.Clamp( (v - f.TurnFadeSpeed) * f.TurnFadeRate, 0, f.TurnFadeMax );
		TurnHeading( wish, Math.Clamp( turn, f.TurnMin, f.TurnMax ), dt );
	}

	/// <summary>How much of the pull along the ground goes his way, within what the game allows.</summary>
	float Downhill( float gravity, float least, float most ) => Math.Clamp( -heading.Y * gravity, least, most );

	/// <summary>Steering in a jump. He never gets faster than he was at its start, which is at least as fast as the game wants.</summary>
	void FrontiersJumpRun( float dt )
	{
		var f = rules.Frontiers;
		var level = Flat( Velocity, WorldUp );
		float v = level.Length(), top = Pace.Speed.Max;
		var way = Unit( level, heading );
		if ( StateTime == 0 )
		{
			// In the air, and back up from a stomp, he keeps what he has.
			if ( ballShown ) airTop = MathF.Max( v, rules.DoubleJump.LimitSpeedMin );
			else
			{
				airTop = Math.Clamp( v, rules.AirRun.LimitMin, jumpFromSpin ? f.TopBoostSpeed : top );
				v = v > 0.0001f ? airTop : 0;
				level = way * v;
			}
			jumpFromSpin = false;
		}
		if ( Control )
		{
			var wish = Wish();
			float stick = wish.Length();
			var to = Unit( wish, way );
			if ( stick == 0 ) level = way * MathF.Max( v - f.AirNeutral * dt, 0 );
			else if ( Against( way, wish ) )
			{
				level += wish * f.AirBack * dt;
				if ( SidePath is not null ) heading = to;
			}
			else
			{
				float goal = stick * airTop;
				v = v < goal ? MathF.Min( v + f.AirAccele * dt, goal ) : MathF.Max( v - f.AirDecele * dt, goal );
				float turn = f.AirTurn - Math.Clamp( (v - f.AirTurnFadeSpeed) * f.AirTurnFadeRate, 0, f.AirTurnFadeMax );
				// Estimated: in a side view he faces the other way at once, as Shadow does.
				heading = SidePath is not null ? to : Turn( way, to, turn * ToRadians * dt, WorldUp );
				level = heading * v;
			}
		}
		// The air slows him by the square of his speed, as much as the player wants.
		v = level.Length();
		float drag = MathF.Max( top * 0.1f, 1 ) * f.AirDrag * (v / top) * (v / top) * dt;
		Velocity = Unit( level, Vector3.Zero ) * Math.Clamp( v - drag, 0, airTop ) + WorldUp * Velocity.Y;
	}

	static bool Against( Vector3 way, Vector3 wish ) => wish.Length() >= AgainstStick && Angle( way, wish ) >= AgainstAngle * ToRadians;

	/// <summary>Steering in a fall, off a target and off a spring.</summary>
	void FrontiersFallRun( float dt )
	{
		if ( !Control ) return;
		var f = rules.Frontiers;
		var fall = rules.Fall;
		var (accele, decele, over, turn) = State switch
		{
			MoveState.Bounce => (weakBounce ? f.WeakBounceAccele : f.BounceAccele, weakBounce ? f.WeakBounceDecele : f.BounceDecele, ThrownOver, ThrownTurn),
			MoveState.Launched => (ThrownAccele, ThrownDecele, ThrownOver, ThrownTurn),
			_ => (fall.AcceleForce, fall.DeceleForce, fall.OverSpeedDeceleForce, fall.RotationForce),
		};
		var level = Flat( Velocity, WorldUp );
		float v = level.Length(), top = Pace.Speed.Max;
		var way = Unit( level, heading );
		var wish = Wish();
		if ( v > 0.5f && Against( way, wish ) ) v = MathF.Max( v - rules.Brake.ForceAir * dt, 0 );
		else
		{
			float goal = wish.Length() * top;
			v = v < goal ? MathF.Min( v + accele * dt, goal ) : MathF.Max( v - (v > top ? over : decele) * dt, v > top ? top : goal );
			if ( wish != Vector3.Zero )
			{
				var to = Vector3.Normalize( wish );
				way = SidePath is not null ? to : Turn( way, to, turn * ToRadians * dt, WorldUp );
				heading = SidePath is not null ? to : Turn( heading, to, turn * ToRadians * dt, WorldUp );
			}
		}
		Velocity = way * MathF.Min( v, rules.Speed.MaxSpeedOver ) + WorldUp * Velocity.Y;
	}

	/// <summary>Stomp still held down after the landing: he bounces back up like a ball.</summary>
	bool BounceJump()
	{
		if ( StateTime < BounceWait || !Held( MotionButtons.Stomp ) ) return false;
		LeaveGround( groundVelocity );
		Velocity += WorldUp * rules.Frontiers.BounceSpeed;
		(holding, ballShown) = (false, true);
		Enter( MoveState.Jump, "JUMP_BALL", "sn_stomping_land2" );
		return true;
	}

	/// <summary>The next speed on a rail: towards what it allows, helped or held back by its slope.</summary>
	float FrontiersGrind( float v, float dt )
	{
		var grind = rules.Grind;
		float top = Boosting ? grind.BoostSpeed : grind.MaxSpeed;
		v = v < top ? MathF.Min( v + grind.AcceleForce * dt, top ) : MathF.Max( v - grind.OverSpeedBrake * dt, top );
		return Math.Clamp( v - heading.Y * AirGravity * dt, grind.Speed, grind.MaxOverSpeed );
	}

	/// <summary>Winding up: he stops dead, turns on the spot, and is off when Stomp is let go with Sonic Boom still held.</summary>
	void StepSpinCharge( float dt )
	{
		var spin = rules.Frontiers.SpinDash;
		if ( Pressed( SonicBoom ) ) Tell( MotionEventKind.Sound, "sn_spinboost_charge" );
		if ( Grounded && Pressed( MotionButtons.Jump ) )
		{
			Jump();
			return;
		}
		var wish = Wish();
		if ( wish != Vector3.Zero )
		{
			var to = Vector3.Normalize( wish );
			float share = Between( Angle( heading, to ) / ToRadians, spin.ChargeTurnFrom, spin.ChargeTurnTo );
			heading = Turn( heading, to, share * spin.ChargeTurn * ToRadians * dt, Grounded ? groundNormal : WorldUp );
		}
		if ( Grounded && (chargeOnLanding || !Held( MotionButtons.Stomp )) )
		{
			if ( !Held( SonicBoom ) )
			{
				BackToGround();
				return;
			}
			Boosting = true;
			(boostFromAir, boostTime, spinAir) = (false, 0, 0);
			Velocity = heading * spin.Fast.Speed.Initial;
			Enter( MoveState.SpinDash, "JUMP_BALL", "sn_spinboost" );
			return;
		}
		float left = MathF.Exp( -ChargeStop * dt );
		if ( Grounded )
		{
			Velocity *= left;
			MoveOnGround( dt );
			return;
		}
		Velocity = Flat( Velocity, WorldUp ) * left + WorldUp * Velocity.Y;
		Pull( AirGravity, dt );
		MoveInAir( dt );
	}

	/// <summary>The Spin Dash: a fast roll for as long as Sonic Boom is held and the boost gauge lasts, across gaps as well.</summary>
	void StepSpinDash( float dt )
	{
		var spin = rules.Frontiers.SpinDash;
		if ( Grounded && Pressed( MotionButtons.Jump ) )
		{
			jumpFromSpin = true;
			Jump();
			return;
		}
		if ( !Grounded && AirMoves( true ) ) return;
		if ( burntOut || !Held( SonicBoom ) && StateTime >= spin.ForceRunTime )
		{
			Boosting = false;
			if ( Grounded ) BackToGround();
			else Enter( MoveState.Fall, "FALL" );
			return;
		}

		var wish = Wish();
		// It goes on ahead by itself. Once it has become a slow roll, the stick has to push.
		if ( wish == Vector3.Zero && Boosting ) wish = heading;
		var pace = Boosting ? spin.Fast : spin.Roll;
		float v = Flat( Velocity, Grounded ? groundNormal : WorldUp ).Length(), before = v;
		if ( StateTime < spin.InitialRunTime )
		{
			v = MathF.Max( v, pace.Speed.Initial );
			thrust = 0;
		}
		else if ( Grounded ) v = Press( v, wish, pace, spin.Stop, dt );
		TurnRound( before, v, wish, pace, dt );
		if ( !Grounded )
		{
			// Nothing pulls him down at first, then more and more.
			spinAir += dt;
			Velocity = heading * v + WorldUp * Velocity.Y;
			if ( spinAir >= spin.AirGravityTime ) Pull( Mix( spin.AirGravityMin, spin.AirGravityMax, Between( spinAir, spin.AirGravityTime, spin.AirGravityFullTime ) ), dt );
			Velocity *= MathF.Min( rules.Speed.MaxSpeedOver / MathF.Max( Velocity.Length(), 1 ), 1 );
			if ( !MoveInAir( dt, UpTurnJump ) ) TouchWallOrRail();
			return;
		}
		spinAir = 0;
		v = Math.Clamp( v + Downhill( spin.Gravity, spin.SlopeDecele, spin.SlopeAccele ) * dt, 0, rules.Speed.MaxSpeedOver );
		bool leaps = heading.Y > 0 && v >= spin.JumpOutSpeed && Angle( groundNormal, WorldUp ) >= spin.JumpOutAngle * ToRadians;
		Velocity = heading * v;
		var way = Velocity;
		MoveOnGround( dt );
		if ( Grounded && leaps && Vector3.Dot( way, groundNormal ) > v * 0.01f )
		{
			// The ground bends away below him, and he flies on the way he was going.
			LeaveGround( Vector3.Zero );
			Velocity = way;
		}
		if ( Boosting && v < spin.EndSpeed )
		{
			Boosting = false;
			Tell( MotionEventKind.Action, "BALL_MOVE" );
		}
	}
}
