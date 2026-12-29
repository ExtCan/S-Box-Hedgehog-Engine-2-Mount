namespace HedgehogEngine2.Characters;

using System;
using System.Numerics;
using static MotionMath;

public sealed partial class ShadowMotion
{
	/// <summary>How far from his feet a rail still catches him. Estimated.</summary>
	const float RailReach = 0.8f;
	/// <summary>How fast he is pulled onto the middle of a rail (from the game's program).</summary>
	const float RailPull = 10;
	/// <summary>A rail he just left leaves him alone for this long. Estimated.</summary>
	const float RailRestTime = 0.3f;
	/// <summary>The pull while hopping between rails (from the game's program), and how long a hop takes (estimated).</summary>
	const float HopGravity = 120, HopTime = 0.25f;
	/// <summary>How far to the side another rail may be. Estimated.</summary>
	const float HopNear = 1.5f, HopFar = 8;

	/// <summary>The rail he is on, the one he hops over to, and the one he jumped off last.</summary>
	IMotionPath rail, hopRail, leftRail;
	float railDistance, railSpeed, railWay = 1, railRest, rideLeft, hopDistance;
	Vector3 railOffset;

	/// <summary>True while on a path.</summary>
	public bool Riding => State is MoveState.Grind or MoveState.Ride or MoveState.RailHop;
	/// <summary>The path he is on, and how far along it.</summary>
	public IMotionPath RidingPath => Riding ? rail : null;
	public float RidingDistance => railDistance;

	/// <summary>
	/// Puts him on a path. A rail is ground on and can be left by jumping; any other path carries him to its end at this
	/// speed. A negative speed goes backwards.
	/// </summary>
	public void Ride( IMotionPath path, float distance, float speed, bool isRail )
	{
		if ( State == MoveState.Dead || path is null ) return;
		if ( isRail )
		{
			// Whoever puts him on it goes by where he is. Right after a jump off a rail that leads down he is still on its way.
			if ( railRest <= 0 || path != leftRail ) StartGrind( path, distance, speed );
			return;
		}
		Hold( path, distance );
		(railWay, railSpeed) = (speed < 0 ? -1 : 1, MathF.Abs( speed ));
		rideLeft = path.Length;
		Boosting = false;
		Enter( MoveState.Ride, "DASHRING" );
	}

	void Hold( IMotionPath path, float distance )
	{
		rail = path;
		railDistance = distance;
		railOffset = Position - path.At( distance ).Position;
		Grounded = false;
		noControl = 0;
		RefreshAir();
	}

	void StartGrind( IMotionPath path, float distance, float speed )
	{
		Hold( path, distance );
		railWay = speed < 0 ? -1 : 1;
		railSpeed = Math.Clamp( MathF.Abs( speed ), rules.Grind.Speed, rules.Grind.MaxOverSpeed );
		Enter( MoveState.Grind, "GRIND_LAND", "sd_rail_contact" );
		Tell( MotionEventKind.Action, "GRIND" );
	}

	bool CatchRail()
	{
		if ( railRest > 0 || Rise( Velocity ) > 0 ) return false;
		var path = world.Rail( Position, RailReach, out float distance );
		if ( path is null || !path.Closed && (distance <= 0 || distance >= path.Length) ) return false;
		float along = Vector3.Dot( Velocity, path.At( distance ).Forward );
		// Straight down onto it: the way he looks counts.
		if ( MathF.Abs( along ) < 1 ) along = Vector3.Dot( heading, path.At( distance ).Forward ) < 0 ? -1 : 1;
		StartGrind( path, distance, along );
		return true;
	}

