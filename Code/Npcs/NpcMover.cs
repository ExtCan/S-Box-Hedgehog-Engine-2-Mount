using System;

namespace HedgehogEngine2;

/// <summary>
/// Moves an NPC through the world as an upright capsule: over steps and slopes, along walls, down when there is no ground.
/// It needs no navigation mesh, but goes around things with one. It costs nothing while the NPC stands still.
/// </summary>
sealed class NpcMover( Component owner, float radius, float height )
{
	const float M = He2Space.Scale;

	/// <summary>Stays in the air by itself.</summary>
	public bool Flies { get; set; }

	/// <summary>Stops in front of an abyss instead of walking into it.</summary>
	public bool MindsEdges { get; set; } = true;

	/// <summary>Pull on it while it falls, units per second squared.</summary>
	public float Gravity { get; init; }

	/// <summary>Speed of falling at most, units per second.</summary>
	public float FallSpeed { get; set; } = 60 * M;

	public Vector3 Velocity { get; private set; }
	public bool OnGround { get; private set; }

	/// <summary>What stopped it in the last step, or null.</summary>
	public GameObject Blocked { get; private set; }
	public Vector3 BlockedNormal { get; private set; }

	/// <summary>The last step ended at an edge.</summary>
	public bool AtEdge { get; private set; }

	float fall;
	float? steady;
	TimeSince stuck;
	TimeUntil look;
	List<Vector3> way;
	Vector3 wayTo;
	TimeUntil newWay;

	float Step => MathF.Min( radius * 0.8f, 0.45f * M );

	SceneTrace Trace( Vector3 from, Vector3 to )
	{
		// A little thinner than the body, so that walls it stands against don't hold it.
		float r = radius * 0.9f;
		return owner.Scene.Trace.Capsule( new Capsule( Vector3.Up * r, Vector3.Up * MathF.Max( height - r, r + 0.1f ), r ), from, to )
			.IgnoreGameObjectHierarchy( owner.GameObject ).WithoutTags( "trigger", "debris", "ragdoll" );
	}

	/// <summary>Moves for one frame. <paramref name="wish"/> in units per second; walking leaves its height out.</summary>
	public void Move( Vector3 wish )
	{
		float dt = Time.Delta;
		if ( dt <= 0 ) return;
		Blocked = null;
		AtEdge = false;
		if ( Flies )
		{
			Velocity = Slide( owner.WorldPosition, wish, dt );
			return;
		}

		wish = wish.WithZ( 0 );
		if ( OnGround && wish.IsNearZeroLength && !look )
		{
			Velocity = 0;
			return;
		}
		look = 0.4f + Game.Random.Float( 0.2f );

		var at = owner.WorldPosition;
		if ( OnGround && !wish.IsNearZeroLength )
		{
			if ( MindsEdges && !HasGround( at + wish.Normal * (radius + wish.Length * dt) ) )
			{
				AtEdge = true;
				wish = 0;
			}
			else
			{
				// Over a step: lifted first, set down again below.
				var up = Trace( at, at + Vector3.Up * Step ).Run();
				if ( !up.StartedSolid ) owner.WorldPosition = up.EndPosition;
			}
		}
		Velocity = wish.IsNearZeroLength ? 0 : Slide( owner.WorldPosition, wish, dt );

		at = owner.WorldPosition;
		fall = OnGround ? 0 : MathF.Min( steady ?? FallSpeed, fall + Gravity * dt );
		var down = Trace( at, at + Vector3.Down * (OnGround ? Step * 2 + 1 : fall * dt + 0.5f) ).Run();
		bool lands = down.Hit && !down.StartedSolid && down.Normal.z > 0.6f;
		if ( down.StartedSolid )
		{
			// Touching or a little inside the ground, as when it was just put there: out of it, if there is room above.
			var from = at + Vector3.Up * Step;
			var free = Trace( from, at ).Run();
			if ( !free.StartedSolid ) owner.WorldPosition = free.EndPosition + Vector3.Up * 0.1f;
			lands = true;
		}
		else if ( lands ) owner.WorldPosition = down.EndPosition + Vector3.Up * 0.1f; // clear of the ground, or the next step starts inside it
		else if ( !OnGround )
		{
			owner.WorldPosition = down.EndPosition;
			if ( down.Hit )
			{
				// Too steep to stand on: down along it.
				var from = down.EndPosition + down.Normal * 0.2f;
				var along = Trace( from, from + Vector3.VectorPlaneProject( Vector3.Down * fall * dt, down.Normal ) ).Run();
				if ( !along.StartedSolid ) owner.WorldPosition = along.EndPosition;
			}
			// Caught between two steep sides it gets no further: after a moment that is as good as standing.
			if ( at.z - owner.WorldPosition.z < 0.3f ) lands = stuck > 0.5f;
			else stuck = 0;
		}
		else owner.WorldPosition = at + Vector3.Down * Step;
		OnGround = lands;
		if ( OnGround ) (steady, stuck) = (null, 0);
		else Velocity = Velocity.WithZ( -fall );
	}

