namespace HedgehogEngine2;

// After the namespace line, so that the vectors are the game's and not the engine's
using System;
using System.Numerics;
using HedgehogEngine2.Formats.Effects;
using Matrix = System.Numerics.Matrix4x4;

// Everything here works in the game's space (metres, y up) and in its unit of time where speeds are concerned: a speed is what
// a particle travels in one frame of 1/60 second. Nothing touches the engine, so effects can be worked out on any thread.

/// <summary>What an effect started by a particle takes over from it.</summary>
struct Inherited
{
	public Vector3 Velocity, Size, Rotation, Color1, Color2;
	public float Alpha1, Alpha2, Luminance1, Luminance2;
	public bool TurnsWithParent;
	public EffectChild Link;
}

/// <summary>One particle. Kept in a pool: effects make thousands.</summary>
sealed class ParticleState
{
	public float Age, Lifetime, Motion;
	public Vector3 Position, Previous, Velocity, Origin;
	/// <summary>Where it goes, or went when it was last fast enough to tell. One that never moved points along y.</summary>
	public Vector3 Way;
	public Vector3 Rotation, Spin, Size, Scale;
	public uint Seed;
	public int LastPush;
	public bool Seen;
	public ulong Started;
	public ParticleTrail Trail;
	public readonly StageColors First = new(), Second = new();

	// This frame's look
	public Vector3 Extent, Turn;
	public Vector4 Color1, Color2, Color3, Color4;
	public float Gamma1, Gamma2;
}

/// <summary>The colours a particle got when it started, before any curve.</summary>
sealed class StageColors
{
	public Vector3 Color1, Color2;
	public float Alpha1, Alpha2, Luminance1, Luminance2;
	/// <summary>The colour stays what it is, whatever its curve says.</summary>
	public bool Keeps1, Keeps2;
}

/// <summary>Points a ribbon has passed, newest last, in the world.</summary>
sealed class ParticleTrail
{
	public struct Point
	{
		public Vector3 Position;
		public float Width, Age;
		public Vector4 Color1, Color2, Color3, Color4;
	}

	public readonly List<Point> Points = new();
	public float Since;
	public Vector3 Last;
}

/// <summary>One playing <c>.cemt</c>: gives birth to particles, moves them and starts the effects they carry.</summary>
sealed class EmitterState
{
	/// <summary>More than any effect of the game keeps at once; a guard against odd settings.</summary>
	const int MaxParticles = 1500, MaxPerTick = 100;
	const float Tick = 1f / 60;

	public EffectDefinition Definition;
	public PlayingEffect Playing;
	public EmitterState Parent;
	public ParticleState Host;
	public Inherited Inherited;
	public readonly List<ParticleState> Particles = new();

	public float Age, Alpha = 1, Noise;
	public bool Stopping, Dead;
	/// <summary>Effects started by this emitter's particles that still play.</summary>
	public int ChildCount;
	public Vector3 Velocity;
	/// <summary>What the size of the particles is multiplied by, per axis: how large the emitter is, if they follow that.</summary>
	public Vector3 Scale = Vector3.One;

	/// <summary>Size of the emitter in the world, per axis.</summary>
	Vector3 worldScale = Vector3.One;
	Matrix captured, world, draw, drawInverse, emission, emissionInverse, childMatrix;
	Vector3 lastPlace;
	float untilNext, pending, interval;
	uint seed;
	bool placed, emitted;

	public Matrix Draw => draw;
	public Vector3 Place => world.Translation;
	/// <summary>
	/// The game works these particles out on the graphics card, where some rules differ: a list of colours counts without
	/// being asked for, nothing stretches with its speed, and there are fewer kinds of forces.
	/// </summary>
	public bool OnCard => (Definition.Particle.GpuFlags & 1) != 0;

	public void Start( PlayingEffect playing, EffectDefinition definition, EmitterState parent, ParticleState host, EffectChild link )
	{
		Playing = playing;
		Definition = definition;
		Parent = parent;
		Host = host;
		seed = playing.Random.Bits();
		Noise = playing.Random.Next();
		if ( parent is null ) return;
		parent.ChildCount++;
		captured = parent.HostMatrix( host, parent.Definition.Emitter.ChildFollowFlags is 0 ? 7 : parent.Definition.Emitter.ChildFollowFlags, 1 ) * parent.draw;
		Inherited = new Inherited
		{
			Link = link, TurnsWithParent = (link.Flags & 4) != 0,
			Velocity = Vector3.TransformNormal( host.Velocity, parent.draw ), Size = host.Size * host.Scale, Rotation = host.Rotation,
			Color1 = host.First.Color1, Color2 = host.First.Color2, Alpha1 = host.First.Alpha1, Alpha2 = host.First.Alpha2,
			Luminance1 = host.First.Luminance1, Luminance2 = host.First.Luminance2,
		};
	}

