using System;
using System.Text.Json.Serialization;

namespace HedgehogEngine2;

/// <summary>Volumes and buttons that tell other objects when someone is there.</summary>
[Title( "Switch" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "toggle_on" )]
public sealed class SwitchGimmick : StageGimmick, IHomingTarget, Component.IDamageable
{
	bool spent, off;
	float fireAt = float.PositiveInfinity, backAt = float.PositiveInfinity;

	internal override bool Busy => !float.IsPositiveInfinity( fireAt ) || !float.IsPositiveInfinity( backAt );

	protected override void Begin() => off = P.Flag( "eventDriven" );

	bool Accepts( IStageActor who ) => P.Text( "volume.CollisionFilter" ) switch
	{
		// Without the game's enemies, anything that isn't a player counts as one.
		"FILTER_ONLYENEMY" => !who.GameObject.GetComponent<PlayerController>().IsValid(),
		_ => who.GameObject.GetComponent<PlayerController>().IsValid() || who is not StageActor || Kind is not "SwitchVolume",
	};

	/// <summary>The flagged ones also note in the save file that they were passed.</summary>
	string Kind => Source?.Class is { } kind && kind != "FlaggedSwitchVolume" ? kind : "SwitchVolume";

	/// <summary>Made for Chaos Spears. Whoever has none sets it off by touching it.</summary>
	bool ForSpears => Kind.EndsWith( "SpearSwitch" );

	Vector3 IHomingTarget.HomingPoint => WorldPosition + Direction( 0, 0.9f, 0 ) * M;
	bool IHomingTarget.CanBeTargeted => Active && ForSpears && !spent && !off;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !ForSpears || spent || off || Kind == "SwitchVolume" ) return;
		spent = true;
		Press();
	}

	protected override void Touched( IStageActor who )
	{
		if ( spent || off || !Accepts( who ) ) return;
		switch ( P.Text( "condition" ) )
		{
			// It holds for that long, then goes back: lasers are off for five seconds, a spring is there for nine. Only Sonic
			// Frontiers has such times; the timed ones of Shadow Generations that work more than once have none.
			case "COND_TIMER" when P.Number( "lifetime" ) > 0:
				spent = true;
				backAt = Time.Now + P.Number( "lifetime" );
				break;
			case "COND_TIMER" or "COND_TIMER_ONCE":
				spent = true;
				fireAt = Time.Now + P.Number( "lifetime" );
				return;
			case "COND_PULSE" or "COND_ON_STAY":
				break;
			default:
				spent = true;
				break;
		}
		Press();
	}

	void Press()
	{
		if ( Kind != "SwitchVolume" )
		{
			StageSounds.Play( GameObject, ForSpears ? "obj_spearswitch_on" : "obj_switchusual_on" );
			if ( ForSpears ) Effect( "ef_ob_spearswitch01_start01", y: 0.9f );
			Look( pressed: true );
		}
		Fire();
		for ( int i = 0; i < 5; i++ )
		{
			// The switches of White Space bring one of its layers and take away the others.
			StageEvents.Get( Scene ).Layer( P.Text( $"nonActiveLayerName[{i}]" ), false );
			StageEvents.Get( Scene ).Layer( P.Text( $"activeLayerName[{i}]" ), true );
		}
	}

	protected override void Left( IStageActor who )
	{
		if ( P.Is( "condition", "COND_ON_STAY" ) && !off && Accepts( who ) && !Inside.Any( Accepts ) ) Release();
	}

	void Release()
	{
		if ( Kind != "SwitchVolume" ) StageSounds.Play( GameObject, "obj_switchusual_off" );
		Look( pressed: false );
		Fire( opposite: true );
	}

	void Look( bool pressed )
	{
		foreach ( var part in GameObject.Children )
			if ( part.Name == "On" ) part.Enabled = pressed;
			else if ( part.Name == "Off" ) part.Enabled = !pressed;
			else if ( part.Name == "Button" ) StageSounds.Animate( part, "on", back: !pressed );
	}

	public override void Signal( StageSignal signal )
	{
		off = signal != StageSignal.On;
		if ( off ) return;
		// Whoever waits inside already counts.
		foreach ( var who in Inside.ToArray() ) Touched( who );
	}

	protected override void OnFixedUpdate()
	{
		if ( Time.Now >= backAt )
		{
			(backAt, spent) = (float.PositiveInfinity, false);
			Release();
		}
		if ( Time.Now < fireAt ) return;
		fireAt = float.PositiveInfinity;
		if ( P.Is( "condition", "COND_TIMER" ) ) spent = false;
		Press();
	}
}

