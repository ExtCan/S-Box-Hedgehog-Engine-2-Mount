using System;

namespace HedgehogEngine2;

/// <summary>Walls that push out and draw back in turns, and take whoever stands in the way with them.</summary>
[Title( "Crushing Wall" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "compress" )]
public sealed class CrushingWallGimmick : StageGimmick
{
	Vector3 home, offset;
	bool started;
	float since;
	int lastPart;

	protected override void Begin()
	{
		home = WorldPosition;
		var to = P.Vector( "destOffset" );
		offset = Direction( to.X, to.Y, to.Z ) * M;
		// Those another object calls wait for it.
		started = Source?.Called != true;
		since = P.Is( "timeType", "Global" ) && started ? 0 : Time.Now;
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On && !started ) (started, since) = (true, Time.Now);
		else if ( signal != StageSignal.On ) started = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !started ) return;
		float push = MathF.Max( P.Number( "pushingTime" ), 0.01f ), held = P.Number( "pushingWaitTime" ), pull = MathF.Max( P.Number( "pullingTime" ), 0.01f ), rest = P.Number( "pullingWaitTime" );
		float cycle = push + held + pull + rest, t = (Time.Now - since + P.Number( "phase" )) % cycle;
		if ( t < 0 ) t += cycle;
		var (step, part) = t < push ? (1, t / push) : t < push + held ? (2, 1) : t < push + held + pull ? (3, 1 - (t - push - held) / pull) : (4, 0f);
		if ( step != lastPart && step is 1 or 3 && step != lastPart ) Sound( "obj_z05_crushingwall_move" );
		lastPart = step;
		WorldPosition = home + offset * part;
	}
}

/// <summary>A lift that sinks a little under whoever steps on it, then carries them to its other end, and comes back when they are gone.</summary>
[Title( "Gondola" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "elevator" )]
public sealed class GondolaGimmick : StageGimmick
{
	Vector3 home, end;
	float stoodAt = float.NegativeInfinity, boardedAt;
	int way;
	float pace;

	internal override bool Busy => way != 0;

	protected override void Begin()
	{
		home = WorldPosition;
		var to = P.Vector( "moveVector" );
		end = home + Direction( to.X, to.Y, to.Z ) * M;
	}

	protected override void Stood( IStageActor who )
	{
		if ( Time.Now > stoodAt + 0.3f ) boardedAt = Time.Now;
		stoodAt = Time.Now;
	}

	protected override void OnFixedUpdate()
	{
		bool ridden = Time.Now < stoodAt + 0.3f;
		// Without a place to go it only gives way under someone, down to its range.
		var goal = end == home ? (ridden ? home + Vector3.Up * MathF.Min( 0, P.Number( "downwardMovementRange" ) ) * M : home) : ridden ? end : home;
		var left = goal - WorldPosition;
		int now = left.IsNearZeroLength || ridden && Time.Now < boardedAt + P.Number( "waitTimeToRise" ) ? 0 : left.z >= 0 ? 1 : -1;
		if ( now != way && now != 0 ) Sound( now > 0 ? "obj_z05_updawngondola_up" : "obj_z05_updawngondola_dawn" );
		way = now;
		// Sets off gently, so that nobody is left standing where it was. The second this takes is an estimate.
		pace = way == 0 ? 0 : MathF.Min( 1, pace + Time.Delta );
		if ( way == 0 ) return;
		float upright = P.Number( way > 0 ? "upwardMovementSpeed" : "downwardMovementSpeed" ) * M, level = P.Number( "horizontalMovementSpeed" ) * M;
		var flat = left.WithZ( 0 );
		// Both ways at their own speeds; one that has no speed of its own keeps step with the other.
		float seconds = MathF.Max( upright > 0 ? MathF.Abs( left.z ) / upright : 0, level > 0 ? flat.Length / level : 0 );
		if ( seconds <= Time.Delta ) WorldPosition = goal;
		else WorldPosition += left * (pace * Time.Delta / seconds);
	}
}

/// <summary>Drains of Sunset Heights: a sign, then water shoots out and pushes whoever is in front away.</summary>
[Title( "Sewage Pipe" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "water" )]
public sealed class SewageGimmick : StageGimmick
{
	bool on;
	float since;
	int stage;
	CuePlayback rush;

	protected override void Begin() => on = P.Is( "type", "WAIT_TIME" );

	public override void Signal( StageSignal signal )
	{
		(on, since) = (signal == StageSignal.On, Time.Now);
		if ( !on ) Step( 0 );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		rush?.Stop();
		(rush, stage) = (null, 0);
	}

	void Step( int next )
	{
		if ( stage == next ) return;
		stage = next;
		var cap = GameObject.Children.FirstOrDefault( c => c.Name == "Cap" );
		rush?.Stop();
		rush = null;
		if ( next == 1 )
		{
			Sound( "obj_z04_sewagepipe_sign" );
			StageSounds.Animate( cap, "sign" );
		}
		else if ( next == 2 )
		{
			Sound( "obj_z04_sewagepipe_open" );
			StageSounds.Animate( cap, "open" );
			rush = StageSounds.Loop( GameObject, "obj_z04_sewagepipe_water" );
			Effect( P.Text( "animType" ) switch { "ANIM_13M" => "ef_ob_sewer_whitewater03", "ANIM_8M" => "ef_ob_sewer_whitewater02", _ => "ef_ob_sewer_whitewater01" } );
		}
		else
		{
			Sound( "obj_z04_sewagepipe_close" );
			StageSounds.Animate( cap, "close" );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !on ) return;
		float wait = P.Number( "waitTime" ), sign = P.Number( "signTime" ), drain = P.Number( "drainTime" ), t = Time.Now - since;
		if ( P.Is( "type", "WAIT_EVENT" ) )
		{
			if ( t > sign + drain )
			{
				on = false;
				Step( 0 );
				return;
			}
			t += wait;
		}
		else t %= MathF.Max( wait + sign + drain, 0.1f );
		Step( t < wait ? 0 : t < wait + sign ? 1 : 2 );
		if ( stage != 2 ) return;
		var way = Direction( 0, 0, 1 );
		foreach ( var who in Inside.ToArray() )
		{
			// As fast as takes them out of its reach while the water runs.
			float push = P.Number( "drainDistance" ) / MathF.Max( drain, 0.1f ) * 2 * M;
			who.Launch( new StageLaunch { Velocity = way * push + Vector3.Up * MathF.Min( who.Velocity.z, 0 ), NoControl = 0.1f, KeepTime = 0.05f, Pull = StageRules.Current.Gravity } );
		}
	}
}