	/// <summary>Ends the effect the way its file asks for.</summary>
	public void Stop() => Stopping = true;

	public void Update( float seconds )
	{
		var e = Definition.Emitter;
		PlaceEmitter( seconds );
		float before = Age;
		Age += seconds;

		// What fades out goes on giving birth until it has; everything else stops at once
		bool goesOn = (!Stopping || e.Death == EmitterDeath.Fade && Alpha > 0) && Age >= e.StartDelay;
		if ( e.Duration >= 0 && before - e.StartDelay > e.Duration ) goesOn = false;
		if ( e.Duration >= 0 && e.Duration < 0.017f && emitted ) goesOn = false;
		if ( goesOn ) Emit( Math.Min( seconds, Age - e.StartDelay ) );
		bool finished = e.Duration >= 0 && Age - e.StartDelay > e.Duration;

		if ( Stopping )
		{
			if ( e.Death == EmitterDeath.Immediate ) Alpha = 0;
			else if ( e.Death is EmitterDeath.Fade or EmitterDeath.FadeOrWait ) Alpha -= seconds / Math.Max( e.KillDelay, 0.001f );
			if ( Alpha <= 0 )
			{
				Alpha = 0;
				Clear();
			}
		}

		float frames = seconds * 60;
		for ( int i = 0; i < Particles.Count; )
		{
			var p = Particles[i];
			if ( Move( p, seconds, frames ) )
			{
				i++;
				continue;
			}
			Playing.ParticleEnded( this, p );
			Particles.RemoveAt( i );
			Playing.Return( p );
		}
		if ( (finished || Stopping) && Particles.Count == 0 && ChildCount == 0 ) Dead = true;
	}

	/// <summary>Drops every particle at once.</summary>
	public void Clear()
	{
		foreach ( var p in Particles )
		{
			Playing.ParticleEnded( this, p );
			Playing.Return( p );
		}
		Particles.Clear();
	}

	// ---- Where the emitter is

	void PlaceEmitter( float seconds )
	{
		var e = Definition.Emitter;
		var position = e.Position + Three( e.PositionCurve, Age, e.Duration, seed + 1, 0, default );
		var rotation = e.Rotation;
		if ( e.RotationCurve is { Tracks.Length: > 0 } ) rotation = Three( e.RotationCurve, Age, e.Duration, seed + 2, 0, rotation );
		var scale = Three( e.ScaleCurve, Age, e.Duration, seed + 3, 0, e.Scale );
		var local = Matrix.CreateScale( scale ) * Turn( rotation ) * Matrix.CreateTranslation( position );

		if ( Parent is null ) world = local * Playing.Root;
		else
		{
			int flags = Parent.Definition.Emitter.ChildFollowFlags;
			// A particle that stays where it was born and lives as long as the effect would leave the lights it carries hanging in
			// the air when the effect moves on, as with the jets on the wings of the Black Salvo: they go with the emitter instead
			bool left = Host is { Lifetime: < 0 } && Parent.Definition.Emitter.FollowFlags == 0;
			world = local * (flags == 0 ? captured : Host is null || left ? Parent.childMatrix
				: Parent.HostMatrix( Host, flags, Parent.Definition.Emitter.ChildFollowRatio ) * Parent.draw);
		}
		worldScale = Lengths( world );

		draw = Follow( e.FollowFlags, e.FollowRatio );
		Scale = Lengths( draw );
		childMatrix = Follow( e.ChildFollowFlags == 0 ? 16 : e.ChildFollowFlags, e.ChildFollowRatio );
		if ( !Matrix.Invert( draw, out drawInverse ) ) drawInverse = Matrix.Identity;
		emission = world * drawInverse;
		if ( !Matrix.Invert( emission, out emissionInverse ) ) emissionInverse = Matrix.Identity;

		var place = world.Translation;
		Velocity = placed && seconds > 0 ? (place - lastPlace) / (seconds * 60) : default;
		if ( !placed ) lastPlace = place;
		placed = true;
	}

	/// <summary>The part of the emitter's movement its particles take along.</summary>
	Matrix Follow( int flags, float ratio )
	{
		if ( (flags & 16) != 0 ) return world;
		var result = Matrix.Identity;
		if ( (flags & 1) != 0 ) result = Matrix.CreateScale( worldScale );
		if ( (flags & 2) != 0 ) result *= RotationOnly( world );
		if ( (flags & 4) != 0 ) result.Translation = world.Translation * ratio;
		return result;
	}

