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

	SceneTrace Ball( float radius, Vector3 from, Vector3 to ) => owner.Scene.Trace.Sphere( radius, from, to )
		.IgnoreGameObjectHierarchy( owner.GameObject ).WithCollisionRules( owner.Tags );

	public bool Sweep( N.Vector3 from, N.Vector3 to, float radius, out SurfaceHit hit )
	{
		var (a, b) = (MotionSpace.Units( from ), MotionSpace.Units( to ));
		float size = radius * He2Space.Scale;
		var trace = Ball( size, a, b ).Run();
		// A ball that starts in something can still be stopped by the rest: a smaller one, or in the end a line, gets out.
		if ( trace.StartedSolid ) trace = Ball( size * 0.8f, a, b ).Run();
		if ( trace.StartedSolid ) trace = owner.Scene.Trace.Ray( a, b ).IgnoreGameObjectHierarchy( owner.GameObject ).WithCollisionRules( owner.Tags ).Run();
		hit = default;
		if ( !trace.Hit || trace.StartedSolid ) return false;
		hit = Describe( trace );
		if ( trace.Body is { BodyType: PhysicsBodyType.Dynamic } loose ) met.TryAdd( loose, (trace.HitPosition, trace.Normal) );
		return true;
	}

	static SurfaceHit Describe( SceneTraceResult trace )
	{
		var hit = new SurfaceHit
		{
			Fraction = trace.Fraction,
			Point = MotionSpace.Metres( trace.HitPosition ),
			Normal = MotionSpace.Axes( trace.Normal ),
		};
		if ( StageSurfaces.Read( trace, out var surface ) ) hit.Flags = (GroundFlags)(surface.Value & 0xFFFFFF);
		if ( trace.Collider.IsValid() ) hit.Velocity = MotionSpace.Metres( trace.Collider.GetVelocityAtPoint( trace.HitPosition ) );
		return hit;
	}

	public bool Overlap( N.Vector3 centre, float radius, out SurfaceHit hit )
	{
		hit = default;
		var at = MotionSpace.Units( centre );
		float size = radius * He2Space.Scale;
		var trace = Ball( size, at, at + Vector3.Up * 0.01f ).Run();
		if ( !trace.StartedSolid || !trace.Collider.IsValid() ) return false;
		var near = trace.Collider.FindClosestPoint( at );
		float far = near.Distance( at );
		// Nothing to go by when the middle itself is inside.
		if ( far < 0.01f || far >= size ) return false;
		hit = new SurfaceHit { Point = MotionSpace.Metres( near ), Normal = MotionSpace.Axes( (at - near) / far ), Depth = (size - far) / He2Space.Scale };
		return true;
	}

	/// <summary>What he stands on.</summary>
	public CollisionMaterial Material( N.Vector3 normal )
	{
		var down = -MotionSpace.Direction( normal );
		var trace = owner.Scene.Trace.Ray( owner.Middle, owner.Middle + down * 0.8f * He2Space.Scale ).IgnoreGameObjectHierarchy( owner.GameObject ).WithCollisionRules( owner.Tags ).Run();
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
			if ( into > 1 && MathF.Abs( normal.z ) < 0.7f ) body.ApplyImpulseAt( point, -normal * into * MathF.Min( body.Mass, owner.Controller.BodyMass ) );
		}
		met.Clear();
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

	/// <summary>Things that only take damage: living beings and what can break, but not himself or loose scraps.</summary>
	public bool CanHarm( Component thing )
	{
		if ( thing.GameObject.Root == owner.GameObject.Root || thing.GetComponent<StageDebris>().IsValid() ) return false;
		return thing is not Prop prop || prop.Health > 0;
	}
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
