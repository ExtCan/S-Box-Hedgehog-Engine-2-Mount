using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// Which key does what. Every game has its own defaults, and the player can change them (PlayerSettings).
public sealed partial class PlayableCharacter
{
	/// <summary>One of his moves and the sandbox's own actions on the keys it has at first.</summary>
	internal readonly record struct Control( MotionButtons Button, string Title, string Keyboard, string Gamepad );

	internal static readonly Control[] Controls =
	[
		new( MotionButtons.Jump, "Jump", "Jump", "Jump" ),
		new( MotionButtons.Attack, "Homing Attack", "attack1", "Use" ),
		new( MotionButtons.Boost, "Boost", "Duck", "attack1" ),
		new( MotionButtons.Stomp, "Stomp / Slide", "Noclip", "Reload" ),
		new( MotionButtons.ChaosSpear, "Chaos Spear", "attack2", "Duck" ),
		new( MotionButtons.ChaosControl, "Chaos Control", "Flashlight", "attack2" ),
		new( MotionButtons.StepLeft, "Left Step", "SpawnMenu", "SpawnMenu" ),
		new( MotionButtons.StepRight, "Right Step", "Use", "InspectMenu" ),
		new( MotionButtons.Drift, "Drift", "Walk", "Run" ),
	];

	/// <summary>Those he has, as his own game calls them.</summary>
	Control[] Mine => mine ??= [.. Controls.Select( c => c with { Title = Kit.Title( c.Button, c.Title ) } ).Where( c => c.Title is not null )];
	Control[] mine;

	/// <summary>Gives the old body back.</summary>
	internal const string LeaveAction = "Drop", LeaveActionGamepad = "Flashlight";

	MotionButtons down, tapped, pressed;
	Vector2 stick;
	bool ticked;

	/// <summary>Moves whose key the sandbox has until it is let go: it was pressed for a menu, or to use something.</summary>
	MotionButtons lent;

	/// <summary>Whoever is played on this machine, for the names of his keys.</summary>
	static CharacterKit played;

	// ---------------------------------------------------------------- names and pictures of keys

	/// <summary>Set while nobody but him gets to see the controller, see <see cref="CharacterInputSystem"/>.</summary>
	internal static bool PadHidden { get; set; }
	static bool OnPad => PadHidden || Input.UsingController;

	static MoveKeys KeysOf( MotionButtons button ) => (played ??= new()).Keys( button );

	/// <summary>What the player has to press for a move on what they play with, to be read: "Left Ctrl", "RT". Null when it is on nothing.</summary>
	internal static string KeyName( MotionButtons button )
	{
		var keys = KeysOf( button );
		if ( OnPad ) return keys.Pad == PlayerButton.None ? null : PlayerSettings.Title( keys.Pad );
		var key = keys.Key == PlayerKey.None ? keys.Second : keys.Key;
		return key == PlayerKey.None ? null : PlayerSettings.Title( key );
	}

	/// <summary>The same as the engine's picture of the key or button. Null when there is none.</summary>
	internal static Texture KeyPicture( MotionButtons button )
	{
		var keys = KeysOf( button );
		if ( !OnPad ) return PlayerSettings.NameOf( keys.Key == PlayerKey.None ? keys.Second : keys.Key ) is { } key ? Input.Keyboard.GetGlyph( key, InputGlyphSize.Medium, true ) : null;
		using var seen = PadHidden ? Input.PlayerScope( Input.PlayerIndex.Controller1 ) : null;
		return keys.Pad switch
		{
			PlayerButton.None => null,
			PlayerButton.LT => Input.GetGlyph( InputAnalog.LeftTrigger, InputGlyphSize.Medium, true ),
			PlayerButton.RT => Input.GetGlyph( InputAnalog.RightTrigger, InputGlyphSize.Medium, true ),
			_ => ActionOn( keys.Pad ) is { } action ? Input.GetGlyph( action, InputGlyphSize.Medium, true ) : null,
		};
	}

	/// <summary>The picture of the key that gives the old body back.</summary>
	internal static Texture LeavePicture
	{
		get
		{
			using var seen = PadHidden ? Input.PlayerScope( Input.PlayerIndex.Controller1 ) : null;
			return Input.GetGlyph( OnPad ? LeaveActionGamepad : LeaveAction, InputGlyphSize.Medium, true );
		}
	}

