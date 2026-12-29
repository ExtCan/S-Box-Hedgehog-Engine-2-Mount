using System;

namespace HedgehogEngine2;

/// <summary>A throw by a spring, dash ring, jump board... Units and seconds.</summary>
public struct StageLaunch
{
	public Vector3 Velocity;
	/// <summary>Where the flight starts, for objects that catch whoever touches them first.</summary>
	public Vector3? From;
	/// <summary>Seconds without control.</summary>
	public float NoControl;
	/// <summary>The velocity stays as it is over this distance or time (whichever lasts longer), without gravity.</summary>
	public float KeepDistance, KeepTime;
	/// <summary>Thrown by a spring: he follows the arc of the throw at full speed until he has control again.</summary>
	public bool Route;
	/// <summary>Stays on the ground (dash panels).</summary>
	public bool Grounded;
	/// <summary>Pull of the arc in units per second squared; none given: that of springs. Characters use their own.</summary>
	public float? Pull;
}

/// <summary>What can be picked up in a stage.</summary>
public enum StageItem { Ring, Time, Gear, Bolt, Poster, Other }

/// <summary>
/// What stage objects do to those who touch them. A character with moves of its own implements this; everything else with a
/// Rigidbody gets a <see cref="StageActor"/> when it first touches an object.
/// </summary>
public interface IStageActor
{
	GameObject GameObject { get; }
	/// <summary>Velocity in units per second.</summary>
	Vector3 Velocity { get; }
	void Launch( StageLaunch launch );
	/// <summary>Attaches to a path at a distance from its start and moves along it (negative speed: backwards). A rail is left by jumping, any path at its end.</summary>
	void Ride( StagePath path, float distance, float speed );
	/// <summary>
	/// Hangs by the hands from something that carries them, for as long as this is called every tick. <paramref name="pose"/> is
	/// the game's name for how. False for those who have no hands for it.
	/// </summary>
	bool Hang( IHandhold from, Vector3 velocity, string pose ) => false;
	/// <summary>True while on a path.</summary>
	bool Riding { get; }
	/// <summary>The rail they grind on, or null.</summary>
	StagePath Rail { get; }
	void Collect( StageItem item, int amount );
	/// <summary>Returns false if the hit didn't count.</summary>
	bool Damage( GameObject source );
	/// <summary>Out of the stage: back to the last checkpoint.</summary>
	void Fall();
	/// <summary>Remembers where to come back to.</summary>
	void Checkpoint( Transform place );
	/// <summary>Where a fall leads instead, as long as they are in a part of the stage with a place of its own; null ends that.</summary>
	void FallsLead( Transform? place ) { }

	/// <summary>
	/// Runs by itself along a path from here on, at least at <paramref name="speed"/> units per second and within
	/// <paramref name="width"/> units to its sides; null ends it. False for those who can't.
	/// </summary>
	bool Autorun( StagePath path, float speed, float width ) => false;

	/// <summary>Turns the character along a path while it lasts, so that a bend doesn't have to be steered by hand; null ends it.</summary>
	void Assist( StagePath path ) { }

	/// <summary>Switches one of the character's own moves (the game's name for it) on or off here.</summary>
	void Allow( string move, bool allowed ) { }

	/// <summary>The person who plays it pressed jump or attack just now. Things and other people's players never do.</summary>
	bool WantsJump => GameObject.GetComponent<PlayerController>() is { IsProxy: false } && Input.Pressed( "Jump" );
	bool WantsAttack => GameObject.GetComponent<PlayerController>() is { IsProxy: false } && Input.Pressed( "attack1" );

	/// <summary>Whether rings and other pickups go to them: to players and characters of the game, not to loose props.</summary>
	bool Collects => this is not StageActor || GameObject.GetComponent<PlayerController>().IsValid();
}

/// <summary>Something one hangs from by the hands while it carries one along.</summary>
public interface IHandhold
{
	/// <summary>Where the hand goes at this moment, and which way whoever hangs there looks.</summary>
	Transform Grip { get; }

	/// <summary>Whether whoever it carries is gone: removed, or put elsewhere, as at a new start. Nothing it does itself takes them this far from it.</summary>
	bool HasLost( IStageActor who ) => who?.GameObject.IsValid() != true || who.GameObject.WorldPosition.Distance( Grip.Position ) > 6 * He2Space.Scale + who.Velocity.Length * Time.Delta;

