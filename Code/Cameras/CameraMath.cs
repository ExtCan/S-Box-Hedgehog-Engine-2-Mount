namespace HedgehogEngine2.Cameras;

using System;
using System.Numerics;

/// <summary>Angles, directions and the ways the game's cameras get from one value to another.</summary>
public static class CameraMath
{
	public const float Degrees = MathF.PI / 180;

	/// <summary>Upright, when nothing else is said.</summary>
	public static readonly Vector3 Up = Vector3.UnitY;

	public static float Clamp( float value, float min, float max ) => value < min ? min : value > max ? max : value;

	public static float Lerp( float a, float b, float t ) => a + (b - a) * t;

	/// <summary>Where a value lies between two others, 0 to 1; the two may come in either order.</summary>
	public static float Fraction( float value, float from, float to ) => MathF.Abs( to - from ) < 1e-6f ? (value >= to ? 1 : 0) : Clamp( (value - from) / (to - from), 0, 1 );

	/// <summary>Brings an angle into -180..180 degrees.</summary>
	public static float Wrap( float angle ) => angle - MathF.Tau * MathF.Round( angle / MathF.Tau );

	/// <summary>How much of the way to go this step for a "sensitivity" that is given per frame of a 60 Hz game.</summary>
	public static float FrameWeight( float sensitivity, float dt ) => Clamp( sensitivity * 60 * dt, 0, 1 );

	/// <summary>How much of the way to go this step for a rate per second.</summary>
	public static float RateWeight( float rate, float dt ) => 1 - MathF.Exp( -MathF.Max( rate, 0 ) * dt );

	/// <summary>A soft start and a soft end.</summary>
	public static float HalfCosine( float t ) => 0.5f - 0.5f * MathF.Cos( MathF.PI * Clamp( t, 0, 1 ) );

	public static Vector3 Normal( Vector3 v, Vector3 fallback )
	{
		float length = v.Length();
		return length > 1e-5f ? v / length : fallback;
	}

	/// <summary>The part of a vector that lies in the plane with this normal.</summary>
	public static Vector3 Flat( Vector3 v, Vector3 normal ) => v - Vector3.Dot( v, normal ) * normal;

	/// <summary>Any direction at a right angle to another.</summary>
	public static Vector3 Beside( Vector3 v ) => Vector3.Normalize( Vector3.Cross( v, MathF.Abs( v.Y ) < 0.9f ? Vector3.UnitY : Vector3.UnitX ) );

	public static Vector3 Rotate( Vector3 v, Vector3 axis, float angle ) =>
		angle == 0 ? v : Vector3.Transform( v, Quaternion.CreateFromAxisAngle( axis, angle ) );

	/// <summary>Turns a vector the way one direction has to turn to become another.</summary>
	public static Vector3 Carry( Vector3 v, Vector3 from, Vector3 to )
	{
		var axis = Vector3.Cross( from, to );
		float sine = axis.Length();
		return sine < 1e-6f ? v : Rotate( v, axis / sine, MathF.Atan2( sine, Vector3.Dot( from, to ) ) );
	}

	/// <summary>The angle about an axis from one direction to another.</summary>
	public static float AngleAbout( Vector3 axis, Vector3 from, Vector3 to )
	{
		Vector3 a = Flat( from, axis ), b = Flat( to, axis );
		return MathF.Atan2( Vector3.Dot( Vector3.Cross( a, b ), axis ), Vector3.Dot( a, b ) );
	}

	/// <summary>
	/// The direction the game's azimuth and elevation stand for: azimuth 0 is +Z and grows towards +X, elevation is the
	/// height above the horizon.
	/// </summary>
	public static Vector3 Direction( float azimuth, float elevation ) =>
		new( MathF.Sin( azimuth ) * MathF.Cos( elevation ), MathF.Sin( elevation ), MathF.Cos( azimuth ) * MathF.Cos( elevation ) );

	/// <summary>The same, seen from someone who faces <paramref name="ahead"/> with <paramref name="up"/> above.</summary>
	public static Vector3 Direction( float azimuth, float elevation, Vector3 ahead, Vector3 up )
	{
		var d = Direction( azimuth, elevation );
		var front = Normal( Flat( ahead, up ), Beside( up ) );
		return Vector3.Cross( up, front ) * d.X + up * d.Y + front * d.Z;
	}

	public static float Azimuth( Vector3 direction ) => MathF.Atan2( direction.X, direction.Z );

	public static float Elevation( Vector3 direction, Vector3 up ) => MathF.Asin( Clamp( Vector3.Dot( direction, up ), -1, 1 ) );

	/// <summary>
	/// Goes part of the way from one viewing direction to another: round the axis the short way, and in height. Keeps the
	/// turn it chose while <paramref name="turn"/> is passed back in, so a target near the opposite side can't flip it.
	/// </summary>
	public static Vector3 Between( Vector3 from, Vector3 to, float t, Vector3 axis, ref float? turn )
	{
		float a = Elevation( from, axis ), b = Elevation( to, axis );
		Vector3 flatFrom = Flat( from, axis ), flatTo = Flat( to, axis );
		// Straight up or down there is no azimuth to come from or go to.
		if ( flatFrom.LengthSquared() < 1e-6f ) flatFrom = flatTo;
		if ( flatTo.LengthSquared() < 1e-6f ) flatTo = flatFrom;
		if ( flatFrom.LengthSquared() < 1e-6f ) return Normal( Vector3.Lerp( from, to, t ), to );
		float angle = AngleAbout( axis, flatFrom, flatTo );
		if ( turn is { } last ) angle += MathF.Tau * MathF.Round( (last - angle) / MathF.Tau );
		turn = angle;
		float height = Lerp( a, b, t );
		return Rotate( Vector3.Normalize( flatFrom ), axis, angle * t ) * MathF.Cos( height ) + axis * MathF.Sin( height );
	}
}

/// <summary>
/// A value on a critically damped spring: the game's "SuspensionK" numbers are its stiffness. Solved exactly, so the
/// frame rate doesn't matter.
/// </summary>
public struct CameraSpring
{
	public float Value, Speed;

	public CameraSpring( float value ) => (Value, Speed) = (value, 0);

	public float Step( float target, float stiffness, float dt )
	{
		float w = MathF.Sqrt( MathF.Max( stiffness, 0 ) ), off = Value - target, push = Speed + w * off, left = MathF.Exp( -w * dt );
		Value = target + (off + push * dt) * left;
		Speed = (Speed - w * push * dt) * left;
		return Value;
	}
}

/// <summary>The same for a point or an offset.</summary>
public struct CameraSpring3
{
	public Vector3 Value, Speed;

	public CameraSpring3( Vector3 value ) => (Value, Speed) = (value, Vector3.Zero);

	public Vector3 Step( Vector3 target, float stiffness, float dt )
	{
		float w = MathF.Sqrt( MathF.Max( stiffness, 0 ) ), left = MathF.Exp( -w * dt );
		Vector3 off = Value - target, push = Speed + w * off;
		Value = target + (off + push * dt) * left;
		Speed = (Speed - w * push * dt) * left;
		return Value;
	}
}
