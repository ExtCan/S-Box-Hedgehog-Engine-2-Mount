using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

/// <summary>
/// Shadow's pages in the settings of the sandbox's menu: what he can do, how far off the camera is, and what starts each
/// move. The sandbox makes a page of every group of such settings and lets the host change them.
/// </summary>
[Library( "he2_shadow_settings" )] // The sandbox only gets to see the types of a mount that are marked like this.
public static class ShadowSettings
{
	const string Page = "Shadow", Keys = "Shadow Keys", Pad = "Shadow Controller";

	[ConVar( "he2_shadow_doublejump", PlayerSettings.Kept, Help = "A second jump in the air." ), Title( "Double Jump" ), Group( Page ), Order( 1 )]
	public static bool DoubleJump { get; set; } = true;
	[ConVar( "he2_shadow_homingattack", PlayerSettings.Kept, Help = "Flies at an enemy or a target in reach." ), Title( "Homing Attack" ), Group( Page ), Order( 2 )]
	public static bool HomingAttack { get; set; } = true;
	[ConVar( "he2_shadow_airdash", PlayerSettings.Kept, Help = "A dash through the air when nothing is in reach to home in on." ), Title( "Air Dash" ), Group( Page ), Order( 3 )]
	public static bool AirDash { get; set; } = true;
	[ConVar( "he2_shadow_boost", PlayerSettings.Kept, Help = "Runs at boost speed as long as the gauge lasts." ), Title( "Boost" ), Group( Page ), Order( 4 )]
	public static bool Boost { get; set; } = true;
	[ConVar( "he2_shadow_airboost", PlayerSettings.Kept, Help = "Boosts in the air as well." ), Title( "Air Boost" ), Group( Page ), Order( 5 )]
	public static bool AirBoost { get; set; } = true;
	[ConVar( "he2_shadow_stomp", PlayerSettings.Kept, Help = "Drops straight down out of the air." ), Title( "Stomp" ), Group( Page ), Order( 6 )]
	public static bool Stomp { get; set; } = true;
	[ConVar( "he2_shadow_slide", PlayerSettings.Kept, Help = "Slides along the ground." ), Title( "Slide" ), Group( Page ), Order( 7 )]
	public static bool Slide { get; set; } = true;
	[ConVar( "he2_shadow_quickstep", PlayerSettings.Kept, Help = "Steps to the side." ), Title( "Left and Right Step" ), Group( Page ), Order( 8 )]
	public static bool QuickStep { get; set; } = true;
	[ConVar( "he2_shadow_drift", PlayerSettings.Kept, Help = "Slides round bends." ), Title( "Drift" ), Group( Page ), Order( 9 )]
	public static bool Drift { get; set; } = true;
	[ConVar( "he2_shadow_walljump", PlayerSettings.Kept, Help = "Clings to certain walls and kicks off them." ), Title( "Wall Jump" ), Group( Page ), Order( 10 )]
	public static bool WallJump { get; set; } = true;
	[ConVar( "he2_shadow_grinding", PlayerSettings.Kept, Help = "Rides on rails." ), Title( "Grinding" ), Group( Page ), Order( 11 )]
	public static bool Grinding { get; set; } = true;
	[ConVar( "he2_shadow_chaosspear", PlayerSettings.Kept, Help = "Throws spears at up to five targets." ), Title( "Chaos Spear" ), Group( Page ), Order( 12 )]
	public static bool ChaosSpear { get; set; } = true;
	[ConVar( "he2_shadow_chaoscontrol", PlayerSettings.Kept, Help = "Stops time while the gauge is full." ), Title( "Chaos Control" ), Group( Page ), Order( 13 )]
	public static bool ChaosControl { get; set; } = true;