	/// <summary>A particle as the parent of an effect: its place, and its turn and size where asked for.</summary>
	Matrix HostMatrix( ParticleState p, int flags, float ratio )
	{
		var result = Matrix.Identity;
		if ( (flags & 1) != 0 ) result = Matrix.CreateScale( Vector3.Max( p.Size * p.Scale, new Vector3( 1e-4f ) ) );
		if ( (flags & 2) != 0 && Definition.Particle.Type is ParticleType.Plane or ParticleType.Quad ) result *= Turn( p.Rotation );
		if ( (flags & 4) != 0 ) result.Translation = p.Position * ratio;
		return result;
	}

	public static Matrix Turn( Vector3 radians ) => radians == default ? Matrix.Identity
		: Matrix.CreateFromQuaternion( He2Space.EulerQuaternion( radians, EulerOrder.XYZ ) );

	static Vector3 Lengths( in Matrix m ) => new( new Vector3( m.M11, m.M12, m.M13 ).Length(), new Vector3( m.M21, m.M22, m.M23 ).Length(), new Vector3( m.M31, m.M32, m.M33 ).Length() );

	public static Matrix RotationOnly( in Matrix m )
	{
		var x = EmissionPoint.Unit( new Vector3( m.M11, m.M12, m.M13 ), Vector3.UnitX );
		var y = EmissionPoint.Unit( new Vector3( m.M21, m.M22, m.M23 ), Vector3.UnitY );
		var z = EmissionPoint.Unit( new Vector3( m.M31, m.M32, m.M33 ), Vector3.UnitZ );
		return new Matrix( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 );
	}

	/// <summary>A particle's place as a force of this origin sees it.</summary>
	public Vector3 FieldPosition( Vector3 position, int origin ) => origin == 1
		? Vector3.Transform( position, emissionInverse ) : Vector3.Transform( position, draw ) - world.Translation;

	/// <summary>A push of a force of this origin, in the space particles move in.</summary>
	public Vector3 FromFieldSpace( Vector3 push, int origin ) => origin switch
	{
		0 => Vector3.TransformNormal( push, drawInverse ),
		1 => Vector3.TransformNormal( push, emission ),
		2 => Vector3.TransformNormal( push * Scale, drawInverse ),
		_ => push,
	};

	// ---- Birth

	void Emit( float seconds )
	{
		var e = Definition.Emitter;
		ref var random = ref Playing.Random;
		float distance = 1;
		if ( e.MinDistance >= 0 && e.MaxDistance > e.MinDistance )
			distance = 1 + Math.Clamp( (Vector3.Distance( Playing.Camera, world.Translation ) - e.MinDistance) / (e.MaxDistance - e.MinDistance), 0, 1 ) * (e.DistanceAttenuation - 1);
		float volume = (e.AttenuationMode & 1) != 0 ? Math.Abs( worldScale.X * worldScale.Y * worldScale.Z ) : 1;

		if ( e.Mode == EmissionMode.Distance )
		{
			var place = world.Translation;
			float moved = Vector3.Distance( place, lastPlace ), step = Math.Max( NextInterval( ref random ), 0.001f );
			untilNext += moved;
			int count = Math.Min( (int)(untilNext / step), MaxPerTick );
			for ( int i = 0; i < count; i++ ) Burst( Count( ref random ) * distance * volume, count > 0 ? (i + 1f) / count : 1, 0, ref random );
			untilNext %= step;
			if ( !emitted )
			{
				emitted = true;
				Burst( Count( ref random ) * distance * volume, 1, 0, ref random );
			}
			lastPlace = place;
			return;
		}

		if ( !emitted )
		{
			emitted = true;
			interval = NextInterval( ref random );
			untilNext = interval;
			Burst( Count( ref random ) * distance * volume, 1, 0, ref random );
		}
		else
		{
			untilNext -= seconds;
			while ( untilNext <= 1.67e-5f )
			{
				// Particles born between two frames start where the emitter was then, and are that much older
				float late = Math.Clamp( -untilNext, 0, seconds );
				Burst( Count( ref random ) * distance * volume, seconds > 0 ? 1 - late / seconds : 1, late, ref random );
				interval = NextInterval( ref random );
				untilNext += interval;
			}
		}
		lastPlace = world.Translation;
	}

	float NextInterval( ref EffectRandom random )
	{
		var i = Definition.Emitter.Interval;
		return Definition.Emitter.Mode == EmissionMode.Distance ? i.Value * (1 + i.Jitter * random.Next()) : Math.Max( i.Value * (1 + i.Jitter * random.Next()), Tick );
	}

	float Count( ref EffectRandom random )
	{
		var e = Definition.Emitter;
		if ( e.CountCurve is { Tracks.Length: > 0 } c ) return c.Evaluate( 0, c.Frame( Age, e.Duration ), seed + 4, e.Count.Value );
		return e.Count.Value * (1 + e.Count.Jitter * random.Next());
	}

