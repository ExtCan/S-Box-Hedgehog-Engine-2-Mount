using System;

namespace HedgehogEngine2;

/// <summary>
/// A road of wind in Kingdom Valley: a path one glides along like on a rail. Most only blow once the pinwheel in front of
/// them was set turning.
/// </summary>
[Title( "Wind Rail" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "air" )]
public sealed class WindRoadGimmick : StageGimmick
{
	/// <summary>Mount path of the piece of ribbon that is repeated along the road.</summary>
	[Property] public string Ribbon { get; set; }

	StagePath road;
	bool blows;

	protected override void Begin()
	{
		road = StagePath.Find( Scene, P.Text( "pathName" ) );
		// Whatever the path is for otherwise, it carries nobody before it blows.
		if ( road.IsValid() ) road.SetRail( false );
		if ( Source?.Called == true ) Show( false );
		else Blow( false );
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On ) Blow( true );
	}

	void Blow( bool heard )
	{
		if ( blows || !road.IsValid() ) return;
		blows = true;
		Show( true );
		road.SetRail( true );
		if ( !string.IsNullOrEmpty( Ribbon ) && !road.GetComponent<RailModel>().IsValid() )
		{
			var ribbon = road.AddComponent<RailModel>( false );
			ribbon.Source = Ribbon;
			ribbon.Enabled = true;
		}
		if ( heard ) Sound( "obj_z03_windroad_appear" );
		Effect( "ef_ob_windroad_edge01" );
	}
}

/// <summary>The pinwheel at the start of a wind rail: whoever touches it sets it turning, which makes the wind blow and tosses them up into it.</summary>
[Title( "Wind Switch" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "toys" )]
public sealed class PinwheelGimmick : StageGimmick, IHomingTarget
{
	float nextAt;

	Vector3 IHomingTarget.HomingPoint => WorldPosition;
	bool IHomingTarget.CanBeTargeted => Active && Time.Now >= nextAt;
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	protected override void Touched( IStageActor who )
	{
		if ( Time.Now < nextAt || who.Riding ) return;
		nextAt = Time.Now + MathF.Max( P.Number( "ignoreSwingingTime" ), 0.1f );
		StageSounds.Animate( GameObject, P.Is( "animRoll", "Left" ) ? "leftroll" : "rightroll" );
		Sound( "obj_z03_windroadswitch_start" );
		Effect( "ef_ob_windswitch_flash_on01" );

		StageEvents.Get( Scene ).Send( P.Ids( "windRoadList" ), StageSignal.On, 0 );
		// On along their way, no slower and no faster than its settings say, and up.
		var way = who.Velocity.WithZ( 0 );
		float speed = way.Length.Clamp( P.Number( "speedMin" ) * M, P.Number( "speedMax" ) * M );
		who.Launch( new StageLaunch
		{
			Velocity = way.Normal * speed + Vector3.Up * P.Number( "upSpeed" ) * M,
			NoControl = P.Number( "outOfControlTime" ),
			KeepTime = P.Number( "keepVelocityTime" ),
			Pull = StageRules.Current.Gravity,
		} );
		Fire();
	}
}

/// <summary>
/// The great eagle: flies in, waits, and carries whoever takes hold of it along its second path, until it lets go of them.
/// </summary>
[Title( "Eagle" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "flutter_dash" )]
public sealed class EagleGimmick : StageGimmick, IHomingTarget
{
	enum Phase { Waiting, Coming, Hovering, Carrying, Leaving, Gone }

	Phase phase;
	StagePath coming, leaving;
	float at;
	IStageActor rider;
	CuePlayback wings;

	internal override bool Busy => phase is not (Phase.Waiting or Phase.Hovering or Phase.Gone);