/// <summary>Waits until other objects are switched on, off or broken, then sends its own signals.</summary>
[Title( "Event Condition" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "rule" )]
public sealed class EventConditionGimmick : StageGimmick
{
	readonly Dictionary<Guid, bool> met = new();
	bool spent;

	protected override void OnEnabled() => StageEvents.Get( Scene ).Add( this );

	protected override void OnDisabled()
	{
		base.OnDisabled();
		StageEvents.Get( Scene )?.Remove( this );
	}

	/// <summary>One of the objects in the stage changed.</summary>
	internal void Check( StageObject source )
	{
		if ( spent || !source.IsValid() || !P.Ids( "TargetList" ).Contains( source.ObjectId ) ) return;
		var gimmicks = source.GetComponents<StageGimmick>( true ).ToArray();
		bool on = gimmicks.Any( g => g.IsOn ), broken = source.GetComponent<BreakableGimmick>( true ) is { Broken: true } || source.GetComponent<EnemySpawner>( true ) is { IsOn: true };
		// The game's files spell some of these with one G, so only the end of the name counts.
		var wanted = P.Text( "Trigger" );
		met[source.ObjectId] = wanted.EndsWith( "TYPE_DEAD" ) ? broken : wanted.EndsWith( "TYPE_OFF" ) || wanted.EndsWith( "ON_TO_OFF" ) && !wanted.EndsWith( "OFF_TO_ON" ) ? !on : on || broken;
		var targets = P.Ids( "TargetList" ).ToList();
		bool done = P.Is( "Condition", "CONDITION_ALL" ) ? targets.All( id => met.GetValueOrDefault( id ) ) : targets.Any( id => met.GetValueOrDefault( id ) );
		if ( !done ) return;
		spent = !P.Is( "TimesType", "TIMESTYPE_SEVERAL" );
		Fire();
	}
}

/// <summary>Invisible walls and floors that signals put up and take away.</summary>
[Title( "Invisible Wall" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "check_box_outline_blank" )]
public sealed class BlockGimmick : StageGimmick
{
	protected override void Begin() => Set( !P.Values.ContainsKey( "size" ) || P.Flag( "initial" ) );
	public override void Signal( StageSignal signal ) => Set( signal == StageSignal.On );

	void Set( bool solid )
	{
		foreach ( var collider in GetComponents<Collider>( true ).ToArray() ) collider.Enabled = solid;
	}
}

/// <summary>Doors: open by a signal, when their targets are done, or when someone comes near.</summary>
[Title( "Stage Door" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "door_sliding" )]
public sealed class DoorGimmick : StageGimmick
{
	/// <summary>How far the door moves when it opens, in the space of the object, units.</summary>
	[Property] public Vector3 Travel { get; set; }

	Vector3 home;
	bool open, moves;
	float part;

	protected override void Begin() => home = WorldPosition;

	public override void Signal( StageSignal signal ) => Open( signal == StageSignal.On );

	void Open( bool wanted )
	{
		if ( open == wanted ) return;
		open = wanted;
		StageSounds.Play( GameObject, Source?.Class switch { "DoorSV" => "obj_z01_svdoor_open", "BigDoor" => "obj_z02_bigdoor1_open", _ => "obj_z01_speardoor_open" } );
		moves = StageSounds.Animate( GameObject, back: !open );
		if ( moves ) foreach ( var leaf in GameObject.Children.Where( c => c.Name == "Leaf" ) ) foreach ( var collider in leaf.GetComponentsInChildren<Collider>( true ).ToArray() ) collider.Enabled = !open;
		IsOn = open;
	}

	protected override void Touched( IStageActor who )
	{
		// Doors that wait for something else ignore visitors.
		if ( !P.Ids( "targetList" ).Any() ) Open( true );
	}

	protected override void Left( IStageActor who )
	{
		if ( Source?.Class == "DoorSV" && !Inside.Any() ) Open( false );
	}

