namespace HedgehogEngine2;

// After the namespace line, so that the vectors are the game's and not the engine's
using System;
using System.Numerics;
using HedgehogEngine2.Formats.Effects;
using Matrix = System.Numerics.Matrix4x4;

/// <summary>Where on an emitter's shape a particle starts, and the directions its speeds push it in. All in the game's space.</summary>
struct EmissionPoint
{
	public Vector3 Position;
	/// <summary>Away from the middle.</summary>
	public Vector3 Out;
	/// <summary>Along the surface's normal.</summary>
	public Vector3 Normal;
	/// <summary>Away from the vertical axis.</summary>
	public Vector3 Side;

	/// <param name="number">The particle's number within its burst, for shapes that place particles evenly.</param>
	public static EmissionPoint On( EffectEmitter e, Vector3 extent, float inner, float start, float end, float tilt, int number, ref EffectRandom random )
	{
		var result = new EmissionPoint();
		if ( !e.ConsistentAngle )
		{
			float turn = random.Next() * MathF.Tau;
			start += turn;
			end += turn;
		}

		float r = random.Next();
		float share = !e.RadialDistribution ? r : e.Shape == EmissionShape.Sphere ? 1 - r * r * r : 1 - r * r;
		int steps = Math.Max( e.Subdivisions, 1 );
		bool even = e.Subdivide && e.Subdivisions > 0;
		float around = random.Next();
		if ( even )
		{
			bool full = end - start >= 6.2657f;
			around = (float)(number % steps) / Math.Max( full ? steps : steps - 1, 1 );
		}
		float angle = start + (end - start) * around;
		float sin = MathF.Sin( angle ), cos = MathF.Cos( angle );
		float reach = share + (1 - share) * inner;

		switch ( e.Shape )
		{
			case EmissionShape.Sphere:
			{
				float latitude = even ? MathF.PI * ((number / steps % steps + 0.5f) / steps - 0.5f) : MathF.PI * random.Next() - MathF.PI / 2;
				var unit = new Vector3( sin * MathF.Cos( latitude ), MathF.Sin( latitude ), cos * MathF.Cos( latitude ) );
				result.Position = extent * unit * reach;
				result.Out = Unit( result.Position, unit );
				result.Normal = result.Out;
				result.Side = Unit( result.Out with { Y = 0 }, Vector3.UnitZ );
				break;
			}
			case EmissionShape.Disc:
				result.Position = new Vector3( extent.X * sin, 0, extent.Z * cos ) * reach;
				result.Out = result.Side = Unit( result.Position, new Vector3( sin, 0, cos ) );
				result.Normal = tilt > 0
					? new Vector3( MathF.Sin( tilt * reach ) * sin, MathF.Cos( tilt * reach ), MathF.Sin( tilt * reach ) * cos ) : Vector3.UnitY;
				break;
			case EmissionShape.Cylinder:
			{
				float height = even ? (number / steps % steps + 0.5f) / steps * 2 - 1 : random.Signed();
				result.Position = new Vector3( extent.X * sin * reach, extent.Y * height, extent.Z * cos * reach );
				result.Out = result.Side = Unit( result.Position, new Vector3( sin, 0, cos ) );
				result.Normal = Unit( result.Position with { Y = 0 }, new Vector3( sin, 0, cos ) );
				break;
			}
			case EmissionShape.Line:
			{
				var direction = Vector3.Transform( Vector3.UnitZ, He2Space.EulerQuaternion( extent * (MathF.PI / 180), EulerOrder.XYZ ) );
				float along = even ? (float)(number % steps) / Math.Max( steps - 1, 1 ) : share;
				result.Position = direction * ((e.ConsistentAngle ? along - 0.5f : along) * inner);
				result.Out = result.Side = direction;
				result.Normal = Vector3.UnitY;
				break;
			}
			case EmissionShape.Torus:
			{
				float tube = random.Next() * MathF.Tau, thickness = (1 - inner) / (1 + inner), m = 1 + thickness * MathF.Cos( tube );
				result.Position = new Vector3( sin * m * extent.X / (1 + thickness), MathF.Sin( tube ) * extent.Y, cos * m * extent.Z / (1 + thickness) );
				result.Out = result.Side = Unit( result.Position, new Vector3( sin, 0, cos ) );
				result.Normal = new Vector3( MathF.Cos( tube ) * sin, MathF.Sin( tube ), MathF.Cos( tube ) * cos );
				break;
			}
			case EmissionShape.Cube:
			{
				var p = new Vector3( random.Signed(), random.Signed(), random.Signed() );
				if ( inner > 0 && Largest( p ) < inner )
				{
					// Pushed out into the shell that is left between the inner box and the outer one
					float target = inner + (1 - inner) * random.Next();
					p *= target / Math.Max( Largest( p ), 1e-4f );
				}
				result.Position = p * extent;
				result.Out = result.Side = Unit( result.Position, Vector3.UnitY );
				var a = Vector3.Abs( p );
				result.Normal = a.X >= a.Y && a.X >= a.Z ? new Vector3( MathF.Sign( p.X ), 0, 0 ) : a.Y >= a.Z ? new Vector3( 0, MathF.Sign( p.Y ), 0 ) : new Vector3( 0, 0, MathF.Sign( p.Z ) );
				break;
			}
			case EmissionShape.Fixed:
				result.Out = result.Normal = Vector3.UnitY;
				result.Side = Vector3.UnitZ;
				break;
			default:
				result.Out = result.Normal = random.Direction();
				result.Side = Unit( result.Out with { Y = 0 }, Vector3.UnitZ );
				break;
		}
		return result;
	}