	Vector3 IHomingTarget.HomingPoint => WorldPosition;
	bool IHomingTarget.CanBeTargeted => Active && phase is Phase.Coming or Phase.Hovering;
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	protected override void Begin()
	{
		coming = StagePath.Find( Scene, P.Text( "start.pathName" ) );
		leaving = StagePath.Find( Scene, P.Text( "end.pathName" ) );
		if ( P.Flag( "eventDriven" ) ) Show( false );
		else Come();
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On && phase == Phase.Waiting ) Come();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		wings?.Stop();
		wings = null;
	}

	void Come()
	{
		Show( true );
		Set( coming.IsValid() ? Phase.Coming : Phase.Hovering, coming.IsValid() ? "move_free_loop" : "hover_loop" );
	}

	void Set( Phase next, string motion )
	{
		(phase, at) = (next, 0);
		StageSounds.Animate( GameObject, motion, loop: true );
		wings ??= StageSounds.Loop( GameObject, "obj_z03_eagle_fly" );
	}

	protected override void Touched( IStageActor who )
	{
		if ( rider is not null || !leaving.IsValid() || phase is not (Phase.Coming or Phase.Hovering) ) return;
		rider = who;
		Set( Phase.Carrying, "move_f_loop" );
		Fire();
	}

	/// <summary>Moves on along a path; true at its end.</summary>
	bool Fly( StagePath path, string set )
	{
		at += P.Number( set + "speed" ) * M * Time.Delta;
		bool back = P.Flag( set + "isReverse" );
		var place = path.At( back ? path.Length - at : at );
		WorldPosition = place.Position;
		var ahead = back ? -place.Forward : place.Forward;
		WorldRotation = Rotation.LookAt( ahead, P.Flag( "isRotateNormal" ) && rider is null ? place.Up : Vector3.Up );
		return at >= path.Length;
	}

	protected override void OnFixedUpdate()
	{
		switch ( phase )
		{
			case Phase.Coming:
				if ( Fly( coming, "start." ) ) Set( Phase.Hovering, "hover_loop" );
				break;
			case Phase.Carrying:
			{
				bool over = Fly( leaving, "end." ) || at >= P.Number( "releaseDistance" ) * M;
				if ( rider?.GameObject.IsValid() != true ) over = true;
				else
				{
					var velocity = WorldRotation.Forward * P.Number( "end.speed" ) * M;
					float tall = rider.GameObject.GetComponent<PlayerController>() is { } player ? player.BodyHeight : 0;
					// Hanging by the hands below its feet.
					if ( over ) rider.Launch( new StageLaunch { Velocity = velocity, NoControl = 0.1f, Pull = StageRules.Current.Gravity } );
					else rider.Launch( new StageLaunch { Velocity = velocity, From = WorldPosition - Vector3.Up * tall, NoControl = 0.1f, KeepTime = 0.1f } );
				}
				if ( !over ) break;
				float from = at;
				rider = null;
				Set( Phase.Leaving, "move_free_loop" );
				at = from;
				break;
			}
			case Phase.Leaving:
				if ( !Fly( leaving, "end." ) ) break;
				phase = Phase.Gone;
				wings?.Stop();
				wings = null;
				Show( false );
				break;
		}
	}
}

/// <summary>
/// A column of water. Whoever steps into it is carried up and held at the top; jumping from there gives its own height.
/// </summary>
[Title( "Geyser" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "water_drop" )]
public sealed class GeyserGimmick : StageGimmick
{
	/// <summary>Heights of the three sizes and the radius of the water, metres, from the game's code.</summary>
	public const float Radius = 1.25f;
	public static float HeightOf( StageParameters p ) => p.Text( "size" ) switch { "SIZE_M" => 8, "SIZE_L" => 10, _ => 5 };

	/// <summary>
	/// The water, one effect for each size. The names without "_lod0" stand for this one near by and a plainer one far away.
	/// </summary>
	string Water => $"ef_geyser_splash0{P.Text( "size" ) switch { "SIZE_M" => 2, "SIZE_L" => 3, _ => 1 }}_lod0";

	bool off, up;
	float since;
	HedgehogEffect water;
	readonly HashSet<IStageActor> carried = new();
	/// <summary>Those on their way up from a jump.</summary>
	readonly HashSet<IStageActor> jumped = new();

	protected override void Begin()
	{
		off = P.Flag( "eventDriven" );
		since = P.Is( "timeType", "TIME_GLOBAL" ) && !off ? 0 : Time.Now;
	}

	public override void Signal( StageSignal signal )
	{
		off = signal != StageSignal.On;
		since = Time.Now + P.Number( "firstWaitTime" );
		if ( P.Ids( "enemy" ).FirstOrDefault() is var id && !off && StageEvents.Get( Scene ).Find( id ) is { } enemy && StageActor.Of( enemy.GameObject ) is { } who )
			who.Launch( new StageLaunch { Velocity = Vector3.Up * P.Number( "jumpSpeed" ) * M, KeepTime = P.Number( "keepVelocityTime" ) } );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		// Water that is switched off with its object would start again with it, also between two eruptions.
		foreach ( var effect in GetComponentsInChildren<HedgehogEffect>( true ).ToArray() ) effect.GameObject.Destroy();
		up = false;
	}