	void Burst( float count, float along, float late, ref EffectRandom random )
	{
		pending += count;
		int n = Math.Min( Math.Min( (int)(pending + 0.001f), MaxPerTick ), MaxParticles - Particles.Count );
		pending = Math.Clamp( pending - n, 0, 1 );
		if ( Definition.Particle.Type == ParticleType.StripeOfParticles ) n = Math.Min( n, 1 );
		var offset = Vector3.TransformNormal( lastPlace - world.Translation, drawInverse ) * (1 - along);
		if ( (Definition.Emitter.FollowFlags & 16) != 0 ) offset = default;
		for ( int i = 0; i < n; i++ ) Birth( i, offset, late, ref random );
	}

	void Birth( int number, Vector3 offset, float late, ref EffectRandom random )
	{
		var e = Definition.Emitter;
		var d = Definition.Particle;
		var p = Playing.Take();
		p.Seed = random.Bits();
		p.Age = 0;
		p.Started = 0;
		p.LastPush = 0;
		p.Seen = false;

		float One( EffectCurve c, float value, uint at ) => c is { Tracks.Length: > 0 } ? c.Evaluate( 0, c.Frame( Age, e.Duration ), seed + at, value ) : value;
		float tilt = One( e.LocalSpreadCurve, e.LocalSpread, 10 );
		var place = EmissionPoint.On( e, Three( e.ExtentCurve, Age, e.Duration, seed + 5, 0, e.Extent ), One( e.SpreadCurve, e.Spread, 6 ),
			One( e.StartAngleCurve, e.StartAngle, 7 ), One( e.EndAngleCurve, e.EndAngle, 8 ), tilt, number, ref random );
		p.Position = p.Previous = p.Origin = Vector3.Transform( place.Position, emission ) + offset;

		var velocity = place.Out * One( e.Direction1VelocityCurve, e.Direction1Velocity, 11 ) + place.Side * One( e.Direction2VelocityCurve, e.Direction2Velocity, 12 )
			+ place.Normal * One( e.LocalSpreadVelocityCurve, e.LocalSpreadVelocity, 13 );
		if ( e.RandomVelocity != 0 ) velocity += random.Direction() * e.RandomVelocity;
		float spread = One( e.WorldSpreadVelocityCurve, e.WorldSpreadVelocity, 14 );
		if ( spread != 0 )
		{
			var direction = Three( e.WorldSpreadDirectionCurve, Age, e.Duration, seed + 15, 0, e.WorldSpreadDirection );
			direction = e.WorldSpreadDirectionType == 1 ? Vector3.TransformNormal( Vector3.UnitY, Turn( direction ) ) : EmissionPoint.Unit( direction, Vector3.UnitY );
			velocity += EmissionPoint.Cone( direction, One( e.WorldSpreadCurve, e.WorldSpread, 16 ), ref random ) * spread;
		}
		p.Velocity = Vector3.TransformNormal( velocity * (1 + e.InitialVelocityJitter * random.Signed()), emission );
		if ( Inherited.Link is { Velocity: not 0 } moving ) p.Velocity += Vector3.TransformNormal( Inherited.Velocity * moving.Velocity, drawInverse );
		// The flame of a jet and the body of a spear stand still in what carries them: they lie along the emitter's own y
		p.Way = p.Velocity.LengthSquared() < 1e-8f ? Vector3.UnitY : Vector3.Normalize( p.Velocity );
		p.Motion = 1 + e.VelocityJitter * random.Next();

		p.Lifetime = (d.Flags & 0x1000) != 0 && !Playing.EndsItself ? -1 : Spread( d.Lifetime, random.Next() );   // -1: as long as the effect
		p.Size = Spread( d.Size, d.Size.Flags != 0 ? 7 : 0, ref random );
		p.Scale = Spread( d.Scale, d.Scale.Flags, ref random );
		if ( Inherited.Link is { Size: not 0 } sized ) p.Size = Vector3.Lerp( p.Size, Inherited.Size, sized.Size );
		p.Rotation = FirstRotation( d, ref random );
		var spin = (d.Flags & 4) != 0 ? Spread( d.AngularVelocity, d.AngularVelocity.Flags, ref random ) : default;
		if ( (d.Flags & 2) != 0 ) spin *= new Vector3( Side( ref random ), Side( ref random ), Side( ref random ) );
		p.Spin = spin * TurningAxes;

		FirstColors( p.First, d.Colors[0], OnCard, ref random );
		FirstColors( p.Second, d.Colors[1], OnCard, ref random );
		if ( Inherited.Link is { } link ) InheritColors( p.First, link );

		if ( d.Type == ParticleType.Stripe )
		{
			p.Trail ??= new ParticleTrail();
			p.Trail.Points.Clear();
			p.Trail.Since = 0;
		}
		else p.Trail = null;
		Particles.Add( p );
		p.Age = late - Playing.Step;   // Move adds the whole frame to it
	}