	/// <summary>Goes on along the path. False at its end, where he flies off.</summary>
	bool Glide( float dt, float speed )
	{
		moved = true;
		railDistance += railWay * speed * dt;
		bool over = !rail.Closed && (railDistance < 0 || railDistance > rail.Length);
		if ( rail.Closed && rail.Length > 0 ) railDistance -= MathF.Floor( railDistance / rail.Length ) * rail.Length;
		var place = rail.At( Math.Clamp( railDistance, 0, rail.Length ) );
		float off = railOffset.Length();
		railOffset = off <= RailPull * dt ? Vector3.Zero : railOffset * (1 - RailPull * dt / off);
		heading = place.Forward * railWay;
		up = groundNormal = Unit( Flat( place.Up, place.Forward ), WorldUp );
		centre = place.Position + railOffset + up * (Radius + Skin);
		Velocity = heading * speed;
		if ( over ) LeavePath();
		return !over;
	}

	void LeavePath()
	{
		var way = Velocity;
		LeaveGround( Vector3.Zero );
		Velocity = way;
		railRest = RailRestTime;
		rail = null;
	}

	void StepGrind( float dt )
	{
		var rule = rules.Grind;
		if ( Pressed( MotionButtons.StepLeft ) && Hop( 1 ) || Pressed( MotionButtons.StepRight ) && Hop( -1 ) )
		{
			StepRailHop( dt );
			return;
		}
		if ( Pressed( MotionButtons.Jump ) )
		{
			// Leaning over with the stick while jumping goes for the rail on that side.
			float side = Vector3.Dot( Flat( input.Stick, WorldUp ), Vector3.Cross( groundNormal, heading ) );
			if ( MathF.Abs( side ) > 0.7f && Hop( MathF.Sign( side ) ) )
			{
				StepRailHop( dt );
				return;
			}
			Grounded = true;
			groundFlags = GroundFlags.None;
			Jump( "GRIND_JUMP" );
			(leftRail, rail, railRest) = (rail, null, RailRestTime);
			return;
		}
		StartBoost();
		float v = railSpeed;
		if ( Boosting && v < rule.BoostSpeed ) v = MathF.Min( v + rule.AcceleForce * dt, rule.BoostSpeed );
		float pull = -Rise( heading ) * rule.GravityForce * dt;
		if ( pull <= 0 ) v = MathF.Max( v + pull, rule.Speed );
		else if ( v < rule.MaxSpeed ) v = MathF.Min( v + pull, rule.MaxSpeed );
		var stick = Flat( input.Stick, WorldUp );
		if ( stick.Length() > 0.2f && Angle( stick, Flat( heading, WorldUp ) ) > 135 * ToRadians ) v = MathF.Max( v - rule.Brake * dt, rule.Speed );
		if ( v > rule.MaxSpeed ) v = MathF.Max( MathF.Min( v, rule.MaxOverSpeed ) - rule.OverSpeedBrake * dt, rule.MaxSpeed );
		railSpeed = v;
		if ( !Glide( dt, v ) ) Enter( MoveState.Fall, "GRIND_FALL" );
	}

	/// <summary>Over to the next rail on one side, if there is one.</summary>
	bool Hop( int side )
	{
		var aside = Unit( Flat( Vector3.Cross( groundNormal, heading ), WorldUp ), Vector3.Zero ) * side;
		for ( float d = HopNear; d <= HopFar; d += 1 )
		{
			var at = Position + aside * d;
			var path = world.Rail( at, 1.5f, out float distance );
			if ( path is null || path == rail ) continue;
			float way = Vector3.Dot( path.At( distance ).Forward, heading ) < 0 ? -1 : 1;
			float goal = distance + way * railSpeed * HopTime;
			if ( path.Closed ) goal -= MathF.Floor( goal / path.Length ) * path.Length;
			else if ( goal < 0 || goal > path.Length ) continue;
			(hopRail, hopDistance, railWay) = (path, goal, way);
			var gap = path.At( goal ).Position - Position;
			Velocity = gap / HopTime + WorldUp * (HopGravity * HopTime * 0.5f);
			Enter( MoveState.RailHop, side > 0 ? "GRIND_STEP_L" : "GRIND_STEP_R" );
			return true;
		}
		return false;
	}

