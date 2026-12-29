namespace HedgehogEngine2.Characters;

using System;
using System.Collections.Generic;
using System.Numerics;
using static MotionMath;

public enum MoveState
{
	Stand, Run, Brake, QuickTurn, Squat, Slide, Slip, Spin, Step, Drift,
	Jump, DoubleJump, Fall, WallLeave, AirBoost, JumpDash, Homing, Bounce, Stomp, StompLand,
	WallCling, WallJump, WallRun, Grind, RailHop, Ride, Launched, Damage, Dead,
	/// <summary>Only the players of Sonic Frontiers.</summary>
	SpinCharge, SpinDash,
	/// <summary>By the hands from something that carries him.</summary>
	Hang,
}

/// <summary>
/// How Shadow moves: one <see cref="Step"/> takes what the player asks for and a time, and leaves the new place, velocity,
/// direction and state here. The world is reached through <see cref="IMotionWorld"/> only, so the same input always gives
/// the same result. Metres, seconds and the game's axes. The rules are the game's; what had to be estimated says so.
/// </summary>
public sealed partial class ShadowMotion
{
	/// <summary>The game's body for running into things is a sphere standing on the ground.</summary>
	public const float Radius = 0.5f;

	/// <summary>The game's pull in the air unless a move brings its own (exe, reset of the gravity controller).</summary>
	const float AirGravity = 35;
	/// <summary>The pull along slopes for someone running (from the game's program).</summary>
	const float SlopeGravity = 10;
	/// <summary>How fast he straightens up to the ground, radians per second (from the game's program); a jump is quicker.</summary>
	const float UpTurn = 4 * MathF.PI, UpTurnJump = 10 * MathF.PI;
	/// <summary>Cosine of the most the ground may bend in one step (common.movableMaxSlope): 50° for Shadow, 70° on Sonic's islands.</summary>
	float maxBend;

	// Estimated: these are in the part of the exe that can't be read.
	/// <summary>How far below him the ground may drop away in one step.</summary>
	const float SnapDown = 0.35f;
	/// <summary>The highest step he runs up without a jump: as much as the engine's own players take.</summary>
	const float StepHeight = 18 / 39.37f;
	/// <summary>Cosine of the slant at which his sphere may rest on an edge: enough for the steepest stairs.</summary>
	const float EdgeLean = 0.45f;
	/// <summary>Gap kept to every surface, so the next sweep doesn't start inside it.</summary>
	const float Skin = 0.02f;
	/// <summary>How fast he drifts back onto the line of a side-view section.</summary>
	const float SideLock = 10;

	readonly IMotionWorld world;
	readonly List<MotionEvent> events = new();
	readonly float[] pressAge = new float[16];

	ShadowRules rules;
	Vector3 centre, heading = Vector3.UnitZ, groundNormal = Vector3.UnitY, up = Vector3.UnitY;
	MotionInput input;
	MotionButtons held;
	GroundFlags groundFlags;
	SurfaceHit wall;
	bool moved, touchedWall, ignoreSlope, airBoostUsed, dashUsed, doubleJumpUsed;
	float noControl, sinceGround, sinceLanding, steepTime;
	/// <summary>Seconds he has hung still in a fall, held up by something that isn't ground.</summary>
	float propped;
	int toldEvents;

	public ShadowMotion( ShadowRules rules, IMotionWorld world )
	{
		this.rules = rules ?? throw new ArgumentNullException( nameof( rules ) );
		this.world = world ?? throw new ArgumentNullException( nameof( world ) );
		maxBend = MathF.Cos( rules.Common.MovableMaxSlope * ToRadians );
		for ( int i = 0; i < pressAge.Length; i++ ) pressAge[i] = float.MaxValue;
		Teleport( Vector3.Zero, Vector3.UnitZ );
	}

	/// <summary>The numbers in use. Change them when the stage changes between forward view, side view and so on.</summary>
	public ShadowRules Rules
	{
		get => rules;
		set
		{
			rules = value ?? throw new ArgumentNullException( nameof( value ) );
			maxBend = MathF.Cos( rules.Common.MovableMaxSlope * ToRadians );
		}
	}