	[ConVar( "he2_shadow_camera_distance", PlayerSettings.Kept, Help = "How far off the camera is: 1 is as far as in the game. The mouse wheel changes it too." ), Title( "Camera Distance" ), Group( Page ), Order( 40 ), Range( PlayerSettings.Nearest, PlayerSettings.Farthest ), Step( 0.05f )]
	public static float CameraDistance { get; set; } = 1;
	[ConVar( "he2_shadow_camera_sensitivity", PlayerSettings.Kept, Help = "How fast the camera turns." ), Title( "Camera Sensitivity" ), Group( Page ), Order( 41 ), Range( 0, 1 ), Step( 0.05f )]
	public static float CameraSensitivity { get; set; } = 0.5f;
	[ConVar( "he2_shadow_camera_correction", PlayerSettings.Kept, Help = "The camera comes round behind him by itself." ), Title( "Auto Camera Correction" ), Group( Page ), Order( 42 )]
	public static bool CameraCorrection { get; set; } = true;
	[ConVar( "he2_shadow_camera_reverse_h", PlayerSettings.Kept ), Title( "Horizontal Camera: Reverse" ), Group( Page ), Order( 43 )]
	public static bool CameraReverseH { get; set; }
	[ConVar( "he2_shadow_camera_reverse_v", PlayerSettings.Kept ), Title( "Vertical Camera: Reverse" ), Group( Page ), Order( 44 )]
	public static bool CameraReverseV { get; set; }

	[ConVar( "he2_shadow_defaults", PlayerSettings.Once, Help = "Puts everything on these pages back to what the game has." ), Title( "Back to the Game's Defaults" ), Group( Page ), Order( 50 )]
	public static bool Defaults
	{
		get => false;
		set
		{
			if ( value ) PlayerSettings.PutBack( "he2_shadow_", Standard, PlayerKey.C );
		}
	}

	[ConVar( "he2_shadow_press", PlayerSettings.Once, Help = "Pick a move, then press the key or mouse button it is to be on." ), Title( "Press a New Key for" ), Group( Keys ), Order( 0 )]
	public static PlayerMove Press
	{
		get => PlayerSettings.Waiting;
		set => PlayerSettings.Listen( "he2_shadow_", value );
	}

	[ConVar( "he2_shadow_reset_key", PlayerSettings.Kept, Help = "Brings the camera back behind him where it can be moved freely. A tap: held, C opens the inspector." ), Title( "Reset Camera" ), Group( Keys ), Order( 60 )]
	public static PlayerKey ResetKey { get; set; } = PlayerKey.C;
	[ConVar( "he2_shadow_reset_button", PlayerSettings.Kept ), Title( "Reset Camera" ), Group( Pad ), Order( 60 )]
	public static PlayerButton ResetButton { get; set; } = PlayerButton.RightStick;
	[ConVar( "he2_shadow_noclip_key", PlayerSettings.Kept, Help = "The sandbox's own key for it may be on one of his moves." ), Title( "Noclip" ), Group( Keys ), Order( 61 )]
	public static PlayerKey NoclipKey { get; set; } = PlayerKey.J;

	/// <summary>What the player has chosen for the camera.</summary>
	internal static CameraWish Camera => new( CameraDistance, CameraSensitivity, CameraCorrection, CameraReverseH, CameraReverseV );

	[ConVar( "he2_shadow_jump_key", PlayerSettings.Kept ), Title( "Jump" ), Group( Keys ), Order( 1 )]
	public static PlayerKey JumpKey { get; set; } = PlayerKey.Space;
	[ConVar( "he2_shadow_attack_key", PlayerSettings.Kept ), Title( "Homing Attack" ), Group( Keys ), Order( 3 )]
	public static PlayerKey AttackKey { get; set; } = PlayerKey.LeftMouse;
	[ConVar( "he2_shadow_boost_key", PlayerSettings.Kept ), Title( "Boost" ), Group( Keys ), Order( 5 )]
	public static PlayerKey BoostKey { get; set; } = PlayerKey.LeftCtrl;
	[ConVar( "he2_shadow_stomp_key", PlayerSettings.Kept ), Title( "Stomp / Slide" ), Group( Keys ), Order( 7 )]
	public static PlayerKey StompKey { get; set; } = PlayerKey.V;
	[ConVar( "he2_shadow_chaosspear_key", PlayerSettings.Kept ), Title( "Chaos Spear" ), Group( Keys ), Order( 9 )]
	public static PlayerKey ChaosSpearKey { get; set; } = PlayerKey.RightMouse;
	[ConVar( "he2_shadow_chaoscontrol_key", PlayerSettings.Kept ), Title( "Chaos Control" ), Group( Keys ), Order( 11 )]
	public static PlayerKey ChaosControlKey { get; set; } = PlayerKey.F;
	[ConVar( "he2_shadow_stepleft_key", PlayerSettings.Kept ), Title( "Left Step" ), Group( Keys ), Order( 13 )]
	public static PlayerKey StepLeftKey { get; set; } = PlayerKey.Q;
	[ConVar( "he2_shadow_stepright_key", PlayerSettings.Kept ), Title( "Right Step" ), Group( Keys ), Order( 15 )]
	public static PlayerKey StepRightKey { get; set; } = PlayerKey.E;
	[ConVar( "he2_shadow_drift_key", PlayerSettings.Kept ), Title( "Drift" ), Group( Keys ), Order( 17 )]
	public static PlayerKey DriftKey { get; set; } = PlayerKey.LeftAlt;

