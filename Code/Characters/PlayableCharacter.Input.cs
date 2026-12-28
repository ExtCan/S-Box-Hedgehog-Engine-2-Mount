using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// Which key does what. Only actions every sandbox player already has are used.
public sealed partial class PlayableCharacter
{
	/// <summary>One of his moves and the input actions that start it, with a keyboard and with a gamepad.</summary>
	internal readonly record struct Control( MotionButtons Button, string Title, string Keyboard, string Gamepad );

	internal static readonly Control[] Controls =
	[
		new( MotionButtons.Jump, "Jump", "Jump", "Jump" ),
		new( MotionButtons.Attack, "Homing Attack", "attack1", "Use" ),
		new( MotionButtons.Boost, "Boost", "Run", "attack1" ),
		new( MotionButtons.Stomp, "Stomp / Slide", "Duck", "Reload" ),
		new( MotionButtons.ChaosSpear, "Chaos Spear", "attack2", "attack2" ),
		new( MotionButtons.ChaosControl, "Chaos Control", "Reload", "Duck" ),
		new( MotionButtons.StepLeft, "Left Step", "SlotPrev", "SlotPrev" ),
		new( MotionButtons.StepRight, "Right Step", "SlotNext", "SlotNext" ),
		new( MotionButtons.Drift, "Drift", "Walk", "Run" ),
	];

	/// <summary>Gives the old body back.</summary>
	internal const string LeaveAction = "Drop", LeaveActionGamepad = "Flashlight";

	MotionButtons down, tapped, pressed;
	Vector2 stick;
	bool ticked;

	/// <summary>
	/// On a keyboard the step to the side is on the mouse wheel, which can't be held as a shoulder button is: while he runs, every
	/// notch counts as held for this long.
	/// </summary>
	const float Notch = 0.3f;
	MotionButtons wheel;
	TimeUntil wheelOver;

	/// <summary>
	/// Looks at the keys once a frame, before anyone else does, and takes away those he uses: a held weapon must not fire
	/// with his homing attack. A tap between two steps is kept for the next one.
	/// </summary>
	internal void SampleInput()
	{
		if ( IsProxy || motion is null ) return;
		(down, stick) = (MotionButtons.None, default);
		// The objects of a stage ask once a tick, and there may be several pictures between two of those.
		if ( ticked ) pressed = MotionButtons.None;
		ticked = false;
		// In a menu.
		if ( !Controller.UseInputControls ) return;
		bool pad = Input.UsingController;
		// Flying about or sitting somewhere, the keys belong to that: a seat is left with Use. Only his own way out stays.
		bool away = Controller.Mode != this;
		foreach ( var control in Controls )
		{
			if ( away ) break;
			var action = pad ? control.Gamepad : control.Keyboard;
			// On a gamepad one button both attacks and uses: standing before something that can be used, it is for that.
			if ( action == "Use" && motion.Grounded && (Controller.Hovered.IsValid() || Controller.Pressed.IsValid()) ) continue;
			if ( Input.Down( action, false ) ) down |= control.Button;
			if ( Input.Pressed( action ) )
			{
				tapped |= control.Button;
				pressed |= control.Button;
				if ( !pad && control.Button is MotionButtons.StepLeft or MotionButtons.StepRight ) (wheel, wheelOver) = (control.Button, Notch);
			}
			Input.Clear( action );
		}
		if ( !away && !wheelOver && motion.State == MoveState.Run ) down |= wheel;
		if ( !away ) stick = Input.AnalogMove;
		if ( Input.Pressed( pad ? LeaveActionGamepad : LeaveAction ) )
		{
			Input.Clear( pad ? LeaveActionGamepad : LeaveAction );
			Leave();
		}
	}

	MotionInput ReadInput()
	{
		var held = (down | tapped) & ~banned;
		tapped = MotionButtons.None;
		return new MotionInput { Stick = Aim(), Held = held, View = MotionSpace.Axes( seen.Forward ) };
	}
}

/// <summary>Reads the keys of characters before any other component gets to see them.</summary>
sealed class CharacterInputSystem : GameObjectSystem
{
	public CharacterInputSystem( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, -100, Read, "Character input" );

	void Read()
	{
		foreach ( var character in Scene.GetAllComponents<PlayableCharacter>().ToArray() ) character.SampleInput();
	}
}