	/// <summary>Takes somebody along for this tick: a character in his pose for it, everybody else right below it.</summary>
	void Carry( IStageActor who, Vector3 velocity, string pose )
	{
		if ( who.Hang( this, velocity, pose ) ) return;
		float tall = who.GameObject.GetComponent<PlayerController>() is { } player ? player.BodyHeight : 0;
		who.Launch( new StageLaunch { Velocity = velocity, From = Grip.Position - Vector3.Up * tall, NoControl = 0.1f, KeepTime = 0.1f } );
	}
}

/// <summary>Lets stage objects act on an ordinary player, NPC or prop by moving its Rigidbody.</summary>
[Title( "Stage Actor" ), Group( "Hedgehog Engine 2" ), Icon( "directions_run" )]
public sealed class StageActor : Component, IStageActor, Component.ICollisionListener
{
	/// <summary>Rings carried. They take the damage as long as there are any.</summary>
	[Property] public int Rings { get; set; }

	/// <summary>Damage of a hit without rings. In the game that is the end; this empties the health of a usual player.</summary>
	[Property] public float HitDamage { get; set; } = 100;

	enum Phase { Free, Keep, Fly, Ride }

	Phase phase;
	PlayerController player;
	Rigidbody body;
	Vector3 velocity;
	Vector3 keptFrom;
	float keepDistance, keepUntil, controlAt, safeUntil, launchedAt, pull;
	bool controlTaken, grounded;
	(float Scale, float Damping)? before;
	StagePath path;
	float along, speed;
	Vector3 railOffset;
	Transform? home;
	/// <summary>Whether that place is a checkpoint they went past.</summary>
	bool passed;
	float controlAfter;
	/// <summary>Fell out of the stage; taken back at the next step.</summary>
	bool fallen;

	public bool Riding => phase == Phase.Ride;
	/// <summary>On a rail, not on the curve of a jump board.</summary>
	internal bool Grinding => Riding && path.IsValid() && path.Kind == StagePathKind.Grind;
	public StagePath Rail => Grinding ? path : null;
	public Vector3 Velocity => body.IsValid() ? body.Velocity : default;

	/// <summary>
	/// Whoever a collider belongs to: a character of the game, or a player, NPC or loose prop, which gets a
	/// <see cref="StageActor"/>. Null for the scenery, and for a spring or ring out of the menu.
	/// </summary>
	public static IStageActor Of( GameObject from )
	{
		if ( !from.IsValid() ) return null;
		if ( from.GetComponentInParent<IStageActor>() is { } known ) return known;
		var holder = from.GetComponentInParent<PlayerController>()?.GameObject ?? from.GetComponentInParent<Rigidbody>()?.GameObject;
		return holder.IsValid() && !holder.IsProxy && holder.GetComponent<StageDebris>() is null && holder.GetComponent<HeldThing>() is null ? holder.AddComponent<StageActor>() : null;
	}

	protected override void OnEnabled()
	{
		player = GetComponent<PlayerController>();
		body = player.IsValid() ? player.Body : GetComponent<Rigidbody>();
		home = WorldTransform;
		fallen = false;
	}

	protected override void OnDisabled() => Release();

	public void Launch( StageLaunch launch )
	{
		if ( !body.IsValid() ) return;
		Take( launch.NoControl );
		if ( launch.From is { } from ) Move( from );
		velocity = launch.Velocity;
		grounded = launch.Grounded;
		keptFrom = WorldPosition;
		keepDistance = launch.KeepDistance;
		keepUntil = Time.Now + launch.KeepTime;
		launchedAt = Time.Now;
		pull = launch.Pull ?? StageRules.LaunchGravity;
		phase = Phase.Keep;
		if ( !grounded ) player?.PreventGrounding( 0.2f );
		body.Velocity = velocity;
		if ( !grounded || player.IsValid() ) SetGravity( grounded ? null : 0 );
		if ( grounded || launch.KeepDistance > 0 || launch.KeepTime > 0 ) return;
		// An arc from the start.
		SetGravity( pull );
		phase = Phase.Fly;
	}

	public void Ride( StagePath path, float distance, float speed )
	{
		if ( !body.IsValid() || !path.IsValid() ) return;
		Take( float.PositiveInfinity );
		(this.path, along, this.speed) = (path, distance, speed);
		// The feet follow the rail, not the origin.
		railOffset = player.IsValid() ? default : Vector3.Up * MathF.Max( 0, WorldPosition.z - body.PhysicsBody.GetBounds().Mins.z );
		SetGravity( 0 );
		phase = Phase.Ride;
	}

	/// <summary>No control before this time, also after the end of the path that is ridden now.</summary>
	internal void Hold( float seconds ) => controlAfter = Time.Now + seconds;

