namespace HedgehogEngine2.Cameras;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>Where the camera can't go.</summary>
public interface ICameraWorld
{
	/// <summary>
	/// Moves a ball from one point to another and says how far it got, 0 to 1. Only what blocks cameras counts: solid
	/// ground, walls and the game's camera layer, not characters or triggers.
	/// </summary>
	float Sweep( Vector3 from, Vector3 to, float radius );
}

/// <summary>How a player gets about, which picks the camera's settings.</summary>
public enum CameraMode { ForwardView, SideView, Boss, WhiteSpace, CyberSpace }

/// <summary>What a player is doing, as far as the camera behind them cares.</summary>
public enum CameraState { Normal, Dash, LockOn, Wall, Loop, Battle, Surf }

/// <summary>The player as the camera sees them this frame, in metres and the game's axes.</summary>
public struct CameraPlayer
{
	public Vector3 Position, Velocity;

	/// <summary>Away from the ground they stand on, and where they face.</summary>
	public Vector3 Up, Facing;

	/// <summary>The way things fall; zero means straight down.</summary>
	public Vector3 Gravity;

	public CameraMode Mode;
	public CameraState State;
	public bool IsBoosting;

	/// <summary>Speed gained per second along the ground, which moves the dash camera away.</summary>
	public float Acceleration;

	/// <summary>The camera stick, -1 to 1: right and up are positive.</summary>
	public Vector2 Stick;

	/// <summary>Mouse movement since the last frame, already in radians, same directions as the stick.</summary>
	public Vector2 Mouse;

	/// <summary>Who they are locked on to or fighting.</summary>
	public Vector3? Opponent;

	/// <summary>A named camera of the running move (<c>Homingshot</c>, <c>Stomping</c>...), or null.</summary>
	public string Action;

	/// <summary>The move stage cameras can wait for: <c>GRIND</c>, <c>DWING</c>, <c>DAMOEBA</c>, <c>PHOTON_DASH</c>...</summary>
	public string StageAction;
	/// <summary>In side view, the path the player is held to: <c>pathName</c> of the <c>DimensionVolume</c> they are in. Null otherwise.</summary>
	public string SidePath;

	public readonly Vector3 Down => Gravity == Vector3.Zero ? -CameraMath.Up : Vector3.Normalize( Gravity );

	/// <summary>Fills in directions that were left out.</summary>
	public readonly CameraPlayer Checked()
	{
		var p = this;
		p.Up = CameraMath.Normal( Up, CameraMath.Up );
		p.Facing = CameraMath.Normal( CameraMath.Flat( Facing, p.Up ), CameraMath.Beside( p.Up ) );
		return p;
	}

	/// <summary>A point given in the player's own directions, raised against gravity: how camera objects say what to look at.</summary>
	public readonly Vector3 Point( Vector3 offset, float againstGravity = 0 ) =>
		Position + Vector3.Cross( Up, Facing ) * offset.X + Up * offset.Y + Facing * offset.Z - Down * againstGravity;
}

/// <summary>Pulls the eye in when something is between it and the player, and lets it out again.</summary>
public struct CameraArm
{
	/// <summary>Stiffness of the way back (the game's number for stage cameras).</summary>
	const float Stiffness = 8;

	// The game's own ball size and waiting time can't be read; these are estimates.
	const float Radius = 0.3f, Wait = 0.2f, Shortest = 1, SteepLift = 0.2f, LiftStiffness = 50;

	CameraSpring length, lift;
	float wait;
	bool started;

	public void Step( ref CameraPose pose, in CameraPlayer owner, ICameraWorld world, float dt )
	{
		if ( world is null ) return;
		var player = owner.Position;
		var eye = pose.Eye;
		// A larger ball here leaves room for the one that looks for the eye.
		var offset = pose.Target - player;
		float open = world.Sweep( player, pose.Target, Radius * 1.5f );
		var from = player + offset * open;
		// Running along a wall or round a loop, "above" in the world is inside the road, and so is a straight line to the eye:
		// both move away from the ground, more the steeper it is.
		float steep = 1 - CameraMath.Fraction( Vector3.Dot( owner.Up, -owner.Down ), 0.5f, 0.9f );
		lift.Step( steep * MathF.Max( offset.Length() * (1 - open), pose.Distance * SteepLift ), LiftStiffness, dt );
		if ( lift.Value > 0.01f )
		{
			var up = owner.Up * lift.Value;
			from += up * world.Sweep( from, from + up, Radius );
			eye += from - pose.Target;
		}
		pose.Target = from;
		var way = eye - from;
		float full = way.Length();
		if ( full < 0.05f ) return;
		(pose.Distance, pose.Direction) = (full, way / full);
		float free = world.Sweep( from, eye, Radius ) * full;
		if ( !started || free <= length.Value )
		{
			// Shortens at once: the wall is there now.
			if ( free < full ) wait = Wait;
			(started, length) = (true, new CameraSpring( free ));
		}
		else if ( wait > 0 ) wait -= dt;
		else
		{
			length.Step( full, Stiffness, dt );
			if ( length.Value > free ) length = new CameraSpring( free );
		}
		// Shorter than this the camera would be inside the player.
		float held = MathF.Min( full, MathF.Max( length.Value, MathF.Min( Shortest, free ) ) );
		if ( held >= full ) return;
		// Up close, a point beside the player would push them out of the picture: it moves in just enough to keep them.
		float room = MathF.Tan( pose.FieldOfView / 2 ) * 0.7f, beside = Vector3.Distance( from, player );
		float near = beside < 1e-3f ? 1 : MathF.Min( 1, held * room / MathF.Min( beside, full * room ) );
		eye = from + pose.Direction * held;
		pose.Target = player + (from - player) * near;
		(pose.Distance, pose.Direction) = (MathF.Max( Vector3.Distance( eye, pose.Target ), 0.05f ), CameraMath.Normal( eye - pose.Target, pose.Direction ));
	}