	static float Side( ref EffectRandom random ) => (random.Bits() & 256) != 0 ? 1 : -1;
	static float Spread( Jittered value, float signed ) => value.Value * (1 + value.Jitter * signed);

	/// <summary>Random spread of three values; axes linked by <paramref name="flags"/> use the same random number.</summary>
	static Vector3 Spread( in Jittered3 v, int flags, ref EffectRandom random )
	{
		float x = random.Signed(), y = (flags & 3) == 3 ? x : random.Signed(), z = (flags & 5) == 5 ? x : (flags & 6) == 6 ? y : random.Signed();
		return new Vector3( Spread( v.X, x ), Spread( v.Y, y ), Spread( v.Z, z ) );
	}

	/// <summary>1 for the axes a particle of this kind can turn about.</summary>
	Vector3 TurningAxes
	{
		get
		{
			var d = Definition.Particle;
			int mask = d.Type switch
			{
				ParticleType.Billboard => 4,
				ParticleType.Plane => d.TypeParameters[4],
				ParticleType.Quad => d.TypeParameters[8],
				ParticleType.StripeOfParticles => 2,
				_ => 7,
			};
			return new Vector3( mask & 1, mask >> 1 & 1, mask >> 2 & 1 );
		}
	}

	Vector3 FirstRotation( EffectParticle d, ref EffectRandom random )
	{
		if ( Inherited.TurnsWithParent ) return Inherited.Rotation;
		var rotation = Spread( d.Rotation, d.Rotation.Flags, ref random );
		var signed = Spread( d.SignedRotation, d.SignedRotation.Flags, ref random );
		if ( (d.Flags & 6) == 2 && d.RotationCurve is not { Tracks.Length: > 0 } )
			signed *= new Vector3( Side( ref random ), Side( ref random ), Side( ref random ) );
		rotation += signed;
		if ( d.QuarterTurns is { Length: >= 3 } turns )
			rotation += new Vector3( QuarterTurn( turns[0], ref random ), QuarterTurn( turns[1], ref random ), QuarterTurn( turns[2], ref random ) );
		return rotation * TurningAxes;
	}

	static float QuarterTurn( int allowed, ref EffectRandom random )
	{
		if ( (allowed & 15) == 0 ) return 0;
		int pick = (int)(random.Next() * (System.Numerics.BitOperations.PopCount( (uint)(allowed & 15) ) + 1));
		for ( int bit = 0; bit < 4; bit++ )
			if ( (allowed >> bit & 1) != 0 && pick-- == 0 )
				return bit switch { 0 => -MathF.PI / 2, 1 => MathF.PI / 2, 2 => MathF.PI, _ => 0 };
		return 0;
	}

	// ---- Colour

	static void FirstColors( StageColors to, EffectColors from, bool onCard, ref EffectRandom random )
	{
		static Vector3 Color( Jittered[] c, ref EffectRandom random )
		{
			float r = c[0].Value + c[0].Jitter * random.Signed(), g = c[1].Value + c[1].Jitter * random.Signed(), b = c[2].Value + c[2].Jitter * random.Signed();
			return Vector3.Clamp( new Vector3( r, g, b ), default, Vector3.One );
		}
		to.Color1 = Color( from.Color1, ref random );
		to.Color2 = Color( from.Color2, ref random );
		to.Alpha1 = Math.Clamp( from.Alpha1.Value + from.Alpha1.Jitter * random.Signed(), 0, 1 );
		to.Alpha2 = Math.Clamp( from.Alpha2.Value + from.Alpha2.Jitter * random.Signed(), 0, 1 );
		to.Luminance1 = Spread( from.Luminance1, random.Signed() );
		to.Luminance2 = Spread( from.Luminance2, random.Signed() );
		to.Keeps1 = to.Keeps2 = false;

		if ( from.Choices is not { Length: >= 10 } choices ) return;
		if ( onCard )
		{
			to.Keeps1 = Listed( choices, 0, ref to.Color1, ref random );
			to.Keeps2 = Listed( choices, 3, ref to.Color2, ref random );
			return;
		}
		float pick = random.Next();
		float Choice( int at, float otherwise, ref EffectRandom random ) => choices[at].Length == 0 ? otherwise : Spread( choices[at][(int)(pick * choices[at].Length)], random.Signed() );
		if ( Marked( from.Color1[0] ) || Picks( from.ColorCurve1 ) )
			to.Color1 = new Vector3( Choice( 0, to.Color1.X, ref random ), Choice( 1, to.Color1.Y, ref random ), Choice( 2, to.Color1.Z, ref random ) );
		if ( Marked( from.Color2[0] ) || Picks( from.ColorCurve2 ) )
			to.Color2 = new Vector3( Choice( 3, to.Color2.X, ref random ), Choice( 4, to.Color2.Y, ref random ), Choice( 5, to.Color2.Z, ref random ) );
		if ( Marked( from.Luminance1 ) || Picks( from.LuminanceCurve1 ) ) to.Luminance1 = Choice( 6, to.Luminance1, ref random );
		if ( Marked( from.Luminance2 ) || Picks( from.LuminanceCurve2 ) ) to.Luminance2 = Choice( 7, to.Luminance2, ref random );
		if ( Marked( from.Alpha1 ) || Picks( from.AlphaCurve1 ) ) to.Alpha1 = Choice( 8, to.Alpha1, ref random );
		if ( Marked( from.Alpha2 ) || Picks( from.AlphaCurve2 ) ) to.Alpha2 = Choice( 9, to.Alpha2, ref random );
	}

