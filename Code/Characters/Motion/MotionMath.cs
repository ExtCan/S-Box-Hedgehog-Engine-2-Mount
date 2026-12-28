namespace HedgehogEngine2.Characters;

using System;
using System.Numerics;

/// <summary>The few bits of vector maths all moves share. Angles in radians unless a name says otherwise.</summary>
public static class MotionMath
{
	public const float ToRadians = MathF.PI / 180;

	/// <summary>The part of a vector along a plane.</summary>
	public static Vector3 Flat( Vector3 v, Vector3 normal ) => v - normal * Vector3.Dot( v, normal );

	public static Vector3 Unit( Vector3 v, Vector3 fallback )
	{
		float square = v.LengthSquared();
		return square < 1e-8f ? fallback : v / MathF.Sqrt( square );
	}

	public static float Angle( Vector3 a, Vector3 b ) => MathF.Atan2( Vector3.Cross( a, b ).Length(), Vector3.Dot( a, b ) );

	public static float Approach( float value, float target, float step ) =>
		MathF.Abs( target - value ) <= step ? target : value + MathF.Sign( target - value ) * step;

	/// <summary>Where x lies between two values, 0 to 1.</summary>
	public static float Between( float x, float from, float to ) =>
		MathF.Abs( to - from ) < 1e-6f ? (x >= to ? 1 : 0) : Math.Clamp( (x - from) / (to - from), 0, 1 );

	public static float Mix( float a, float b, float t ) => a + (b - a) * t;

	public static Vector3 Rotate( Vector3 v, Vector3 axis, float angle )
	{
		float sin = MathF.Sin( angle ), cos = MathF.Cos( angle );
		return v * cos + Vector3.Cross( axis, v ) * sin + axis * (Vector3.Dot( axis, v ) * (1 - cos));
	}

	/// <summary>Turns a direction towards another by at most an angle.</summary>
	public static Vector3 Turn( Vector3 from, Vector3 to, float most, Vector3 spareAxis )
	{
		float angle = Angle( from, to );
		if ( angle <= most ) return to;
		var axis = angle > MathF.PI - 1e-3f ? spareAxis : Unit( Vector3.Cross( from, to ), spareAxis );
		return Unit( Rotate( from, axis, most ), from );
	}

	/// <summary>Carries a vector over from one surface to another, as if it was painted on.</summary>
	public static Vector3 Carry( Vector3 v, Vector3 from, Vector3 to )
	{
		var axis = Vector3.Cross( from, to );
		float sin = axis.Length();
		if ( sin < 1e-6f ) return v;
		return Rotate( v, axis / sin, MathF.Atan2( sin, Vector3.Dot( from, to ) ) );
	}
}
