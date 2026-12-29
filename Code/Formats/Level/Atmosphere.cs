namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Numerics;

/// <summary>What is in the air of a stage, per kilometre at sea level.</summary>
/// <param name="Gas">Share of the light the gas scatters: more of the blue than of the red, which makes the sky blue.</param>
/// <param name="Haze">Share of the light that haze scatters.</param>
/// <param name="HazeLoss">Share of the light that haze swallows.</param>
/// <param name="HazeFocus">How much of it goes on roughly the way it came, 0 to 1: the glow around the sun.</param>
/// <param name="Ground">Share of the light the ground throws back into the air.</param>
/// <param name="HasGround">Whether one sees that ground below the horizon; if not, the sky goes on there as it is on the horizon.</param>
public readonly record struct AirSettings( Vector3 Gas, Vector3 Haze, Vector3 HazeLoss, float HazeFocus, Vector3 Ground, bool HasGround );

/// <summary>
/// Works out a sky and the light that gets through it. Sonic Frontiers has no pictures of most of its skies but calculates
/// them, with the method of Sébastien Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique"
/// (2020). This is the same method, with the sizes and numbers of the game. Lengths are kilometres, y is up, and a light's
/// direction is the one to it.
/// </summary>
public sealed class Atmosphere
{
	/// <summary>How far the ground and the end of the air are from the middle of the world.</summary>
	const float Ground = 6360, Top = 6460;

	/// <summary>From the ground to the end of the air, looking level.</summary>
	const float Level = 1132.2544f;

	/// <summary>Where in each step along a ray the air is looked at.</summary>
	const float Within = 0.3f;

	/// <summary>The part of evenly scattered light that goes one way.</summary>
	const float Even = 1 / (4 * MathF.PI);

	const int PathWidth = 256, PathHeight = 64, AgainWidth = 32, AgainHeight = 4;

	readonly AirSettings air;
	readonly Vector3[] paths = new Vector3[PathWidth * PathHeight], again = new Vector3[AgainWidth * AgainHeight];

	/// <summary>
	/// Prepares the tables every sky of this air needs. <paramref name="parallelFor"/> runs a body for 0..n-1, possibly
	/// concurrently; null runs it in sequence.
	/// </summary>
	public Atmosphere( AirSettings air, Action<int, Action<int>> parallelFor = null )
	{
		this.air = air;
		Each( parallelFor, PathHeight, TracePaths );
		Each( parallelFor, again.Length, TraceAgain );
	}

	static void Each( Action<int, Action<int>> parallelFor, int count, Action<int> body )
	{
		if ( parallelFor != null ) parallelFor( count, body );
		else for ( int i = 0; i < count; i++ ) body( i );
	}

	/// <summary>
	/// The share of a light from outside the air that gets down to a height, when it comes from a direction that rises by
	/// <paramref name="up"/> (1 is straight up). The ground doesn't get in the way here.
	/// </summary>
	public Vector3 Through( float height, float up )
	{
		float r = Ground + height, level = LevelView( height ), least = Top - r;
		float way = MathF.Max( 0, MathF.Sqrt( MathF.Max( 0, Top * Top - r * r * (1 - up * up) ) ) - r * up );
		return Lookup( paths, PathWidth, PathHeight, (way - least) / (level + Level - least) * PathWidth - 0.5f, level / Level * PathHeight - 0.5f );
	}

	/// <summary>The sky over the sea, seen from half a kilometre up, with a sun and a moon that stands opposite to it.</summary>
	public Sky SkyWith( Vector3 toSun, Vector3 sun, Vector3 moon, Action<int, Action<int>> parallelFor = null )
	{
		const float Eye = 0.5f;
		toSun = Vector3.Normalize( toSun );
		var sky = new Sky( toSun, MathF.PI - MathF.Acos( LevelView( Eye ) / (Ground + Eye) ) );
		var light = new Vector3( MathF.Sqrt( MathF.Max( 0, 1 - toSun.Y * toSun.Y ) ), toSun.Y, 0 );
		Each( parallelFor, Sky.Height, y =>
		{
			float angle = sky.RowAngle( y, air.HasGround ), up = MathF.Cos( angle ), side = MathF.Sin( angle );
			for ( int x = 0; x < Sky.Width; x++ )
			{
				float ahead = Sky.ColumnCosine( x );
				var look = new Vector3( side * ahead, up, side * MathF.Sqrt( MathF.Max( 0, 1 - ahead * ahead ) ) );
				sky.Table[y * Sky.Width + x] = Trace( Eye, look, light, sun, moon );
			}
		} );
		return sky;
	}