	/// <summary>Takes one of the colours of a list that starts at <paramref name="at"/>; false if the list is empty.</summary>
	static bool Listed( Jittered[][] choices, int at, ref Vector3 color, ref EffectRandom random )
	{
		int count = Math.Min( choices[at].Length, Math.Min( choices[at + 1].Length, choices[at + 2].Length ) );
		if ( count == 0 ) return false;
		int pick = Math.Min( (int)(random.Next() * count), count - 1 );
		color = Vector3.Clamp( new Vector3( choices[at][pick].Value, choices[at + 1][pick].Value, choices[at + 2][pick].Value ), default, Vector3.One );
		return true;
	}

	// Values marked so take what was picked from the file's list instead of their own. Many files have a list and no such mark
	static bool Marked( Jittered value ) => EffectCurve.IsPicked( value.Jitter );
	static bool Picks( EffectCurve curve ) => curve is { Tracks.Length: > 0 } && curve.Tracks[0].Keys is { Length: > 0 } keys && EffectCurve.IsPicked( keys[0].Jitter );

	void InheritColors( StageColors to, EffectChild link )
	{
		float Mix( float a, float b, float t ) => a + (b - a) * t;
		if ( link.ColorMode != 3 )
		{
			if ( link.ColorMode != 2 ) to.Color1 = Vector3.Lerp( to.Color1, Inherited.Color1, link.Color );
			to.Alpha1 = Mix( to.Alpha1, Inherited.Alpha1, link.Alpha );
			to.Luminance1 = Mix( to.Luminance1, Inherited.Luminance1, link.Luminance );
		}
		to.Color2 = Vector3.Lerp( to.Color2, Inherited.Color2, link.Color );
		to.Alpha2 = Mix( to.Alpha2, Inherited.Alpha2, link.Alpha );
		to.Luminance2 = Mix( to.Luminance2, Inherited.Luminance2, link.Luminance );
	}

	/// <summary>A stage's two colours now: brightness multiplied in, opacity in w.</summary>
	void Colors( ParticleState p, StageColors first, EffectColors c, uint at, float opacity, out Vector4 one, out Vector4 two, out float gamma )
	{
		float Curve( EffectCurve curve, float value, uint number, bool additive ) => curve is not { Tracks.Length: > 0 } || Picks( curve ) ? value
			: curve.Evaluate( 0, curve.Frame( curve.UseEmitterTime ? Age : p.Age, p.Lifetime ), p.Seed + at + number, value, additive );
		Vector3 Color( EffectCurve curve, Vector3 value, uint number ) => curve is not { Tracks.Length: > 0 } || Picks( curve ) ? value
			: Vector3.Clamp( Three( curve, curve.UseEmitterTime ? Age : p.Age, p.Lifetime, p.Seed + at + number, 7, value, true ), default, Vector3.One );

		one = new Vector4( Color( first.Keeps1 ? null : c.ColorCurve1, first.Color1, 0 ) * Curve( c.LuminanceCurve1, first.Luminance1, 1, false ), Math.Clamp( Curve( c.AlphaCurve1, first.Alpha1, 2, true ), 0, 1 ) * opacity );
		two = new Vector4( Color( first.Keeps2 ? null : c.ColorCurve2, first.Color2, 3 ) * Curve( c.LuminanceCurve2, first.Luminance2, 4, false ), Math.Clamp( Curve( c.AlphaCurve2, first.Alpha2, 5, true ), 0, 1 ) );
		gamma = 1 / Math.Max( 0.001f, Curve( c.AlphaGammaCurve, c.AlphaGamma, 6, false ) );
	}

