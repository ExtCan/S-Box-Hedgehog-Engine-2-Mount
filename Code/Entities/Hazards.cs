using System;
using System.Text.Json.Serialization;

namespace HedgehogEngine2;

/// <summary>Hurts whoever touches it: spikes, spiked balls, bombs, damage volumes.</summary>
[Title( "Hazard" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "dangerous" )]
public sealed class HazardGimmick : StageGimmick
{
	/// <summary>Bursts on contact and hurts everyone within this many units.</summary>
	[Property] public float BlastRadius { get; set; }

	bool off;

	protected override void Begin() => off = P.Flag( "eventDriven" ) && P.Has( "damageType" );
	public override void Signal( StageSignal signal ) => off = signal != StageSignal.On;

	protected override void Touched( IStageActor who )
	{
		if ( off ) return;
		if ( BlastRadius <= 0 )
		{
			who.Damage( GameObject );
			return;
		}
		off = true;
		foreach ( var near in Scene.FindInPhysics( new Sphere( WorldPosition, BlastRadius ) ).Select( StageActor.Of ).Where( a => a is not null ).Distinct().ToArray() ) near.Damage( GameObject );
		StageSounds.Play( GameObject, "obj_bomb_explosion" );
		Effect( "ef_ob_bomb_explosion01" );
		Fire();
		Show( false );
	}

	protected override void OnFixedUpdate()
	{
		// Standing in it goes on hurting.
		if ( off || BlastRadius > 0 ) return;
		foreach ( var who in Inside.ToArray() ) who.Damage( GameObject );
	}
}

/// <summary>Spikes in the ground: always out, hidden until a signal, or in and out in turns.</summary>
[Title( "Spikes" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "dangerous" )]
public sealed class SpikesGimmick : StageGimmick
{
	[Property, JsonIgnore, ClientEditable, Title( "Go In and Out" )]
	public bool Moves
	{
		get => P.Is( "type", "TYPE_MOVE" );
		set
		{
			Change( "type", value ? "TYPE_MOVE" : "TYPE_APPEAR" );
			raised = true;
		}
	}
	[Property, JsonIgnore, ClientEditable, Title( "Out For (s)" ), Range( 0.1f, 30 ), Step( 0.1f ), ShowIf( nameof( Moves ), true )]
	public float OutTime { get => P.Number( "onTime" ); set => Change( "onTime", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "In For (s)" ), Range( 0.1f, 30 ), Step( 0.1f ), ShowIf( nameof( Moves ), true )]
	public float InTime { get => P.Number( "offTime" ); set => Change( "offTime", value ); }

	// How deep they sink and how long that takes, from the game's code.
	const float Depth = 0.9f, MoveTime = 0.1f;

	float since;
	bool running, raised, wasOut;
	float height = 1;

	protected override void Begin()
	{
		running = !P.Flag( "eventDriven" );
		wasOut = raised = !P.Is( "type", "TYPE_DISAPPEAR" );
	}

	/// <summary>Starts the turns, or brings out and hides spikes that have none.</summary>
	public override void Signal( StageSignal signal )
	{
		running = signal == StageSignal.On;
		since = Time.Now;
		if ( !P.Is( "type", "TYPE_MOVE" ) ) raised = running;
	}

	protected override void OnFixedUpdate()
	{
		if ( P.Is( "type", "TYPE_MOVE" ) && running )
		{
			float on = P.Number( "onTime" ), cycle = on + P.Number( "offTime" ) + 2 * MoveTime;
			float t = (Time.Now - since - P.Number( "phase" )) % cycle;
			raised = (t < 0 ? t + cycle : t) < on + MoveTime;
		}
		if ( raised != wasOut )
		{
			wasOut = raised;
			StageSounds.Play( GameObject, raised ? "obj_thorn_out" : "obj_thorn_in" );
		}
		float next = MathX.Approach( height, raised ? 1 : 0, Time.Delta / MoveTime );
		if ( next != height )
			foreach ( var spikes in GameObject.Children.Where( c => c.Name == "Spikes" ) ) spikes.LocalPosition = Vector3.Up * Depth * M * (next - 1);
		height = next;
		if ( height > 0.5f ) foreach ( var who in Inside.ToArray() ) who.Damage( GameObject );
	}
}

