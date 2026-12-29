using System;
using System.Text.Json.Serialization;

namespace HedgehogEngine2;

/// <summary>Springs of every kind: throws whoever touches it along its own up, first at a steady speed, then in an arc.</summary>
[Title( "Spring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "expand" )]
public sealed class SpringGimmick : StageGimmick, IHomingTarget
{
	/// <summary>How fast it throws.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Power (m/s)" ), Range( 1, 100 ), Step( 1 )]
	public float Power { get => P.Number( "firstSpeed" ); set => Change( "firstSpeed", value ); }
	/// <summary>How long the player can't steer after it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Control Lock (s)" ), Range( 0, 5 ), Step( 0.05f )]
	public float ControlLock { get => P.Number( "outOfControl" ); set => Change( "outOfControl", value ); }
	/// <summary>How far they fly at full speed before they slow down and fall.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Keep Speed For (m)" ), Range( 0, 250 ), Step( 1 )]
	public float Straight { get => P.Number( "keepVelocityDistance" ); set => Change( "keepVelocityDistance", value ); }
	/// <summary>Whether a homing attack aims for it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Homing Attack Target" )]
	public bool CanBeHomed { get => !P.Has( "isHorming" ) || P.Flag( "isHorming" ); set => Change( "isHorming", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Vanishes After Use" )]
	public bool Once { get => P.Flag( "isDisposable" ); set => Change( "isDisposable", value ); }
	/// <summary>Unseen it works all the same, as some of the game's own do.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Visible" )]
	public bool Visible { get => IsSeen; set => See( value ); }

	bool spent, off;

	protected override void Begin()
	{
		off = P.Flag( "isEventOn" );
		if ( off ) Show( false );
	}

	protected override void Touched( IStageActor who )
	{
		if ( spent || off || who.Riding ) return;
		who.Launch( new StageLaunch
		{
			// A wide spring leans towards whoever comes, but it throws straight up: the rings over the leaning ones stand in a column.
			Velocity = (Source?.Class == "WideSpring" ? Vector3.Up : Direction( 0, 1, 0 )) * P.Number( "firstSpeed" ) * M,
			// The flight of a spring starts a little above its foot.
			From = Source?.Class == "WideSpring" ? null : WorldPosition + Direction( 0, 1, 0 ) * 0.35f * M,
			Route = true,
			NoControl = P.Number( "outOfControl" ),
			KeepDistance = P.Number( "keepVelocityDistance" ) * M,
		} );
		StageSounds.Animate( GameObject );
		Sound( Source?.Class switch { "SpringEgg" => "obj_springegg", "WideSpring" => "obj_widespring", "SpringClassic" => "obj_springclassic", _ => "obj_spring" } );
		Fire();
		if ( P.Flag( "isDisposable" ) )
		{
			spent = true;
			Show( false );
		}
	}

	public override void Signal( StageSignal signal )
	{
		off = signal != StageSignal.On;
		if ( !spent ) Show( !off );
	}

	// It throws whoever arrives, so an attack needs no bounce of its own.
	Vector3 IHomingTarget.HomingPoint => WorldPosition;
	bool IHomingTarget.CanBeTargeted => Active && !spent && !off && CanBeHomed;
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;
}

/// <summary>Trap springs open for a while and throw at an angle.</summary>
[Title( "Trap Spring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "expand" )]
public sealed class TrapSpringGimmick : StageGimmick
{
	/// <summary>How fast it throws.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Power (m/s)" ), Range( 1, 100 ), Step( 1 )]
	public float Power { get => P.Number( "firstSpeed" ); set => Change( "firstSpeed", value ); }
	/// <summary>0 throws straight up, 90 straight ahead.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Lean (degrees)" ), Range( 0, 90 ), Step( 1 )]
	public float Lean { get => P.Number( "dir" ); set => Change( "dir", value ); }
	/// <summary>Turns the throw to the side.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Turn (degrees)" ), Range( -180, 180 ), Step( 1 )]
	public float Turn { get => P.Number( "dirY" ); set => Change( "dirY", value ); }
	/// <summary>How long the player can't steer after it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Control Lock (s)" ), Range( 0, 5 ), Step( 0.05f )]
	public float ControlLock { get => P.Number( "outOfControl" ); set => Change( "outOfControl", value ); }
	/// <summary>How far they fly at full speed before they slow down and fall.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Keep Speed For (m)" ), Range( 0, 250 ), Step( 1 )]
	public float Straight { get => P.Number( "keepVelocityDistance" ); set => Change( "keepVelocityDistance", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Closes After (s)" ), Range( 0.5f, 60 ), Step( 0.5f )]
	public float OpenTime { get => P.Number( "CloseTime" ); set => Change( "CloseTime", value ); }

	float closeAt = float.PositiveInfinity;

	internal override bool Busy => !float.IsPositiveInfinity( closeAt );

	protected override void Touched( IStageActor who )
	{
		// dir leans the throw forward from straight up, dirY turns it.
		float lean = P.Number( "dir" ) * MathF.PI / 180, turn = P.Number( "dirY" ) * MathF.PI / 180;
		who.Launch( new StageLaunch
		{
			Velocity = Direction( MathF.Sin( lean ) * MathF.Sin( turn ), MathF.Cos( lean ), MathF.Sin( lean ) * MathF.Cos( turn ) ) * P.Number( "firstSpeed" ) * M,
			From = WorldPosition,
			NoControl = P.Number( "outOfControl" ),
			KeepDistance = P.Number( "keepVelocityDistance" ) * M,
			Route = true,
		} );
		if ( float.IsPositiveInfinity( closeAt ) ) Sound( "obj_trapspring_open" );
		StageSounds.Animate( GameObject, "jump" );
		closeAt = Time.Now + P.Number( "CloseTime" );
		Fire();
	}

	protected override void OnFixedUpdate()
	{
		if ( Time.Now < closeAt ) return;
		closeAt = float.PositiveInfinity;
		Sound( "obj_trapspring_close" );
		StageSounds.Animate( GameObject, "close" );
	}
}

/// <summary>Dash panels, dash rollers and dash rings: a push along the object's forward; an ordinary ring throws out at its back.</summary>
[Title( "Dash" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "double_arrow" )]
public sealed class DashGimmick : StageGimmick
{
	bool gone;

	/// <summary>Rings throw through the air, everything else pushes along the ground.</summary>
	[Property, Hide, JsonIgnore] public bool IsRing => Source?.Class?.Contains( "Ring" ) == true;

	// The two kinds have their own names for the same.
	string LockName => IsRing ? "OutOfControl" : "ocTime";
	string PlaceName => IsRing ? "PosConst" : "isPosConst";

	[Property, JsonIgnore, ClientEditable, Title( "Speed (m/s)" ), Range( 1, 200 ), Step( 1 )]
	public float Speed { get => P.Number( "speed" ); set => Change( "speed", value ); }
	/// <summary>How long the player can't steer after it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Control Lock (s)" ), Range( 0, 10 ), Step( 0.05f )]
	public float ControlLock { get => P.Number( LockName ); set => Change( LockName, value ); }
	/// <summary>How long they fly at full speed before they slow down and fall.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Keep Speed For (s)" ), Range( 0, 10 ), Step( 0.05f ), ShowIf( nameof( IsRing ), true )]
	public float KeepSpeed { get => P.Number( "KeepVelocity" ); set => Change( "KeepVelocity", value ); }
	/// <summary>Whoever is faster already gets its speed as well; otherwise they keep their own.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Slows Down Too" ), ShowIf( nameof( IsRing ), false )]
	public bool Exact { get => P.Flag( "isOverrideVelocity" ); set => Change( "isOverrideVelocity", value ); }
	/// <summary>Whoever touches it starts from its middle.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Pulls to Its Middle" )]
	public bool Centred { get => P.Flag( PlaceName ); set => Change( PlaceName, value ); }
	/// <summary>Unseen it works all the same, as some of the game's own do.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Visible" )]
	public bool Visible { get => IsSeen; set => See( value ); }

	protected override void Begin()
	{
		if ( P.Flag( "eventDriven" ) ) gone = true;
	}

	public override void Signal( StageSignal signal )
	{
		gone = signal != StageSignal.On;
		if ( P.Flag( "challengeParam.isWait" ) || P.Flag( "isWaitAppear" ) && Source.Called ) Show( !gone );
	}

	protected override void Touched( IStageActor who )
	{
		if ( gone || who.Riding ) return;
		bool ring = IsRing;
		// In the stages a ring's back, not its front, points at the next one. The large ones of the islands stand the other way round.
		// The sandbox puts things down with their front towards the player, so one from the menu throws them on, too.
		var way = Direction( 0, 0, ring && Source.Class != "ExDashRing" ? -1 : 1 );
		float speed = P.Number( "speed" ) * M;
		// Whoever is faster already keeps the speed, unless the panel is set to override it.
		if ( !ring && !P.Flag( "isOverrideVelocity" ) ) speed = MathF.Max( speed, Vector3.Dot( who.Velocity, way ) );
		who.Launch( new StageLaunch
		{
			Velocity = way * speed,
			From = P.Flag( ring ? "PosConst" : "isPosConst" ) ? WorldPosition : null,
			NoControl = P.Number( ring ? "OutOfControl" : "ocTime" ),
			KeepTime = P.Number( ring ? "KeepVelocity" : "ocTime" ),
			Grounded = !ring,
		} );

		var (cue, effect) = Source?.Class switch
		{
			"DashRoller" => ("obj_dashroller", null),
			"ExDashRing" => ("obj_new_exdashring", "ef_ob_exdashring01"),
			"PhotonDashRing" or "MOLPhotonDashRing" => ("obj_dashring", "ef_so_skill_airtrick_obj01"),
			_ => P.Text( "visual" ) switch
			{
				"WaterDashRing" when ring => ("obj_surf_dashring", "ef_ob_waterdashring01"),
				"WaterDashRing" or "WaterDashRingSV" => ("obj_surf_dashpanel", "ef_ob_waterdashring02"),
				var look when look.Contains( "Rainbow" ) => ("obj_rainbowring", "ef_ob_rainbowring01"),
				"HeartRing" => ("obj_dashring", "ef_ob_dashring01_heart"),
				_ when ring => ("obj_dashring", "ef_ob_dashring01"),
				_ => ("obj_dashpanel", null),
			},
		};
		Sound( cue );
		if ( effect is not null ) Effect( effect );

		Fire();
		// The rings of a challenge call each other up one after the other.
		StageEvents.Get( Scene ).Send( P.Ids( "challengeParam.nextObjects" ), StageSignal.On, 0 );
		if ( !P.Flag( "challengeParam.isOnece" ) ) return;
		gone = true;
		Show( false );
	}
}

/// <summary>Speeds up whoever grinds through it.</summary>
[Title( "Dash Rail" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "double_arrow" )]
public sealed class GrindBoosterGimmick : StageGimmick
{
	/// <summary>Sonic Frontiers has one for both ways, with a speed for each.</summary>
	[Property, Hide, JsonIgnore] public bool BothWays => P.Has( "frontParam.frontSpeed" );

	[Property, JsonIgnore, ClientEditable, Title( "Speed (m/s)" ), Range( 1, 200 ), Step( 1 ), ShowIf( nameof( BothWays ), false )]
	public float Speed { get => P.Number( "speed" ); set => Change( "speed", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Speed Forward (m/s)" ), Range( 1, 200 ), Step( 1 ), ShowIf( nameof( BothWays ), true )]
	public float FrontSpeed { get => P.Number( "frontParam.frontSpeed" ); set => Change( "frontParam.frontSpeed", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Speed Backward (m/s)" ), Range( 1, 200 ), Step( 1 ), ShowIf( nameof( BothWays ), true )]
	public float BackSpeed { get => P.Number( "backParam.backSpeed" ); set => Change( "backParam.backSpeed", value ); }
	/// <summary>Whoever is faster already gets its speed as well; otherwise they keep their own.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Slows Down Too" )]
	public bool Exact { get => P.Flag( "isOverrideVelocity" ); set => Change( "isOverrideVelocity", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Pushes Backward" ), ShowIf( nameof( BothWays ), false )]
	public bool Reverse { get => P.Flag( "reverse" ); set => Change( "reverse", value ); }
	/// <summary>Unseen it works all the same, as some of the game's own do.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Visible" )]
	public bool Visible { get => IsSeen; set => See( value ); }

	protected override void Touched( IStageActor who )
	{
		// Sonic Frontiers has one for both ways, with numbers for each: it speeds one up the way one comes.
		bool both = BothWays, back = both && Vector3.Dot( who.Velocity, Direction( 0, 0, 1 ) ) < 0;
		string set = !both ? "" : back ? "backParam.back" : "frontParam.front";
		var way = Direction( 0, 0, P.Flag( "reverse" ) || back ? -1 : 1 );
		float speed = P.Number( set + "speed" ) * M;
		if ( !P.Flag( "isOverrideVelocity" ) ) speed = MathF.Max( speed, Vector3.Dot( who.Velocity, way ) );
		StagePath rail = null;
		float at = 0;
		foreach ( var path in StageRails.Get( Scene ).Rails )
			if ( path.Nearest( WorldPosition, 1.5f * M, out at ) )
			{
				rail = path;
				break;
			}
		if ( rail.IsValid() ) who.Ride( rail, at, speed * MathF.Sign( Vector3.Dot( rail.At( at ).Forward, way ) ) );
		else who.Launch( new StageLaunch { Velocity = way * speed, NoControl = P.Number( set + "ocTime" ), KeepTime = P.Number( set + "ocTime" ) } );
		Sound( "obj_grindbooster" );
		Fire();
	}
}

/// <summary>
/// Ramps that throw whoever is fast enough. The usual ones send them along a curve the designers shaped: how far, how high,
/// how it leaves the ramp and how it comes down. Those on water and in the sixth world throw at a speed that depends on
/// how fast one arrives.
/// </summary>
[Title( "Jump Panel" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "moving" )]
public sealed class JumpBoardGimmick : StageGimmick
{
	/// <summary>How steep the ramps are, from the game's code: the curve leaves them at this angle.</summary>
	const float RampAngle = 30 * MathF.PI / 180;

	/// <summary>Those that throw along a curve; the others go by how fast one arrives.</summary>
	[Property, Hide, JsonIgnore] public bool HasCurve => P.Number( "distance" ) > 0;

	/// <summary>How far it throws.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Distance (m)" ), Range( 5, 250 ), Step( 1 ), ShowIf( nameof( HasCurve ), true )]
	public float Distance { get => P.Number( "distance" ); set => Change( "distance", value ); }
	/// <summary>How much higher than the ramp they arrive.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Height (m)" ), Range( -50, 100 ), Step( 1 ), ShowIf( nameof( HasCurve ), true )]
	public float Rise { get => P.Number( "height" ); set => Change( "height", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "To the Left (m)" ), Range( -100, 100 ), Step( 1 ), ShowIf( nameof( HasCurve ), true )]
	public float Aside { get => P.Number( "distanceX" ); set => Change( "distanceX", value ); }
	/// <summary>How fast they fly.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Speed (m/s)" ), Range( 10, 150 ), Step( 1 ), ShowIf( nameof( HasCurve ), true )]
	public float Speed { get => P.Number( "impulseSpeedOn", 35 ); set => Change( "impulseSpeedOn", value ); }
	/// <summary>How long the player can't steer after it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Control Lock (s)" ), Range( 0, 10 ), Step( 0.05f ), ShowIf( nameof( HasCurve ), true )]
	public float ControlLock { get => P.Number( "outOfControl" ); set => Change( "outOfControl", value ); }
	/// <summary>How steeply they come down.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Landing Angle (degrees)" ), Range( -20, 90 ), Step( 1 ), ShowIf( nameof( HasCurve ), true )]
	public float Steepness { get => P.Number( "inAngle" ); set => Change( "inAngle", value ); }
	/// <summary>How long the flight keeps to the angle of the ramp.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Curve at the Ramp" ), Range( 0.1f, 4 ), Step( 0.1f ), ShowIf( nameof( HasCurve ), true )]
	public float OutStrength { get => P.Number( "outStrength" ); set => Change( "outStrength", value ); }
	/// <summary>How early the flight bends down.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Curve at the End" ), Range( 0.1f, 4 ), Step( 0.1f ), ShowIf( nameof( HasCurve ), true )]
	public float InStrength { get => P.Number( "inStrength" ); set => Change( "inStrength", value ); }

	StagePath curve;
	StageParameters curveOf;

	protected override void OnFixedUpdate()
	{
		if ( !Inside.Any() || GetComponentInChildren<ModelCollider>( true ) is not { } ramp ) return;
		// The ramp seen from the object, in front of which it rises. A model that is only a shape has no bounds of its own.
		var size = BBox.FromPoints( ramp.LocalBounds.Corners.Select( c => WorldTransform.PointToLocal( ramp.WorldTransform.PointToWorld( c ) ) ) );
		var ahead = Direction( 0, 0, 1 ).WithZ( 0 ).Normal;
		foreach ( var who in Inside.ToArray() )
		{
			// Just before they would run into the foot of the ramp, which would stop them.
			float pace = Vector3.Dot( who.Velocity, ahead );
			var place = WorldTransform.PointToLocal( who.GameObject.WorldPosition );
			if ( pace < 1 || who.Riding || MathF.Abs( place.y - size.Center.y ) > size.Extents.y + 0.3f * M || place.z > size.Maxs.z || place.x > size.Maxs.x || place.x + pace * Time.Delta * 2 + 0.5f * M < size.Mins.x ) continue;
			// The flight starts at the upper edge, wherever on the ramp they were.
			var edge = new Vector3( size.Maxs.x, 0, size.Maxs.z + 0.3f * M );
			if ( P.Number( "distance" ) > 0 ) Follow( who, WorldTransform.PointToWorld( edge ) );
			else if ( !Throw( who, WorldTransform.PointToWorld( edge.WithY( place.y ) ), pace ) ) continue;
			Sound( Source?.Class switch { "JumpBoardSurf" => "obj_surf_jump_board", "JumpBoardW6" => "obj_z06_jump_board", _ => "obj_jump_board" } );
			Fire();
		}
	}

	void Follow( IStageActor who, Vector3 edge )
	{
		if ( curveOf != P && curve.IsValid() ) curve.GameObject.Destroy(); // its settings were changed
		if ( curveOf != P || !curve.IsValid() ) (curve, curveOf) = (Curve( edge ), P);
		who.Ride( curve, 0, P.Number( "impulseSpeedOn", 35 ) * M );
		(who as StageActor)?.Hold( P.Number( "outOfControl" ) );
	}

	/// <summary>
	/// The game's own curve (Hermite): it leaves at the angle of the ramp and arrives at <c>inAngle</c> below level, each
	/// direction weighing half the distance times its strength.
	/// </summary>
	StagePath Curve( Vector3 edge )
	{
		var way = Direction( P.Number( "distanceX" ), P.Number( "height" ), P.Number( "distance" ) ) * M;
		float down = P.Number( "inAngle" ) * MathF.PI / 180, half = way.Length / 2;
		var leaving = Direction( 0, MathF.Sin( RampAngle ), MathF.Cos( RampAngle ) ) * half * P.Number( "outStrength" );
		var arriving = Direction( 0, -MathF.Sin( down ), MathF.Cos( down ) ) * half * P.Number( "inStrength" );

		var go = new GameObject( GameObject, true, "Curve" );
		go.Flags |= GameObjectFlags.Hidden | GameObjectFlags.NotSaved;
		go.WorldTransform = new Transform( edge );
		var made = go.AddComponent<StagePath>( false ); // a path in use is a rail unless it says otherwise first
		made.Kind = StagePathKind.Object;
		int steps = Math.Max( 8, (int)(way.Length / M) );
		for ( int i = 0; i <= steps; i++ )
		{
			float t = (float)i / steps, t2 = t * t, t3 = t2 * t;
			made.Points.Add( leaving * (t3 - 2 * t2 + t) + way * (3 * t2 - 2 * t3) + arriving * (t3 - t2) );
			made.Ups.Add( Vector3.Up );
		}
		made.Enabled = true;
		return made;
	}

	/// <summary>The strongest throw their speed is enough for.</summary>
	bool Throw( IStageActor who, Vector3 edge, float pace )
	{
		string set = null;
		float most = float.MinValue;
		for ( int i = 0, n = P.Count( "launchInfos" ); i < n; i++ )
		{
			float needed = P.Number( $"launchInfos[{i}].threathold" );
			if ( pace < needed * M || needed < most ) continue;
			(most, set) = (needed, $"launchInfos[{i}].");
		}
		if ( set is null || P.Number( set + "firstSpeed" ) <= 0 ) return false;
		float steep = P.Number( set + "elevation" ) * MathF.PI / 180;
		who.Launch( new StageLaunch
		{
			From = edge,
			Velocity = Direction( 0, MathF.Sin( steep ), MathF.Cos( steep ) ) * P.Number( set + "firstSpeed" ) * M,
			NoControl = P.Number( set + "outOfControl" ),
			KeepDistance = P.Number( set + "keepVelocityDistance" ) * M,
		} );
		return true;
	}
}

/// <summary>When a fan runs.</summary>
public enum FanRuns { [Title( "Always" )] Always, [Title( "On and Off" )] Cycle, [Title( "Never" )] Never }

/// <summary>Air that lifts whoever is in it.</summary>
[Title( "Fan" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "air" )]
public sealed class FanGimmick : StageGimmick
{
	/// <summary>How fast it lifts.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Wind (m/s)" ), Range( 1, 200 ), Step( 1 )]
	public float Wind { get => P.Number( "velocity", 30 ); set => Change( "velocity", value ); }
	/// <summary>How high the wind carries.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Reach (m)" ), Range( 1, 100 ), Step( 1 )]
	public float Reach
	{
		get => P.Number( "length", 20 );
		set
		{
			Change( "length", value );
			foreach ( var air in GetComponents<BoxCollider>( true ).Where( c => c.IsTrigger ) )
				(air.Scale, air.Center) = (air.Scale.WithZ( value * M ), air.Center.WithZ( value * M / 2 ));
		}
	}
	[Property, JsonIgnore, ClientEditable, Title( "Runs" )]
	public FanRuns Runs
	{
		get => P.Text( "type" ) switch { "TYPE_CYCLE" => FanRuns.Cycle, "TYPE_OFF" => FanRuns.Never, _ => FanRuns.Always };
		set
		{
			Change( "type", value switch { FanRuns.Cycle => "TYPE_CYCLE", FanRuns.Never => "TYPE_OFF", _ => "TYPE_ON" } );
			off = value == FanRuns.Never;
		}
	}
	[Property, JsonIgnore, ClientEditable, Title( "On For (s)" ), Range( 0, 30 ), Step( 0.1f ), ShowIf( nameof( Runs ), FanRuns.Cycle )]
	public float OnTime { get => P.Number( "durOn" ); set => Change( "durOn", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Off For (s)" ), Range( 0, 30 ), Step( 0.1f ), ShowIf( nameof( Runs ), FanRuns.Cycle )]
	public float OffTime { get => P.Number( "durOff" ); set => Change( "durOff", value ); }

	bool off, blew;
	CuePlayback hum;

	protected override void Begin() => off = P.Flag( "eventDriven" ) || P.Is( "type", "TYPE_OFF" );

	public override void Signal( StageSignal signal ) => off = signal != StageSignal.On;

	bool Blowing
	{
		get
		{
			if ( off ) return false;
			if ( !P.Is( "type", "TYPE_CYCLE" ) ) return true;
			float on = P.Number( "durOn" ), cycle = on + P.Number( "durOff" );
			return cycle <= 0 || (Time.Now + P.Number( "phase" )) % cycle < on;
		}
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		hum?.Stop();
		(hum, blew) = (null, false);
	}

	protected override void OnFixedUpdate()
	{
		bool blows = Blowing;
		if ( blows != blew )
		{
			blew = blows;
			hum?.Stop();
			hum = blows ? StageSounds.Loop( GameObject, P.Is( "model", "BIG" ) ? "obj_fan_big" : "obj_fan" ) : null;
			if ( blows ) StageSounds.Animate( GameObject, loop: true );
		}
		if ( !blows ) return;
		foreach ( var blades in GameObject.Children.Where( c => c.Name == "Blades" ) ) blades.LocalRotation *= Rotation.FromYaw( 720 * Time.Delta );
		var up = Direction( 0, 1, 0 );
		float length = MathF.Max( P.Number( "length" ), 1 ) * M, pull = Rules.Gravity;
		foreach ( var who in Inside.ToArray() )
		{
			if ( who.Riding ) continue;
			// As fast as the fan blows, but no faster than what comes to rest where its reach ends.
			float far = (Vector3.Dot( who.GameObject.WorldPosition - WorldPosition, up ) / length).Clamp( 0, 1 );
			float wanted = MathF.Min( P.Number( "velocity", 30 ) * M, MathF.Sqrt( 2 * pull * length * (1 - far) ) );
			float now = Vector3.Dot( who.Velocity, up ), next = MathX.Approach( now, wanted, 4 * pull * Time.Delta );
			var velocity = who.Velocity + up * (next - now);
			// Characters of the game move by rules of their own and only take whole throws.
			if ( who is StageActor && who.GameObject.GetComponent<Rigidbody>() is { } body )
			{
				who.GameObject.GetComponent<PlayerController>()?.PreventGrounding( 0.1f );
				body.Velocity = velocity;
			}
			else who.Launch( new StageLaunch { Velocity = velocity } );
		}
	}
}