	/// <summary>A curve of three components. <paramref name="linked"/> tells which of them share their random numbers.</summary>
	public static Vector3 Three( EffectCurve curve, float seconds, float lifetime, uint seed, int linked, Vector3 otherwise, bool additive = false )
	{
		if ( curve is not { Tracks.Length: > 0 } ) return otherwise;
		float frame = curve.Frame( seconds, lifetime );
		uint y = (linked & 3) == 3 ? seed : seed + 7919, z = (linked & 5) == 5 ? seed : (linked & 6) == 6 ? y : seed + 15838;
		return new Vector3( curve.Evaluate( 0, frame, seed, otherwise.X, additive ), curve.Evaluate( 1, frame, y, otherwise.Y, additive ), curve.Evaluate( 2, frame, z, otherwise.Z, additive ) );
	}

	// ---- Life

	/// <summary>One frame of a particle's life; false when it is over.</summary>
	bool Move( ParticleState p, float seconds, float frames )
	{
		var d = Definition.Particle;
		p.Age += seconds;
		if ( p.Age < 0 ) p.Age = 0;
		if ( p.Lifetime >= 0 && p.Age >= p.Lifetime && p.Seen ) return false;
		// An effect that waits for its particles would wait for ever for these
		if ( Stopping && p.Lifetime < 0 && Definition.Emitter.Death == EmitterDeath.WaitForParticles ) return false;
		p.Seen = true;   // even a life shorter than the frame is seen once

		bool moves = (d.Flags & 0x800) == 0;
		if ( moves )
		{
			var time = d.RotationCurve is { UseEmitterTime: true } ? Age : p.Age;
			if ( (d.Flags & 4) != 0 || d.RotationCurve is not { Tracks.Length: > 0 } ) p.Turn = p.Rotation + p.Spin * (p.Age * 60);
			else p.Turn = Three( d.RotationCurve, time, p.Lifetime, p.Seed + 20, d.Rotation.Flags, p.Rotation ) * TurningAxes;
		}
		else p.Turn = p.Rotation;

		var scale = Three( d.ScaleCurve, d.ScaleCurve is { UseEmitterTime: true } ? Age : p.Age, p.Lifetime, p.Seed + 21, d.Scale.Flags, p.Scale );
		var size = Three( d.SizeCurve, d.SizeCurve is { UseEmitterTime: true } ? Age : p.Age, p.Lifetime, p.Seed + 22, d.Size.Flags, p.Size );
		float opacity = 1;
		p.Previous = p.Position;
		if ( moves )
		{
			if ( (d.Flags & 0x2000) == 0 ) EffectForces.Apply( this, p, frames, ref opacity, ref scale );
			p.Position += p.Velocity * (frames * p.Motion);
			// Below 1 cm in a sixtieth of a second it keeps the direction it had
			var way = p.Position - p.Previous;
			if ( way.LengthSquared() >= 1e-4f * frames * frames && way != default ) p.Way = Vector3.Normalize( way );
		}
		p.Extent = size * scale;
		if ( d.DistanceScaleMultiplier != 1 && d.DistanceScaleMax > d.DistanceScaleMin )
		{
			float far = Math.Clamp( (Vector3.Distance( Playing.Camera, world.Translation ) - d.DistanceScaleMin) / (d.DistanceScaleMax - d.DistanceScaleMin), 0, 1 );
			p.Extent *= 1 + (d.DistanceScaleMultiplier - 1) * far;
		}
		// Sparks stretch with their speed
		if ( d.Type == ParticleType.Quad && d.TypeParameters[10] != 0 && !OnCard ) p.Extent.Y *= 1 + 0.5f / Math.Max( scale.Y, 0.01f ) * p.Velocity.Length();

		Colors( p, p.First, d.Colors[0], 30, opacity * Alpha, out p.Color1, out p.Color2, out p.Gamma1 );
		Colors( p, p.Second, d.Colors[1], 40, 1, out p.Color3, out p.Color4, out p.Gamma2 );

		if ( p.Trail is not null ) Lay( p, seconds );
		if ( Stopping ) return true;   // an effect that is ending starts nothing new
		for ( int i = 0; i < Definition.Children.Length; i++ )
		{
			if ( (p.Started >> i & 1) != 0 || Definition.Children[i] is not { } child ) continue;
			var link = d.Children[i];
			if ( (link.Flags & 1) != 0 && link.EnableCurve is { Tracks.Length: > 0 } on && on.Evaluate( 0, on.Frame( p.Age, p.Lifetime ), 0, 1 ) < 0.5f ) continue;
			p.Started |= 1ul << i;
			Playing.Add( child, this, p, link );
		}
		return true;
	}