	protected override void OnFixedUpdate()
	{
		var targets = P.Ids( "targetList" ).ToList();
		if ( !open && targets.Count > 0 && targets.All( IsDone ) ) Open( true );
		float next = MathX.Approach( part, open ? 1 : 0, Time.Delta / MathF.Max( P.Number( "openTime", 0.5f ), 0.01f ) );
		// Doors with a motion of their own are opened by it; the others slide out of the way. The trigger stays where it is.
		if ( next == part || moves ) return;
		part = next;
		foreach ( var leaf in GameObject.Children.Where( c => c.Name == "Leaf" ) ) leaf.LocalPosition = Travel * part;
	}

	bool IsDone( Guid id )
	{
		var target = StageEvents.Get( Scene ).Find( id );
		return target.IsValid() && target.GetComponents<StageGimmick>( true ).Any( g => g.IsOn || g is BreakableGimmick { Broken: true } );
	}
}

/// <summary>Checkpoints and start positions: where to come back to.</summary>
[Title( "Checkpoint" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "flag" )]
public sealed class CheckpointGimmick : StageGimmick
{
	[Property, JsonIgnore, ClientEditable, Title( "Width (m)" ), Range( 2, 40 ), Step( 0.5f )]
	public float Width
	{
		get => P.Number( "Width" ) * 2; // the game counts from the middle to each post
		set
		{
			Change( "Width", value / 2 );
			Change( "passPlane.width", value );
			foreach ( var part in GameObject.Children )
				if ( part.Name is "Left" or "Right" ) part.LocalPosition = part.LocalPosition.WithY( (part.Name == "Left" ? -1 : 1) * value / 2 * M );
				else if ( part.Name == "Laser" ) part.LocalScale = part.LocalScale.WithY( value );
			foreach ( var gate in GetComponents<BoxCollider>( true ).Where( c => c.IsTrigger ) ) gate.Scale = gate.Scale.WithY( value * M );
		}
	}

	bool passed;
	readonly HashSet<IStageActor> through = new();

	protected override void Touched( IStageActor who )
	{
		// Whoever runs back through one that is behind them keeps the later one.
		if ( !through.Add( who ) ) return;
		// Those that are met head on look at whoever comes, those of a stage seen from the side along the way. He starts again
		// looking onward.
		bool side = P.Text( "StageType" ).StartsWith( "SIDEVIEW" );
		who.Checkpoint( side ? WorldTransform : WorldTransform.WithRotation( WorldRotation * Rotation.FromYaw( 180 ) ) );
		if ( passed ) return;
		passed = true;
		StageSounds.Play( GameObject, "obj_pointmarker" );
		Effect( "ef_ob_pointmarker_pass01" );
		foreach ( var laser in GameObject.Children.Where( c => c.Name == "Laser" ) ) laser.Enabled = false;
		Fire();
	}
}

/// <summary>The ring at the end of a stage.</summary>
[Title( "Goal Ring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "sports_score" )]
public sealed class GoalGimmick : StageGimmick
{
	/// <summary>Someone reached the end of the stage.</summary>
	public static event Action<GameObject> Reached;

	bool done;
	CuePlayback hum;

	internal static void Clear() => Reached = null;

	protected override void OnEnabled()
	{
		// It can be heard from as far as its setting says; there is a sound for every distance.
		int far = P.Text( "seType" ) switch { "SE_30M" => 2, "SE_60M" => 3, "SE_95M" => 4, "SE_150M" => 5, "SE_190M" => 6, _ => 0 };
		if ( !done && far > 0 ) hum = StageSounds.Loop( GameObject, $"obj_goalring_{far}" );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		hum?.Stop();
		hum = null;
	}

	protected override void Touched( IStageActor who )
	{
		if ( done || !who.GameObject.GetComponent<PlayerController>().IsValid() && who is StageActor ) return;
		done = true;
		hum?.Stop();
		Show( false );
		Fire();
		// The gates at the end of Cyber Space swallow whoever comes. Around most of them is a space that counts as the goal too,
		// and together they are one.
		if ( Source?.Class == "PortalGate" )
		{
			Sound( "obj_portalgate_out01" );
			Effect( "ef_ob_portalgate_absorption01" );
		}
		if ( Mount?.Game == He2Game.Frontiers && Scene.GetAllComponents<GoalGimmick>().Any( g => g != this && g.done && g.WorldPosition.Distance( WorldPosition ) < 10 * M ) ) return;
		Reached?.Invoke( who.GameObject );
	}
}