	/// <summary>The line of a side-view section he is kept on, or null in the open.</summary>
	public IMotionPath SidePath { get; set; }

	/// <summary>True while a stage runs him along a path of its own: its loops count, marked or not.</summary>
	public bool Led { get; set; }

	/// <summary>The soles of his feet.</summary>
	public Vector3 Position => centre - up * (Radius + Skin);
	public Vector3 Velocity { get; private set; }
	public Vector3 Up => up;
	/// <summary>Where he looks: unit length, square to <see cref="Up"/>.</summary>
	public Vector3 Facing => Unit( Flat( heading, up ), Unit( Flat( Vector3.UnitZ, up ), Vector3.UnitX ) );
	public Vector3 GroundNormal => groundNormal;
	/// <summary>The flags of the surface he stands on.</summary>
	public GroundFlags Ground => Grounded ? groundFlags : GroundFlags.None;
	public bool Grounded { get; private set; }
	public MoveState State { get; private set; }
	/// <summary>Seconds in the current state.</summary>
	public float StateTime { get; private set; }
	/// <summary>What happened in the last step, and to him since the step before, in order.</summary>
	public IReadOnlyList<MotionEvent> Events => events;
	/// <summary>True while stage objects are in charge of him.</summary>
	public bool OutOfControl => noControl > 0;
	/// <summary>He hurts what he touches.</summary>
	public bool Attacking => State is MoveState.Homing or MoveState.JumpDash or MoveState.Stomp or MoveState.Slide or MoveState.Spin or MoveState.SpinDash
		|| State is MoveState.Jump or MoveState.DoubleJump && StateTime >= rules.Jump.PreActionTime
		|| State == MoveState.AirBoost && StateTime < rules.AirBoost.AttackTime || Boosting && Grounded;

	/// <summary>Away from where he falls: up, but in the parts of a stage that have a gravity of their own.</summary>
	public Vector3 WorldUp { get; private set; } = Vector3.UnitY;
	/// <summary>How much of a direction goes up.</summary>
	float Rise( Vector3 way ) => Vector3.Dot( way, WorldUp );
	bool Control => noControl <= 0;
	bool Upright => Vector3.Dot( groundNormal, WorldUp ) >= ((groundFlags & GroundFlags.NotStand) != 0 ? 0.9999f : MathF.Cos( rules.Common.LandingMaxSlope * ToRadians ));

	/// <summary>Puts him somewhere, standing still.</summary>
	public void Teleport( Vector3 position, Vector3 facing )
	{
		up = groundNormal = WorldUp = world.Up( position );
		centre = position + up * (Radius + Skin);
		heading = Unit( Flat( facing, up ), Vector3.UnitZ );
		Velocity = Vector3.Zero;
		noControl = railRest = 0;
		Boosting = Grounded = touchedWall = ignoreSlope = pushed = false;
		// The rail he jumped off before he fell out of the stage may be the one it begins on.
		rail = leftRail = null;
		RefreshAir();
		var was = State;
		Enter( MoveState.Fall );
		if ( Probe( SnapDown ) ) Enter( MoveState.Stand );
		// Beaten, running or in the air a moment ago, he must not go on looking like it.
		if ( State != was ) Tell( MotionEventKind.Action, Grounded ? "STAND" : "FALL" );
	}