	[ConVar( "he2_shadow_jump_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Jump (2)" ), Group( Keys ), Order( 2 )]
	public static PlayerKey JumpKey2 { get; set; } = PlayerKey.None;
	[ConVar( "he2_shadow_attack_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Homing Attack (2)" ), Group( Keys ), Order( 4 )]
	public static PlayerKey AttackKey2 { get; set; } = PlayerKey.K;
	[ConVar( "he2_shadow_boost_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Boost (2)" ), Group( Keys ), Order( 6 )]
	public static PlayerKey BoostKey2 { get; set; } = PlayerKey.None;
	[ConVar( "he2_shadow_stomp_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Stomp / Slide (2)" ), Group( Keys ), Order( 8 )]
	public static PlayerKey StompKey2 { get; set; } = PlayerKey.None;
	[ConVar( "he2_shadow_chaosspear_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Chaos Spear (2)" ), Group( Keys ), Order( 10 )]
	public static PlayerKey ChaosSpearKey2 { get; set; } = PlayerKey.L;
	[ConVar( "he2_shadow_chaoscontrol_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Chaos Control (2)" ), Group( Keys ), Order( 12 )]
	public static PlayerKey ChaosControlKey2 { get; set; } = PlayerKey.None;
	[ConVar( "he2_shadow_stepleft_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Left Step (2)" ), Group( Keys ), Order( 14 )]
	public static PlayerKey StepLeftKey2 { get; set; } = PlayerKey.None;
	[ConVar( "he2_shadow_stepright_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Right Step (2)" ), Group( Keys ), Order( 16 )]
	public static PlayerKey StepRightKey2 { get; set; } = PlayerKey.None;
	[ConVar( "he2_shadow_drift_key2", PlayerSettings.Kept, Help = "Another key for the same." ), Title( "Drift (2)" ), Group( Keys ), Order( 18 )]
	public static PlayerKey DriftKey2 { get; set; } = PlayerKey.None;

	[ConVar( "he2_shadow_jump_button", PlayerSettings.Kept ), Title( "Jump" ), Group( Pad ), Order( 19 )]
	public static PlayerButton JumpButton { get; set; } = PlayerButton.A;
	[ConVar( "he2_shadow_attack_button", PlayerSettings.Kept ), Title( "Homing Attack" ), Group( Pad ), Order( 20 )]
	public static PlayerButton AttackButton { get; set; } = PlayerButton.X;
	[ConVar( "he2_shadow_boost_button", PlayerSettings.Kept ), Title( "Boost" ), Group( Pad ), Order( 21 )]
	public static PlayerButton BoostButton { get; set; } = PlayerButton.RT;
	[ConVar( "he2_shadow_stomp_button", PlayerSettings.Kept ), Title( "Stomp / Slide" ), Group( Pad ), Order( 22 )]
	public static PlayerButton StompButton { get; set; } = PlayerButton.B;
	[ConVar( "he2_shadow_chaosspear_button", PlayerSettings.Kept ), Title( "Chaos Spear" ), Group( Pad ), Order( 23 )]
	public static PlayerButton ChaosSpearButton { get; set; } = PlayerButton.Y;
	[ConVar( "he2_shadow_chaoscontrol_button", PlayerSettings.Kept ), Title( "Chaos Control" ), Group( Pad ), Order( 24 )]
	public static PlayerButton ChaosControlButton { get; set; } = PlayerButton.LT;
	[ConVar( "he2_shadow_stepleft_button", PlayerSettings.Kept ), Title( "Left Step" ), Group( Pad ), Order( 25 )]
	public static PlayerButton StepLeftButton { get; set; } = PlayerButton.LB;
	[ConVar( "he2_shadow_stepright_button", PlayerSettings.Kept ), Title( "Right Step" ), Group( Pad ), Order( 26 )]
	public static PlayerButton StepRightButton { get; set; } = PlayerButton.RB;
	[ConVar( "he2_shadow_drift_button", PlayerSettings.Kept ), Title( "Drift" ), Group( Pad ), Order( 27 )]
	public static PlayerButton DriftButton { get; set; } = PlayerButton.LeftStick;