	// ---------------------------------------------------------------- reading them

	static readonly Dictionary<PlayerButton, string> actionOn = new();

	/// <summary>The engine tells of a controller's buttons only through the actions they are bound to: the first one on a button, or null.</summary>
	static string ActionOn( PlayerButton button )
	{
		if ( button == PlayerButton.None ) return null;
		if ( actionOn.TryGetValue( button, out var known ) ) return known;
		var code = PlayerSettings.CodeOf( button );
		return actionOn[button] = Input.GetActions().FirstOrDefault( a => a.GamepadCode == code )?.Name;
	}

	static readonly Dictionary<PlayerKey, string[]> actionsOn = new();

	/// <summary>What the sandbox does on a key, by the player's own bindings.</summary>
	static string[] ActionsOn( PlayerKey key, bool again = false )
	{
		if ( !again && actionsOn.TryGetValue( key, out var known ) ) return known;
		return actionsOn[key] = PlayerSettings.NameOf( key ) is { } name ? [.. Input.Keyboard.GetBoundActions( [name] ).Select( a => a.Name )] : [];
	}

	/// <summary>Whether a move's key is down, and whether it was pressed just now.</summary>
	static (bool Down, bool Pressed) Ask( in MoveKeys keys )
	{
		if ( Input.UsingController )
		{
			if ( ActionOn( keys.Pad ) is { } action ) return (Input.Down( action, false ), Input.Pressed( action ));
			return default;
		}
		string first = PlayerSettings.NameOf( keys.Key ), second = PlayerSettings.NameOf( keys.Second );
		return (first is not null && Input.Keyboard.Down( first ) || second is not null && Input.Keyboard.Down( second ),
			first is not null && Input.Keyboard.Pressed( first ) || second is not null && Input.Keyboard.Pressed( second ));
	}

	/// <summary>Slower than this he isn't under way, metres a second: then he can use things and open menus.</summary>
	const float Idle = 3;

	/// <summary>
	/// He stands about, jumps on the spot or runs out: a step to the side while running needs a direction. On a rail the steps
	/// take him to the next one, and where the stage runs him along he steps without.
	/// </summary>
	bool Lingers => State != MoveState.Grind && !runway.IsValid() && (Input.AnalogMove.Length < 0.1f || Speed.WithZ( 0 ).Length < Idle * He2Space.Scale);

	/// <summary>
	/// Some of the game's keys are the sandbox's as well: the steps to the side are where the menus and Use are. They are his,
	/// but with a menu open they are the menu's, and while he lingers before something it is used.
	/// </summary>
	bool IsLent( MotionButtons button, in MoveKeys keys, bool pad )
	{
		if ( pad ) return Lends( ActionOn( keys.Pad ) );
		foreach ( var action in ActionsOn( keys.Key, true ) ) if ( Lends( action ) ) return true;
		foreach ( var action in ActionsOn( keys.Second, true ) ) if ( Lends( action ) ) return true;
		return false;

		bool Lends( string action ) => action?.ToLowerInvariant() switch
		{
			"spawnmenu" or "inspectmenu" => Mouse.Active,
			// The homing attack is nothing on the ground.
			"use" => (Lingers || motion.Grounded && button == MotionButtons.Attack) && (Controller.Hovered.IsValid() || Controller.Pressed.IsValid()),
			"chat" => true,
			_ => false,
		};
	}

	/// <summary>The menu the sandbox opens with a key of his, or null.</summary>
	static string MenuOn( in MoveKeys keys, bool pad )
	{
		if ( pad ) return IsMenu( ActionOn( keys.Pad ) ) ? ActionOn( keys.Pad ) : null;
		return ActionsOn( keys.Key ).FirstOrDefault( IsMenu ) ?? ActionsOn( keys.Second ).FirstOrDefault( IsMenu );

		static bool IsMenu( string action ) => action?.ToLowerInvariant() is "spawnmenu" or "inspectmenu";
	}

	/// <summary>The move whose key may still become a menu's, that menu, and how long the key has been down.</summary>
	(MotionButtons Button, string Menu, float Time) undecided;

	/// <summary>Seconds a menu's key has to be down for the menu. Let go before that it was his.</summary>
	const float MenuHold = 0.2f;

