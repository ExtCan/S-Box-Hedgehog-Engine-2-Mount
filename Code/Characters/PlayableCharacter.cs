using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;
using N = System.Numerics;

namespace HedgehogEngine2;

/// <summary>
/// Makes a player move as a character of the game. It sits on the player's own object beside the PlayerController and wins
/// over walking, so the player keeps their name, health and menus. <see cref="Become"/> puts it there, <see cref="Leave"/>
/// gives the old body back. Whoever owns the player works out the movement (<see cref="ShadowMotion"/>); everyone else
/// only sees the result.
/// </summary>
[Title( "Playable Character" ), Group( "Hedgehog Engine 2" ), Icon( "sprint" )]
public sealed partial class PlayableCharacter : Sandbox.Movement.MoveMode
{
	/// <summary>From the middle of his body to the soles of his feet, units.</summary>
	const float FeetBelow = 0.52f * He2Space.Scale;
	/// <summary>The length of a step of the game.</summary>
	const float GameStep = 1 / 60f;

	/// <summary>Which mounted game he comes from.</summary>
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>His model inside the mount, without the ending.</summary>
	[Property] public string Character { get; set; } = "character/shadow/chr_shadow";

	/// <summary>The object that shows him; it turns every way he does, the player's own stays upright.</summary>
	[Property] public GameObject Body { get; set; }

	[Property, Hide] public OldBody Before { get; set; }

	/// <summary>Where he came from, if anywhere. Without it he goes.</summary>
	[Property] public GameObject Stand { get; set; }

	ShadowMotion motion;
	PlayerWorld world;
	Vector3 wanted;
	bool placedOnce, stood, aside;

	/// <summary>The mounted game, or null when it went away.</summary>
	public He2Mount Host => He2Mount.Find( Game );

	/// <summary>What moves him. Null for players on other machines.</summary>
	public ShadowMotion Motion => motion;

	// What everyone may know.
	[Sync] public MoveState State { get; set; }
	[Sync] public Vector3 Up { get; set; } = Vector3.Up;
	[Sync] public Vector3 Facing { get; set; } = Vector3.Forward;
	[Sync] public Vector3 Speed { get; set; }
	[Sync] public bool Boosting { get; set; }
	[Sync] public int Rings { get; set; }

	/// <summary>The middle of his body, in the world.</summary>
	public Vector3 Middle => WorldPosition + Vector3.Up * OldBody.Low;
	/// <summary>The soles of his feet.</summary>
	public Vector3 Feet => Middle - Up * FeetBelow;

	// ---------------------------------------------------------------- in and out

	/// <summary>Turns a player into a character. Call it where the player is controlled; null when it isn't possible.</summary>
	public static PlayableCharacter Become( PlayerController player, string character, string game = "shadowgenerations", GameObject stand = null )
	{
		if ( !player.IsValid() || player.IsProxy || He2Mount.Find( game ) is not { } host || host.GetByPath( host.Asset( character + ".vmdl" ) ) is null ) return null;
		foreach ( var old in player.GetComponents<PlayableCharacter>( true ).ToArray() ) old.Leave();
		var made = player.GameObject.AddComponent<PlayableCharacter>( false );
		(made.Game, made.Character, made.Stand) = (game, character, stand);
		// Written down before anything changes: other machines get the player as he is afterwards.
		made.Before = OldBody.Of( player );
		made.MakeBody();
		made.Enabled = true;
		player.GameObject.Network.Refresh();
		return made;
	}

	/// <summary>Gives the player their old body back.</summary>
	public void Leave()
	{
		if ( IsProxy || !this.IsValid() ) return;
		var player = GameObject;
		Destroy();
		if ( player.IsValid() ) player.Network.Refresh();
	}

	protected override void OnEnabled()
	{
		if ( !Controller.IsValid() ) return;
		Before?.Hide( Controller );
		if ( IsProxy ) return;
		if ( Host is not { } host || Read( host, ShadowRules.Forward ) is not { } rules )
		{
			Leave();
			return;
		}
		world = new PlayerWorld( this );
		motion = new ShadowMotion( rules, world );
		motion.Teleport( MotionSpace.Metres( WorldPosition ), MotionSpace.Axes( Controller.EyeAngles.WithPitch( 0 ).Forward ) );
		motion.Checkpoint( motion.Position, motion.Facing );
		// In a stage the gauge is earned; elsewhere there is little to earn it with.
		if ( StageInfo.Of( Scene ) is not { } stage ) motion.ChaosGauge = rules.TimeStop.GaugeMax;
		else Begin( stage );
		(stood, appeared, aside) = (Stand.IsValid(), 0, false);
		PassStand( true );
		// Before his first step: what that tells the animation would be lost otherwise, and he'd run on in his standing pose.
		FindBody();
		Show();
		Put( MotionSpace.Units( motion.Position ), Up );
	}

