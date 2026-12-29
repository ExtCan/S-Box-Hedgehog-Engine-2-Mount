namespace HedgehogEngine2.Characters;

using System;
using System.Collections.Generic;
using System.Numerics;
using static MotionMath;

public sealed partial class ShadowMotion
{
	/// <summary>How far from his feet a rail still catches Sonic. Estimated; for Shadow see CatchRail.</summary>
	const float RailReach = 0.8f;
	/// <summary>How fast he is pulled onto the middle of a rail (from the game's program).</summary>
	const float RailPull = 10;
	/// <summary>How far apart the ends of two rails that make one may be. Estimated.</summary>
	const float RailJoint = 0.5f;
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
		Enter( MoveState.Ride, BoardClip );
	}

	/// <summary>Thrown by a jump board, along a path or freely. Shadow has a clip of his own for it.</summary>
	string BoardClip => rules.Frontiers is null ? "JUMPBOARD" : "DASHRING";

	void Hold( IMotionPath path, float distance )
	{
		rail = path;
		railDistance = distance;
		railOffset = Position - path.At( distance ).Position;
		Grounded = false;
		if ( !pushed ) noControl = 0;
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

	/// <summary>
	/// A rail near enough to take him. Falling, Shadow reaches 1.5 m round his feet, as long as 3 m of the rail are left ahead of
	/// him. In every other case it has to touch him: at the feet when he runs, over his head in the air, or round his middle.
	/// </summary>
	bool CatchRail()
	{
		if ( railRest > 0 || !Can( MotionAbilities.Grinding ) ) return false;
		if ( rules.Frontiers is not null ) return Rise( Velocity ) <= 0 && Take( Position, RailReach );
		return !Grounded && Rise( Velocity ) < 0 && Take( Position, 1.5f, 3 )
			|| Take( Grounded ? Position : Position + up * 1.2f, 0.3f ) || Take( centre, 0.55f );
	}

	bool Take( Vector3 from, float reach, float ahead = 0.01f )
	{
		var path = world.Rail( from, reach, out float distance );
		if ( path is null ) return false;
		var forward = path.At( distance ).Forward;
		// Falling onto a slope doesn't turn him downhill: where he was going counts, or the way he looks if he came straight down.
		float way = Vector3.Dot( Flat( Velocity, WorldUp ), forward );
		if ( MathF.Abs( way ) < 1 ) way = Vector3.Dot( heading, forward );
		float along = MathF.Max( MathF.Abs( Vector3.Dot( Velocity, forward ) ), 1 ) * (way < 0 ? -1 : 1);
		if ( !path.Closed && (along < 0 ? distance : path.Length - distance) <= ahead ) return false;
		StartGrind( path, distance, along );
		return true;
	}

	/// <summary>Goes on along the path. False at its end, where he flies off.</summary>
	bool Glide( float dt, float speed )
	{
		moved = true;
		railDistance += railWay * speed * dt;
		bool over = !rail.Closed && (railDistance < 0 || railDistance > rail.Length);
		if ( over && State == MoveState.Grind && Join() ) over = false;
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

	/// <summary>
	/// Goes on along the rail that begins where this one ends, if there is one: the game lays some out of short pieces, one on
	/// each platform.
	/// </summary>
	bool Join()
	{
		var end = rail.At( railWay > 0 ? rail.Length : 0 );
		var ahead = end.Forward * railWay;
		if ( world.Rail( end.Position + ahead * RailJoint, RailJoint, out float distance ) is not { } next || next == rail ) return false;
		var place = next.At( distance );
		float turn = Vector3.Dot( place.Forward, ahead );
		if ( MathF.Abs( turn ) < 0.8f || !next.Closed && (turn > 0 ? next.Length - distance : distance) < RailJoint ) return false;
		// As far into it as he went past the end of the last one.
		float past = MathF.Max( 0, railWay > 0 ? railDistance - rail.Length : -railDistance ) - RailJoint;
		(rail, railWay) = (next, turn < 0 ? -1 : 1);
		railDistance = Math.Clamp( distance + past * railWay, 0, next.Length );
		return true;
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
		if ( rules.Frontiers is not null ) v = FrontiersGrind( v, dt );
		else
		{
			if ( Boosting && v < rule.BoostSpeed ) v = MathF.Min( v + rule.AcceleForce * dt, rule.BoostSpeed );
			float pull = -Rise( heading ) * rule.GravityForce * dt;
			if ( pull <= 0 ) v = MathF.Max( v + pull, rule.Speed );
			else if ( v < rule.MaxSpeed ) v = MathF.Min( v + pull, rule.MaxSpeed );
			var stick = Flat( input.Stick, WorldUp );
			if ( stick.Length() > 0.2f && Angle( stick, Flat( heading, WorldUp ) ) > 135 * ToRadians ) v = MathF.Max( v - rule.Brake * dt, rule.Speed );
			if ( v > rule.MaxSpeed ) v = MathF.Max( MathF.Min( v, rule.MaxOverSpeed ) - rule.OverSpeedBrake * dt, rule.MaxSpeed );
		}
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
		pushed = launch.Grounded;
		if ( Riding && (pushed || Vector3.Distance( launch.Velocity, Velocity ) < 1) )
		{
			// On a rail it only sets the speed along it: some stages begin on one that lies in such a place. And what gives him the
			// speed he has only takes the controls away.
			float along = Vector3.Dot( launch.Velocity, rail?.At( railDistance ).Forward ?? default );
			if ( State == MoveState.Grind && MathF.Abs( along ) > rules.Grind.Speed )
				(railWay, railSpeed) = (along < 0 ? -1 : 1, MathF.Min( MathF.Abs( along ), rules.Grind.MaxOverSpeed ));
			noControl = launch.NoControl;
			return;
		}
		rail = null;
		// Pushed on while he comes down onto a rail, he is on it at once and with all of that speed: some stages begin like
		// this. A moment later he would only have what is left of it after he touched whatever carries the rail.
		if ( pushed && !Grounded && launch.Velocity.Length() > rules.Grind.Speed )
		{
			(Velocity, heading) = (launch.Velocity, Unit( Flat( launch.Velocity, WorldUp ), heading ));
			if ( CatchRail() )
			{
				noControl = launch.NoControl;
				return;
			}
		}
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
		// Nobody jumps off the ground any more once something has thrown him.
		sinceGround = float.MaxValue;
		Velocity = launch.Velocity;
		var level = Flat( Velocity, WorldUp );
		// He looks where he flies. Only a throw straight up leaves him looking where he looked.
		if ( level.Length() > Velocity.Length() * 1e-3f ) heading = Vector3.Normalize( level );
		noControl = launch.NoControl;
		(keepDistance, keepTime, keptFrom) = (launch.KeepDistance, launch.KeepTime, centre);
		route.Clear();
		bool spring = launch.Route || launch.KeepDistance > 0;
		if ( spring && rules.Frontiers is null )
		{
			float speed = Velocity.Length();
			LayRoute( Velocity, speed < 0.1f ? 0 : MathF.Max( launch.KeepDistance / speed, launch.KeepTime ), launch.NoControl );
		}
		crossing = SidePath is not null && MathF.Abs( Vector3.Dot( Unit( Velocity, Vector3.Zero ), Across( SidePlace() ) ) ) > 0.1f;
		Boosting = false;
		RefreshAir();
		if ( !pushed ) railRest = MathF.Max( railRest, launch.NoControl );
		bool board = spring && !launch.Route && rules.Frontiers is null;
		Enter( MoveState.Launched, board ? BoardClip : !spring && level.Length() > MathF.Abs( Rise( Velocity ) ) ? "DASHRING" : "SPRING_JUMP" );
	}

	/// <summary>
	/// Hangs by his hands from something that carries him and says each time where he is. When it says no more he falls.
	/// </summary>
	public void Hang( Vector3 position, Vector3 facing, Vector3 upwards, Vector3 velocity, string pose )
	{
		if ( State == MoveState.Dead ) return;
		if ( State != MoveState.Hang )
		{
			rail = null;
			route.Clear();
			Boosting = pushed = false;
			if ( Grounded ) LeaveGround( Vector3.Zero );
			sinceGround = float.MaxValue;
			RefreshAir();
			Enter( MoveState.Hang, pose );
		}
		heading = Unit( facing, heading );
		up = groundNormal = Unit( Flat( upwards, heading ), WorldUp );
		(Velocity, unheld) = (velocity, 0);
		centre = position + up * (Radius + Skin);
	}

	/// <summary>Seconds since what carries him was last heard of, and how many of them he waits.</summary>
	float unheld;
	const float HoldsFor = 0.15f;

	void StepHang( float dt )
	{
		moved = true;
		unheld += dt;
		if ( unheld > HoldsFor ) Enter( MoveState.Fall, "FALL" );
	}

	/// <summary>The last thing that set him going did so on the ground: the time without control it asked for goes on on a rail.</summary>
	bool pushed;
	float keepDistance, keepTime;
	Vector3 keptFrom;

	/// <summary>Thrown from one line of a side view to another: the one he leaves doesn't hold him.</summary>
	bool crossing;

	/// <summary>
	/// The line a spring sends him along, a point every metre: straight on for the distance it keeps, then bent by gravity until
	/// he is given control again. He follows it at the spring's full speed to its end and only then flies freely, so a
	/// spring carries higher than a plain throw. The Rings over the springs of the stages hang on these lines.
	/// </summary>
	readonly List<Vector3> route = new();
	int routeAt;
	float routeSpeed;
	Vector3 routePlace;

	void LayRoute( Vector3 velocity, float keep, float control )
	{
		const float Tick = 1f / 60;
		(routeAt, routeSpeed, routePlace) = (0, velocity.Length(), centre);
		var at = centre;
		route.Add( at );
		for ( float t = 0; t < MathF.Max( keep, control ); t += Tick )
		{
			if ( t >= keep ) velocity = Pulled( velocity, AirGravity * Tick );
			at += velocity * Tick;
			if ( Vector3.Distance( at, route[^1] ) >= 1 ) route.Add( at );
		}
		float length = 0;
		for ( int i = 1; i < route.Count; i++ ) length += Vector3.Distance( route[i - 1], route[i] );
		if ( route.Count < 2 ) route.Clear();
		// The arc counts from here on, not the time the spring was set to.
		else (noControl, keepDistance, keepTime) = (length / routeSpeed + Tick, 0, 0);
	}

	/// <summary>One step along the line of a spring, at its speed.</summary>
	void FollowRoute( float dt )
	{
		float left = routeSpeed * dt;
		var from = routePlace;
		var way = Unit( Velocity, up );
		while ( routeAt < route.Count - 1 )
		{
			var to = route[routeAt + 1] - routePlace;
			float length = to.Length();
			way = Unit( to, way );
			if ( length > left ) break;
			routePlace = route[++routeAt];
			left -= length;
		}
		routePlace += way * left;
		bool over = routeAt >= route.Count - 1;
		Velocity = (routePlace - from) / dt;
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else if ( touchedWall && Vector3.Dot( Velocity, way ) < routeSpeed * 0.5f ) route.Clear();
		else if ( !touchedWall ) Velocity = way * routeSpeed;
		if ( !over || State != MoveState.Launched ) return;
		route.Clear();
		noControl = 0;
	}

	void StepLaunched( float dt )
	{
		// Something that throws him is still beside him: he doesn't land on it.
		aloft = StateTime < ThrownAtLeast;
		StepThrown( dt );
		aloft = false;
	}

	/// <summary>Seconds after a throw in which he comes down on nothing.</summary>
	const float ThrownAtLeast = 0.2f;

	void StepThrown( float dt )
	{
		if ( route.Count > 0 )
		{
			FollowRoute( dt );
			return;
		}
		bool kept = StateTime <= keepTime + dt * 0.5f || Vector3.Distance( centre, keptFrom ) < keepDistance;
		if ( kept )
		{
			// Something is in the way: the rest of the straight flight is off.
			var way = Velocity;
			if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
			else if ( touchedWall && Vector3.Dot( Velocity, way ) < way.LengthSquared() * 0.5f ) keepDistance = keepTime = 0;
			return;
		}
		if ( rules.Frontiers is not null )
		{
			if ( Control && AirMoves( true ) ) return;
			FrontiersFallRun( dt );
		}
		else if ( Control )
		{
			// He falls from here on, also while he still goes up. Thrown hardly sideways he is easy to steer.
			Enter( MoveState.Fall );
			(gentle, rising) = (Flat( Velocity, WorldUp ).Length() < rules.SpringFall.ThresholdHorzSpeed, true);
			StepFall( dt );
			return;
		}
		Pull( AirGravity, dt );
		if ( MoveInAir( dt ) ) BackToGround( "LANDING" );
		else if ( !TouchWallOrRail() && Control && Rise( Velocity ) < 0 ) Enter( MoveState.Fall, "FALL" );
	}
}