	/// <summary>Keeps the point looked at from being pushed through a ceiling (or any wall) between it and the player.</summary>
	public static void CheckCeiling( ref CameraPose pose, Vector3 from, ICameraWorld world )
	{
		var way = pose.Target - from;
		if ( world is not null && way.LengthSquared() > 1e-4f ) pose.Target = from + way * world.Sweep( from, pose.Target, Radius );
	}
}

/// <summary>A path of the stage: rails for cameras, side-view lines, ready-made and drawn ones alike.</summary>
public sealed class CameraPath
{
	readonly Vector3[] points, ups, along;
	readonly float[] distances;

	public bool IsClosed { get; }
	public float Length => distances[^1];

	public CameraPath( IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3> normals, bool closed = false )
	{
		if ( positions is null || positions.Count < 2 ) throw new ArgumentException( "a path needs two points" );
		// Ready-made rings end where they start without saying so.
		IsClosed = closed || (positions.Count > 3 && Vector3.Distance( positions[0], positions[^1] ) < 0.05f);
		int count = positions.Count;
		(points, ups, along, distances) = (new Vector3[count], new Vector3[count], new Vector3[count], new float[count]);
		for ( int i = 0; i < count; i++ )
		{
			points[i] = positions[i];
			ups[i] = normals is not null && i < normals.Count ? CameraMath.Normal( normals[i], CameraMath.Up ) : CameraMath.Up;
			if ( i > 0 ) distances[i] = distances[i - 1] + Vector3.Distance( points[i - 1], points[i] );
		}
		for ( int i = 0; i < count; i++ )
		{
			// Points sit on corners, so each takes the middle of the directions beside it.
			var before = i > 0 ? CameraMath.Normal( points[i] - points[i - 1], Vector3.Zero ) : Vector3.Zero;
			var after = i + 1 < count ? CameraMath.Normal( points[i + 1] - points[i], Vector3.Zero ) : Vector3.Zero;
			along[i] = CameraMath.Normal( before + after, i > 0 ? along[i - 1] : Vector3.UnitZ );
		}
		if ( IsClosed ) along[0] = along[^1] = CameraMath.Normal( along[0] + along[^1], along[0] );
	}

	public Vector3 At( float distance, out Vector3 tangent, out Vector3 up )
	{
		distance = IsClosed ? distance - Length * MathF.Floor( distance / Length ) : CameraMath.Clamp( distance, 0, Length );
		int i = Array.BinarySearch( distances, distance );
		i = Math.Clamp( i < 0 ? ~i - 1 : i, 0, points.Length - 2 );
		float span = distances[i + 1] - distances[i], t = span > 0 ? (distance - distances[i]) / span : 0;
		tangent = CameraMath.Normal( Vector3.Lerp( along[i], along[i + 1], t ), along[i] );
		up = CameraMath.Normal( Vector3.Lerp( ups[i], ups[i + 1], t ), ups[i] );
		return Vector3.Lerp( points[i], points[i + 1], t );
	}

	/// <summary>The distance along the path nearest to a point, over all of it or only near a known distance.</summary>
	public float Nearest( Vector3 point, float near = 0, float reach = float.PositiveInfinity )
	{
		float best = float.PositiveInfinity, found = CameraMath.Clamp( near, 0, Length );
		for ( int i = 0; i + 1 < points.Length; i++ )
		{
			if ( !IsClosed && (distances[i + 1] < near - reach || distances[i] > near + reach) ) continue;
			var step = points[i + 1] - points[i];
			float t = CameraMath.Clamp( Vector3.Dot( point - points[i], step ) / MathF.Max( step.LengthSquared(), 1e-6f ), 0, 1 );
			float off = Vector3.DistanceSquared( points[i] + step * t, point );
			if ( off < best ) (best, found) = (off, distances[i] + (distances[i + 1] - distances[i]) * t);
		}
		return found;
	}
}

/// <summary>A placed object as the stage file has it.</summary>
public sealed class CameraObject
{
	public string Type { get; init; }
	public Guid Id { get; init; }
	public Vector3 Position { get; init; }
	public Quaternion Rotation { get; init; } = Quaternion.Identity;
	public CameraFields Fields { get; init; }

	public Vector3 Left => Vector3.Transform( Vector3.UnitX, Rotation );
	public Vector3 Up => Vector3.Transform( Vector3.UnitY, Rotation );
	public Vector3 Ahead => Vector3.Transform( Vector3.UnitZ, Rotation );
}

/// <summary>What camera objects look up: the paths of their stage by name, and where other objects are.</summary>
public sealed class CameraScene
{
	public ICameraWorld World { get; init; }
	public Func<string, CameraPath> Path { get; init; } = _ => null;
	public Func<Guid, Vector3?> Place { get; init; } = _ => null;
}