	/// <summary>
	/// Pushes an ordinary player along; they can still steer to the sides. Whoever just stands there isn't run off with: some
	/// stages begin in the middle of it, and one comes in to look around first.
	/// </summary>
	public bool Autorun( StagePath path, float speed, float width )
	{
		if ( !player.IsValid() ) return false;
		(run, runSpeed, runWidth) = (path, speed, width);
		return !path.IsValid() || path.Nearest( WorldPosition, 50 * He2Space.Scale, out float at ) && OnTheWay( path.At( at ).Forward.WithZ( 0 ).Normal );
	}

	bool OnTheWay( Vector3 ahead ) => Vector3.Dot( player.WishVelocity, ahead ) > 1 || Vector3.Dot( body.Velocity, ahead ) > 2 * He2Space.Scale;

	StagePath run;
	float runSpeed, runWidth;

	void KeepRunning()
	{
		if ( !run.IsValid() || !run.Nearest( WorldPosition, 50 * He2Space.Scale, out float at ) ) return;
		var place = run.At( at );
		if ( !run.Closed && at >= run.Length - 1 )
		{
			run = null;
			return;
		}
		var ahead = place.Forward.WithZ( 0 ).Normal;
		if ( !OnTheWay( ahead ) ) return;
		var side = place.Rotation.Right.WithZ( 0 ).Normal;
		float off = Vector3.Dot( WorldPosition - place.Position, side ), push = Vector3.Dot( player.WishVelocity, side );
		if ( runWidth > 0 && MathF.Abs( off + push * 0.1f ) > runWidth ) push = -off;
		float pace = MathF.Max( runSpeed, Vector3.Dot( body.Velocity, ahead ) );
		body.Velocity = ahead * pace + side * push + Vector3.Up * body.Velocity.z;
	}

	public void Collect( StageItem item, int amount )
	{
		if ( item == StageItem.Ring ) Rings = Math.Clamp( Rings + amount, 0, StageRules.Of( GameObject ).MaxRings );
	}

	public bool Damage( GameObject source )
	{
		if ( Time.Now < safeUntil ) return false;
		var rules = StageRules.Of( source );
		safeUntil = Time.Now + rules.SafeTime;

		var away = (WorldPosition - source.WorldPosition).WithZ( 0 ).Normal;
		if ( away.IsNearZeroLength ) away = -WorldRotation.Forward.WithZ( 0 ).Normal;
		if ( player.IsValid() ) Launch( new StageLaunch { Velocity = away * rules.KnockBack + Vector3.Up * rules.KnockUp, NoControl = 0.3f } );

		if ( Rings > 0 )
		{
			// Up to 20 rings go at once, of more than that at least 20 or four fifths.
			int lost = Rings <= 20 ? Rings : Math.Max( 20, Rings * 4 / 5 );
			Rings -= lost;
			StageRings.Scatter( Scene, StageInfo.GameOf( source ), WorldPosition + Vector3.Up * 0.8f * He2Space.Scale, Math.Min( lost, 20 ) );
			StageSounds.Play( GameObject, "obj_ringspread", source );
			return true;
		}

		var hit = new DamageInfo( HitDamage, source, source ) { Position = WorldPosition, Origin = source.WorldPosition };
		foreach ( var target in GetComponents<IDamageable>().ToArray() ) target.OnDamage( hit );
		return true;
	}

	public void Checkpoint( Transform place ) => (home, passed) = (place, true);

	Transform? fallsLead;
	public void FallsLead( Transform? place ) => fallsLead = place;

	public void Fall()
	{
		// Loose props have no life to lose; they fall on. A player is moved at the next fixed update, not now: the call may come
		// from a trigger, inside the physics step, and the walking player's collision pass after it pushes them out of any wall
		// between the old place and the new one, which left them hundreds of metres from the checkpoint.
		fallen = player.IsValid();
	}

	void Return()
	{
		fallen = false;
		Release();
		// Without a checkpoint it is the stage's start: where they were first met may be in the very pit they fell into.
		var start = passed ? null : Scene.GetAllComponents<StageObject>().Where( o => o.Class == "StartPosition" ).OrderBy( o => o.WorldPosition.DistanceSquared( WorldPosition ) ).FirstOrDefault();
		Move( fallsLead?.Position ?? (start.IsValid() ? start.WorldPosition : home?.Position ?? WorldPosition) );
		body.Velocity = 0;
		run = null;
		Rings = 0;
	}

	void Move( Vector3 to )
	{
		WorldPosition = to;
		Transform.ClearInterpolation();
	}

	void Take( float seconds )
	{
		controlAt = Time.Now + seconds;
		if ( player.IsValid() && !controlTaken && seconds > 0 )
		{
			controlTaken = player.UseInputControls;
			player.UseInputControls = false;
			player.WishVelocity = 0;
		}
	}

