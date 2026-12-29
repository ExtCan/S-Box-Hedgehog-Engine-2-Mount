using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

/// <summary>Keys and mouse buttons a move can be put on.</summary>
public enum PlayerKey
{
	None,
	[Title( "Left Mouse Button" )] LeftMouse,
	[Title( "Right Mouse Button" )] RightMouse,
	[Title( "Middle Mouse Button" )] MiddleMouse,
	[Title( "Mouse Button 4" )] Mouse4,
	[Title( "Mouse Button 5" )] Mouse5,
	Space,
	[Title( "Left Ctrl" )] LeftCtrl,
	[Title( "Left Shift" )] LeftShift,
	[Title( "Left Alt" )] LeftAlt,
	[Title( "Right Ctrl" )] RightCtrl,
	[Title( "Right Shift" )] RightShift,
	[Title( "Right Alt" )] RightAlt,
	Tab,
	[Title( "Caps Lock" )] CapsLock,
	Enter,
	Backspace,
	A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
	[Title( "0" )] Number0,
	[Title( "1" )] Number1,
	[Title( "2" )] Number2,
	[Title( "3" )] Number3,
	[Title( "4" )] Number4,
	[Title( "5" )] Number5,
	[Title( "6" )] Number6,
	[Title( "7" )] Number7,
	[Title( "8" )] Number8,
	[Title( "9" )] Number9,
	[Title( "Up Arrow" )] UpArrow,
	[Title( "Down Arrow" )] DownArrow,
	[Title( "Left Arrow" )] LeftArrow,
	[Title( "Right Arrow" )] RightArrow,
}

/// <summary>Buttons of a controller, called as on an Xbox one.</summary>
public enum PlayerButton
{
	None,
	A, B, X, Y,
	[Title( "LB" )] LB,
	[Title( "RB" )] RB,
	[Title( "LT" )] LT,
	[Title( "RT" )] RT,
	[Title( "Left Stick" )] LeftStick,
	[Title( "Right Stick" )] RightStick,
	[Title( "D-Pad Up" )] Up,
	[Title( "D-Pad Down" )] Down,
	[Title( "D-Pad Left" )] Left,
	[Title( "D-Pad Right" )] Right,
	[Title( "View" )] View,
}

/// <summary>A move that is waiting for a new key.</summary>
public enum PlayerMove
{
	None,
	Jump,
	[Title( "Homing Attack" )] Attack,
	Boost,
	[Title( "Stomp / Slide" )] Stomp,
	[Title( "Chaos Spear / Spin Dash" )] ChaosSpear,
	[Title( "Chaos Control" )] ChaosControl,
	[Title( "Left Step" )] StepLeft,
	[Title( "Right Step" )] StepRight,
	Drift,
}

/// <summary>What the player wants of the camera: how many times as far off as in the game, how fast it turns (0 to 1), and which way.</summary>
internal readonly record struct CameraWish( float Distance, float Speed, bool Corrects, bool ReverseX, bool ReverseY );

/// <summary>What starts a move: a key, a second one, and a button of the controller.</summary>
internal readonly record struct MoveKeys( PlayerKey Key, PlayerKey Second, PlayerButton Pad );

/// <summary>What the settings pages of all characters share.</summary>
internal static class PlayerSettings
{
	/// <summary>The sandbox makes a page of its settings menu out of these, and they are kept between sessions.</summary>
	public const ConVarFlags Kept = ConVarFlags.Replicated | ConVarFlags.GameSetting | ConVarFlags.Server | ConVarFlags.Saved;

	/// <summary>The same for a row that does something and has nothing to keep.</summary>
	public const ConVarFlags Once = ConVarFlags.Replicated | ConVarFlags.GameSetting | ConVarFlags.Server;

	/// <summary>How near and how far the camera may be, as many times the game's distance.</summary>
	public const float Nearest = 0.5f, Farthest = 3;

	/// <summary>Sets a setting the way the menu does, so that it is kept.</summary>
	public static void Set( string name, object value ) => ConsoleSystem.SetValue( name, value );