	/// <summary>Moves him by a time. Steps of a 60th of a second are what the game does.</summary>
	public void Step( in MotionInput wanted, float dt )
	{
		// What stage objects did to him since the last step stays in the list for this one.
		events.RemoveRange( 0, toldEvents );
		toldEvents = 0;
		if ( !(dt > 0 && dt < 1) ) return;

		WorldUp = world.Up( centre );
		input = wanted;
		var pressed = wanted.Held & ~held;
		held = wanted.Held;
		for ( int i = 0; i < pressAge.Length; i++ )
			pressAge[i] = ((int)pressed >> i & 1) != 0 ? 0 : MathF.Min( pressAge[i] + dt, float.MaxValue );
		// The second test also catches what isn't a number: one bad stick would spoil his place for good.
		if ( !Control || !(input.Stick.LengthSquared() < 1e6f) ) input.Stick = Vector3.Zero;
		if ( input.Stick.LengthSquared() > 1 ) input.Stick = Vector3.Normalize( input.Stick );

		StateTime += dt;
		safeTime = MathF.Max( safeTime - dt, 0 );
		railRest = MathF.Max( railRest - dt, 0 );
		sinceGround = Grounded ? 0 : sinceGround + dt;
		sinceLanding = Grounded ? sinceLanding + dt : 0;
		steepTime = !Grounded && touchedWall && TooSteep( wall ) ? steepTime + dt : 0;
		pressTime = PressesWall() ? pressTime + dt : 0;
		touchedWall = false;
		SqueezeOut();
		StepBoost( dt );
		StepPowers( dt );

		moved = false;
		var before = State;
		Act( dt );
		// A state that begins in the middle of a step still moves in that step: else its length would matter.
		if ( !moved && State != before ) Act( dt );
		noControl = MathF.Max( noControl - dt, 0 );
		toldEvents = events.Count;
	}

	void Act( float dt )
	{
		switch ( State )
		{
			case MoveState.Stand: StepStand( dt ); break;
			case MoveState.Run: StepRun( dt ); break;
			case MoveState.Brake: StepBrake( dt ); break;
			case MoveState.QuickTurn: StepQuickTurn( dt ); break;
			case MoveState.Squat: StepSquat( dt ); break;
			case MoveState.Slide: StepSlide( dt ); break;
			case MoveState.Slip: StepSlip( dt ); break;
			case MoveState.Spin: StepSpin( dt ); break;
			case MoveState.Step: StepSideStep( dt ); break;
			case MoveState.Drift: StepDrift( dt ); break;
			case MoveState.Jump or MoveState.DoubleJump: StepJump( dt ); break;
			case MoveState.Fall: StepFall( dt ); break;
			case MoveState.WallLeave: StepWallLeave( dt ); break;
			case MoveState.AirBoost: StepAirBoost( dt ); break;
			case MoveState.JumpDash: StepJumpDash( dt ); break;
			case MoveState.Homing: StepHoming( dt ); break;
			case MoveState.Bounce: StepBounce( dt ); break;
			case MoveState.Stomp: StepStomp( dt ); break;
			case MoveState.StompLand: StepStompLand( dt ); break;
			case MoveState.WallCling: StepWallCling( dt ); break;
			case MoveState.WallJump: StepWallJump( dt ); break;
			case MoveState.WallRun: StepWallRun( dt ); break;
			case MoveState.Grind: StepGrind( dt ); break;
			case MoveState.RailHop: StepRailHop( dt ); break;
			case MoveState.Ride: StepRide( dt ); break;
			case MoveState.Launched: StepLaunched( dt ); break;
			case MoveState.Hang: StepHang( dt ); break;
			case MoveState.Damage: StepDamage( dt ); break;
			case MoveState.Dead: StepDead( dt ); break;
			case MoveState.SpinCharge: StepSpinCharge( dt ); break;
			case MoveState.SpinDash: StepSpinDash( dt ); break;
		}
	}

	void Enter( MoveState state, string action = null, string sound = null )
	{
		State = state;
		StateTime = 0;
		propped = thrust = 0;
		stopping = gentle = rising = false;
		if ( state != MoveState.Run ) (shoulder, side, beside) = (MotionButtons.None, 0, Vector3.Zero);
		main = action ?? main;
		if ( action is not null ) Tell( MotionEventKind.Action, action );
		if ( sound is not null ) Tell( MotionEventKind.Sound, sound );
	}

	void Tell( MotionEventKind kind, string name = null, int amount = 0 )
	{
		if ( name is not null && rules.Frontiers is not null && (name = FrontiersName( name )) is null ) return;
		events.Add( new() { Kind = kind, Name = name, Amount = amount } );
		if ( kind == MotionEventKind.Action && rules.Frontiers is not null && FrontiersSound( name ) is { } sound ) events.Add( new() { Kind = MotionEventKind.Sound, Name = sound } );
	}

