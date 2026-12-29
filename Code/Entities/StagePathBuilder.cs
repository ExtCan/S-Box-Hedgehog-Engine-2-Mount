using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

/// <summary>A path as a row of points about a metre apart, in the game's axes and metres.</summary>
sealed class PathLine
{
	public readonly List<Vector3> Points = new(), Ups = new(), Tangents = new();
	public bool Closed;

	public void Add( Vector3 point, Vector3 tangent, Vector3 up )
	{
		if ( Points.Count > 0 && Vector3.DistanceSquared( Points[^1], point ) < 1e-10f ) return;
		Points.Add( point );
		Tangents.Add( tangent );
		Ups.Add( Upright( up, tangent ) );
	}

	public void Add( PathLine other )
	{
		for ( int i = 0; i < other.Points.Count; i++ ) Add( other.Points[i], other.Tangents[i], other.Ups[i] );
	}

	static Vector3 Upright( Vector3 up, Vector3 along )
	{
		var result = up - Vector3.Dot( up, along ) * along;
		if ( result.LengthSquared() < 1e-10f ) result = Vector3.Cross( along, MathF.Abs( along.X ) < 0.9f ? Vector3.UnitX : Vector3.UnitZ );
		return Vector3.Normalize( result );
	}
}

/// <summary>
/// Rebuilds the paths designers drew with objects (Path, PathLine, PathLoop, PathSpiral...): the game makes them when a
/// stage starts. Path and PathSpiral agree with paths the game stores ready-made elsewhere; the other shapes follow from
/// their settings.
/// </summary>
sealed class StagePathBuilder
{
	readonly Dictionary<Guid, (WorldObject Object, StageParameters P)> objects = new();
	readonly Dictionary<Guid, PathLine> built = new();

	/// <summary>Circles and polygons lie flat around their object. Otherwise a circle begins at it and a polygon stands on it.</summary>
	readonly bool around;

	public StagePathBuilder( IEnumerable<(WorldObject, string)> placements, bool around = false )
	{
		this.around = around;
		foreach ( var (source, parameters) in placements )
			if ( source.Type.StartsWith( "Path" ) ) objects.TryAdd( source.Id, (source, new StageParameters( parameters )) );
	}

	/// <summary>The path an object stands for, or null.</summary>
	public PathLine Build( Guid id )
	{
		if ( built.TryGetValue( id, out var done ) ) return done;
		built[id] = null;
		if ( !objects.TryGetValue( id, out var o ) ) return null;
		var line = o.Object.Type == "PathConnector" ? Connect( o.P ) : Draw( o.Object, o.P );
		return built[id] = line is { Points.Count: > 1 } ? line : null;
	}