	bool Erupting
	{
		get
		{
			if ( off || Time.Now < since ) return false;
			if ( P.Flag( "keepRise" ) ) return true;
			float rest = P.Number( "disableTime" ), cycle = rest + P.Number( "enableTime" );
			return cycle <= 0 || (Time.Now - since) % cycle >= rest;
		}
	}

	protected override void OnFixedUpdate()
	{
		bool erupts = Erupting;
		if ( erupts != up )
		{
			// Its model is only the hole in the ground, which stays.
			up = erupts;
			if ( water.IsValid() ) water.Stop();
			water = up && !Application.IsHeadless && He2Mount.Find( "shadowgenerations" ) is { } mount ? He2Effects.PlayOn( GameObject, mount, null, Water ) : null;
		}
		carried.RemoveWhere( w => !w.GameObject.IsValid() || !up );
		if ( !up ) return;

		var way = Direction( 0, 1, 0 );
		// One metre below the top is where one stays.
		float top = (HeightOf( P ) - 1) * M, gravity = StageRules.Current.Gravity;
		foreach ( var who in Inside.ToArray() )
		{
			if ( who.Riding ) continue;
			// Someone who has jumped is not pulled back before they sink again.
			if ( jumped.Contains( who ) && Vector3.Dot( who.Velocity, way ) > 0 ) continue;
			jumped.Remove( who );
			if ( carried.Add( who ) ) Sound( "obj_z04_geyser_touch" );
			float high = Vector3.Dot( who.GameObject.WorldPosition - WorldPosition, way );
			if ( who.WantsJump )
			{
				carried.Remove( who );
				jumped.Add( who );
				who.Launch( new StageLaunch { Velocity = who.Velocity.WithZ( 0 ) + way * P.Number( "jumpSpeed" ) * M, NoControl = P.Number( "outOfControl" ), KeepTime = P.Number( "keepVelocityTime" ), Pull = gravity } );
				Sound( "obj_z04_geyser_jump2" );
				continue;
			}
			// Someone on their way out over the top is not pulled back.
			if ( high > top + M && Vector3.Dot( who.Velocity, way ) > 0 ) continue;
			float rise = MathF.Min( P.Number( "riseSpeed" ) * M, MathF.Max( 0, top - high ) / Time.Delta );
			who.Launch( new StageLaunch { Velocity = who.Velocity.WithZ( 0 ) + way * rise, KeepTime = 0.05f, Pull = gravity } );
		}
	}

	protected override void Left( IStageActor who )
	{
		carried.Remove( who );
		jumped.Remove( who );
	}
}

/// <summary>
/// A rope across a gap that gives under whoever lands on it and throws them back up: higher with every landing in a row,
/// and highest after a stomp.
/// </summary>
[Title( "Jump Rope" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "linear_scale" )]
public sealed class JumpRopeGimmick : StageGimmick
{
	/// <summary>How far the rope sinks for each of its four throws, metres, from the game's code.</summary>
	static readonly float[] depths = [1, 2, 3, 5];

	/// <summary>The game hands the throw over a little before the rope is straight again.</summary>
	const float ThrowAt = 0.95f;

	const float Thickness = 0.1f;

	RopeModel rope;
	IStageActor who;
	int level;
	float since, spot, sway, chainUntil;

	internal override bool Busy => who is not null;

	protected override void Begin() => rope = GetComponent<RopeModel>( true );

	/// <summary>Seconds the rope takes down and up again.</summary>
	float Period => MathF.Max( 2 * depths[level] / MathF.Max( P.Number( $"spring[{level}].firstSpeed" ), 1 ), 0.05f );

	protected override void Touched( IStageActor visitor )
	{
		if ( who is not null || visitor.Riding || visitor.Velocity.z > 1 ) return;
		bool stomp = visitor.GameObject.GetComponent<PlayableCharacter>() is { State: Characters.MoveState.Stomp };
		level = stomp ? 3 : Time.Now < chainUntil ? Math.Min( level + 1, 2 ) : 0;
		(who, since) = (visitor, Time.Now);
		// Where along the rope they landed; it bends there.
		spot = Vector3.Dot( visitor.GameObject.WorldPosition - WorldPosition, Direction( 1, 0, 0 ) );
		Sound( "obj_z03_jumprope" );
	}

	float Sag => who is null ? 0 : -MathF.Sin( ((Time.Now - since) / Period).Clamp( 0, 1 ) * MathF.PI ) * depths[level] * M;