	/// <summary>What he may do at all, whatever the keys say.</summary>
	public MotionAbilities Allowed { get; set; } = MotionAbilities.All;

	bool Can( MotionAbilities ability ) => (Allowed & ability) != 0;

	bool Held( MotionButtons button ) => Control && (held & button) != 0;

	/// <summary>True once for every press, also if it came a moment too early (common.priorityInputTime).</summary>
	bool Pressed( MotionButtons button )
	{
		int i = BitOperations.TrailingZeroCount( (int)button );
		if ( !Control || pressAge[i] > rules.Common.PriorityInputTime ) return false;
		pressAge[i] = float.MaxValue;
		return true;
	}

	void RefreshAir() => airBoostUsed = dashUsed = doubleJumpUsed = false;

	/// <summary>The stick along the ground, or along the line of a side-view section. Zero if it is barely touched.</summary>
	Vector3 Wish()
	{
		var stick = Flat( input.Stick, WorldUp );
		if ( stick.LengthSquared() < 0.05f * 0.05f ) return Vector3.Zero;
		if ( SidePath is not null )
		{
			// Only what goes along the line counts, measured on the ground: holding on takes him all the way around a loop.
			var level = Grounded ? groundNormal : WorldUp;
			var line = Unit( Flat( SidePlace().Forward, level ), heading );
			float along = Vector3.Dot( Carry( stick, WorldUp, level ), line );
			return MathF.Abs( along ) < 0.05f ? Vector3.Zero : line * along;
		}
		return Grounded ? Carry( stick, WorldUp, groundNormal ) : stick;
	}

	PathPlace SidePlace() => SidePath.At( SidePath.Nearest( centre ) );

	/// <summary>Straight across the line at a place of it; zero where the line has no clear side.</summary>
	static Vector3 Across( in PathPlace place ) => Unit( Vector3.Cross( place.Up, place.Forward ), Vector3.Zero );

	/// <summary>Takes away what leads off the line of a side-view section, and returns the way back to it.</summary>
	Vector3 HoldLine( float dt )
	{
		if ( SidePath is null || crossing && State == MoveState.Launched ) return Vector3.Zero;
		var place = SidePlace();
		var aside = Across( place );
		if ( aside == Vector3.Zero ) return Vector3.Zero;
		var turned = Flat( Velocity, aside );
		Velocity = Unit( turned, Vector3.Zero ) * Velocity.Length();
		heading = Unit( Flat( heading, aside ), heading );
		return aside * Math.Clamp( Vector3.Dot( place.Position - centre, aside ), -SideLock * dt, SideLock * dt );
	}

	/// <summary>Whether the stage lets one stand on a surface at all, however level it is.</summary>
	static bool Footing( in SurfaceHit hit ) => (hit.Flags & (GroundFlags.Unsupported | GroundFlags.Wall)) == 0;

	/// <summary>
	/// Walls of a stage may end a hand's breadth above the road they stand in. Nobody can stand on such an edge, but with ground
	/// right behind it, no higher than a step, it is nothing that stops a runner.
	/// </summary>
	bool GoesOnBehind( in SurfaceHit edge )
	{
		var back = Unit( Flat( -edge.Normal, groundNormal ), heading );
		foreach ( float far in (ReadOnlySpan<float>)[0.02f, 0.5f] )
			if ( world.Sweep( edge.Point + back * far + groundNormal * 0.1f, edge.Point + back * far - groundNormal * StepHeight, 0.01f, out var road ) && CanRunOn( road, groundNormal ) ) return true;
		return false;
	}

	/// <summary>Whether he can run on a surface, coming from another one.</summary>
	bool CanRunOn( in SurfaceHit hit, Vector3 from )
	{
		if ( !Footing( hit ) || Vector3.Dot( hit.Normal, from ) < maxBend ) return false;
		float level = Vector3.Dot( hit.Normal, WorldUp );
		if ( level >= MathF.Cos( rules.Common.SlidingMaxSlope * ToRadians ) ) return true;
		// Walls and ceilings only while running, and past 130° only where the stage says it is a loop or leads him through one.
		return State is not (MoveState.Stand or MoveState.Squat or MoveState.StompLand)
			&& ((hit.Flags & GroundFlags.Loop) != 0 || Led || level >= MathF.Cos( rules.Common.WallAngleMaxSlope * ToRadians ));
	}