	static float Largest( Vector3 v ) => Math.Max( MathF.Abs( v.X ), Math.Max( MathF.Abs( v.Y ), MathF.Abs( v.Z ) ) );

	public static Vector3 Unit( Vector3 v, Vector3 otherwise )
	{
		float length = v.Length();
		return length > 1e-6f ? v / length : otherwise;
	}

	/// <summary>A random direction no further than <paramref name="half"/> radians from another.</summary>
	public static Vector3 Cone( Vector3 direction, float half, ref EffectRandom random )
	{
		var side = Unit( Vector3.Cross( direction, MathF.Abs( direction.Y ) < 0.99f ? Vector3.UnitY : Vector3.UnitX ), Vector3.UnitX );
		var other = Vector3.Cross( direction, side );
		float angle = half * random.Next(), turn = random.Next() * MathF.Tau;
		return direction * MathF.Cos( angle ) + (side * MathF.Cos( turn ) + other * MathF.Sin( turn )) * MathF.Sin( angle );
	}
}

/// <summary>Forces on the particles of an emitter.</summary>
static class EffectForces
{
	/// <summary>
	/// Applies an emitter's fields to one particle. Changes go into its speed or its place; <paramref name="alpha"/> and
	/// <paramref name="size"/> are what a fluctuation does to its look this frame.
	/// </summary>
	public static void Apply( EmitterState emitter, ParticleState p, float frames, ref float alpha, ref Vector3 size )
	{
		foreach ( var field in emitter.Definition.Particle.Fields )
		{
			if ( !field.Enabled ) continue;
			// On the graphics card the game has these four only.
			if ( emitter.OnCard && field.Type is not (FieldType.Gravity or FieldType.Speed or FieldType.Vortex or FieldType.Fluctuation) ) continue;
			if ( field.Type == FieldType.Fluctuation )
			{
				Fluctuate( emitter, p, field, ref alpha, ref size );
				continue;
			}
			var change = field.Type == FieldType.Random ? Push( emitter, p, field )
				: field.Type == FieldType.Speed ? emitter.FromFieldSpace( p.Velocity * (Settings( emitter, p, field, 0, field.Values[0] ) - 1) * frames, field.Origin )
				: emitter.FromFieldSpace( Change( emitter, p, field, frames ), field.Origin );
			if ( field.Mode == 1 ) p.Position += change * p.Motion;
			else p.Velocity += change;
		}
	}

	/// <summary>A setting of a field: its curve where it has one, else the fixed value. On the card always that.</summary>
	static float Settings( EmitterState emitter, ParticleState p, EffectField f, int slot, float fixedValue )
	{
		var curve = f.Curves is { } all && slot < all.Length && !emitter.OnCard ? all[slot] : null;
		return curve is not { Tracks.Length: > 0 } ? fixedValue
			: curve.Evaluate( 0, curve.Frame( curve.UseEmitterTime ? emitter.Age : p.Age, p.Lifetime ), p.Seed + 900, fixedValue );
	}