	/// <summary>
	/// While he lingers, a key both want is his when it is only tapped and the menu's when it is held; the one for the camera
	/// always. True as long as that isn't settled, and when the menu got it.
	/// </summary>
	bool Decide( MotionButtons button, in MoveKeys keys, bool pad, bool isDown, ref bool isPressed )
	{
		if ( isPressed && (Lingers || button == ResetCamera) && MenuOn( keys, pad ) is { } menu ) undecided = (button, menu, 0);
		if ( undecided.Button != button ) return false;
		Take( keys, pad );
		undecided.Time += RealTime.Delta;
		if ( isDown && undecided.Time < MenuHold ) return true;
		if ( isDown )
		{
			// The menu looks for a key that goes down, so it goes down now.
			lent |= button;
			using var keysOnly = Input.PlayerScope( Input.PlayerIndex.KeyboardAndMouse );
			Input.SetAction( undecided.Menu, true );
			Input.SetLastAction( undecided.Menu, false );
		}
		else isPressed = true;
		undecided = default;
		return isDown;
	}

	/// <summary>
	/// Nobody else gets to see the key: a held weapon must not fire with his homing attack. Single buttons of a controller can't
	/// be taken away, so while he uses one the whole controller is.
	/// </summary>
	void Take( in MoveKeys keys, bool pad )
	{
		if ( pad )
		{
			HidesPad = true;
			return;
		}
		foreach ( var action in ActionsOn( keys.Key ) ) Clear( action );
		foreach ( var action in ActionsOn( keys.Second ) ) Clear( action );
	}

	/// <summary>
	/// Takes an action away from all who ask after him. The engine answers for the keys and the controller together but writes
	/// only to the keys, so without the scope every button held on the controller would be left behind among the keys.
	/// </summary>
	static void Clear( string action )
	{
		using var keysOnly = Input.PlayerScope( Input.PlayerIndex.KeyboardAndMouse );
		Input.Clear( action );
	}

	/// <summary>Whether a key of his is down and was pressed. Neither while the sandbox has it; otherwise the sandbox doesn't.</summary>
	(bool Down, bool Pressed) Own( MotionButtons button, in MoveKeys keys, bool pad )
	{
		var (isDown, isPressed) = Ask( keys );
		// Settled when it goes down: what is used stays so when he sets off, and a step doesn't open a menu when he stops.
		if ( isPressed ) lent = IsLent( button, keys, pad ) ? lent | button : lent & ~button;
		else if ( !isDown ) lent &= ~button;
		if ( (lent & button) != 0 || Decide( button, keys, pad, isDown, ref isPressed ) ) return default;
		if ( isDown || isPressed ) Take( keys, pad );
		return (isDown, isPressed);
	}

	/// <summary>Stands for the key that brings the camera back behind him; not one of his moves.</summary>
	const MotionButtons ResetCamera = (MotionButtons)(1 << 30);

	/// <summary>He uses the controller in this picture, and the sandbox must not do anything with the same buttons.</summary>
	internal bool HidesPad { get; private set; }

	/// <summary>
	/// Looks at the keys once a frame, before anyone else does, and takes away those he uses. A tap between two steps is kept
	/// for the next one.
	/// </summary>
	internal void SampleInput()
	{
		HidesPad = false;
		if ( IsProxy || motion is null ) return;
		played = Kit;
		motion.Allowed = Kit.Allowed;
		(down, stick, looking) = (MotionButtons.None, default, default);
		// The objects of a stage ask once a tick, and there may be several pictures between two of those.
		if ( ticked ) pressed = MotionButtons.None;
		ticked = false;
		// In a menu.
		if ( !Controller.UseInputControls ) return;
		bool pad = Input.UsingController;
		// With a menu open the controller moves the pointer.
		if ( pad && Mouse.Active ) return;
		// Flying about or sitting somewhere, the keys belong to that: a seat is left with Use. Only his own way out stays.
		bool away = Controller.Mode != this;
		bool building = StageBuilder.InHand( Scene );
		foreach ( var control in Mine )
		{
			if ( away ) break;
			// With the Stage Builder in hand the mouse, R and Alt are the builder's: he runs, jumps and boosts, no more.
			if ( building && control.Button is not (MotionButtons.Jump or MotionButtons.Boost) ) continue;
			var (isDown, isPressed) = Own( control.Button, Kit.Keys( control.Button ), pad );
			if ( isDown ) down |= control.Button;
			if ( isPressed )
			{
				tapped |= control.Button;
				pressed |= control.Button;
			}
		}
		if ( !away )
		{
			stick = Input.AnalogMove;
			LookAbout( pad );
			if ( !building ) Zoom( pad );
		}
		Fly( pad );
		if ( Input.Pressed( pad ? LeaveActionGamepad : LeaveAction ) )
		{
			Clear( pad ? LeaveActionGamepad : LeaveAction );
			HidesPad |= pad;
			Leave();
		}
	}