	bool CanLandOn( in SurfaceHit hit )
	{
		if ( !Footing( hit ) ) return false;
		float level = Vector3.Dot( hit.Normal, WorldUp );
		return level >= MathF.Cos( rules.Common.ActiveLandingSlope * ToRadians )
			|| level >= MathF.Cos( rules.Common.SlidingMaxSlope * ToRadians ) && Vector3.Dot( hit.Normal, up ) >= maxBend;
	}

	/// <summary>Ground, but too steep to land on: between the 50° and the 80° of the data.</summary>
	bool TooSteep( in SurfaceHit hit ) => Footing( hit )
		&& Rise( hit.Normal ) < MathF.Cos( rules.Common.ActiveLandingSlope * ToRadians ) && Rise( hit.Normal ) >= MathF.Cos( rules.Common.SlidingMaxSlope * ToRadians );

	/// <summary>Out of whatever moved into him, but not into something else.</summary>
	void SqueezeOut()
	{
		for ( int i = 0; i < 3 && world.Overlap( centre, Radius, out var hit ); i++ )
		{
			var way = hit.Normal * (hit.Depth + Skin * 0.5f);
			float over = Grounded ? -Vector3.Dot( hit.Normal, groundNormal ) : 0;
			if ( over > 0 )
			{
				// The nearest way out of a car that has come over him leads into the ground. It shoves him along instead.
				float far = Radius - hit.Depth;
				var aside = Flat( hit.Normal, groundNormal );
				float ahead = aside.Length();
				if ( ahead < 0.1f ) (aside, ahead) = (Flat( hit.Drive, groundNormal ), 0);
				way = Unit( aside, -heading ) * (MathF.Sqrt( Radius * Radius - far * over * far * over ) - far * ahead + Skin * 0.5f);
			}
			if ( world.Sweep( centre, centre + way, Radius, out var stop ) && Vector3.Dot( stop.Normal, way ) < 0 ) way *= stop.Fraction;
			centre += way;
		}
	}

	/// <summary>Moves along the ground and stays on it. The velocity keeps its size over bends and loses what goes into walls.</summary>
	void MoveOnGround( float dt )
	{
		moved = true;
		var aside = HoldLine( dt );
		var carrier = groundVelocity;
		var motion = (Velocity + beside + carrier) * dt + aside;
		bool stepped = false;
		for ( int i = 0; i < 5; i++ )
		{
			float length = motion.Length();
			if ( length < 1e-5f ) break;
			var way = motion / length;
			if ( !world.Sweep( centre, centre + way * (length + Skin), Radius, out var hit ) )
			{
				centre += motion;
				break;
			}
			float gone = Math.Clamp( hit.Fraction * (length + Skin) - Skin, 0, length );
			centre += way * gone;
			motion = way * (length - gone);
			if ( Vector3.Dot( way, hit.Normal ) >= 0 ) continue;
			if ( (hit.Rim != Vector3.Zero || !Footing( hit ) && GoesOnBehind( hit )) && Rise( centre - hit.Point ) - Radius + StepHeight >= 0 )
			{
				// The sphere rolls up over the edge of a step. He stays as upright and as fast as he is.
				stepped = true;
				motion = Carry( motion, groundNormal, hit.Normal );
				motion -= hit.Normal * MathF.Min( Vector3.Dot( motion, hit.Normal ), 0 );
				continue;
			}
			if ( CanRunOn( hit, groundNormal ) )
			{
				motion = Carry( motion, groundNormal, hit.Normal );
				motion -= hit.Normal * MathF.Min( Vector3.Dot( motion, hit.Normal ), 0 );
				Follow( hit );
				continue;
			}
			if ( Rise( hit.Normal ) >= MathF.Cos( rules.Common.ActiveLandingSlope * ToRadians ) && CanLandOn( hit ) )
			{
				// Too sharp a bend to run through, but level ground: he comes down on it.
				Velocity = Flat( Velocity, hit.Normal );
				motion = Flat( motion, hit.Normal );
				heading = Unit( Flat( heading, hit.Normal ), Unit( Velocity, heading ) );
				groundNormal = hit.Normal;
				continue;
			}
			// A wall: square to the ground, so that running into one never lifts him.
			var stop = Unit( Flat( hit.Normal, groundNormal ), hit.Normal );
			if ( Vector3.Dot( Velocity, stop ) < 0 )
			{
				if ( !touchedWall ) (touchedWall, wall) = (true, hit);
				Graze( stop );
			}
			Velocity -= stop * MathF.Min( Vector3.Dot( Velocity, stop ), 0 );
			motion -= stop * MathF.Min( Vector3.Dot( motion, stop ), 0 );
			motion -= hit.Normal * MathF.Min( Vector3.Dot( motion, hit.Normal ), 0 );
		}

		if ( !Probe( SnapDown, stepped ) ) LeaveGround( carrier );
		else TurnUp( groundNormal, UpTurn * dt );
	}