	/// <summary>
	/// Whoever becomes him where a stage lets players in begins where the game does: standing, running or in the air. The
	/// place he came from stays his checkpoint, because some starts have no ground and need something else to go right.
	/// </summary>
	void Begin( StageInfo stage )
	{
		const float Near = 20 * He2Space.Scale;
		if ( !stage.HasStart || stage.StartType is not ("STAND" or "RUNNING" or "FALL") ) return;
		if ( !Scene.GetAllComponents<SpawnPoint>().Any( s => s.WorldPosition.Distance( WorldPosition ) < Near ) ) return;
		var way = stage.Start.Rotation.Forward;
		motion.Teleport( MotionSpace.Metres( stage.Start.Position ), MotionSpace.Axes( way ) );
		if ( stage.StartType == "RUNNING" && stage.StartSpeed > 0 ) motion.Launch( new MotionLaunch { Velocity = MotionSpace.Metres( way * stage.StartSpeed ), Grounded = true } );
		Controller.EyeAngles = way.EulerAngles.WithRoll( 0 );
	}

	/// <summary>
	/// The one he was taken from stands right in front of him, in a stage where he starts running. While he is played he goes
	/// through it, by the sandbox's own tag for things that only touch the world.
	/// </summary>
	void PassStand( bool through )
	{
		if ( Stand.IsValid() ) Stand.Tags.Set( "nocollide_props", through );
	}

	protected override void OnDisabled()
	{
		motion = null;
		if ( !IsProxy ) PassStand( false );
		FreeTime();
		Silence();
		ShowOthers();
		if ( !Controller.IsValid() ) return;
		if ( !IsProxy ) TakeWeaponsOut();
		var feet = Feet;
		Before?.Restore( Controller );
		// Upright again, with the feet where his were.
		if ( IsProxy || !placedOnce ) return;
		WorldPosition = Up.z > 0.5f ? feet : Middle - Vector3.Up * FeetBelow;
		Transform.ClearInterpolation();
		if ( Controller.Body.IsValid() ) Controller.Body.Velocity = Speed;
	}

	protected override void OnDestroy()
	{
		if ( Body.IsValid() ) Body.Destroy();
	}

	/// <summary>The numbers he moves by, also on machines that only watch.</summary>
	internal ShadowRules Numbers => motion?.Rules ?? (Host is { } host ? Read( host, ShadowRules.Forward ) : null);

	static readonly Dictionary<(string Game, string Mode), ShadowRules> numbers = new();

	/// <summary>The game's numbers for one kind of play; read once.</summary>
	static ShadowRules Read( He2Mount host, string mode )
	{
		if ( numbers.TryGetValue( (host.Ident, mode), out var known ) ) return known;
		if ( host.Library.Get( "character/playercommon" )?.Find( "player_common", "rfl" ) is not { } entry ) return null;
		return numbers[(host.Ident, mode)] = new ShadowRules( RflFile.Read( entry, SxsgTemplates.Get() ).Root, mode );
	}

	internal static void Forget() => numbers.Clear();

	// ---------------------------------------------------------------- the player controller asks

	/// <summary>Above walking, swimming and ladders, below flying about.</summary>
	public override int Score( PlayerController controller ) => 900;
	public override bool AllowGrounding => false;
	public override bool AllowFalling => false;

	public override void UpdateRigidBody( Rigidbody body )
	{
		body.Gravity = false;
		body.LinearDamping = 0;
		body.AngularDamping = 1;
	}

	/// <summary>He has his own ideas about speed.</summary>
	public override void AddVelocity() { }
	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => Vector3.Zero;

	/// <summary>His head, for whoever aims at the player's eyes. The controller asks once more after he is gone.</summary>
	public override Transform CalculateEyeTransform() => !this.IsValid() ? base.CalculateEyeTransform() : new( Middle + Up * 0.35f * He2Space.Scale, Controller.EyeAngles.ToRotation() );

	/// <summary>
	/// Noclip or a seat has taken the player over, so he is no longer stepped: whatever was going on ends, and he stands.
	/// </summary>
	public override void OnModeEnd( Sandbox.Movement.MoveMode next )
	{
		// The controller also says so after he is gone.
		if ( motion is null ) return;
		aside = true;
		if ( motion.TimeStopped )
		{
			HoldTime( false );
			Say( "sd_timestop_out" );
		}
		motion.LetGo();
		// The mouse and the Use key are the player's own again: that is how a seat is left.
		Controller.UseLookControls = Before?.UseLookControls ?? true;
		(runway, bend, banned, down, tapped, pressed, stick) = (null, null, MotionButtons.None, default, default, default, default);
		StandAt( motion.Position, motion.Facing );
		FindBody();
		animator?.SetState( "STAND", true );
	}