	/// <summary>
	/// Falls from now on, starting at a given speed. With <paramref name="even"/> it gets no faster until it lands, as those
	/// who drop into the scene do.
	/// </summary>
	public void Drop( float speed, bool even = false ) { (fall, steady, OnGround, stuck) = (speed, even ? speed : null, false, 0); }

	Vector3 Slide( Vector3 from, Vector3 velocity, float dt )
	{
		var hit = Trace( from, from + velocity * dt ).Run();
		if ( hit.StartedSolid )
		{
			// Inside something, a player for instance: only further out.
			var out_ = (from - hit.HitPosition).WithZ( Flies ? 1 : 0 ).Normal;
			if ( hit.GameObject.IsValid() ) Blocked = hit.GameObject;
			if ( Vector3.Dot( out_, velocity ) >= 0 || !Blocked.IsValid() ) owner.WorldPosition = from + velocity * dt;
			return velocity;
		}
		owner.WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return velocity;
		if ( !Flies && hit.Normal.z > 0.6f )
		{
			// A slope: along it.
			var along = Vector3.VectorPlaneProject( velocity, hit.Normal ).Normal * velocity.Length;
			owner.WorldPosition = Trace( hit.EndPosition, hit.EndPosition + along * dt * (1 - hit.Fraction) ).Run().EndPosition;
			return along;
		}
		(Blocked, BlockedNormal) = (hit.GameObject, hit.Normal);
		var rest = velocity - hit.Normal * Vector3.Dot( velocity, hit.Normal );
		if ( !Flies ) rest = rest.WithZ( 0 );
		var second = Trace( hit.EndPosition, hit.EndPosition + rest * dt * (1 - hit.Fraction) ).Run();
		if ( !second.StartedSolid ) owner.WorldPosition = second.EndPosition;
		return rest;
	}

	/// <summary>True when there is something to stand on below a place, not deeper than a metre.</summary>
	public bool HasGround( Vector3 at ) =>
		owner.Scene.Trace.Ray( at + Vector3.Up * Step, at + Vector3.Down * M ).IgnoreGameObjectHierarchy( owner.GameObject ).WithoutTags( "trigger", "debris", "ragdoll", "player", "npc" ).Run().Hit;

	/// <summary>Which way to go to get somewhere: straight, or along the navigation mesh when something is between.</summary>
	public Vector3 Towards( Vector3 goal )
	{
		var at = owner.WorldPosition;
		var mesh = owner.Scene.NavMesh;
		if ( Flies || mesh is not { IsEnabled: true } ) return Flat( goal - at );
		if ( newWay || wayTo.DistanceSquared( goal ) > M * M * 4 )
		{
			newWay = 0.5f + Game.Random.Float( 0.2f );
			wayTo = goal;
			var line = Trace( at + Vector3.Up * Step, goal + Vector3.Up * Step ).WithoutTags( "trigger", "debris", "ragdoll", "player", "npc" ).Run();
			way = line.Hit ? mesh.CalculatePath( new() { Start = at, Target = goal } ).Points?.Select( p => p.Position ).ToList() : null;
		}
		while ( way is { Count: > 0 } && (way[0] - at).WithZ( 0 ).Length < radius + 8 ) way.RemoveAt( 0 );
		return Flat( (way is { Count: > 0 } ? way[0] : goal) - at );
	}

	Vector3 Flat( Vector3 v ) => (Flies ? v : v.WithZ( 0 )).Normal;
}