	/// <summary>Looks for ground below and stands on it. On his way up a step its edge will do.</summary>
	bool Probe( float reach, bool stepping = false )
	{
		float length = reach + Skin;
		bool ran = Grounded;
		Grounded = world.Sweep( centre, centre - groundNormal * length, Radius, out var hit );
		// He touches something beside him that is no ground, such as the ledge at the foot of a wall he runs down: the ground may
		// still be right behind it.
		if ( ran && Grounded && hit.Fraction * length <= Skin * 2 && !CanRunOn( hit, groundNormal ) )
		{
			var beside = centre + hit.Normal * Skin;
			if ( world.Sweep( beside, beside - groundNormal * length, Radius, out var behind ) && CanRunOn( behind, groundNormal ) ) (centre, hit) = (beside, behind);
		}
		// Over an edge he stands the way the ground beside it does, not leaning like the sphere's side.
		if ( hit.Rim != Vector3.Zero && (stepping || Rise( hit.Normal ) > EdgeLean) ) hit.Normal = hit.Rim;
		// His side rests on something that gives no footing, but there is ground under his middle: that is what he stands on.
		if ( Grounded && !Footing( hit ) && world.Sweep( centre, centre - groundNormal * (Radius + length), 0.05f, out var below ) && Footing( below ) )
		{
			below.Fraction = hit.Fraction;
			hit = below;
		}
		Grounded = Grounded && CanRunOn( hit, groundNormal );
		if ( !Grounded ) return false;
		centre -= groundNormal * MathF.Max( hit.Fraction * length - Skin, -Skin );
		// From one thing onto another that moves differently he takes along the speed he has, he doesn't gain by it. Ground that
		// starts or stops more gently than this carries him with it.
		if ( ran && Vector3.Distance( groundVelocity, hit.Velocity ) > 1 )
		{
			var way = Unit( Velocity, heading );
			Velocity = way * MathF.Max( Vector3.Dot( Velocity + groundVelocity - hit.Velocity, way ), 0 );
		}
		groundVelocity = hit.Velocity;
		Follow( hit );
		return true;
	}

	/// <summary>Takes a surface as the new ground: everything along the old one turns with it.</summary>
	void Follow( in SurfaceHit hit )
	{
		Velocity = Flat( Carry( Velocity, groundNormal, hit.Normal ), hit.Normal );
		heading = Unit( Flat( Carry( heading, groundNormal, hit.Normal ), hit.Normal ), heading );
		groundNormal = hit.Normal;
		groundFlags = hit.Flags;
	}

	Vector3 groundVelocity;

	void LeaveGround( Vector3 carrier )
	{
		Grounded = false;
		Velocity += carrier + beside;
		beside = Vector3.Zero;
		groundVelocity = Vector3.Zero;
		var ahead = Flat( heading, WorldUp );
		heading = ahead.LengthSquared() > 0.01f ? Vector3.Normalize( ahead ) : Unit( Flat( Carry( heading, groundNormal, WorldUp ), WorldUp ), Vector3.UnitZ );
	}

