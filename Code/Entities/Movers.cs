using System;

namespace HedgehogEngine2;

/// <summary>
/// Moves an object of the stage as its settings say: to a point and back, round and round, or along a path. Whoever stands
/// on it is carried, because its colliders move with it.
/// </summary>
[Title( "Mover" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "open_with" )]
public sealed class MoverGimmick : StageGimmick
{
	// Floors that keep their own time finish their way before they rest; those on the stage's clock know where they belong.
	internal override bool Busy => started && !P.Is( Prefix + "timeType", "TIME_GLOBAL" ) && P.Is( Prefix + "patrolType", "PATROL_ONEWAY" ) && !arrived;
	bool arrived;

	/// <summary>Start of the names of the settings, for classes that keep them in a group.</summary>
	[Property] public string Prefix { get; set; } = "";

	Vector3 home, offset;
	StagePath path;
	float startAt, length, startDistance;
	bool started, told;
	Vector3 axis;
	Rotation facing;
	float angle;

	protected override void Begin()
	{
		home = WorldPosition;
		facing = WorldRotation;
		var around = P.Vector( Prefix + "rotAxis" );
		axis = Direction( around.X, around.Y, around.Z ).Normal;
		bool waits = P.Flag( Prefix + "eventDriven" ) || P.Is( Prefix + "eventDriven", "EVENT_NO_MOVE" );
		started = !waits;
		// Objects on "global" time stay in step with each other whenever they appear.
		startAt = P.Is( Prefix + "timeType", "TIME_GLOBAL" ) && !waits ? 0 : Time.Now;

		if ( P.Text( Prefix + "moveType" ).EndsWith( "PATH" ) )
		{
			path = StagePath.Find( Scene, P.Text( Prefix + "pathName" ) );
			if ( path.IsValid() )
			{
				length = path.Length;
				// Where it is placed along a closed way is where it begins. Some of Sonic Frontiers' are a good deal above theirs.
				if ( !path.Nearest( home, 5 * M, out startDistance ) && Mount?.Game == He2Game.Frontiers ) path.Nearest( home, 100 * M, out startDistance );
			}
		}
		else
		{
			var to = P.Vector( Prefix + "moveVector" ) + P.Vector( Prefix + "twoPointOffset" ) + P.Vector( Prefix + "destOffset" );
			offset = Direction( to.X, to.Y, to.Z ) * M;
			length = offset.Length;
		}
	}

	public override void Signal( StageSignal signal )
	{
		told = signal == StageSignal.On;
		if ( signal == StageSignal.On && !started )
		{
			started = true;
			startAt = Time.Now;
		}
		else if ( signal != StageSignal.On ) started = false;
	}

	protected override void OnFixedUpdate()
	{
		// Some turn all the time, some faster or only once they were told to.
		float turn = P.Number( Prefix + "rotSpeed" ), after = P.Number( Prefix + "rotSpeedEvent" );
		if ( told && after != 0 ) turn = after;
		if ( turn != 0 && axis != default ) WorldRotation = Rotation.FromAxis( axis, angle = (angle + turn * Time.Delta) % 360 ) * facing;

		float speed = P.Number( Prefix + "speed", P.Number( Prefix + "moveSpeed" ) ) * M;
		if ( !started || length < 1 || speed <= 0 ) return;
		arrived = (Time.Now - startAt) * speed >= length;
		float at = Along( Time.Now - startAt + P.Number( Prefix + "phase" ), speed );
		if ( path.IsValid() )
		{
			var place = path.At( path.Closed ? startDistance + at : at );
			WorldPosition = place.Position;
			if ( P.Flag( Prefix + "isSyncRot" ) ) WorldRotation = place.Rotation;
		}
		else WorldPosition = home + offset * (at / length);
	}

	/// <summary>How far along the way it is after some time, with the pauses at the ends.</summary>
	float Along( float time, float speed )
	{
		float travel = length / speed, wait = P.Number( Prefix + "waitTime" );
		bool back = P.Flag( Prefix + "isReverse" );
		float part;
		switch ( P.Text( Prefix + "patrolType" ) )
		{
			case "PATROL_ONEWAY":
				part = (time / travel).Clamp( 0, 1 );
				break;
			case "PATROL_LOOP":
				part = (time % (travel + wait) / travel).Clamp( 0, 1 );
				break;
			default:
			{
				float t = time % (2 * (travel + wait));
				part = t < travel + wait ? (t / travel).Clamp( 0, 1 ) : 1 - ((t - travel - wait) / travel).Clamp( 0, 1 );
				break;
			}
		}
		if ( P.Flag( Prefix + "isSmoothMove" ) ) part = part * part * (3 - 2 * part);
		return (back ? 1 - part : part) * length;
	}
}

/// <summary>A floor that falls a while after someone stepped on it, and comes back if it is meant to.</summary>
[Title( "Falling Platform" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "south" )]
public sealed class FallingGimmick : StageGimmick, Component.ICollisionListener
{
	float fallAt = float.PositiveInfinity, speed;
	Vector3 home;
	bool gone;
	CuePlayback rattle;