	protected override void OnFixedUpdate()
	{
		if ( who is null )
		{
			// Trembles on for a while after a throw.
			if ( Time.Now < since + 2 ) Bend( sway * MathF.Cos( (Time.Now - since) * 25 ) * MathF.Max( 0, 1 - (Time.Now - since) / 2 ) );
			return;
		}
		if ( !who.GameObject.IsValid() )
		{
			who = null;
			return;
		}
		float sag = Sag;
		Bend( sag );
		var foot = WorldPosition + Direction( 1, 0, 0 ) * spot + Vector3.Up * (sag + Thickness * M);
		if ( Time.Now - since < Period * ThrowAt )
		{
			who.Launch( new StageLaunch { From = foot, NoControl = 0.1f, KeepTime = 0.1f } );
			return;
		}
		var set = $"spring[{level}].";
		who.Launch( new StageLaunch { From = foot, Velocity = Direction( 0, 1, 0 ) * P.Number( set + "firstSpeed" ) * M, NoControl = P.Number( set + "outOfControl" ), KeepTime = P.Number( set + "keepVelocityTime" ) } );
		(who, since, sway) = (null, Time.Now, 0.15f * M);
		// Up and down again takes this long; whoever is back by then goes on counting.
		chainUntil = Time.Now + 2 * P.Number( set + "firstSpeed" ) * M / StageRules.LaunchGravity + 0.5f;
	}

	void Bend( float sag )
	{
		if ( !rope.IsValid() ) return;
		float at = (spot / MathF.Max( P.Number( "ropeDistance" ) * M / 2, 1 )).Clamp( -0.95f, 0.95f );
		// Straight from both ends to the feet when someone is on it, a wave otherwise.
		if ( who is null ) rope.Bend( x => sag * MathF.Cos( x * MathF.PI / 2 ) );
		else rope.Bend( x => sag * (x < at ? (x + 1) / (at + 1) : (1 - x) / (1 - at)) );
	}
}

/// <summary>
/// Switches of Rail Canyon that change between the blue and the red rails of their area, the signs that show which way the
/// rails go, and the object that says which rails those are.
/// </summary>
[Title( "Track Switch" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "alt_route" )]
public sealed class RailSwitchGimmick : StageGimmick, Component.IDamageable
{
	/// <summary>Mount paths of the pieces of a blue and a red rail, on the object that knows the rails.</summary>
	[Property] public string BlueRail { get; set; }
	[Property] public string RedRail { get; set; }

	bool red;
	float nextAt;

	protected override void Begin()
	{
		if ( Source?.Class == "RailSwitchPathController" ) Turn( P.Is( "defaultPathType", "Red" ) );
		else if ( Scene.GetComponentsInChildren<RailSwitchGimmick>( true ).FirstOrDefault( s => s.Source?.Class == "RailSwitchPathController" && s.P.Whole( "switchId" ) == P.Whole( "switchId" ) ) is { } knows )
			Turn( knows.begunRed );
	}

	bool begunRed => red || P.Is( "defaultPathType", "Red" ) && nextAt == 0;

	protected override void Touched( IStageActor who )
	{
		if ( Source?.Class == "RailSwitch" && !P.Flag( "enableSpearTrigger" ) ) Press();
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Source?.Class == "RailSwitch" && P.Flag( "enableSpearTrigger" ) && damage.Tags.Has( HomingTags.Spear ) ) Press();
	}

	void Press()
	{
		if ( Time.Now < nextAt ) return;
		nextAt = Time.Now + P.Number( "collisionTime" );
		Sound( "obj_z02_railswitch_change" );
		bool next = !red;
		int id = P.Whole( "switchId" );
		foreach ( var part in Scene.GetComponentsInChildren<RailSwitchGimmick>( true ).Where( s => s.P.Whole( "switchId" ) == id ).ToArray() ) part.Turn( next );
		Fire();
	}

	void Turn( bool toRed )
	{
		red = toRed;
		foreach ( var part in GameObject.Children )
			if ( part.Name == "Blue" ) part.Enabled = !red;
			else if ( part.Name == "Red" ) part.Enabled = red;
		if ( Source?.Class != "RailSwitchPathController" ) return;
		for ( int i = 1; i <= 5; i++ )
		{
			Open( P.Text( $"bluePathName{i}" ), !red, BlueRail );
			Open( P.Text( $"redPathName{i}" ), red, RedRail );
		}
	}

	void Open( string name, bool open, string piece )
	{
		if ( StagePath.Find( Scene, name ) is not { } rail ) return;
		rail.SetRail( open );
		var look = rail.GetComponent<RailModel>( true );
		if ( !look.IsValid() )
		{
			if ( string.IsNullOrEmpty( piece ) ) return;
			look = rail.AddComponent<RailModel>( false );
			look.Source = piece;
		}
		look.Enabled = open;
		foreach ( var cap in rail.GameObject.Children.Where( c => c.Name == "Cap" ) ) cap.Enabled = open;
	}
}

