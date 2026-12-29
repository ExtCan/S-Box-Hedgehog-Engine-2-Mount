using System;

namespace HedgehogEngine2;

/// <summary>Springs of every kind: throws whoever touches it along its own up, first at a steady speed, then in an arc.</summary>
[Title( "Spring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "expand" )]
public sealed class SpringGimmick : StageGimmick, IHomingTarget
{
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
			Velocity = Direction( 0, 1, 0 ) * P.Number( "firstSpeed" ) * M,
			From = Source?.Class == "WideSpring" ? null : WorldPosition,
			NoControl = P.Number( "outOfControl" ),
			KeepDistance = P.Number( "keepVelocityDistance" ) * M,
		} );
		StageSounds.Animate( GameObject );
		Sound( Source?.Class switch { "SpringEgg" => "obj_springegg", "WideSpring" => "obj_widespring", _ => "obj_spring" } );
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
	bool IHomingTarget.CanBeTargeted => Active && !spent && !off;
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;
}

/// <summary>Trap springs open for a while and throw at an angle.</summary>
[Title( "Trap Spring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "expand" )]
public sealed class TrapSpringGimmick : StageGimmick
{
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

/// <summary>Dash panels, dash rollers and dash rings: a push along the object's forward; a ring throws out at its back.</summary>
[Title( "Dash" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "double_arrow" )]
public sealed class DashGimmick : StageGimmick
{
	bool gone;

	/// <summary>Rings throw through the air, everything else pushes along the ground.</summary>
	bool IsRing => Source?.Class.Contains( "Ring" ) == true;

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
		// In the stages a ring's back, not its front, points at the next one.
		var way = Direction( 0, 0, ring ? -1 : 1 );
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
			"PhotonDashRing" or "MOLPhotonDashRing" => ("obj_dashring", "ef_so_skill_airtrick_obj01"),
			_ => P.Text( "visual" ) switch
			{
				"WaterDashRing" when ring => ("obj_surf_dashring", "ef_ob_waterdashring01"),
				"WaterDashRing" or "WaterDashRingSV" => ("obj_surf_dashpanel", "ef_ob_waterdashring02"),
				var look when look.Contains( "Rainbow" ) => ("obj_rainbowring", "ef_ob_rainbowring01"),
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
	protected override void Touched( IStageActor who )
	{
		var way = Direction( 0, 0, P.Flag( "reverse" ) ? -1 : 1 );
		float speed = P.Number( "speed" ) * M;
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
		else who.Launch( new StageLaunch { Velocity = way * speed, NoControl = P.Number( "ocTime" ), KeepTime = P.Number( "ocTime" ) } );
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

	StagePath curve;

	protected override void OnFixedUpdate()
	{
		if ( !Inside.Any() || GetComponentInChildren<ModelCollider>( true ) is not { } ramp ) return;
		var size = ramp.LocalBounds; // a model that is only a shape has no bounds of its own
		var ahead = Direction( 0, 0, 1 ).WithZ( 0 ).Normal;
		foreach ( var who in Inside.ToArray() )
		{
			// Just before they would run into the foot of the ramp, which would stop them.
			float pace = Vector3.Dot( who.Velocity, ahead );
			var place = ramp.WorldTransform.PointToLocal( who.GameObject.WorldPosition );
			if ( pace < 1 || who.Riding || MathF.Abs( place.y - size.Center.y ) > size.Extents.y + 0.3f * M || place.z > size.Maxs.z || place.x > size.Maxs.x || place.x + pace * Time.Delta * 2 + 0.5f * M < size.Mins.x ) continue;
			// The flight starts at the upper edge, wherever on the ramp they were.
			var edge = new Vector3( size.Maxs.x, 0, size.Maxs.z + 0.3f * M );
			if ( P.Number( "distance" ) > 0 ) Follow( who, ramp.WorldTransform.PointToWorld( edge ) );
			else if ( !Throw( who, ramp.WorldTransform.PointToWorld( edge.WithY( place.y ) ), pace ) ) continue;
			Sound( Source?.Class switch { "JumpBoardSurf" => "obj_surf_jump_board", "JumpBoardW6" => "obj_z06_jump_board", _ => "obj_jump_board" } );
			Fire();
		}
	}

	void Follow( IStageActor who, Vector3 edge )
	{
		if ( !curve.IsValid() ) curve = Curve( edge );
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
		go.Flags |= GameObjectFlags.NotSaved;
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

/// <summary>Air that lifts whoever is in it.</summary>
[Title( "Fan" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "air" )]
public sealed class FanGimmick : StageGimmick
{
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
		float length = MathF.Max( P.Number( "length" ), 1 ) * M, pull = StageRules.Current.Gravity;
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