	internal override bool Busy => !float.IsPositiveInfinity( fallAt );

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( StageActor.Of( collision.Other.GameObject ) is { } who ) Touched( who );
	}

	protected override void Stood( IStageActor who ) => Touched( who );

	protected override void Touched( IStageActor who )
	{
		if ( P.Flag( "isFall" ) && float.IsPositiveInfinity( fallAt ) )
		{
			Shake();
			fallAt = Time.Now + P.Number( "waitFallTime" );
		}
	}

	void Shake()
	{
		home = WorldPosition;
		rattle?.Stop();
		rattle = StageSounds.Loop( GameObject, "obj_normal_floor_shake" );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		rattle?.Stop();
		rattle = null;
	}

	/// <summary>Finish makes it fall at once.</summary>
	public override void Signal( StageSignal signal )
	{
		if ( signal != StageSignal.Finish || !float.IsPositiveInfinity( fallAt ) ) return;
		Shake();
		fallAt = Time.Now;
	}

	protected override void OnFixedUpdate()
	{
		if ( Time.Now < fallAt ) return;
		rattle?.Stop();
		rattle = null;
		var mover = GetComponent<MoverGimmick>( true );
		if ( !gone )
		{
			if ( mover.IsValid() ) mover.Enabled = false;
			speed += Rules.Gravity * Time.Delta;
			WorldPosition += Vector3.Down * speed * Time.Delta;
			// Out of sight after five seconds of falling, some three hundred metres.
			if ( Time.Now < fallAt + 5 ) return;
			gone = true;
			Show( false );
		}
		// Floors that say nothing about coming back stay away until the stage starts again.
		if ( !P.Flag( "doesRespawn" ) || Time.Now < fallAt + P.Number( "respawnTime" ) ) return;
		(gone, speed, fallAt) = (false, 0, float.PositiveInfinity);
		WorldPosition = home;
		if ( mover.IsValid() ) mover.Enabled = true;
		Show( true );
		Sound( "obj_normal_floor_appear" );
	}
}

/// <summary>
/// A thin floor one can jump through from below and stand on. This engine's shapes are solid from every side, so the floor
/// is there only for someone above it: it lets go while a player near it is lower than its top.
/// </summary>
[Title( "One-way Platform" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "layers" )]
public sealed class OneWayGimmick : StageGimmick
{
	Collider[] shapes;
	BBox size;
	bool open;

	protected override void Begin()
	{
		shapes = GetComponentsInChildren<Collider>( true ).Where( c => !c.IsTrigger ).ToArray();
		size = shapes.OfType<ModelCollider>().Select( c => c.LocalBounds ).FirstOrDefault();
	}

	protected override void OnFixedUpdate()
	{
		if ( shapes is null || size.Size.IsNearZeroLength ) return;
		bool below = false, above = false;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var character = player.GetComponent<PlayableCharacter>();
			var at = WorldTransform.PointToLocal( character.IsValid() ? character.Feet : player.WorldPosition );
			if ( !size.Grow( 3 * M ).Contains( at ) ) continue;
			// A hand's width of doubt, because feet sink in a little when someone lands.
			if ( at.z < size.Maxs.z - 0.15f * M ) below = true;
			else above = true;
		}
		// With one player on it and one below, it holds.
		bool wanted = below && !above;
		if ( wanted == open ) return;
		open = wanted;
		foreach ( var shape in shapes ) if ( shape.IsValid() ) shape.Enabled = !open;
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		open = false;
		foreach ( var shape in shapes ?? [] ) if ( shape.IsValid() ) shape.Enabled = true;
	}
}

/// <summary>Pillars that push out and draw back, with times of their own for each way.</summary>
[Title( "Moving Pillar" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "open_with" )]
public sealed class PillarGimmick : StageGimmick
{
	Vector3 home, offset;
	float startAt;
	bool started;

	protected override void Begin()
	{
		home = WorldPosition;
		var to = P.Vector( "moveVector" );
		offset = Direction( to.X, to.Y, to.Z ) * M;
		started = !P.Flag( "eventDriven" );
		startAt = P.Is( "timeType", "TIME_GLOBAL" ) && started ? 0 : Time.Now;
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On && !started ) (started, startAt) = (true, Time.Now);
		else if ( signal != StageSignal.On ) started = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !started ) return;
		float there = MathF.Max( P.Number( "moveTime" ), 0.01f ), stay = P.Number( "waitTime" ), back = MathF.Max( P.Number( "moveTimeBackward" ), 0.01f ), rest = P.Number( "waitTimeBackward" );
		float t = (Time.Now - startAt + P.Number( "phase" )) % (there + stay + back + rest);
		float part = t < there ? t / there : t < there + stay ? 1 : t < there + stay + back ? 1 - (t - there - stay) / back : 0;
		if ( P.Is( "initState", "BACKWARD" ) ) part = 1 - part;
		WorldPosition = home + offset * part;
	}
}

/// <summary>
/// Something a generator puts out: it floats along its direction for its time and starts over, or stays where it is when
/// it has no speed. Whoever touches it may set off what the designers connected.
/// </summary>
[Title( "Generated Object" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "all_inclusive" )]
public sealed class GeneratedGimmick : StageGimmick
{
	Vector3 home, step;
	float from, lasts, again;
	bool stepped;

	protected override void Begin()
	{
		home = WorldPosition;
		var way = P.Vector( "moveDirection" );
		float speed = P.Number( "moveSpeed" );
		step = speed > 0 ? Direction( way.X, way.Y, way.Z ).Normal * speed * M : default;
		lasts = P.Number( "activeTime" );
		// Without a time to come back it goes only once.
		again = MathF.Max( P.Number( "spawnInterval" ), MathF.Max( P.Number( "respawnTime" ), 0 ) );
		from = Time.Now + P.Number( "spawnDelay" );
	}

	protected override void Stood( IStageActor who )
	{
		if ( stepped ) return;
		stepped = true;
		Fire( "touchActions" );
	}

	protected override void OnFixedUpdate()
	{
		if ( step == default || lasts <= 0 ) return;
		float t = Time.Now - from;
		if ( t > lasts && again > 0 && t > MathF.Max( again, lasts ) )
		{
			from = Time.Now;
			t = 0;
		}
		WorldPosition = home + step * Math.Clamp( t, 0, lasts );
	}
}