	/// <summary>Light the air throws towards an eye from one direction.</summary>
	Vector3 Trace( float eye, Vector3 look, Vector3 toSun, Vector3 sun, Vector3 moon )
	{
		float r = Ground + eye, way = Reach( r, look.Y, out _ ), cosine = Vector3.Dot( look, toSun );
		// As few steps as the game takes: 4, and 14 for a hundred kilometres or more.
		float steps = 4 + 10 * Math.Clamp( way / 100, 0, 1 );
		int whole = (int)steps;
		var (sunward, moonward) = (Turned( cosine ), Turned( -cosine ));
		var (sum, left) = (Vector3.Zero, Vector3.One);
		for ( int i = 0; i < steps; i++ )
		{
			float from = End( i ), step = End( i + 1 ) - from;
			var at = new Vector3( 0, r, 0 ) + look * (from + step * Within);
			float height = at.Length() - Ground, up = Vector3.Dot( toSun, at ) / at.Length();
			var (gas, haze, lost) = At( height );
			var light = sun * ((sunward.Gas * gas + sunward.Haze * haze) * Lit( height, up ) + (gas + haze) * Again( height, up ))
				+ moon * ((moonward.Gas * gas + moonward.Haze * haze) * Lit( height, -up ) + (gas + haze) * Again( height, -up ));
			var kept = Exp( -lost * step );
			sum += left * light * (Vector3.One - kept) / lost;
			left *= kept;
		}
		return sum;

		// Short steps near the eye, where the air is thick.
		float End( int step ) => step > whole ? way : way * whole / steps * (step * step) / (whole * whole);
	}

	/// <summary>How much of the light gas and haze send on at an angle to the way it came, by the cosine of that angle.</summary>
	(float Gas, float Haze) Turned( float cosine )
	{
		float g = air.HazeFocus, side = 1 + cosine * cosine;
		return (3 / (16 * MathF.PI) * side, 3 / (8 * MathF.PI) * (1 - g * g) * side / ((2 + g * g) * MathF.Pow( MathF.Max( 1e-6f, 1 + g * g - 2 * g * cosine ), 1.5f )));
	}

	/// <summary>What the air at a height does to light, per kilometre: what its gas and its haze scatter, and all that is lost.</summary>
	(Vector3 Gas, Vector3 Haze, Vector3 Lost) At( float height )
	{
		float thin = MathF.Exp( -height / 1.2f );
		var (gas, haze) = (air.Gas * MathF.Exp( -height / 8 ), air.Haze * thin);
		// Ozone only swallows light, in a layer around 25 km.
		float ozone = Math.Clamp( height < 25 ? height / 15 - 2 / 3f : 8 / 3f - height / 15, 0, 1 );
		return (gas, haze, gas + haze + air.HazeLoss * thin + new Vector3( 0.00065f, 0.001881f, 0.000085f ) * ozone);
	}

	/// <summary><see cref="Through"/>, but nothing where the world itself is in front of the light.</summary>
	Vector3 Lit( float height, float up ) => up < -LevelView( height ) / (Ground + height) ? Vector3.Zero : Through( height, up );

	/// <summary>One row of the table of <see cref="Through"/>, for one height.</summary>
	void TracePaths( int y )
	{
		const int Steps = 40;
		float level = (y + 0.5f) / PathHeight * Level, r = MathF.Sqrt( level * level + Ground * Ground ), least = Top - r;
		for ( int x = 0; x < PathWidth; x++ )
		{
			float way = (x + 0.5f) / PathWidth * (Level + level - least) + least;
			float up = Math.Clamp( (Level * Level - level * level - way * way) / (2 * way * r), -1, 1 );
			var lost = Vector3.Zero;
			for ( int i = 0; i < Steps; i++ ) lost += At( HeightOn( r, up, way * (i + Within) / Steps ) ).Lost;
			paths[y * PathWidth + x] = Exp( -lost * (way / Steps) );
		}
	}

	/// <summary>
	/// Light that reaches a place only after it was scattered twice or more, for a light of brightness 1: what one more time adds
	/// is the same share again and again.
	/// </summary>
	void TraceAgain( int i )
	{
		const int Rays = 8, Steps = 20;
		float up = i % AgainWidth / (AgainWidth - 1f) * 2 - 1;
		// The heights are the game's, whose lowest row is not quite the ground.
		float height = Math.Clamp( AgainWidth / (AgainWidth - 1f) * ((i / AgainWidth + 0.5f) / AgainHeight - 0.5f / AgainWidth) + 0.01f, 0, 1 ) * (Top - Ground - 0.01f), r = Ground + height;
		var toLight = new Vector3( 0, up, MathF.Sqrt( MathF.Max( 0, 1 - up * up ) ) );
		var (sum, share) = (Vector3.Zero, Vector3.Zero);
		for ( int ray = 0; ray < Rays * Rays; ray++ )
		{
			var (high, high2) = MathF.SinCos( (ray % Rays + 0.5f) / Rays * MathF.PI );
			var (round, round2) = MathF.SinCos( (ray / Rays + 0.5f) / Rays * 2 * MathF.PI );
			var look = new Vector3( high * round2, high2, high * round );
			float way = Reach( r, look.Y, out bool ground ), step = way / Steps;
			var left = Vector3.One;
			for ( int s = 0; s < Steps; s++ )
			{
				var at = new Vector3( 0, r, 0 ) + look * ((s + Within) * step);
				float there = at.Length() - Ground;
				var (gas, haze, lost) = At( there );
				var kept = Exp( -lost * step );
				var seen = left * (gas + haze) * (Vector3.One - kept) / lost;
				sum += seen * Lit( there, Vector3.Dot( toLight, at ) / at.Length() ) * Even;
				share += seen;
				left *= kept;
			}
			if ( !ground ) continue;
			var foot = Vector3.Normalize( new Vector3( 0, r, 0 ) + look * way );
			float facing = Math.Clamp( Vector3.Dot( foot, toLight ), 0, 1 );
			sum += left * air.Ground * Through( 0, facing ) * (facing / MathF.PI);
		}
		again[i] = sum / (Rays * Rays) / (Vector3.One - share / (Rays * Rays));
	}