	/// <summary>Flies along the velocity. Lands on what he can stand on, slides along the rest. True if he landed.</summary>
	bool MoveInAir( float dt, float upTurn = UpTurn )
	{
		moved = true;
		var motion = Velocity * dt + HoldLine( dt );
		var last = Vector3.Zero;
		TurnUp( WorldUp, upTurn * dt );
		for ( int i = 0; i < 5; i++ )
		{
			float length = motion.Length();
			if ( length < 1e-5f ) break;
			var way = motion / length;
			if ( !world.Sweep( centre, centre + way * (length + Skin), Radius, out var hit ) )
			{
				centre += motion;
				break;
			}
			float gone = Math.Clamp( hit.Fraction * (length + Skin) - Skin, 0, length );
			centre += way * gone;
			motion = way * (length - gone);
			if ( Vector3.Dot( way, hit.Normal ) >= 0 ) continue;
			if ( !aloft && CanLandOn( hit ) && Vector3.Dot( Velocity, hit.Normal ) <= 0 )
			{
				Land( hit );
				return true;
			}
			if ( !touchedWall ) (touchedWall, wall) = (true, hit);
			Velocity = Slide( Velocity, hit.Normal, last );
			motion = Slide( motion, hit.Normal, last );
			last = hit.Normal;
		}
		return false;
	}

	/// <summary>Takes away what goes into a surface; between two of them only the way along both is left.</summary>
	static Vector3 Slide( Vector3 v, Vector3 normal, Vector3 other )
	{
		v -= normal * MathF.Min( Vector3.Dot( v, normal ), 0 );
		if ( other == Vector3.Zero || Vector3.Dot( v, other ) >= -1e-5f ) return v;
		var crease = Unit( Vector3.Cross( normal, other ), Vector3.Zero );
		return crease * Vector3.Dot( v, crease );
	}

	void Land( in SurfaceHit hit )
	{
		Grounded = true;
		sinceGround = sinceLanding = 0;
		groundNormal = hit.Normal;
		groundFlags = hit.Flags;
		groundVelocity = hit.Velocity;
		Velocity = Flat( Velocity - hit.Velocity, hit.Normal );
		heading = Unit( Flat( heading, hit.Normal ), Unit( Velocity, heading ) );
		RefreshAir();
		Tell( MotionEventKind.Landed );
	}

	/// <summary>Turns his up direction; what he looks at turns along.</summary>
	void TurnUp( Vector3 to, float most )
	{
		if ( up == to ) return;
		up = Turn( up, to, most, Unit( Vector3.Cross( heading, up ), Vector3.UnitX ) );
	}

	/// <summary>Running or standing, whichever fits the speed he has.</summary>
	void BackToGround( string landing = null )
	{
		float speed = Flat( Velocity, groundNormal ).Length();
		bool moving = speed > 0.5f || Wish() != Vector3.Zero;
		// Hardly moving, pressed at a wall for example, he keeps looking where he looked.
		if ( speed > 1 ) heading = Unit( Flat( Velocity, groundNormal ), heading );
		Enter( moving ? MoveState.Run : MoveState.Stand, moving ? RunAction : landing ?? "STAND" );
	}

	string RunAction => side > 0 ? "SHIFT_L" : side < 0 ? "SHIFT_R" : Boosting ? "BOOST" : "RUNNING";

	/// <summary>What he goes on with once a gesture is over, such as throwing a spear. His machine knows the way back, not the moment.</summary>
	public string Onward => rules.Frontiers is null ? Next : FrontiersOnward( Next );

	string Next => State switch
	{
		MoveState.Stand or MoveState.Step => "STAND",
		MoveState.Squat => "SQUAT_LOOP",
		MoveState.Run or MoveState.Brake or MoveState.QuickTurn => RunAction,
		MoveState.Slide or MoveState.Slip or MoveState.Drift or MoveState.WallRun or MoveState.WallCling => main,
		MoveState.Grind => "GRIND",
		_ => "FALL",
	};

	string main = "STAND";
}
