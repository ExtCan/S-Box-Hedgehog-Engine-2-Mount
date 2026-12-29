using System;
using System.Collections.Generic;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

/// <summary>
/// What a game calls the things that belong to a playable character: the file with his numbers, the ball he rolls up into,
/// and the sounds and effects its code starts for him by name. Everything else is in his own files. What isn't set is as
/// Shadow has it.
/// </summary>
sealed record CharacterKit
{
	/// <summary>File with his numbers in character/playercommon.</summary>
	public string Numbers { get; init; } = "player_common";

	/// <summary>The ball he rolls up into: model and state machine. Null for those named after him, as chr_shadowspin and chr_shadow_spin are.</summary>
	public (string Model, string Machine)? Ball { get; init; }

	/// <summary>Which of his numbers count in a side view.</summary>
	public string SideView { get; init; } = ShadowRules.Side;

	/// <summary>He has Chaos powers, and a gauge for them.</summary>
	public bool Chaos { get; init; } = true;

	/// <summary>What he drives through while he boosts takes harm. Sonic Frontiers has no such attack for its open islands.</summary>
	public bool BoostHurts( string mode ) => Chaos || mode != FrontiersRules.OpenZone;

	/// <summary>Sonic himself, and not one of the three who are played on the last island.</summary>
	bool IsSonic => Lines == Voice( "sonic" );

	/// <summary>The sheet with his sounds, where several characters have theirs under the same names, and the one with his lines, without the language.</summary>
	public string Sounds { get; init; }
	public string Lines { get; init; }

	/// <summary>Sounds without an end that belong to the boost and not to a move: they go on from one to the next.</summary>
	public string[] BoostSounds { get; init; } = ["sd_boost_run"];

	/// <summary>This one has an end, but the game breaks it off with the move.</summary>
	public string HomingSound { get; init; } = "sd_homing";
	public string LandSound { get; init; } = "sd_land_dirt";

	/// <summary>The sets of effects around him while he boosts in the air, and while he does with all the Rings he can hold.</summary>
	public string AirAura { get; init; } = "air_dash_loop";
	public string PowerAura { get; init; }

	/// <summary>The burst a boost begins with; others for a side view, for all Rings and for a Spin Dash.</summary>
	public string BoostBurst { get; init; } = "ef_sd_boost_impact_fv01";
	public string SideBurst { get; init; }
	public string PowerBurst { get; init; }
	public string SpinBurst { get; init; }

	/// <summary>Effects of the second jump, and of his hand when a Chaos Spear leaves it. Null where the game has none.</summary>
	public string SecondJump { get; init; } = "ef_sd_spinatk01_jump01";
	public string SpearHand { get; init; } = "ef_sd_cspear01_hand01";

	/// <summary>Texture of the streaks he leaves in the air.</summary>
	public string Streaks { get; init; } = "ef_y01_sd_locus01";

	/// <summary>All of these effects, to be read ahead.</summary>
	public IEnumerable<string> Effects
	{
		get
		{
			foreach ( var name in new[] { BoostBurst, SideBurst, PowerBurst, SpinBurst, SecondJump, SpearHand } )
				if ( name is not null ) yield return name;
		}
	}

	/// <summary>The burst for a boost that begins now.</summary>
	public string Burst( string mode, bool spins, bool full ) => (mode == SideView ? SideBurst : full && PowerBurst is not null ? PowerBurst : spins ? SpinBurst : null) ?? BoostBurst;

	/// <summary>Which set of effects is around him at the moment, or null.</summary>
	public string Aura( bool boosts, bool loose, bool full ) => !boosts ? null : full && PowerAura is not null ? PowerAura : loose ? AirAura : "dash_loop";

	/// <summary>What his game calls the move on a button, or null when he has none there.</summary>
	public string Title( MotionButtons button, string usual ) => Chaos ? usual : button switch
	{
		MotionButtons.ChaosSpear => "Spin Dash",
		MotionButtons.ChaosControl => null,
		MotionButtons.Drift when !IsSonic => null,
		MotionButtons.StepLeft => "Quick Step Left",
		MotionButtons.StepRight => "Quick Step Right",
		_ => usual,
	};

	/// <summary>What starts a move of his, and what he may do: the player's settings for his game.</summary>
	public MoveKeys Keys( MotionButtons button ) => Chaos ? ShadowSettings.Of( button ) : SonicSettings.Of( button );
	public MotionAbilities Allowed => Chaos ? ShadowSettings.Allowed : SonicSettings.Allowed;
	public CameraWish Camera
	{
		get
		{
			var set = Chaos ? ShadowSettings.Camera : SonicSettings.Camera;
			return wheel is { } last && last.Kept == set.Distance ? set with { Distance = last.Wished } : set;
		}
	}

	/// <summary>
	/// What the mouse wheel last asked for, and the setting as it was right after. The console doesn't know the settings of a
	/// mount that is open as a project until its code has been compiled again, and the wheel has to work all the same.
	/// </summary>
	(float Kept, float Wished)? wheel;