	Vector3 Again( float height, float up ) => Lookup( again, AgainWidth, AgainHeight,
		(Math.Clamp( up * 0.5f + 0.5f, 0, 1 ) + 0.5f / AgainWidth) * AgainWidth / (AgainWidth + 1f) * AgainWidth - 0.5f,
		(Math.Clamp( height / (Top - Ground), 0, 1 ) + 0.5f / AgainHeight) * AgainHeight / (AgainHeight + 1f) * AgainHeight - 0.5f );

	/// <summary>From a height to the horizon.</summary>
	static float LevelView( float height ) => MathF.Sqrt( MathF.Max( 0, height * (2 * Ground + height) ) );

	static float HeightOn( float r, float up, float way ) => MathF.Sqrt( r * r + way * way + 2 * r * way * up ) - Ground;

	/// <summary>How far a ray goes until it hits the ground or leaves the air.</summary>
	static float Reach( float r, float up, out bool ground )
	{
		float height = r - Ground, half = r * up, inside = half * half - height * (2 * Ground + height);
		ground = up < 0 && inside >= 0;
		return ground ? -half - MathF.Sqrt( inside ) : MathF.Sqrt( MathF.Max( 0, half * half + Top * Top - r * r ) ) - half;
	}

	static Vector3 Exp( Vector3 v ) => new( MathF.Exp( v.X ), MathF.Exp( v.Y ), MathF.Exp( v.Z ) );

	/// <summary>A value between the four nearest of a table.</summary>
	internal static Vector3 Lookup( Vector3[] table, int width, int height, float x, float y )
	{
		(x, y) = (Math.Clamp( x, 0, width - 1 ), Math.Clamp( y, 0, height - 1 ));
		int x0 = (int)x, y0 = (int)y, x1 = Math.Min( x0 + 1, width - 1 ), y1 = Math.Min( y0 + 1, height - 1 );
		return Vector3.Lerp( Vector3.Lerp( table[y0 * width + x0], table[y0 * width + x1], x - x0 ), Vector3.Lerp( table[y1 * width + x0], table[y1 * width + x1], x - x0 ), y - y0 );
	}
}

/// <summary>
/// The brightness of a calculated sky in every direction, without the disc of the sun. Rows go from straight up over the
/// horizon to straight down, close together at the horizon; columns from the side of the sun to the opposite one.
/// </summary>
public sealed class Sky
{
	internal const int Width = 200, Height = 100;

	internal readonly Vector3[] Table = new Vector3[Width * Height];
	readonly Vector2 sunward;
	readonly float horizon;

	/// <param name="toSun">Direction to the sun.</param>
	/// <param name="horizon">Angle between straight up and the horizon.</param>
	internal Sky( Vector3 toSun, float horizon )
	{
		var flat = new Vector2( toSun.X, toSun.Z );
		sunward = flat.LengthSquared() > 1e-12f ? Vector2.Normalize( flat ) : Vector2.UnitX;
		this.horizon = horizon;
	}

	internal float RowAngle( int y, bool below )
	{
		float v = MathF.Min( y / (Height - 1f), below ? 1 : 0.49f );
		return v < 0.5f ? horizon * (1 - (1 - 2 * v) * (1 - 2 * v)) : horizon + (MathF.PI - horizon) * (2 * v - 1) * (2 * v - 1);
	}

	internal static float ColumnCosine( int x )
	{
		float u = x / (Width - 1f);
		return 1 - 2 * u * u / (2 * (u * u - u) + 1);
	}

	/// <summary>The brightness in a direction of length 1.</summary>
	public Vector3 At( Vector3 direction )
	{
		float angle = MathF.Acos( Math.Clamp( direction.Y, -1, 1 ) );
		float v = angle <= horizon ? (1 - MathF.Sqrt( 1 - angle / horizon )) / 2 : MathF.Sqrt( (angle - horizon) / (MathF.PI - horizon) ) / 2 + 0.5f;
		var flat = new Vector2( direction.X, direction.Z );
		float away = flat.LengthSquared() > 1e-12f ? Math.Clamp( 0.5f - Vector2.Dot( Vector2.Normalize( flat ), sunward ) / 2, 0, 1 ) : 0.5f;
		float u = MathF.Abs( away - 0.5f ) < 1e-4f ? 0.5f : (MathF.Sqrt( away * (1 - away) ) - away) / (1 - 2 * away);
		return Atmosphere.Lookup( Table, Width, Height, u * (Width - 1), v * (Height - 1) );
	}
}