/// <summary>A laser between two points that can go on and off.</summary>
[Title( "Laser Field" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "flash_on" )]
public sealed class LaserGimmick : StageGimmick
{
	[Property, JsonIgnore, ClientEditable, Title( "Goes On and Off" )]
	public bool Cycles { get => P.Is( "actionType", "ACT_LOOP" ); set => Change( "actionType", value ? "ACT_LOOP" : "ACT_KEEP" ); }
	[Property, JsonIgnore, ClientEditable, Title( "On For (s)" ), Range( 0.1f, 30 ), Step( 0.1f ), ShowIf( nameof( Cycles ), true )]
	public float OnTime { get => P.Number( "activeTime" ); set => Change( "activeTime", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Off For (s)" ), Range( 0, 30 ), Step( 0.1f ), ShowIf( nameof( Cycles ), true )]
	public float OffTime { get => P.Number( "waitTime" ); set => Change( "waitTime", value ); }

	bool on = true, signalled;
	float since;
	/// <summary>The beam where it is an effect and no part of the model, as in Sonic Frontiers.</summary>
	HedgehogEffect ray;

	protected override void Begin()
	{
		since = P.Is( "timeType", "TIME_GLOBAL" ) ? 0 : Time.Now;
		signalled = !P.Flag( "isEventDriven" );
	}

	public override void Signal( StageSignal signal )
	{
		(signalled, since) = (signal == StageSignal.On, Time.Now);
		if ( signal != StageSignal.On && P.Is( "actionType", "ACT_KEEP" ) ) stopped = true;
		else stopped = false;
	}

	bool stopped;

	protected override void OnDisabled()
	{
		base.OnDisabled();
		// An effect switched off with its object would start again with it, also one that was fading out.
		foreach ( var effect in GetComponentsInChildren<HedgehogEffect>( true ).ToArray() ) effect.GameObject.Destroy();
		ray = null;
	}

	protected override void OnFixedUpdate()
	{
		float wait = P.Number( "waitTime" ), active = P.Number( "activeTime" ), t = Time.Now - since + P.Number( "phase" );
		bool wanted = !stopped && P.Text( "actionType" ) switch
		{
			"ACT_LOOP" => signalled && (wait + active <= 0 || t % (wait + active) >= wait),
			"ACT_ONCE" => signalled && t >= wait && t < wait + active,
			_ => true,
		};
		if ( wanted != on )
		{
			on = wanted;
			foreach ( var beam in GameObject.Children.Where( c => c.Name == "Laser" ) ) beam.Enabled = on;
		}
		// Its file has it one metre long.
		if ( on && ray is null && !Application.IsHeadless && Mount is { Game: He2Game.Frontiers } mount )
			ray = He2Effects.PlayOn( GameObject, mount, null, "ef_ob_laserfence_laser01", global::Transform.Zero.WithScale( new Vector3( 1, 1, P.Number( "laserLength" ) ) ) );
		else if ( !on && ray is not null )
		{
			if ( ray.IsValid() ) ray.Stop();
			ray = null;
		}
		if ( !on ) return;
		foreach ( var who in Inside.ToArray() )
			if ( who.Damage( GameObject ) ) StageSounds.Play( GameObject, "obj_laserfence_hit" );
	}
}

/// <summary>Spiked balls that swing to and fro or circle, and arms of balls that turn.</summary>
[Title( "Spiked Ball Motion" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "sync" )]
public sealed class BallMotionGimmick : StageGimmick
{
	/// <summary>Balls around a middle; the others swing or roll by themselves.</summary>
	[Property, Hide, JsonIgnore] public bool Circles => P.Has( "angularVelocity" );
	[Property, Hide, JsonIgnore] public bool Swings => !Circles && P.Is( "type", "TYPE_MOVE" );

	[Property, JsonIgnore, ClientEditable, Title( "Turning (degrees/s)" ), Range( 0, 720 ), Step( 10 ), ShowIf( nameof( Circles ), true )]
	public float TurnSpeed { get => P.Number( "angularVelocity" ); set => Change( "angularVelocity", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Turns Left" ), ShowIf( nameof( Circles ), true )]
	public bool TurnsLeft { get => P.Is( "rotateType", "TYPE_LEFT" ); set => Change( "rotateType", value ? "TYPE_LEFT" : "TYPE_RIGHT" ); }
	[Property, JsonIgnore, ClientEditable, Title( "Time to Swing (s)" ), Range( 0.2f, 20 ), Step( 0.1f ), ShowIf( nameof( Swings ), true )]
	public float SwingTime { get => P.Number( "moveParam.time" ); set => Change( "moveParam.time", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Swings To Each Side (m)" ), Range( 0, 20 ), Step( 0.5f ), ShowIf( nameof( Swings ), true )]
	public float SwingWay { get => P.Number( "moveParam.distance" ); set => Change( "moveParam.distance", value ); }

	Vector3 home;
	Rotation homeTurn;
	bool started;
	float since;

	protected override void Begin()
	{
		(home, homeTurn) = (WorldPosition, WorldRotation);
		started = !P.Flag( "eventDriven" ) && !P.Is( "startType", "START_WAIT" );
	}

	public override void Signal( StageSignal signal ) => (started, since) = (signal == StageSignal.On, Time.Now);

	protected override void OnFixedUpdate()
	{
		if ( !started ) return;
		float time = Time.Now - since;
		if ( P.Has( "angularVelocity" ) )
		{
			float way = P.Is( "rotateType", "TYPE_LEFT" ) ? 1 : -1;
			WorldRotation = homeTurn * Rotation.FromYaw( way * P.Number( "angularVelocity" ) * time % 360 );
			return;
		}
		switch ( P.Text( "type" ) )
		{
			case "TYPE_MOVE":
			{
				bool upright = P.Is( "moveParam.direction", "DIR_VERTICAL" );
				float cycle = MathF.Max( P.Number( "moveParam.time", 2 ), 0.01f );
				float swing = MathF.Sin( (time + P.Number( "moveParam.phase" )) / cycle * MathF.Tau ) * P.Number( "moveParam.distance" ) * M;
				WorldPosition = home + Direction( upright ? 0 : 1, upright ? 1 : 0, 0 ) * swing;
				break;
			}
			case "TYPE_ROLLING":
			{
				bool upright = P.Is( "rollingParam.direction", "DIR_VERTICAL" );
				float turned = (time + P.Number( "rollingParam.phase" )) / MathF.Max( P.Number( "rollingParam.time", 2 ), 0.01f ) * MathF.Tau, r = P.Number( "rollingParam.radius" ) * M;
				WorldPosition = home + (Direction( MathF.Sin( turned ), 0, 0 ) + Direction( 0, upright ? MathF.Cos( turned ) : 0, upright ? 0 : MathF.Cos( turned ) )) * r;
				break;
			}
		}
	}
}

/// <summary>Takes whoever falls out of the stage back to the last checkpoint.</summary>
[Title( "Death Volume" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "south" )]
public sealed class FallGimmick : StageGimmick
{
	bool off;

	protected override void Begin() => off = P.Is( "drive", "DRIVE_EVENT" );
	public override void Signal( StageSignal signal ) => off = signal != StageSignal.On;

	protected override void Touched( IStageActor who )
	{
		if ( !off ) who.Fall();
	}
}
