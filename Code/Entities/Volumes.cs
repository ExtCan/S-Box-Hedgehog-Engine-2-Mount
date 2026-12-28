using System;

namespace HedgehogEngine2;

/// <summary>
/// A space in which something holds for players: it starts when one comes in and ends when they leave. Many wait for a
/// signal first, or work only once.
/// </summary>
public abstract class VolumeGimmick : StageGimmick
{
	bool off, spent;
	readonly HashSet<IStageActor> held = new();

	/// <summary>The game means players when it says nothing else.</summary>
	protected static bool IsPlayer( IStageActor who ) => who.GameObject.GetComponent<PlayerController>().IsValid();

	protected override void Begin() => off = P.Flag( "eventDriven" ) || P.Flag( "isEventDriven" ) || P.Is( "state", "DEFAULTSTATE_OFF" );

	public override void Signal( StageSignal signal )
	{
		off = signal != StageSignal.On;
		if ( off ) foreach ( var who in held.ToArray() ) Let( who );
		else foreach ( var who in Inside.ToArray() ) Touched( who );
	}

	protected sealed override void Touched( IStageActor who )
	{
		if ( off || spent || !IsPlayer( who ) || !held.Add( who ) ) return;
		spent = P.Is( "action", "ACTION_ONCE" ) || P.Is( "condition", "COND_ONCE" ) || P.Is( "condition", "COND_ON_TRIGGER" ) || P.Is( "condition", "COND_TIMER_ONCE" ) || P.Flag( "oneTimeOnly" );
		Enter( who );
	}

	protected sealed override void Left( IStageActor who ) => Let( who );

	void Let( IStageActor who )
	{
		if ( held.Remove( who ) && who.GameObject.IsValid() ) Leave( who );
	}

	protected override void OnDisabled()
	{
		foreach ( var who in held.ToArray() ) Let( who );
		base.OnDisabled();
	}

	protected virtual void Enter( IStageActor who ) { }
	protected virtual void Leave( IStageActor who ) { }
}

/// <summary>Stretches where the player runs by themselves along a path and only steers to the sides.</summary>
[Title( "Autorun" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "directions_run" )]
public sealed class AutorunGimmick : VolumeGimmick
{
	// Triggers start or end it as one passes; volumes hold it while one is inside.
	bool IsTrigger => P.Has( "passPlane.width" );

	protected override void Enter( IStageActor who )
	{
		if ( P.Is( "action", "ACT_FINISH" ) )
		{
			who.Autorun( null, 0, 0 );
			return;
		}
		var path = StagePath.Find( Scene, P.Text( "pathName" ) );
		if ( !path.IsValid() ) return;
		// -1 leaves the speed to the character.
		float speed = MathF.Max( 0, MathF.Max( P.Number( "speed" ), P.Number( "speedMin" ) ) ), first = P.Number( "initialSpeed" ), still = P.Number( "outOfControlTime" );
		if ( !who.Autorun( path, speed * M, P.Number( "width" ) / 2 * M ) ) return;
		if ( (!P.Flag( "shouldSetInitialSpeed" ) || first <= 0) && still <= 0 ) return;
		path.Nearest( who.GameObject.WorldPosition, 50 * M, out float at );
		var way = path.At( at ).Forward;
		who.Launch( new StageLaunch { Velocity = way * MathF.Max( first * M, Vector3.Dot( who.Velocity, way ) ), NoControl = still, Grounded = true } );
	}

	protected override void Leave( IStageActor who )
	{
		if ( !IsTrigger ) who.Autorun( null, 0, 0 );
	}
}

/// <summary>Turns characters along a path, so that a bend taken at full speed doesn't have to be steered by hand.</summary>
[Title( "Steering Assist" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "turn_slight_right" )]
public sealed class SteeringGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who ) => who.Assist( StagePath.Find( Scene, P.Text( "pathName" ) ) );
	protected override void Leave( IStageActor who ) => who.Assist( null );
}

/// <summary>Takes the controls away for a while: scenes the stage plays while one runs on, and places to stand still in.</summary>
[Title( "No Control" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "videogame_asset_off" )]
public sealed class ControlGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who )
	{
		bool stop = Source?.Class == "HoldPlayerVolume";
		float seconds = P.Number( stop ? "waitTime" : "time" );
		if ( seconds <= 0 ) return;
		var speed = who.Velocity;
		who.Launch( new StageLaunch { Velocity = stop ? 0 : speed, NoControl = seconds, Grounded = MathF.Abs( speed.z ) < 2 * M } );
	}
}

/// <summary>Switches one of the character's moves on or off inside.</summary>
[Title( "Ability Volume" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "block" )]
public sealed class AbilityGimmick : VolumeGimmick
{
	(string Move, bool Allowed) Rule => Source?.Class switch
	{
		"TimeStopBanVolume" => ("TimeStop", false),
		"DWingBanVolume" => ("DWing", false),
		"WallBreakawayVolume" => ("WallRun", false),
		_ => (P.Text( "abilityType" ), P.Flag( "enable" )),
	};