	static Vector3 Settings( EmitterState emitter, ParticleState p, EffectField f, int slot, Vector3 fixedValue )
	{
		var curve = f.Curves is { } all && slot < all.Length && !emitter.OnCard ? all[slot] : null;
		return curve is not { Tracks.Length: > 0 } ? fixedValue
			: EmitterState.Three( curve, curve.UseEmitterTime ? emitter.Age : p.Age, p.Lifetime, p.Seed + 910, 0, fixedValue );
	}

	/// <summary>The push of a field in its own space: the emitter's for origin 1, else the world's axes about the emitter.</summary>
	static Vector3 Change( EmitterState emitter, ParticleState p, EffectField f, float frames )
	{
		float One( int slot, int at ) => Settings( emitter, p, f, slot, f.Values[at] );
		Vector3 Vector( int slot, int at ) => Settings( emitter, p, f, slot, f.Vector( at ) );
		var position = emitter.FieldPosition( p.Position, f.Origin );
		switch ( f.Type )
		{
			case FieldType.Gravity:
			{
				var direction = Vector( 0, 1 );
				return (f.Bytes[16] == 1 ? Axis( direction ) : direction) * (One( 1, 0 ) * frames);
			}
			case FieldType.Magnet:
				return EmissionPoint.Unit( Vector( 1, 0 ) - position, default ) * (One( 0, 3 ) * frames);
			case FieldType.Newton:
			{
				var to = Vector( 1, 0 ) - position;
				float squared = to.LengthSquared(), radius = One( 2, 4 );
				return EmissionPoint.Unit( to, default ) * (One( 0, 3 ) * (squared > radius * radius ? radius * radius / squared : 1) * frames);
			}
			case FieldType.Vortex:
			{
				var axis = Vector( 3, 3 );
				axis = f.Bytes[24] == 1 ? Axis( axis ) : EmissionPoint.Unit( axis, Vector3.UnitY );
				var across = position - axis * Vector3.Dot( position, axis );
				float squared = across.LengthSquared(), radius = One( 2, 2 ), most = One( 0, 0 ), least = One( 1, 1 );
				float strength = squared >= radius * radius ? least : most + (least - most) * (squared / (radius * radius));
				return Vector3.Cross( EmissionPoint.Unit( across, default ), axis ) * (strength * frames);
			}
			case FieldType.Spin:
			{
				var axis = Vector( 1, 1 );
				axis = f.Bytes[16] == 1 ? Axis( axis ) : EmissionPoint.Unit( axis, Vector3.UnitY );
				return Vector3.Transform( position, System.Numerics.Quaternion.CreateFromAxisAngle( axis, One( 0, 0 ) * frames ) ) - position;
			}
			case FieldType.Spin2:
			{
				var axis = Vector( 4, 4 );
				axis = f.Bytes[28] == 1 ? Axis( axis ) : EmissionPoint.Unit( axis, Vector3.UnitY );
				var across = position - axis * Vector3.Dot( position, axis );
				float least = One( 0, 0 ), most = One( 1, 1 ), share = Math.Min( 1, across.Length() / Math.Max( One( 2, 3 ), 1e-4f ) );
				var turned = Vector3.Transform( across, System.Numerics.Quaternion.CreateFromAxisAngle( axis, One( 3, 2 ) * frames ) ) - across;
				return turned + EmissionPoint.Unit( across, default ) * ((least + (most - least) * share) * frames);
			}
			case FieldType.Tail:
				return emitter.Velocity * -One( 0, 0 );
			case FieldType.Noise:
			{
				var at = position * (0.01f * f.Values[1]) + new Vector3( MathF.PI * 100 * emitter.Noise );
				var noise = new Vector3( Noise( at ), Noise( at + new Vector3( 31.4f, 0, 0 ) ), Noise( at + new Vector3( 0, 47.2f, 0 ) ) );
				int axes = f.Bytes[8];
				return new Vector3( (axes & 1) != 0 ? noise.X : 0, (axes & 2) != 0 ? noise.Y : 0, (axes & 4) != 0 ? noise.Z : 0 ) * One( 0, 0 );
			}
			default:
				return default;
		}
	}