/// <summary>
/// The armored train of Rail Canyon: starts at a signal, runs along its rails faster and faster, and runs over whoever is on
/// them.
/// </summary>
[Title( "Armored Train" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "train" )]
public sealed class TrainGimmick : StageGimmick
{
	readonly List<StagePath> rails = new();
	bool runs, over;
	float at, speed;
	CuePlayback rattle;

	internal override bool Busy => runs && !over;

	protected override void Begin()
	{
		foreach ( var name in new[] { "centerPath", "centerPath2", "centerPath3" } )
			if ( StagePath.Find( Scene, P.Text( name ) ) is { } rail ) rails.Add( rail );
		speed = P.Number( "firstSpeed" ) * M;
		if ( !P.Flag( "eventDriven" ) ) Start();
	}

	void Start()
	{
		if ( runs || rails.Count == 0 ) return;
		runs = true;
		rails[0].Nearest( WorldPosition, 100 * M, out at );
		if ( P.Flag( "isReverse" ) ) at = rails[0].Length - at;
		rattle = StageSounds.Loop( GameObject, P.Flag( "isHuge" ) ? "obj_z02_ogretrain2_run" : "obj_z02_ogretrain1_run" );
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On ) Start();
		else if ( runs ) End();
	}

	void End()
	{
		over = true;
		rattle?.Stop();
		rattle = null;
		Show( false );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		rattle?.Stop();
		rattle = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( !runs || over ) return;
		foreach ( var who in Inside.ToArray() ) if ( !who.Riding ) who.Damage( GameObject );
		speed = MathX.Approach( speed, P.Number( "targetSpeed" ) * M, P.Number( "accelPower" ) * M * Time.Delta );
		at += speed * Time.Delta;
		while ( at > rails[0].Length )
		{
			at -= rails[0].Length;
			rails.RemoveAt( 0 );
			if ( rails.Count > 0 ) continue;
			End();
			Fire();
			return;
		}
		bool back = P.Flag( "isReverse" );
		var place = rails[0].At( back ? rails[0].Length - at : at );
		WorldPosition = place.Position;
		WorldRotation = Rotation.LookAt( back ? -place.Forward : place.Forward, place.Up );
	}
}

/// <summary>The great eye targets, the ring that breaks open, manhole covers: objects that play one motion when they are told or touched.</summary>
[Title( "Motion on Signal" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "play_circle" )]
public sealed class MotionGimmick : StageGimmick
{
	/// <summary>Motions for on and for off; an empty one is the motion called like the model.</summary>
	[Property] public string On { get; set; } = "";
	[Property] public string Off { get; set; }
	[Property] public string Cue { get; set; }
	[Property] public string Effects { get; set; }

	/// <summary>Someone coming near is enough.</summary>
	[Property] public bool ByTouch { get; set; }

	/// <summary>Solid only before it was told, like a cover that opens.</summary>
	[Property] public bool Opens { get; set; }

	bool on;

	protected override void Touched( IStageActor who )
	{
		if ( ByTouch ) Set( true );
	}

	public override void Signal( StageSignal signal ) => Set( signal == StageSignal.On );

	void Set( bool wanted )
	{
		if ( on == wanted ) return;
		on = IsOn = wanted;
		if ( on || Off is not null ) StageSounds.Animate( GameObject, on ? On : Off, P.Flag( "isLoop" ) );
		if ( Opens ) foreach ( var collider in GetComponentsInChildren<Collider>( true ).Where( c => !c.IsTrigger ).ToArray() ) collider.Enabled = !on;
		Sound( Cue );
		Effect( Effects );
		if ( on ) Fire();
	}
}

/// <summary>
/// The Collection Boxes of White Space. They open for whoever has collected as many keys as they ask for, which in the game are
/// found in the stages.
/// </summary>
[Title( "Collection Box" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "inventory_2" )]
public sealed class GearBoxGimmick : StageGimmick, Component.IPressable
{
	bool open;

	string Colour => P.Text( "type" ) switch { "Green" => "g", "Yellow" => "y", _ => "b" };

	protected override void Begin() => StageSounds.Animate( GameObject, "idle", loop: true );

	protected override void Touched( IStageActor who )
	{
		// Nobody counts gears here yet, so coming up to it is enough.
		if ( who.GameObject.GetComponent<PlayerController>().IsValid() && !P.Flag( "isEventDriven" ) ) Open();
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On ) Open();
	}

	bool IPressable.Press( IPressable.Event e )
	{
		Open();
		return true;
	}

	void Open()
	{
		if ( open ) return;
		open = IsOn = true;
		StageSounds.Animate( GameObject, "open" );
		Effect( $"ef_ob_gearbox{Colour}_open01" );
		Fire();
	}
}