	/// <summary>Puts everything on a character's pages back to what the game has.</summary>
	public static void PutBack( string prefix, Func<MotionButtons, MoveKeys> standard, PlayerKey reset )
	{
		foreach ( var ability in Enum.GetValues<MotionAbilities>() )
			if ( ability is not (MotionAbilities.None or MotionAbilities.All) ) Set( prefix + ability.ToString().ToLowerInvariant(), true );
		foreach ( var move in Enum.GetValues<MotionButtons>() )
		{
			if ( move == MotionButtons.None ) continue;
			var (name, keys) = (prefix + move.ToString().ToLowerInvariant(), standard( move ));
			Set( name + "_key", keys.Key );
			Set( name + "_key2", keys.Second );
			Set( name + "_button", keys.Pad );
		}
		foreach ( var (name, value) in new (string, object)[] { ("camera_distance", 1f), ("camera_sensitivity", 0.5f), ("camera_correction", true), ("camera_reverse_h", false), ("camera_reverse_v", false),
			("reset_key", reset), ("reset_button", PlayerButton.RightStick), ("noclip_key", PlayerKey.J) } )
			Set( prefix + name, value );
	}

	/// <summary>The move whose new key the player is to press.</summary>
	public static PlayerMove Waiting { get; private set; }

	/// <summary>Takes the next key or mouse button that is pressed for a move. A key belongs to one move: whatever had it gets the move's old one.</summary>
	public static void Listen( string prefix, PlayerMove move )
	{
		Waiting = move;
		if ( move == PlayerMove.None ) return;
		Input.Keyboard.Capture( pressed =>
		{
			Waiting = PlayerMove.None;
			if ( pressed.Count == 0 || Enum.GetValues<PlayerKey>().FirstOrDefault( k => string.Equals( NameOf( k ), pressed[0], StringComparison.OrdinalIgnoreCase ) ) is var key && key == PlayerKey.None ) return;
			string mine = $"{prefix}{move.ToString().ToLowerInvariant()}_key", before = ConsoleSystem.GetValue( mine );
			foreach ( var other in Enum.GetValues<PlayerMove>() )
				foreach ( var row in new[] { "_key", "_key2" } )
				{
					string name = prefix + other.ToString().ToLowerInvariant() + row;
					if ( name != mine && ConsoleSystem.GetValue( name ) == key.ToString() ) Set( name, before );
				}
			Set( mine, key );
		} );
	}

	/// <summary>What the engine calls a key.</summary>
	public static string NameOf( PlayerKey key ) => key switch
	{
		PlayerKey.None => null,
		PlayerKey.LeftMouse => "mouse1",
		PlayerKey.RightMouse => "mouse2",
		PlayerKey.MiddleMouse => "mouse3",
		PlayerKey.Mouse4 => "mouse4",
		PlayerKey.Mouse5 => "mouse5",
		PlayerKey.LeftCtrl => "ctrl",
		PlayerKey.LeftShift => "shift",
		PlayerKey.LeftAlt => "alt",
		PlayerKey.RightCtrl => "rctrl",
		PlayerKey.RightShift => "rshift",
		PlayerKey.RightAlt => "ralt",
		_ when Names.TryGetValue( key, out var name ) => name,
		_ => Names[key] = key is >= PlayerKey.Number0 and <= PlayerKey.Number9 ? $"{key - PlayerKey.Number0}" : key.ToString().ToLowerInvariant(),
	};
	static readonly Dictionary<PlayerKey, string> Names = new();

	public static GamepadCode CodeOf( PlayerButton button ) => button switch
	{
		PlayerButton.A => GamepadCode.A,
		PlayerButton.B => GamepadCode.B,
		PlayerButton.X => GamepadCode.X,
		PlayerButton.Y => GamepadCode.Y,
		PlayerButton.LB => GamepadCode.SwitchLeftBumper,
		PlayerButton.RB => GamepadCode.SwitchRightBumper,
		PlayerButton.LT => GamepadCode.LeftTrigger,
		PlayerButton.RT => GamepadCode.RightTrigger,
		PlayerButton.LeftStick => GamepadCode.LeftJoystickButton,
		PlayerButton.RightStick => GamepadCode.RightJoystickButton,
		PlayerButton.Up => GamepadCode.DpadNorth,
		PlayerButton.Down => GamepadCode.DpadSouth,
		PlayerButton.Left => GamepadCode.DpadWest,
		PlayerButton.Right => GamepadCode.DpadEast,
		PlayerButton.View => GamepadCode.SwitchLeftMenu,
		_ => GamepadCode.None,
	};

	/// <summary>A name to show: "Left Ctrl", "RT".</summary>
	public static string Title<T>( T value ) where T : struct, Enum => DisplayInfo.ForEnumValues<T>().FirstOrDefault( v => v.value.Equals( value ) ).info.Name ?? value.ToString();
}