	/// <summary>A new push in a random direction every so many frames, however many frames the game draws.</summary>
	static Vector3 Push( EmitterState emitter, ParticleState p, EffectField f )
	{
		int now = (int)(p.Age * 60) / (BitConverter.ToUInt16( f.Bytes, 8 ) + 1);
		if ( now == p.LastPush ) return default;
		p.LastPush = now;
		float scale = Settings( emitter, p, f, 0, f.Values[0] );
		int flags = f.Bytes[10];
		ref var random = ref emitter.Playing.Random;
		Vector3 push;
		if ( (flags & 2) != 0 )
			push = new Vector3( random.Signed(), random.Signed(), random.Signed() ) * ((flags & 1) != 0 ? p.Velocity.Length() : scale);
		else push = EmissionPoint.Cone( EmissionPoint.Unit( p.Velocity, Vector3.UnitY ), f.Values[1], ref random ) * ((flags & 1) != 0 ? scale : scale * random.Next());
		if ( (flags & 4) == 0 ) push.X = 0;
		if ( (flags & 8) == 0 ) push.Y = 0;
		if ( (flags & 16) == 0 ) push.Z = 0;
		return (flags & 2) != 0 ? emitter.FromFieldSpace( push, f.Origin ) : push;
	}

	/// <summary>Flickering: a wave on the opacity or the size.</summary>
	static void Fluctuate( EmitterState emitter, ParticleState p, EffectField f, ref float alpha, ref Vector3 size )
	{
		float period = Settings( emitter, p, f, 0, f.Values[2] * (1 + f.Values[3] * EffectRandom.Hash( p.Seed, 920 )) );
		float height = Settings( emitter, p, f, 1, f.Values[4] * (1 + f.Values[5] * EffectRandom.Hash( p.Seed, 921 )) );
		float phase = p.Age * 60 / Math.Max( period, 0.01f ) % 1;
		float wave = f.Bytes[0] switch
		{
			0 => 4 * Math.Min( phase, 1 - phase ) - 1,
			1 => 1 - 2 * phase,
			2 => 2 * phase - 1,
			3 => phase > 0.5f ? -1 : 1,
			_ => MathF.Sin( phase * MathF.Tau ),
		};
		float value = wave * height + f.Values[1];
		int axes = f.Bytes[2];
		if ( f.Bytes[1] == 0 ) alpha *= value;
		else size *= new Vector3( (axes & 1) != 0 ? value : 1, (axes & 2) != 0 ? value : 1, (axes & 4) != 0 ? value : 1 );
	}

	/// <summary>The direction three angles turn "up" to.</summary>
	static Vector3 Axis( Vector3 angles ) => Vector3.Transform( Vector3.UnitY, He2Space.EulerQuaternion( angles, EulerOrder.XYZ ) );

	/// <summary>Smooth random hills from -1 to 1.</summary>
	static float Noise( Vector3 p )
	{
		int x = (int)MathF.Floor( p.X ), y = (int)MathF.Floor( p.Y ), z = (int)MathF.Floor( p.Z );
		float u = Ease( p.X - x ), v = Ease( p.Y - y ), w = Ease( p.Z - z );
		float At( int i, int j, int k ) => EffectRandom.Hash( (uint)((x + i) * 73856093 ^ (y + j) * 19349663 ^ (z + k) * 83492791), 0 ) * 2 - 1;
		float Mix( float a, float b, float t ) => a + (b - a) * t;
		return Mix( Mix( Mix( At( 0, 0, 0 ), At( 1, 0, 0 ), u ), Mix( At( 0, 1, 0 ), At( 1, 1, 0 ), u ), v ),
			Mix( Mix( At( 0, 0, 1 ), At( 1, 0, 1 ), u ), Mix( At( 0, 1, 1 ), At( 1, 1, 1 ), u ), v ), w );
	}

	static float Ease( float t ) => t * t * (3 - 2 * t);
}