	void GiveControl()
	{
		if ( controlTaken && player.IsValid() ) player.UseInputControls = true;
		controlTaken = false;
	}

	/// <summary>Sets the pull on the body in units per second squared, or gives back its own.</summary>
	void SetGravity( float? pull )
	{
		if ( !body.IsValid() ) return;
		if ( pull is { } p )
		{
			before ??= (body.GravityScale, body.LinearDamping);
			body.GravityScale = p / MathF.Max( Scene.PhysicsWorld.Gravity.Length, 1 );
			body.LinearDamping = 0;
		}
		else if ( before is { } b )
		{
			(body.GravityScale, body.LinearDamping) = b;
			before = null;
		}
	}

	void Release()
	{
		SetGravity( null );
		GiveControl();
		phase = Phase.Free;
		path = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !body.IsValid() ) return;
		if ( fallen ) Return();
		if ( phase == Phase.Free )
		{
			KeepRunning();
			return;
		}
		if ( controlTaken && Time.Now >= controlAt ) GiveControl();
		if ( phase == Phase.Ride ) FollowPath();
		else if ( phase == Phase.Keep ) Keep();
		// On the ground again: back to normal.
		else if ( player.IsValid() && player.IsOnGround && Time.Now > launchedAt + 0.25f ) Release();
	}

	void Keep()
	{
		float gone = WorldPosition.Distance( keptFrom ), step = MathF.Max( velocity.Length * Time.Delta, 0.001f );
		// How many steps of the steady part are left. It rarely ends right on a step, and at these speeds one step is half a metre.
		float left = MathF.Max( Time.Now < launchedAt + 5 ? (keepDistance - gone) / step : 0, (keepUntil - Time.Now) / Time.Delta );
		if ( left >= 1 )
		{
			// Something in the way ends the flight.
			if ( Time.Now > launchedAt + 0.1f && body.Velocity.Length < velocity.Length * 0.2f ) keepDistance = keepUntil = 0;
			else
			{
				body.Velocity = grounded ? velocity.WithZ( body.Velocity.z ) : velocity;
				if ( !grounded ) player?.PreventGrounding( 0.1f );
				return;
			}
		}
		if ( grounded )
		{
			phase = Phase.Fly;
			return;
		}
		SetGravity( pull );
		// No weight yet for the rest of the steady part that falls into this step.
		if ( left > 0 ) body.Velocity = velocity + Vector3.Up * pull * left * Time.Delta;
		phase = Phase.Fly;
	}

	void FollowPath()
	{
		if ( !path.IsValid() )
		{
			Release();
			return;
		}
		var rules = StageRules.Of( path.GameObject );
		if ( path.Kind == StagePathKind.Grind )
		{
			float way = MathF.Sign( speed ), pace = MathF.Max( MathF.Abs( speed ), rules.GrindLeast );
			if ( pace < rules.GrindSpeed ) pace = MathF.Min( rules.GrindSpeed, pace + rules.GrindAcceleration * Time.Delta );
			else if ( pace > rules.GrindMaxSpeed ) pace = MathF.Max( rules.GrindMaxSpeed, pace - rules.GrindBrake * Time.Delta );
			pace -= path.At( along ).Forward.z * way * rules.GrindGravity * Time.Delta;
			speed = way * pace;
		}

		along += speed * Time.Delta;
		var at = path.At( along );
		bool over = !path.Closed && (along <= 0 || along >= path.Length);
		bool grinding = path.Kind == StagePathKind.Grind;
		bool jump = player.IsValid() && grinding && Input.Pressed( "Jump" );
		if ( over && grinding && !jump && StageRails.Get( Scene )?.After( path, speed > 0, out float next, out float turned ) is { } further )
		{
			(path, along, speed) = (further, next, MathF.Abs( speed ) * turned);
			(at, over) = (path.At( along ), false);
		}
		if ( over || jump )
		{
			var leave = at.Forward * speed;
			if ( jump ) leave += at.Up * rules.JumpSpeed;
			Release();
			// Off a rail it is a jump like any other; a path of an object (a jump board's curve) goes on as the throw it is.
			Launch( new StageLaunch { Velocity = leave, Pull = grinding ? rules.Gravity : null, NoControl = MathF.Max( 0, controlAfter - Time.Now ) } );
			controlAfter = 0;
			return;
		}

		player?.PreventGrounding( 0.1f );
		body.Velocity = (at.Position + railOffset - WorldPosition) / Time.Delta;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		// A thrown prop falls like any other once it has hit something.
		if ( phase == Phase.Fly && !player.IsValid() && Time.Now > launchedAt + 0.1f ) Release();
	}
}
