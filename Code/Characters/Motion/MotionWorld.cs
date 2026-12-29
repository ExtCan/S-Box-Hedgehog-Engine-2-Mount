namespace HedgehogEngine2.Characters;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>What the game's collision faces say about themselves; the bits of the surface word that matter for moving.</summary>
[Flags]
public enum GroundFlags : uint
{
	None = 0,
	/// <summary>No footing: he slips off it, however flat the slope.</summary>
	NotStand = 1 << 0,
	/// <summary>Never ground.</summary>
	Unsupported = 1 << 3,
	/// <summary>Can be run along at any angle.</summary>
	Loop = 1 << 5,
	/// <summary>Never ground either.</summary>
	Wall = 1 << 6,
	/// <summary>A wall that can be run along.</summary>
	Parkour = 1 << 8,
	Decelerate = 1 << 9,
	Amoeba = 1 << 11,
	/// <summary>A wall to cling to and kick off.</summary>
	WallJump = 1 << 14,
	/// <summary>Only allows the low jump.</summary>
	LocalJump = 1 << 18,
}

/// <summary>Where a moving sphere touched something.</summary>
public struct SurfaceHit
{
	/// <summary>How far along the sweep, 0 to 1.</summary>
	public float Fraction;
	public Vector3 Point;
	/// <summary>Unit length, away from the surface.</summary>
	public Vector3 Normal;
	/// <summary>How deep the sphere already is in the surface (overlaps only).</summary>
	public float Depth;
	/// <summary>The low 24 bits of the game's surface word.</summary>
	public GroundFlags Flags;
	/// <summary>Velocity of the thing that was hit, for lifts and trains.</summary>
	public Vector3 Velocity;
	/// <summary>Set when the sphere only met the edge of a step, a kerb or the like: the direction of the ground up there.</summary>
	public Vector3 Rim;
	/// <summary>Where a thing the sphere is in drives it (overlaps only): the way it moves, or away from its middle.</summary>
	public Vector3 Drive;
}

/// <summary>A place on a path: forward along it, up away from it.</summary>
public readonly record struct PathPlace( Vector3 Position, Vector3 Forward, Vector3 Up );

/// <summary>A rail, or the line a side-view section runs along.</summary>
public interface IMotionPath
{
	float Length { get; }
	bool Closed { get; }
	PathPlace At( float distance );
	/// <summary>The distance along the path nearest to a position.</summary>
	float Nearest( Vector3 position );
}

/// <summary>Something the homing attack and Chaos Spears can aim for.</summary>
public struct MotionTarget
{
	public object Id;
	public Vector3 Position;
	/// <summary>Springs and the like, which throw him themselves: no bounce off them.</summary>
	public bool TakesOver;
	/// <summary>Uses the weaker of the two bounces.</summary>
	public bool Weak;
}

/// <summary>What Shadow's movement needs to know about the world around him. Metres, the game's axes (Y up, Z forward).</summary>
public interface IMotionWorld
{
	/// <summary>The first solid surface a sphere meets on its way. A sphere that starts inside something ignores that thing.</summary>
	bool Sweep( Vector3 from, Vector3 to, float radius, out SurfaceHit hit );
	/// <summary>The deepest solid surface a sphere is in, with the way out as its normal.</summary>
	bool Overlap( Vector3 centre, float radius, out SurfaceHit hit );
	/// <summary>The nearest rail within reach of a position, or null.</summary>
	IMotionPath Rail( Vector3 position, float reach, out float distance );
	/// <summary>Everything that can be aimed for within reach. Adds to the list.</summary>
	void Targets( Vector3 position, float reach, List<MotionTarget> targets );
	/// <summary>Which way is up at a place. In parts of a stage walls or ceilings are the floor, and things fall towards them.</summary>
	Vector3 Up( Vector3 position ) => Vector3.UnitY;
	/// <summary>Whether something solid stands between a place and a target. The target's own body doesn't, where it is known.</summary>
	bool Hides( Vector3 from, in MotionTarget target )
	{
		float far = Vector3.Distance( from, target.Position );
		return Sweep( from, target.Position, 0.1f, out var hit ) && hit.Fraction * far < far - 1;
	}
	/// <summary>Whether the player sees this place on the screen: he only aims for what is in the picture.</summary>
	bool InPicture( Vector3 position ) => true;
	/// <summary>Whether a sphere touches a target's body, where that is known.</summary>
	bool Touches( Vector3 centre, float radius, in MotionTarget target ) => false;
}

/// <summary>Buttons by what they do.</summary>
[Flags]
public enum MotionButtons
{
	None = 0,
	Jump = 1,
	/// <summary>Homing attack, or a dash through the air without a target.</summary>
	Attack = 2,
	Boost = 4,
	/// <summary>Stomp in the air, slide or squat on the ground.</summary>
	Stomp = 8,
	StepLeft = 16,
	StepRight = 32,
	Drift = 64,
	ChaosSpear = 128,
	ChaosControl = 256,
}

/// <summary>What a player can switch off in the settings. Running, jumping and being hurt always work.</summary>
[Flags]
public enum MotionAbilities
{
	None = 0,
	DoubleJump = 1,
	HomingAttack = 2,
	/// <summary>The dash through the air when there is nothing to home in on.</summary>
	AirDash = 4,
	Boost = 8,
	AirBoost = 16,
	Stomp = 32,
	Slide = 64,
	QuickStep = 128,
	Drift = 256,
	WallJump = 512,
	Grinding = 1024,
	ChaosSpear = 2048,
	ChaosControl = 4096,
	All = 8191,
}

/// <summary>What the player asks for in one step.</summary>
public struct MotionInput
{
	/// <summary>Where the stick points, seen from the camera, as a direction in the world. Length 0 to 1.</summary>
	public Vector3 Stick;
	/// <summary>Everything held down right now; presses are found by comparing with the step before.</summary>
	public MotionButtons Held;
	/// <summary>Where the camera looks: left and right mean what the player sees. Without it, it looks from behind him.</summary>
	public Vector3 View;
}

public enum MotionEventKind
{
	/// <summary>Name is a state of <c>chr_shadow.asm</c>.</summary>
	Action,
	/// <summary>Name is a sound cue.</summary>
	Sound,
	/// <summary>Name is an effect.</summary>
	Effect,
	/// <summary>The homing attack reached <see cref="MotionEvent.Target"/>.</summary>
	Hit,
	/// <summary>A Chaos Spear flies off at <see cref="MotionEvent.Target"/> (which has no Id if there was nothing to aim for).</summary>
	Spear,
	/// <summary>Rings fly out; <see cref="MotionEvent.Amount"/> of them.</summary>
	RingsLost,
	TimeStopped,
	TimeResumed,
	Landed,
	/// <summary>The end of the way back to the last checkpoint is up to the glue.</summary>
	Died,
}

public struct MotionEvent
{
	public MotionEventKind Kind;
	public string Name;
	public MotionTarget Target;
	public int Amount;
}

/// <summary>A throw by a stage object; the same as the mount's StageLaunch, in metres.</summary>
public struct MotionLaunch
{
	public Vector3 Velocity;
	public Vector3? From;
	public float NoControl, KeepDistance, KeepTime;
	public bool Grounded;
	/// <summary>Thrown by a spring: he follows the arc of the throw to its end. Springs that keep their speed over a distance needn't say so.</summary>
	public bool Route;
}
