using System;

namespace HedgehogEngine2;

/// <summary>A smooth line through the points a player set.</summary>
static class RailCurve
{
	/// <summary>Distance between the points of a finished line, half of what the game stores for its own.</summary>
	const float Step = 0.5f * He2Space.Scale;

	/// <param name="round">0: straight from point to point. 1: as round as it goes without swinging out.</param>
	public static (List<Vector3> Points, List<Vector3> Ups) Through( IReadOnlyList<Vector3> corners, bool closed, float round )
	{
		var points = new List<Vector3>();
		var ups = new List<Vector3>();
		int count = corners.Count, spans = closed ? count : count - 1;
		if ( count < 2 ) return (points, ups);

		Vector3 Corner( int i ) => corners[(i % count + count) % count];
		Vector3 Along( int span ) => (Corner( span + 1 ) - Corner( span )).Normal;
		// The way through a point halves the bend there. At an open end the bend of the next point is mirrored, which makes an arc.
		Vector3 Way( int i )
		{
			if ( closed || i > 0 && i < count - 1 ) return (Along( i - 1 ) + Along( i )).Normal is { IsNearZeroLength: false } way ? way : Along( i );
			var chord = i == 0 ? Along( 0 ) : Along( count - 2 );
			if ( count < 3 ) return chord;
			var next = Way( i == 0 ? 1 : count - 2 );
			return (chord * (2 * Vector3.Dot( next, chord )) - next).Normal;
		}

		for ( int s = 0; s < spans; s++ )
		{
			Vector3 a = Corner( s ), b = Corner( s + 1 ), chord = b - a;
			float length = chord.Length;
			if ( length < 1 ) continue;
			Vector3 pullA = Vector3.Lerp( Along( s ), Way( s ), round ) * length, pullB = Vector3.Lerp( Along( s ), Way( closed ? (s + 1) % count : s + 1 ), round ) * length;
			int steps = Math.Max( 1, (int)MathF.Ceiling( length / Step ) );
			for ( int i = points.Count == 0 ? 0 : 1; i <= steps; i++ )
			{
				float t = (float)i / steps, t2 = t * t, t3 = t2 * t;
				points.Add( (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * pullA + (3 * t2 - 2 * t3) * b + (t3 - t2) * pullB );
			}
		}

		// Up is carried along the line, so a loop has its inside on top all the way round. Where the line is nearly level it
		// slowly turns upright again, or every climbing bend would leave the rail a little more tilted.
		var up = Vector3.Up;
		for ( int i = 0; i < points.Count; i++ )
		{
			var ahead = (points[Math.Min( i + 1, points.Count - 1 )] - points[Math.Max( i - 1, 0 )]).Normal;
			up = Across( up, ahead );
			if ( up.z > 0 && MathF.Abs( ahead.z ) < 0.7f ) up = Across( Vector3.Lerp( up, Across( Vector3.Up, ahead ), 0.2f ), ahead );
			ups.Add( up );
		}
		return (points, ups);
	}

	static Vector3 Across( Vector3 up, Vector3 ahead )
	{
		var result = up - ahead * Vector3.Dot( up, ahead );
		return result.LengthSquared > 1e-6f ? result.Normal : Vector3.Cross( ahead, MathF.Abs( ahead.y ) < 0.9f ? Vector3.Left : Vector3.Forward ).Normal;
	}
}
