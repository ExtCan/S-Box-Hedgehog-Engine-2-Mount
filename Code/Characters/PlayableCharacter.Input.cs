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
		new( MotionButtons.StepLeft, "Side Step Left", "SlotPrev", "SlotPrev" ),
		new( MotionButtons.StepRight, "Side Step Right", "SlotNext", "SlotNext" ),
		new( MotionButtons.Drift, "Drift", "Walk", "Run" ),
	];

	/// <summary>Gives the old body back.</summary>
	internal const string LeaveAction = "Drop", LeaveActionGamepad = "Flashlight";

	MotionButtons down, tapped;
	Vector2 stick;

	/// <summary>
	/// Looks at the keys once a frame, before anyone else does, and takes away those he uses: a held weapon must not fire
	/// with his homing attack. A tap between two steps is kept for the next one.
	/// </summary>
	internal void SampleInput()
	{
		if ( IsProxy || motion is null ) return;
		(down, stick) = (MotionButtons.None, default);
		// In a menu, or sitting somewhere.
		if ( !Controller.UseInputControls ) return;
		bool pad = Input.UsingController;
		foreach ( var control in Controls )
		{
			var action = pad ? control.Gamepad : control.Keyboard;
			if ( Input.Down( action, false ) ) down |= control.Button;
			if ( Input.Pressed( action ) ) tapped |= control.Button;
			// Looking at something that can be used, the key is for that.
			if ( action != "Use" || Controller.Hovered is null ) Input.Clear( action );
		}
		stick = Input.AnalogMove;
		if ( Input.Pressed( pad ? LeaveActionGamepad : LeaveAction ) )
		{
			Input.Clear( pad ? LeaveActionGamepad : LeaveAction );
			Leave();
		}
	}

	MotionInput ReadInput()
	{
		var held = down | tapped;
		tapped = MotionButtons.None;
		return new MotionInput { Stick = Aim(), Held = held };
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
