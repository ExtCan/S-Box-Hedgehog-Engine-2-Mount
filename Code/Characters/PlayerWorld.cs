using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Formats.Level;
using N = System.Numerics;

namespace HedgehogEngine2;

/// <summary>
/// Answers the movement's questions about the scene: whatever stops a player stops him, the game's own collision also says
/// what kind of surface it is.
/// </summary>
sealed class PlayerWorld( PlayableCharacter owner ) : IMotionWorld
{
	readonly Dictionary<StagePath, RidePath> lines = new();
	readonly Dictionary<PhysicsBody, (Vector3 Point, Vector3 Normal)> met = new();
	readonly List<(IHomingTarget Aimed, Component Plain)> found = new();

	SceneTrace Ball( float radius, Vector3 from, Vector3 to ) => Solid( owner.Scene.Trace.Sphere( radius, from, to ) );
	SceneTrace Line( Vector3 from, Vector3 to ) => Solid( owner.Scene.Trace.Ray( from, to ) );

	/// <summary>What stops a player, without splinters and rings flying about: he would stand on those he has just lost.</summary>
	SceneTrace Solid( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( owner.GameObject ).WithCollisionRules( owner.Tags ).WithoutTags( "debris" );

	public bool Sweep( N.Vector3 from, N.Vector3 to, float radius, out SurfaceHit hit )
	{
		var (a, b) = (MotionSpace.Units( from ), MotionSpace.Units( to ));
		float size = radius * He2Space.Scale, length = MathF.Max( a.Distance( b ), 0.001f ), ahead = 0;
		var way = (b - a).Normal;
		var trace = Run( Ball( size, a, b ) );
		// A ball that starts in something can still be stopped by the rest: a smaller one, or in the end a line, gets out. It
		// looks further ahead by what it is smaller, or he would sink into what stops it.
		if ( trace.StartedSolid ) trace = Run( Ball( size * 0.8f, a, b + way * (ahead = size * 0.2f) ) );
		if ( trace.StartedSolid ) trace = Run( Line( a, b + way * (ahead = size) ) );
		// In the middle of a wall, after noclip: the ground is there all the same.
		if ( trace.StartedSolid )
		{
			trace = Run( Ball( size, a, b ).IgnoreGameObjectHierarchy( trace.GameObject ) );
			ahead = 0;
		}
		hit = default;
		if ( !trace.Hit || trace.StartedSolid ) return false;
		hit = Describe( trace );
		if ( ahead > 0 ) hit.Fraction = MathF.Max( trace.Fraction * (length + ahead) - ahead / MathF.Max( -Vector3.Dot( way, trace.Normal ), 0.3f ), 0 ) / length;
		if ( trace.Body is { BodyType: PhysicsBodyType.Dynamic } loose ) met.TryAdd( loose, (trace.HitPosition, trace.Normal) );
		return true;
	}

	public N.Vector3 Up( N.Vector3 position ) =>
		GravityField.At( owner.Scene, MotionSpace.Units( position ) ) is { } field ? MotionSpace.Axes( field.WorldRotation.Up ) : N.Vector3.UnitY;

	/// <summary>The first thing on the way that stops him.</summary>
	SceneTraceResult Run( SceneTrace trace )
	{
		var hit = trace.Run();
		while ( hit.Hit && GivesWay( hit ) )
		{
			// Where he is already in it there is no side to push on: it goes the way he does, or stays behind.
			if ( !hit.StartedSolid ) met.TryAdd( hit.Body, (hit.HitPosition, hit.Normal) );
			else if ( Vector3.Dot( hit.Body.MassCenter - owner.Middle, owner.Speed ) > 0 ) met.TryAdd( hit.Body, (hit.Body.MassCenter, -owner.Speed.Normal) );
			hit = (trace = trace.IgnoreGameObjectHierarchy( hit.GameObject )).Run();
		}
		return hit;
	}

	/// <summary>The weight up to which loose things don't stop him, kilograms as the engine counts them: a wooden crate has 370.</summary>
	const float Light = 400;
	/// <summary>How long such a thing has to get out of his way before it counts as stuck, seconds.</summary>
	const float Patience = 0.06f;
	/// <summary>How long he remembers what he has touched.</summary>
	const float Lately = 0.3f;
	readonly Dictionary<PhysicsBody, (float First, float Last)> knocked = new();

	/// <summary>
	/// Loose things that aren't too heavy don't stop him: he knocks them away and runs on. Not what he stands on, unless he has
	/// only just kicked it, nor what can't get away, such as a box against a wall. Estimated: the game has few such things and
	/// its rule isn't known.
	/// </summary>
	bool GivesWay( in SceneTraceResult hit )
	{
		if ( hit.Body is not { BodyType: PhysicsBodyType.Dynamic } body || body.Mass > Light ) return false;
		bool known = knocked.TryGetValue( body, out var times ) && Time.Now - times.Last < Lately;
		if ( MathF.Abs( hit.Normal.z ) > 0.7f && !known ) return false;
		if ( !known ) times.First = Time.Now;
		knocked[body] = (times.First, Time.Now);
		var way = owner.Speed;
		// Behind him it is out of his way already.
		return Time.Now - times.First < Patience || Vector3.Dot( body.MassCenter - owner.Middle, way ) < 0 || Vector3.Dot( body.Velocity, way ) > 0.5f * way.LengthSquared;
	}

	SurfaceHit Describe( SceneTraceResult trace )
	{
		var hit = new SurfaceHit
		{
			Fraction = trace.Fraction,
			Point = MotionSpace.Metres( trace.HitPosition ),
			Normal = MotionSpace.Axes( trace.Normal ),
		};
		// The game's own stages have a ramp where one sees steps.
		if ( StageSurfaces.Read( trace, out var surface ) ) hit.Flags = (GroundFlags)(surface.Value & 0xFFFFFF);
		else if ( trace.Normal.z is > 0.05f and < 0.98f ) hit.Rim = Rim( trace );
		if ( trace.Collider.IsValid() ) hit.Velocity = MotionSpace.Metres( trace.Collider.GetVelocityAtPoint( trace.HitPosition ) );
		// The top of something that rolls away under him is twice as fast as the thing itself.
		if ( trace.Body is { BodyType: PhysicsBodyType.Dynamic } loose ) hit.Velocity = MotionSpace.Metres( loose.Velocity + Vector3.Cross( Vector3.Up * loose.AngularVelocity.z, trace.HitPosition - loose.MassCenter ) );
		return hit;
	}

	/// <summary>
	/// A ball meets the edge of a step at a slant, as if it were a slope. When there is level ground right behind the edge, its
	/// direction is what counts; on a real slope this finds the slope itself.
	/// </summary>
	N.Vector3 Rim( SceneTraceResult trace )
	{
		var over = trace.HitPosition - trace.Normal.WithZ( 0 ).Normal * 0.5f;
		var top = Line( over + Vector3.Up * 4, over - Vector3.Up ).Run();
		return top.Hit && !top.StartedSolid && top.Normal.z > 0.7f && top.HitPosition.z < trace.HitPosition.z + 1 ? MotionSpace.Axes( top.Normal ) : default;
	}

	public bool Overlap( N.Vector3 centre, float radius, out SurfaceHit hit )
	{
		hit = default;
		var at = MotionSpace.Units( centre );
		float size = radius * He2Space.Scale;
		var trace = Run( Ball( size, at, at + Vector3.Up * 0.01f ) );
		if ( !trace.StartedSolid || !trace.Collider.IsValid() ) return false;
		var near = trace.Collider.FindClosestPoint( at );
		float far = near.Distance( at );
		// Nothing to go by when the middle itself is inside.
		if ( far < 0.01f || far >= size ) return false;
		hit = new SurfaceHit { Point = MotionSpace.Metres( near ), Normal = MotionSpace.Axes( (at - near) / far ), Depth = (size - far) / He2Space.Scale };
		var drive = trace.Collider.GetVelocityAtPoint( near ).WithZ( 0 );
		if ( drive.Length < He2Space.Scale ) drive = at - trace.Collider.GetWorldBounds().Center;
		hit.Drive = MotionSpace.Axes( drive );
		return true;
	}

	/// <summary>Whether his middle has room somewhere, loose things aside. Out of what only his edge is in, he gets by himself.</summary>
	public bool Fits( Vector3 middle ) => !Ball( ShadowMotion.Radius * 0.5f * He2Space.Scale, middle, middle ).IgnoreDynamic().Run().StartedSolid;

	/// <summary>What he stands on.</summary>
	public CollisionMaterial Material( N.Vector3 normal )
	{
		var down = -MotionSpace.Direction( normal );
		var trace = Line( owner.Middle, owner.Middle + down * 0.8f * He2Space.Scale ).Run();
		return StageSurfaces.Read( trace, out var surface ) ? surface.Material : CollisionMaterial.None;
	}

	/// <summary>Gives loose things he ran into a push, as his body would.</summary>
	public void Push()
	{
		foreach ( var (body, (point, normal)) in met )
		{
			if ( !body.IsValid() ) continue;
			float into = -Vector3.Dot( owner.Speed - body.GetVelocityAtPoint( point ), normal );
			// Standing on something isn't pushing it.
			if ( into > 1 && MathF.Abs( normal.z ) < 0.7f ) body.ApplyImpulseAt( point, -normal * into * (body.Mass > Light ? MathF.Min( body.Mass, owner.Controller.BodyMass ) : body.Mass) );
		}
		met.Clear();
		foreach ( var (body, (_, last)) in knocked )
			if ( !body.IsValid() || Time.Now - last > Lately ) knocked.Remove( body );
	}

	// ---------------------------------------------------------------- rails

	public RidePath Line( StagePath path )
	{
		if ( !path.IsValid() ) return null;
		if ( !lines.TryGetValue( path, out var line ) ) lines[path] = line = new RidePath( path );
		return line;
	}

	public IMotionPath Rail( N.Vector3 position, float reach, out float distance )
	{
		distance = 0;
		var at = MotionSpace.Units( position );
		float best = reach * He2Space.Scale;
		RidePath nearest = null;
		foreach ( var path in owner.Scene.GetAllComponents<StagePath>() )
		{
			if ( path.Kind != StagePathKind.Grind || !path.Nearest( at, best, out float along ) ) continue;
			best = path.At( along ).Position.Distance( at );
			distance = along / He2Space.Scale;
			nearest = Line( path );
		}
		return nearest;
	}

	// ---------------------------------------------------------------- targets

	public void Targets( N.Vector3 position, float reach, List<MotionTarget> targets )
	{
		var at = MotionSpace.Units( position );
		float far = reach * He2Space.Scale;
		found.Clear();
		foreach ( var target in owner.Scene.GetAll<IHomingTarget>() )
			if ( target.GameObject.IsValid() && target.CanBeTargeted && target.HomingPoint.Distance( at ) <= far )
				found.Add( (target, null) );
		foreach ( var plain in owner.Scene.GetAll<Component.IDamageable>() )
			if ( plain is Component { Active: true } thing && CanHarm( thing ) && thing.WorldPosition.Distance( at ) <= far + 200 && !found.Exists( f => f.Aimed?.GameObject == thing.GameObject ) )
				found.Add( (null, thing) );
		foreach ( var (aimed, plain) in found )
			targets.Add( new MotionTarget
			{
				Id = (object)aimed ?? plain,
				Position = MotionSpace.Metres( aimed?.HomingPoint ?? plain.GameObject.GetBounds().Center ),
				TakesOver = aimed?.Bounce == HomingBounce.None,
				Weak = aimed?.Bounce == HomingBounce.Weak,
			} );
	}

	/// <summary>The object of something to aim for. Its body is everything solid in it.</summary>
	static GameObject Aimed( in MotionTarget target ) => (target.Id as IHomingTarget)?.GameObject ?? (target.Id as Component)?.GameObject;

	public bool Hides( N.Vector3 from, in MotionTarget target )
	{
		var trace = Ball( 0.1f * He2Space.Scale, MotionSpace.Units( from ), MotionSpace.Units( target.Position ) );
		var hit = Run( Aimed( target ) is { } thing && thing.IsValid() ? trace.IgnoreGameObjectHierarchy( thing ) : trace );
		float far = N.Vector3.Distance( from, target.Position );
		// What is close to it belongs to it: a spring is set into the ground.
		return hit.Hit && !hit.StartedSolid && hit.Fraction * far < far - 1;
	}

	public bool InPicture( N.Vector3 position )
	{
		if ( owner.Scene.Camera is not { } camera || !camera.IsValid() ) return true;
		var at = camera.PointToScreenNormal( MotionSpace.Units( position ), out bool behind );
		return !behind && at.x is >= 0 and <= 1 && at.y is >= 0 and <= 1;
	}

	public bool Touches( N.Vector3 centre, float radius, in MotionTarget target )
	{
		if ( Aimed( target ) is not { } thing || !thing.IsValid() ) return false;
		foreach ( var part in owner.Scene.FindInPhysics( new Sphere( MotionSpace.Units( centre ), radius * He2Space.Scale ) ) )
			if ( part == thing || thing.IsDescendant( part ) ) return true;
		return false;
	}

	/// <summary>Things that only take damage: living beings and what can break, but not himself or loose scraps.</summary>
	public bool CanHarm( Component thing )
	{
		if ( thing.GameObject.Root == owner.GameObject.Root || thing.GetComponent<StageDebris>().IsValid() ) return false;
		return thing is not Prop prop || prop.Health > 0;
	}
}

/// <summary>The line through the middle of a box of the stage, along its depth. It goes on beyond the box.</summary>
sealed class BoxLine( StageObject box ) : IMotionPath
{
	readonly N.Vector3 middle = MotionSpace.Metres( box.WorldPosition ), way = MotionSpace.Axes( box.WorldRotation.Forward ), up = MotionSpace.Axes( box.WorldRotation.Up );

	public float Length => float.MaxValue;
	public bool Closed => false;
	public PathPlace At( float distance ) => new( middle + way * distance, way, up );
	public float Nearest( N.Vector3 position ) => N.Vector3.Dot( position - middle, way );
}

/// <summary>A path of the stage in the game's axes and metres.</summary>
sealed class RidePath( StagePath path ) : IMotionPath
{
	public StagePath Path => path;
	public float Length => path.IsValid() ? path.Length / He2Space.Scale : 0;
	public bool Closed => path.IsValid() && path.Closed;

	float last;

	public PathPlace At( float distance )
	{
		if ( !path.IsValid() ) return new( default, N.Vector3.UnitZ, N.Vector3.UnitY );
		var at = path.At( distance * He2Space.Scale );
		return new( MotionSpace.Metres( at.Position ), MotionSpace.Axes( at.Forward ), MotionSpace.Axes( at.Up ) );
	}

	public float Nearest( N.Vector3 position )
	{
		if ( path.IsValid() && path.Nearest( MotionSpace.Units( position ), 1e6f, out float distance ) ) last = distance / He2Space.Scale;
		return last;
	}
}