	void StepRailHop( float dt )
	{
		// Worked out for the whole hop, so it ends on the rail whatever the length of a step.
		moved = true;
		float t = MathF.Min( StateTime + (StateTime == 0 ? dt : 0), HopTime );
		if ( StateTime == 0 ) StateTime = dt;
		var goal = hopRail.At( hopDistance ).Position;
		var gap = goal - Position;
		float left = HopTime - t;
		var from = centre;
		float step = MathF.Min( dt, HopTime );
		centre += gap * (step / MathF.Max( left + step, 1e-4f ));
		centre += WorldUp * (HopGravity * 0.5f * step * left);
		Velocity = (centre - from) / step;
		if ( left > 1e-4f ) return;
		StartGrind( hopRail, hopDistance, railSpeed * railWay );
	}

	void StepRide( float dt )
	{
		// Once around is enough on a path without an end, and one that doesn't move him has nothing to wait for.
		rideLeft -= railSpeed * dt;
		bool on = railSpeed >= 0.01f && Glide( dt, railSpeed );
		// Some jump boards throw him onto a rail, across the end of their curve.
		if ( on && CatchRail() ) return;
		if ( on && (!rail.Closed || rideLeft > 0) ) return;
		if ( rail is not null ) LeavePath();
		Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>
	/// Throws him: springs, dash rings, jump boards, dash panels. The velocity stays as it is over the given distance or
	/// time, whichever lasts longer.
	/// </summary>
	public void Launch( in MotionLaunch launch )
	{
		if ( State == MoveState.Dead ) return;
		// It sets people going on the ground: whoever jumps over that place, or off a rail in it, keeps their jump.
		if ( launch.Grounded && State == MoveState.Jump ) return;
		rail = null;
		if ( launch.Grounded && Grounded )
		{
			var along = Flat( launch.Velocity, groundNormal );
			heading = Unit( along, heading );
			Velocity = heading * launch.Velocity.Length();
			noControl = launch.NoControl;
			if ( State != MoveState.Run ) Enter( MoveState.Run, RunAction );
			return;
		}
		if ( launch.From is { } from ) centre = from + up * (Radius + Skin);
		if ( Grounded ) LeaveGround( Vector3.Zero );
		Velocity = launch.Velocity;
		var level = Flat( Velocity, WorldUp );
		if ( level.LengthSquared() > 1 ) heading = Vector3.Normalize( level );
		noControl = launch.NoControl;
		(keepDistance, keepTime, keptFrom) = (launch.KeepDistance, launch.KeepTime, centre);
		Boosting = false;
		RefreshAir();
		railRest = MathF.Max( railRest, launch.NoControl );
		Enter( MoveState.Launched, level.Length() > MathF.Abs( Rise( Velocity ) ) ? "DASHRING" : "SPRING_JUMP" );
	}

	float keepDistance, keepTime;
	Vector3 keptFrom;

	void StepLaunched( float dt )
	{
		bool kept = StateTime <= keepTime + dt * 0.5f || Vector3.Distance( centre, keptFrom ) < keepDistance;
		if ( kept )
		{
			// Something is in the way: the rest of the straight flight is off.
			var way = Velocity;
			if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
			else if ( touchedWall && Vector3.Dot( Velocity, way ) < way.LengthSquared() * 0.5f ) keepDistance = keepTime = 0;
			return;
		}
		if ( Control && AirMoves( true ) )
		{
			return;
		}
		// Slow sideways: the gentle steering of springs. Otherwise that of a fall.
		if ( Flat( Velocity, WorldUp ).Length() < 10 ) SimpleRun( dt );
		else FallRun( dt );
		Pull( AirGravity, dt );
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else if ( !TouchWallOrRail() && Control && Rise( Velocity ) < 0 ) Enter( MoveState.Fall, "FALL" );
	}
}