	protected override void Enter( IStageActor who ) => who.Allow( Rule.Move, Rule.Allowed );

	// A volume that allows a move ends a ban from an earlier one; it doesn't take anything back when left.
	protected override void Leave( IStageActor who )
	{
		if ( !Rule.Allowed ) who.Allow( Rule.Move, true );
	}
}

/// <summary>A ledge that only lets one jump off at a set speed, so that nobody overshoots what comes next.</summary>
[Title( "Edge Jump" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "moving" )]
public sealed class EdgeJumpGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who )
	{
		float speed = who.Velocity.Length;
		if ( speed < P.Number( "minSpeed" ) * M ) return;
		float wanted = P.Number( speed > P.Number( "setSpeedNormal" ) * M ? "setSpeedBoost" : "setSpeedNormal" ) * M;
		who.Launch( new StageLaunch { Velocity = who.Velocity.Normal * wanted, NoControl = P.Number( "outOfControlTime" ) } );
	}
}

/// <summary>Brings a layer of the stage or takes it away when someone passes.</summary>
[Title( "Layer Switch" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "layers" )]
public sealed class LayerGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who ) => StageEvents.Get( Scene ).Layer( P.Text( "layerName" ), P.Flag( "enabled" ) );
}

/// <summary>Plays other music while someone is in it.</summary>
[Title( "Music Change" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "library_music" )]
public sealed class MusicGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who ) => Change( who, "enterChangeBGMData." );
	protected override void Leave( IStageActor who ) => Change( who, "leaveChangeBGMData." );

	void Change( IStageActor who, string set )
	{
		if ( who.GameObject.IsProxy || Application.IsHeadless || P.Text( set + "cueName" ) is not { Length: > 0 } cue ) return;
		He2Music.Play( He2Mount.Find( "shadowgenerations" ), cue, P.Number( set + "fadeOutTime", 1 ) );
	}
}

/// <summary>What somebody says when one comes by: the voice of the scene.</summary>
[Title( "Conversation" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "record_voice_over" )]
public sealed class VoiceGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who )
	{
		if ( who.GameObject.IsProxy || Application.IsHeadless || He2Mount.Find( "shadowgenerations" ) is not { } mount ) return;
		var label = P.Text( "labelName", P.Text( "labelNames[0]" ) );
		if ( label != "" ) He2Audio.Play( mount, label );
	}
}

/// <summary>
/// Gives a volume the shape of a tube along a path. The path is another object, so the pieces are made when the stage is
/// there: boxes from joint to joint.
/// </summary>
[Title( "Path Volume" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "timeline" )]
public sealed class PathVolume : Component
{
	protected override void OnStart()
	{
		if ( GetComponent<StageObject>( true ) is not { Values: { } p } || StagePath.Find( Scene, p.Text( "volume.pathName" ) ) is not { } path ) return;
		float wide = MathF.Max( p.Number( "volume.CollisionWidth" ), 1 ) * He2Space.Scale, high = MathF.Max( p.Number( "volume.CollisionHeight" ), 1 ) * He2Space.Scale;
		int count = Math.Clamp( p.Whole( "volume.pathDivideNum", 20 ), 1, 60 );
		for ( int i = 0; i < count; i++ )
		{
			var (from, to) = (path.At( path.Length * i / count ), path.At( path.Length * (i + 1) / count ));
			var points = new List<Vector3>();
			foreach ( var end in new[] { from, to } )
				foreach ( var (y, z) in new[] { (-0.5f, -0.5f), (0.5f, -0.5f), (0.5f, 0.5f), (-0.5f, 0.5f) } )
					points.Add( WorldTransform.PointToLocal( end.Position + end.Rotation * new Vector3( 0, y * wide, z * high ) ) );
			var piece = AddComponent<HullCollider>();
			(piece.Type, piece.Points, piece.IsTrigger) = (HullCollider.PrimitiveType.Points, points, true);
			piece.Flags |= ComponentFlags.NotSaved;
		}
	}
}