	/// <summary>Back from noclip or a seat: he starts afresh where the player is now.</summary>
	public override void OnModeBegin()
	{
		if ( motion is null || !aside ) return;
		aside = false;
		Controller.UseLookControls = false;
		StandAt( MotionSpace.Metres( WorldPosition + Vector3.Up * (OldBody.Low - FeetBelow) ), MotionSpace.Axes( Controller.EyeAngles.WithPitch( 0 ).Forward ) );
		(wanted, lastSpeed, gaining) = (WorldPosition, 0, 0);
		// Left in mid-air, he has to look like it.
		if ( State == MoveState.Fall ) animator?.SetState( "FALL", true );
	}

	/// <summary>Nothing left of the move he was in; rings and gauges stay.</summary>
	void StandAt( System.Numerics.Vector3 feet, System.Numerics.Vector3 facing )
	{
		if ( State != MoveState.Dead ) motion.Teleport( feet, facing );
		Show();
	}

	/// <summary>While something else has the player, he only turns with them.</summary>
	protected override void OnFixedUpdate()
	{
		if ( motion is null || !aside ) return;
		Up = WorldRotation.Up;
		Facing = Controller.Mode is Sandbox.Movement.SitMoveMode ? WorldRotation.Forward : Rotation.FromYaw( Controller.EyeAngles.yaw ).Forward;
	}

	public override void PrePhysicsStep()
	{
		if ( motion is null ) return;
		if ( HoldsTime )
		{
			Controller.Body.Velocity = 0;
			return;
		}
		// Something else moved the player (a teleport, a lift out of trouble): he goes on from there.
		if ( placedOnce && WorldPosition.Distance( wanted ) > 0.5f * He2Space.Scale )
			motion.Teleport( MotionSpace.Metres( WorldPosition + Vector3.Up * (OldBody.Low - FeetBelow) ), motion.Facing );

		Advance( Time.Delta );
		// Moved by its velocity, the body meets triggers on the way and other machines see it glide.
		Controller.Body.Velocity = (wanted - WorldPosition) / Time.Delta;
	}

	/// <summary>Lets him do what the keys say for a time.</summary>
	void Advance( float dt )
	{
		// All of the time is used at once, in equal steps near the game's sixtieth of a second. Keeping a rest for the next
		// tick would make some ticks move him much further than others, which shows at speed.
		dt = MathF.Min( dt, 0.1f );
		if ( !(dt > 0) ) return;
		int steps = Math.Max( 1, (int)MathF.Ceiling( dt / (GameStep * 1.25f) ) );
		// Running into something ends a boost at once, but what he ran into was still hit by it.
		charged = motion.Boosting && motion.Grounded;
		for ( int i = 0; i < steps; i++ )
		{
			motion.Step( ReadInput(), dt / steps );
			charged |= motion.Boosting && motion.Grounded;
			Hear( motion.Events );
		}
		world.Push();
		var before = Middle;
		Show();
		float now = Speed.Length / He2Space.Scale;
		gaining = MathX.Lerp( gaining, (now - lastSpeed) / dt, 0.2f );
		lastSpeed = now;
		Underfoot = motion.Grounded ? world.Material( motion.GroundNormal ) : CollisionMaterial.None;
		var middle = MotionSpace.Units( motion.Position ) + Up * FeetBelow;
		ChooseMode( before, middle );
		Strike();
		PutWeaponsAway();
		wanted = middle - Vector3.Up * OldBody.Low;
		Touch( before, middle );
		Suffer( before, middle );
	}

	public override void PostPhysicsStep()
	{
		if ( motion is null ) return;
		if ( WorldPosition.Distance( wanted ) > 0.05f ) WorldPosition = wanted;
		placedOnce = true;
		Controller.Body.Velocity = Speed;
	}

	/// <summary>Takes over what the last step came to.</summary>
	void Show()
	{
		State = motion.State;
		Up = MotionSpace.Direction( motion.Up );
		Facing = MotionSpace.Direction( motion.Facing );
		Speed = MotionSpace.Units( motion.Velocity );
		Boosting = motion.Boosting;
		Rings = motion.Rings;
	}

	void Put( Vector3 feet, Vector3 up )
	{
		wanted = feet + up * FeetBelow - Vector3.Up * OldBody.Low;
		WorldPosition = wanted;
		Transform.ClearInterpolation();
		placedOnce = true;
	}
}

/// <summary>The way back from <see cref="He2Space"/>: this engine's axes and units to the game's.</summary>
static class MotionSpace
{
	public static N.Vector3 Axes( Vector3 v ) => new( v.y, v.z, v.x );
	public static N.Vector3 Metres( Vector3 v ) => new( v.y / He2Space.Scale, v.z / He2Space.Scale, v.x / He2Space.Scale );
	public static Vector3 Units( N.Vector3 v ) => He2Space.Position( v );
	public static Vector3 Direction( N.Vector3 v ) => He2Space.Direction( v );
}