/// <summary>
/// Holds whoever flies into it for a moment and asks for a button: the right one in time throws them on, the wrong one or
/// none lets them drop.
/// </summary>
[Title( "Four-way Cannon" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "gamepad" )]
public sealed class JumpSelectorGimmick : StageGimmick, IHomingTarget
{
	IStageActor who;
	float since, freeAt;
	bool spent;
	CuePlayback ticking;

	internal override bool Busy => who is not null;

	Vector3 IHomingTarget.HomingPoint => WorldPosition;
	bool IHomingTarget.CanBeTargeted => Active && who is null && !spent && Time.Now >= freeAt;
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	protected override void Touched( IStageActor visitor )
	{
		if ( who is not null || spent || Time.Now < freeAt || visitor.Riding ) return;
		(who, since) = (visitor, Time.Now);
		ticking = StageSounds.Loop( GameObject, "obj_jumpselector_timer" );
	}

	protected override void OnFixedUpdate()
	{
		if ( who is null ) return;
		if ( !who.GameObject.IsValid() )
		{
			End();
			return;
		}
		bool person = who.GameObject.GetComponent<PlayerController>().IsValid(), up = P.Is( "type", "JUMP" ) || P.Is( "type", "SELECT" );
		bool jump = who.WantsJump, attack = who.WantsAttack;
		// Things have no buttons to press; they go on as if they had.
		if ( !person ) (jump, attack) = (up, !up);
		if ( jump && up ) Throw( "launchJump.", Direction( 0, 1, 0 ) );
		else if ( attack && !P.Is( "type", "JUMP" ) ) Throw( "launchAttack.", Direction( 0, 0, 1 ) );
		else if ( jump || attack || Time.Now > since + P.Number( "inputTime" ) )
		{
			who.Launch( new StageLaunch { NoControl = P.Number( "outOfControlMiss" ), Pull = StageRules.Current.Gravity } );
			StageSounds.Animate( GameObject, "miss" );
			Sound( "obj_jumpselector_ng" );
			End();
		}
		else who.Launch( new StageLaunch { From = WorldPosition - Vector3.Up * 0.9f * M, NoControl = 0.1f, KeepTime = 0.1f } );
	}

	void Throw( string set, Vector3 way )
	{
		who.Launch( new StageLaunch { From = WorldPosition, Velocity = way * P.Number( set + "firstSpeed" ) * M, NoControl = P.Number( set + "outOfControl" ), KeepDistance = P.Number( set + "keepVelocityDistance" ) * M } );
		StageSounds.Animate( GameObject, "correct" );
		Sound( "obj_jumpselector_ok" );
		Effect( "ef_ob_jumpselector_jump01" );
		spent = !P.Flag( "reusable" );
		End();
	}

	void End()
	{
		ticking?.Stop();
		(who, ticking, freeAt) = (null, null, Time.Now + 0.5f);
	}
}

/// <summary>The turning drums of the space colony. Solid and turning; that they pull one onto themselves is up to the character.</summary>
[Title( "Spinning Drum" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "sync" )]
public sealed class DrumGimmick : StageGimmick
{
	CuePlayback hum;
	Rotation home;

	protected override void Begin() => home = WorldRotation;

	protected override void OnEnabled() => hum = StageSounds.Loop( GameObject, "obj_z01_gcylinder" );

	protected override void OnDisabled()
	{
		base.OnDisabled();
		hum?.Stop();
		hum = null;
	}

	protected override void OnFixedUpdate()
	{
		float way = P.Text( "rotationDir" ) switch { "Left" => 1, "Right" => -1, _ => 0 };
		if ( way == 0 ) return;
		// Its rotationSpeed is how fast it carries someone round; the drum itself turns at this rate, from the game's code.
		const float degrees = 0.35f * 180 / MathF.PI;
		WorldRotation = home * Rotation.FromYaw( way * degrees * Time.Now % 360 );
	}
}