	public MoveKeys ResetCamera => Chaos ? new( ShadowSettings.ResetKey, PlayerKey.None, ShadowSettings.ResetButton ) : new( SonicSettings.ResetKey, PlayerKey.None, SonicSettings.ResetButton );
	public PlayerKey Noclip => Chaos ? ShadowSettings.NoclipKey : SonicSettings.NoclipKey;
	/// <summary>Sets how far off the camera stays, as the mouse wheel does: here at once, and through the console for next time.</summary>
	public void KeepDistance( float distance )
	{
		if ( Chaos ) ShadowSettings.CameraDistance = distance;
		else SonicSettings.CameraDistance = distance;
		PlayerSettings.Set( Chaos ? "he2_shadow_camera_distance" : "he2_sonic_camera_distance", distance );
		wheel = (Chaos ? ShadowSettings.CameraDistance : SonicSettings.CameraDistance, distance);
	}

	/// <summary>The button to hold down first, or none. Sonic Frontiers winds a Spin Dash up from a crouch and lets it go with the crouch.</summary>
	public MotionButtons First( MotionButtons button ) => !Chaos && button == MotionButtons.ChaosSpear ? MotionButtons.Stomp : MotionButtons.None;

	/// <summary>What he does when he is left standing about, one of these at a time.</summary>
	public string[] Gestures( string mode ) => Chaos ? ["IDLE_ACT00", "IDLE_ACT01", "IDLE_ACT02"] : mode == SideView ? ["IDLE_ACT08_SV", "IDLE_ACT09_SV"]
		: mode == FrontiersRules.OpenZone ? ["IDLE_ACT00", "IDLE_ACT01"] : ["IDLE_ACT06", "IDLE_ACT07"];

	/// <summary>
	/// The number of the line that goes with something in a step of the movement, or -1 for what is done in silence. The sheets
	/// name the lines by it: sa1001 is a jump, whoever speaks.
	/// </summary>
	public int LineOf( MotionEvent e ) => (e.Kind, e.Name) switch
	{
		(MotionEventKind.Sound, "sn_jump") => 1001,
		(MotionEventKind.Sound, "sn_2ndjump") => 1002,
		(MotionEventKind.Sound, "sn_homing") => 1003,
		(MotionEventKind.Sound, "sn_stomping_start") => 1004,
		(MotionEventKind.Action, "SLIDING_LOOP") => 1005,
		(MotionEventKind.Action, "SIDESTEP_LEFT" or "SIDESTEP_RIGHT") => 1007,
		// The others have it in the clip of a step out of a run.
		(MotionEventKind.Action, "QUICKSTEP_LEFT" or "QUICKSTEP_RIGHT") when IsSonic => 1007,
		(MotionEventKind.Action, "DAMAGE") => 1025,
		(MotionEventKind.Action, "DEAD") => 1028,
		(MotionEventKind.Action, "QUICK_TURN") => 1034,
		(MotionEventKind.Action, "RUN_SLIP" or "RUN_SLIP_FRONT") => 1035,
		(MotionEventKind.Action, "WALLJUMP") => 1038,
		_ => -1,
	};

	static string Voice( string name ) => "voice_rangers_" + name;

	/// <param name="game">Name of the mounted game.</param>
	/// <param name="character">His model inside the mount, without the ending.</param>
	public static CharacterKit Of( string game, string character )
	{
		if ( game != "sonicfrontiers" ) return new();
		var sonic = new CharacterKit
		{
			SideView = FrontiersRules.CyberSpaceSide, Chaos = false,
			Sounds = "se_rangers_player_sonic", Lines = Voice( "sonic" ), BoostSounds = ["sn_boost_run", "sn_powerboost"], HomingSound = "sn_homing", LandSound = "sn_land_dirt",
			// It has no set of its own for the air.
			AirAura = "dash_loop", PowerAura = "powdash_loop",
			BoostBurst = "ef_so_boost_impact_fv01", SideBurst = "ef_so_boost_impact_sv01", PowerBurst = "ef_so_pow_boost_impact_fv01", SpinBurst = "ef_so_boost_impact_fv04",
			SecondJump = null, SpearHand = null, Streaks = "ef_y01_so_locus01",
		};
		// The three others boost and roll in their own colours. With all Rings each has another move for it, which isn't made yet.
		CharacterKit Friend( string name ) => sonic with
		{
			Numbers = name + "_common", Ball = ($"character/{name}P/chr_{name}spin", $"chr_{name}spin"),
			Sounds = "se_rangers_player_" + name, Lines = Voice( name ),
			PowerAura = null, BoostBurst = "ef_frcom_boost_impact_fv01", PowerBurst = null, SpinBurst = "ef_frcom_spinboost_impact01",
		};
		return character[(character.LastIndexOf( '/' ) + 1)..] switch
		{
			"chr_amyP" => Friend( "amy" ),
			"chr_knucklesP" => Friend( "knuckles" ),
			"chr_tailsP" => Friend( "tails" ),
			_ => sonic,
		};
	}
}