	/// <summary>Adds to the ribbon behind a particle.</summary>
	void Lay( ParticleState p, float seconds )
	{
		var words = Definition.Particle.TypeParameters;
		var points = p.Trail.Points;
		int most = Math.Clamp( BitConverter.ToInt32( words, 16 ), 2, 200 );
		float life = words[9] / 60f, step = BitConverter.ToSingle( words, 20 );
		bool byDistance = words[15] != 0;
		var place = Vector3.Transform( p.Position, draw );
		var head = new ParticleTrail.Point
		{
			Position = place, Width = p.Extent.X * Scale.X, Color1 = p.Color1, Color2 = p.Color2, Color3 = p.Color3, Color4 = p.Color4,
		};

		for ( int i = 0; i < points.Count; i++ ) points[i] = points[i] with { Age = points[i].Age + seconds };
		if ( life > 0 )
		{
			int old = 0;
			while ( old < points.Count - 1 && points[old].Age > life ) old++;
			if ( old > 0 ) points.RemoveRange( 0, old );
		}

		p.Trail.Since += byDistance ? points.Count == 0 ? 0 : Vector3.Distance( place, p.Trail.Last ) : seconds;
		p.Trail.Last = place;
		// The newest point moves with the particle until it is far or old enough to stay behind
		if ( points.Count < 2 || p.Trail.Since >= step )
		{
			points.Add( head );
			p.Trail.Since = step > 0 ? p.Trail.Since % step : 0;
			if ( points.Count > most ) points.RemoveAt( 0 );
		}
		else points[^1] = head;
	}

	/// <summary>The direction a particle's y axis is aligned with, in the space it moves in.</summary>
	public Vector3 Direction( ParticleState p, int kind, int index ) => kind switch
	{
		1 => p.Way,
		2 => EmissionPoint.Unit( p.Position - emission.Translation, p.Way ),
		3 => EmissionPoint.Unit( new Vector3( emission.M31, emission.M32, emission.M33 ), Vector3.UnitZ ),
		4 or 5 when Particles.Count > 1 => EmissionPoint.Unit( index + 1 < Particles.Count ? Particles[index + 1].Position - p.Position : p.Position - Particles[index - 1].Position, Vector3.UnitY ),
		_ => Vector3.UnitY,
	};
}

/// <summary>An effect with everything it started, being played somewhere.</summary>
sealed class PlayingEffect
{
	const int MaxEmitters = 400;
	/// <summary>Longest step taken at once; a longer frame just slows effects down.</summary>
	const float LongestStep = 0.1f;

	public readonly List<EmitterState> Emitters = new();
	public EffectRandom Random;
	/// <summary>Where the effect plays, in the game's space.</summary>
	public Matrix Root = Matrix.Identity;
	public Vector3 Camera;
	/// <summary>A point of the ground under the effect and which way it faces, in the game's space. Null where there is none.</summary>
	public (Vector3 Point, Vector3 Normal)? Ground;
	/// <summary>Height on screen of something a metre high and a metre away.</summary>
	public float PixelsPerMetre = 1300;
	public float Step;
	/// <summary>Nobody will stop the effect: particles that would live until then get the life their file names instead.</summary>
	public bool EndsItself;

	readonly Stack<ParticleState> spare = new();

	public PlayingEffect( EffectDefinition definition, uint seed )
	{
		Random = new EffectRandom( seed );
		Add( definition, null, null, null );
	}

	public bool IsOver => Emitters.Count == 0;
	public int ParticleCount => Emitters.Sum( e => e.Particles.Count );

	public void Add( EffectDefinition definition, EmitterState parent, ParticleState host, EffectChild link )
	{
		if ( Emitters.Count >= MaxEmitters ) return;
		var emitter = new EmitterState();
		emitter.Start( this, definition, parent, host, link );
		Emitters.Add( emitter );
	}

	public void Stop()
	{
		foreach ( var emitter in Emitters ) emitter.Stop();
	}

	public void Update( float seconds )
	{
		Step = Math.Min( seconds, LongestStep );
		// Effects started on the way are added at the end and take part at once
		for ( int i = 0; i < Emitters.Count; i++ ) Emitters[i].Update( Step );
		for ( int i = Emitters.Count - 1; i >= 0; i-- )
		{
			if ( !Emitters[i].Dead ) continue;
			if ( Emitters[i].Parent is { } parent ) parent.ChildCount--;
			Emitters.RemoveAt( i );
		}
	}

	/// <summary>
	/// The effects a particle started stay where the emitter goes on without it. They end with a particle that lived longer
	/// than a moment; a particle of a single frame only launches them.
	/// </summary>
	public void ParticleEnded( EmitterState emitter, ParticleState p )
	{
		if ( p.Started == 0 ) return;
		foreach ( var child in Emitters )
		{
			if ( child.Host != p ) continue;
			child.Host = null;
			if ( p.Lifetime is < 0 or > 0.017f ) child.Stop();
		}
	}

	public ParticleState Take() => spare.TryPop( out var p ) ? p : new ParticleState();

	public void Return( ParticleState p )
	{
		if ( spare.Count < 256 ) spare.Push( p );
	}
}