	/// <summary>
	/// What the game starts his moves with, by the tables in its program: the keyboard, the mouse (the second key here is the one
	/// it has beside the mouse button), and the controller in the layout it calls "Standard". It has no button for the drift.
	/// </summary>
	internal static MoveKeys Standard( MotionButtons move ) => move switch
	{
		MotionButtons.Jump => new( PlayerKey.Space, PlayerKey.None, PlayerButton.A ),
		MotionButtons.Attack => new( PlayerKey.LeftMouse, PlayerKey.K, PlayerButton.X ),
		MotionButtons.Boost => new( PlayerKey.LeftCtrl, PlayerKey.None, PlayerButton.RT ),
		MotionButtons.Stomp => new( PlayerKey.V, PlayerKey.None, PlayerButton.B ),
		MotionButtons.ChaosSpear => new( PlayerKey.RightMouse, PlayerKey.L, PlayerButton.Y ),
		MotionButtons.ChaosControl => new( PlayerKey.F, PlayerKey.None, PlayerButton.LT ),
		MotionButtons.StepLeft => new( PlayerKey.Q, PlayerKey.None, PlayerButton.LB ),
		MotionButtons.StepRight => new( PlayerKey.E, PlayerKey.None, PlayerButton.RB ),
		MotionButtons.Drift => new( PlayerKey.LeftAlt, PlayerKey.None, PlayerButton.LeftStick ),
		_ => default,
	};

	/// <summary>What starts a move now.</summary>
	internal static MoveKeys Of( MotionButtons move ) => move switch
	{
		MotionButtons.Jump => new( JumpKey, JumpKey2, JumpButton ),
		MotionButtons.Attack => new( AttackKey, AttackKey2, AttackButton ),
		MotionButtons.Boost => new( BoostKey, BoostKey2, BoostButton ),
		MotionButtons.Stomp => new( StompKey, StompKey2, StompButton ),
		MotionButtons.ChaosSpear => new( ChaosSpearKey, ChaosSpearKey2, ChaosSpearButton ),
		MotionButtons.ChaosControl => new( ChaosControlKey, ChaosControlKey2, ChaosControlButton ),
		MotionButtons.StepLeft => new( StepLeftKey, StepLeftKey2, StepLeftButton ),
		MotionButtons.StepRight => new( StepRightKey, StepRightKey2, StepRightButton ),
		MotionButtons.Drift => new( DriftKey, DriftKey2, DriftButton ),
		_ => default,
	};

	/// <summary>What he may do.</summary>
	internal static MotionAbilities Allowed
	{
		get
		{
			var may = MotionAbilities.All;
			if ( !DoubleJump ) may &= ~MotionAbilities.DoubleJump;
			if ( !HomingAttack ) may &= ~MotionAbilities.HomingAttack;
			if ( !AirDash ) may &= ~MotionAbilities.AirDash;
			if ( !Boost ) may &= ~MotionAbilities.Boost;
			if ( !AirBoost ) may &= ~MotionAbilities.AirBoost;
			if ( !Stomp ) may &= ~MotionAbilities.Stomp;
			if ( !Slide ) may &= ~MotionAbilities.Slide;
			if ( !QuickStep ) may &= ~MotionAbilities.QuickStep;
			if ( !Drift ) may &= ~MotionAbilities.Drift;
			if ( !WallJump ) may &= ~MotionAbilities.WallJump;
			if ( !Grinding ) may &= ~MotionAbilities.Grinding;
			if ( !ChaosSpear ) may &= ~MotionAbilities.ChaosSpear;
			if ( !ChaosControl ) may &= ~MotionAbilities.ChaosControl;
			return may;
		}
	}
}