	PathLine Draw( WorldObject source, StageParameters p )
	{
		const string set = "setParameter.";
		var at = source.Transform.Position;
		var turn = source.Transform.Quaternion;
		Vector3 x = Vector3.Transform( Vector3.UnitX, turn ), y = Vector3.Transform( Vector3.UnitY, turn ), z = Vector3.Transform( Vector3.UnitZ, turn );
		float step = p.Number( set + "divideLength", 1 );
		var line = new PathLine();

		switch ( source.Type )
		{
			case "Path":
			{
				var corners = new List<(Vector3 At, Vector3 Ahead, Vector3 Up, string Type)> { (at, z, y, p.Text( set + "startLineType" )) };
				foreach ( var id in p.Ids( set + "nodeList" ) )
					if ( objects.TryGetValue( id, out var node ) )
						corners.Add( (node.Object.Transform.Position, Vector3.Transform( Vector3.UnitZ, node.Object.Transform.Quaternion ),
							Vector3.Transform( Vector3.UnitY, node.Object.Transform.Quaternion ), node.P.Text( "lineType" )) );
				line.Closed = p.Flag( set + "isLoopPath" ) && corners.Count > 2;
				if ( line.Closed ) corners.Add( corners[0] );
				for ( int i = 0; i + 1 < corners.Count; i++ )
				{
					var (a, b) = (corners[i], corners[i + 1]);
					float length = Vector3.Distance( a.At, b.At );
					if ( length < 1e-3f ) continue;
					if ( a.Type == "LINETYPE_STRAIGHT" ) Straight( line, a.At, b.At, a.Up, b.Up, 0, step );
					else Curve( line, a.At, b.At, a.Ahead * length, b.Ahead * length, a.Up, b.Up, step );
				}
				break;
			}
			case "PathLine":
				Straight( line, at, at + z * p.Number( set + "distance" ), y, y, p.Number( set + "twistAngle" ), step );
				break;
			case "PathLoop" or "PathSpiral":
			{
				bool spiral = source.Type == "PathSpiral";
				float r0 = p.Number( set + "inRadius", 1 ), r1 = p.Number( set + "outRadius", 1 ), angle = p.Number( set + "angle" ) * MathF.PI / 180;
				float lead = p.Number( set + "inDistance" ), tail = p.Number( set + "outDistance" );
				if ( lead > 0 ) Straight( line, at - z * lead, at, y, y, 0, step );
				// A loop turns upwards about a centre above it and drifts to the right, a spiral sideways about one beside it and
				// drifts up. The next path in the stages starts exactly there.
				var side = spiral ? p.Is( set + "rotDir", "ROT_DIR_LEFT" ) ? x : -x : y;
				Arc( line, at + side * r0, -side, z, spiral ? y : -x, r0, r1, angle, p.Number( set + "shiftDistance" ),
					p.Number( set + "easingForce" ), p.Text( set + "easingPoint" ), spiral ? Facing.Axis : Facing.Centre, step );
				if ( tail > 0 ) Straight( line, line.Points[^1], line.Points[^1] + line.Tangents[^1] * tail, line.Ups[^1], line.Ups[^1], 0, step );
				break;
			}
			case "PathCircle":
			{
				float radius = p.Number( set + "radius", 1 ), part = p.Number( set + "divideRate", 1 );
				var side = p.Flag( set + "isReverse" ) ? -x : x;
				var facing = p.Text( set + "normalType" ) switch { "NOR_OUTSIDE" => Facing.Outside, "NOR_INSIDE" => Facing.Centre, _ => Facing.Axis };
				line.Closed = part >= 0.999f;
				Arc( line, around ? at : at + side * radius, -side, z, y, radius, radius, MathF.Tau * part, 0, 0, "", facing, 1 );
				break;
			}
			case "PathPolygon":
			{
				float w = p.Number( set + "width", 1 ) / 2, h = p.Number( set + "height", 1 );
				var (far, up) = around ? (z, y) : (y, z);
				var low = at + y * p.Number( set + "offsetHeight" ) - (around ? z * h / 2 : Vector3.Zero);
				var corners = p.Is( set + "polygonType", "TRIANGLE_PATH" )
					? new[] { low - x * w, low + far * h, low + x * w, low - x * w }
					: new[] { low - x * w, low - x * w + far * h, low + x * w + far * h, low + x * w, low - x * w };
				line.Closed = true;
				for ( int i = 0; i + 1 < corners.Length; i++ ) Straight( line, corners[i], corners[i + 1], up, up, 0, step );
				break;
			}
			default: return null;
		}
		return line;
	}

	/// <summary>Joins paths end to end; each says how the gap to the next is closed.</summary>
	PathLine Connect( StageParameters p )
	{
		var members = p.Ids( "pathList" ).Select( id => (Line: Build( id ), P: objects.TryGetValue( id, out var o ) ? o.P : null) ).Where( m => m.Line is not null ).ToList();
		if ( members.Count == 0 ) return null;
		float step = p.Number( "divideLength", 1 );
		var line = new PathLine { Closed = p.Flag( "isLoopPath" ) };
		for ( int i = 0; i < members.Count; i++ )
		{
			if ( i > 0 ) Bridge( members[i - 1].P, members[i].Line );
			line.Add( members[i].Line );
		}
		if ( line.Closed ) Bridge( members[^1].P, members[0].Line );
		return line;

		void Bridge( StageParameters from, PathLine to )
		{
			const string how = "setParameter.connectParam.";
			if ( from is null || !from.Flag( how + "isConnect" ) || Vector3.Distance( line.Points[^1], to.Points[0] ) < 1e-3f ) return;
			if ( from.Is( how + "connectType", "CONNECT_SNS" ) )
			{
				float pull = from.Number( how + "splineTangentLength", 50 );
				Curve( line, line.Points[^1], to.Points[0], line.Tangents[^1] * pull, to.Tangents[0] * pull, line.Ups[^1], to.Ups[0], step );
			}
			else Straight( line, line.Points[^1], to.Points[0], line.Ups[^1], to.Ups[0], 0, step );
		}
	}