	/// <summary>The right stick or the arrow keys turn the camera, and one key brings it back behind him.</summary>
	void LookAbout( bool pad )
	{
		looking = pad ? new( Input.GetAnalog( InputAnalog.RightStickX ), -Input.GetAnalog( InputAnalog.RightStickY ) )
			: new( Down( "rightarrow" ) - Down( "leftarrow" ), Down( "uparrow" ) - Down( "downarrow" ) );
		behind |= Own( ResetCamera, Kit.ResetCamera, pad ).Pressed;

		static float Down( string key ) => Input.Keyboard.Down( key ) ? 1 : 0;
	}

	/// <summary>The wheel or the D-pad brings the camera nearer and farther.</summary>
	void Zoom( bool pad )
	{
		float away = -Input.MouseWheel.y * WheelStep;
		if ( pad ) away = (Input.Down( "SlotPrev", false ) ? 1 : Input.Down( "SlotNext", false ) ? -1 : 0) * PadZoom * RealTime.Delta;
		Clear( "SlotPrev" );
		Clear( "SlotNext" );
		if ( away == 0 ) return;
		HidesPad |= pad;
		float distance = Kit.Camera.Distance * MathF.Exp( away );
		// A notch gives a value that reads well; the little steps of a held button would be rounded away.
		Kit.KeepDistance( MathX.Clamp( pad ? distance : MathF.Round( distance, 2 ), PlayerSettings.Nearest, PlayerSettings.Farthest ) );
	}

	/// <summary>How much farther off a notch of the wheel takes the camera, and a second on the D-pad.</summary>
	const float WheelStep = 0.1f, PadZoom = 1;

	bool flying;

	/// <summary>The sandbox's own key for noclip is on one of his moves, so he has another one for it.</summary>
	void Fly( bool pad )
	{
		if ( flying ) Clear( "Noclip" );
		flying = !pad && PlayerSettings.NameOf( Kit.Noclip ) is { } key && Input.Keyboard.Pressed( key );
		if ( flying ) Input.SetAction( "Noclip", true );
	}

	MotionInput ReadInput()
	{
		if ( Opening() is { } own )
		{
			tapped = MotionButtons.None;
			return own;
		}
		var held = (down | tapped) & ~banned;
		tapped = MotionButtons.None;
		return new MotionInput { Stick = Aim(), Held = held, View = MotionSpace.Axes( seen.Forward ) };
	}
}

/// <summary>
/// Reads the keys of characters before any other component gets to see them. What a character uses of a controller stays
/// hidden until all components have had their turn: a step to the left would open the menu that is on the same button.
/// </summary>
sealed class CharacterInputSystem : GameObjectSystem
{
	public CharacterInputSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, -100, Read, "Character input" );
		Listen( Stage.FinishUpdate, 1000, Show, "Character input: controller back" );
	}

	IDisposable hiding;

	void Read()
	{
		Show();
		bool hide = false;
		foreach ( var character in Scene.GetAllComponents<PlayableCharacter>().ToArray() )
		{
			character.SampleInput();
			hide |= character.HidesPad;
		}
		if ( !hide ) return;
		hiding = Input.PlayerScope( Input.PlayerIndex.KeyboardAndMouse );
		PlayableCharacter.PadHidden = true;
	}

	void Show()
	{
		if ( hiding is null ) return;
		hiding.Dispose();
		hiding = null;
		PlayableCharacter.PadHidden = false;
	}

	public override void Dispose()
	{
		Show();
		base.Dispose();
	}
}