/// <summary>A ring with a question mark: whoever takes it is told something, and it is back a little later.</summary>
[Title( "Hint Ring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "help" )]
public sealed class HintGimmick : StageGimmick
{
	/// <summary>Someone took a hint: the player and the name of its text in the game's own text files.</summary>
	public static event Action<GameObject, string> Taken;

	internal static void Clear() => Taken = null;

	float backAt;

	protected override void Touched( IStageActor who )
	{
		if ( backAt > 0 || !who.GameObject.GetComponent<PlayerController>().IsValid() ) return;
		backAt = Time.Now + MathF.Max( P.Number( "respawnTime" ), 0.1f );
		Sound( "obj_hintring" );
		foreach ( var part in GetComponentsInChildren<ModelRenderer>( true ).ToArray() ) part.Enabled = false;
		if ( P.Text( "bodyLabel" ) is { Length: > 0 } text ) Taken?.Invoke( who.GameObject, text );
	}

	protected override void OnFixedUpdate()
	{
		if ( backAt <= 0 || Time.Now < backAt ) return;
		backAt = 0;
		foreach ( var part in GetComponentsInChildren<ModelRenderer>( true ).ToArray() ) part.Enabled = true;
	}
}

/// <summary>
/// Where the game shows which button does what comes next. Here it is the name of the key and of the move, and only for
/// moves the character has.
/// </summary>
[Title( "Button Guide" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "keyboard" )]
public sealed class InputGuideGimmick : VolumeGimmick
{
	PlayableCharacter reader;
	float until;

	/// <summary>The local player's prompt, while there is one.</summary>
	public string Shown { get; private set; }

	internal override bool Busy => reader.IsValid();

	static Characters.MotionButtons Button( string move ) => move switch
	{
		"TIMESTOP" => Characters.MotionButtons.ChaosControl,
		"JUMP" => Characters.MotionButtons.Jump,
		"BOOST" => Characters.MotionButtons.Boost,
		"CHAOS_SPEAR" => Characters.MotionButtons.ChaosSpear,
		_ when move.StartsWith( "HOMING" ) => Characters.MotionButtons.Attack,
		_ when move.StartsWith( "STOMP" ) || move.StartsWith( "SLID" ) => Characters.MotionButtons.Stomp,
		"DRIFT" => Characters.MotionButtons.Drift,
		"STEP_LEFT" => Characters.MotionButtons.StepLeft,
		"STEP_RIGHT" => Characters.MotionButtons.StepRight,
		_ => Characters.MotionButtons.None,
	};

	protected override void Enter( IStageActor who )
	{
		if ( who is not PlayableCharacter { IsProxy: false } character || Button( P.Text( "guideType" ) ) == Characters.MotionButtons.None ) return;
		reader = character;
		until = P.Is( "endRule", "DISPLAY_TIME" ) ? Time.Now + P.Number( "displayTime", 3 ) : float.MaxValue;
	}

	protected override void Leave( IStageActor who )
	{
		if ( ReferenceEquals( who, reader ) && !P.Is( "endRule", "DISPLAY_TIME" ) ) reader = null;
	}

	protected override void OnUpdate()
	{
		Shown = null;
		if ( !reader.IsValid() || Time.Now > until )
		{
			reader = null;
			return;
		}
		var button = Button( P.Text( "guideType" ) );
		var control = PlayableCharacter.Controls.First( c => c.Button == button );
		Shown = $"[{Input.GetButtonOrigin( Input.UsingController ? control.Gamepad : control.Keyboard )?.ToUpperInvariant()}]  {control.Title}";
		if ( Application.IsHeadless || !Scene.Camera.IsValid() ) return;

		using var hud = Scene.Camera.BeginHud();
		var screen = hud.Bounds.Size;
		float s = screen.y / 1080f;
		var at = new Vector2( screen.x / 2, screen.y * 0.68f );
		// Some prompts hang on a marker in the world.
		if ( P.Is( "displayType", "DISPLAYTYPE_3D" ) && P.Ids( "locator" ).Select( id => StageEvents.Get( Scene ).Find( id ) ).FirstOrDefault( o => o.IsValid() ) is { } marker )
		{
			var offset = P.Vector( "locatorOffset" );
			var spot = Scene.Camera.PointToScreenNormal( marker.WorldPosition + Direction( offset.X, offset.Y, offset.Z ) * M, out bool behind );
			if ( !behind ) at = spot * screen;
		}
		var box = new Rect( at.x - 170 * s, at.y - 24 * s, 340 * s, 48 * s );
		(hud.Fill, hud.Stroke) = (new Color( 0.05f, 0.06f, 0.08f, 0.72f ), Stroke.None);
		hud.Rect( box, 12 * s );
		hud.TextStyle = TextStyle.Default.WithSize( 24 * s ).WithWeight( 600 ).WithColor( Color.White ).WithAlignment( TextFlag.Center );
		hud.Text( Shown, box );
	}
}

/// <summary>Shakes the controller of a player who comes in.</summary>
[Title( "Vibration" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "vibration" )]
public sealed class VibrationGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who )
	{
		if ( who.GameObject.IsProxy || Application.IsHeadless ) return;
		// The patterns are named after the motor that leads and how long they last; their strengths are not in the files.
		var name = P.Text( "name" );
		bool high = name.StartsWith( "high" );
		Input.TriggerHaptics( high ? 0.2f : 0.8f, high ? 0.8f : 0.2f, duration: name.EndsWith( "long" ) ? 1000 : 300 );
	}
}

/// <summary>Plays an effect of the game when it is told to; the object itself has nothing to see.</summary>
[Title( "Effect on Signal" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "auto_awesome" )]
public sealed class EffectGimmick : StageGimmick
{
	[Property] public string Effects { get; set; }

	public override void Signal( StageSignal signal )
	{
		if ( signal != StageSignal.On ) return;
		Effect( Effects );
		Fire();
	}
}