	static void Straight( PathLine line, Vector3 a, Vector3 b, Vector3 upA, Vector3 upB, float twist, float step )
	{
		float length = Vector3.Distance( a, b );
		if ( length < 1e-4f ) return;
		var along = (b - a) / length;
		int count = Math.Max( 1, (int)MathF.Ceiling( length / step ) );
		for ( int i = 0; i <= count; i++ )
		{
			float t = (float)i / count;
			var up = Vector3.Lerp( upA, upB, t );
			if ( twist != 0 ) up = Vector3.Transform( up, Quaternion.CreateFromAxisAngle( along, twist * t * MathF.PI / 180 ) );
			line.Add( Vector3.Lerp( a, b, t ), along, up );
		}
	}

	static void Curve( PathLine line, Vector3 a, Vector3 b, Vector3 pullA, Vector3 pullB, Vector3 upA, Vector3 upB, float step ) => Even( line, t =>
	{
		float t2 = t * t, t3 = t2 * t;
		var tangent = (6 * t2 - 6 * t) * a + (3 * t2 - 4 * t + 1) * pullA + (6 * t - 6 * t2) * b + (3 * t2 - 2 * t) * pullB;
		return ((2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * pullA + (3 * t2 - 2 * t3) * b + (t3 - t2) * pullB,
			tangent.LengthSquared() > 1e-8f ? Vector3.Normalize( tangent ) : Vector3.Normalize( b - a ), Vector3.Lerp( upA, upB, t ));
	}, step );

	enum Facing { Axis, Centre, Outside }

	static void Arc( PathLine line, Vector3 centre, Vector3 from, Vector3 ahead, Vector3 axis, float r0, float r1, float angle, float shift, float force, string easing, Facing facing, float step )
	{
		float Ease( float t )
		{
			if ( force <= 0 ) return t;
			float k = 1 + force;
			return easing switch
			{
				"BeginPoint" => MathF.Pow( t, k ),
				"EndPonit" or "EndPoint" => 1 - MathF.Pow( 1 - t, k ),
				_ => t < 0.5f ? 0.5f * MathF.Pow( 2 * t, k ) : 1 - 0.5f * MathF.Pow( 2 * (1 - t), k ),
			};
		}

		Vector3 Middle( float t ) => centre + axis * (shift * Ease( t ));
		Vector3 At( float t )
		{
			float turned = angle * t, radius = r0 + (r1 - r0) * Ease( t );
			return Middle( t ) + (from * MathF.Cos( turned ) + ahead * MathF.Sin( turned )) * radius;
		}

		Even( line, t =>
		{
			var point = At( t );
			var tangent = Vector3.Normalize( At( MathF.Min( 1, t + 1e-3f ) ) - At( MathF.Max( 0, t - 1e-3f ) ) );
			var up = facing switch { Facing.Centre => Middle( t ) - point, Facing.Outside => point - Middle( t ), _ => axis };
			return (point, tangent, up);
		}, step );
	}

	/// <summary>Adds a curve in steps of equal length.</summary>
	static void Even( PathLine line, Func<float, (Vector3 Point, Vector3 Tangent, Vector3 Up)> at, float step )
	{
		// A fine first pass measures the curve; the second places the points.
		var rough = 0f;
		var last = at( 0 ).Point;
		for ( int i = 1; i <= 64; i++ )
		{
			var next = at( i / 64f ).Point;
			rough += Vector3.Distance( last, next );
			last = next;
		}
		int fine = Math.Clamp( (int)(rough / 0.05f), 64, 20000 );
		var reached = new float[fine + 1];
		last = at( 0 ).Point;
		for ( int i = 1; i <= fine; i++ )
		{
			var next = at( (float)i / fine ).Point;
			reached[i] = reached[i - 1] + Vector3.Distance( last, next );
			last = next;
		}
		float length = reached[fine];
		if ( length < 1e-4f ) return;
		int count = Math.Max( 1, (int)MathF.Ceiling( length / step - 1e-4f ) );
		for ( int i = 0, k = 0; i <= count; i++ )
		{
			float wanted = length * i / count;
			while ( k < fine - 1 && reached[k + 1] < wanted ) k++;
			float span = reached[k + 1] - reached[k];
			var (point, tangent, up) = at( i == count ? 1 : (k + (span > 0 ? (wanted - reached[k]) / span : 0)) / fine );
			line.Add( point, tangent, up );
		}
	}
}
