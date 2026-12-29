using System;

namespace HedgehogEngine2;

/// <summary>
/// How the enemies, guardians and titans of Sonic Frontiers fight on their own. Clips, the moment they hurt, how far they carry
/// the body, strength, effects and sounds are the game's; speeds come from their files where those have them. Which attack
/// follows on which, how far an arm reaches and the speeds written here are ours. Who isn't here stands, looks and can be beaten.
/// </summary>
static class FrontiersManners
{
	static ShotKind Ball( string attack, string trail, string hit, float speed, float life, float radius = 0.5f ) => new() { Attack = attack, Trail = trail, HitEffect = hit, Speed = speed, Life = life, Radius = radius };

	static BossManner Small( string idle, string dead, string cue, params BossAct[] acts ) => new( idle, acts ) { Blasts = 1, DeadEffect = dead, DeadCue = cue, Sight = 0, Turning = 120, Strides = true };

	static BossManner Big( string name, string idle, string cue, params BossAct[] acts ) => new( idle, acts ) { DeadEffect = $"ef_{name}_miniexplode01", DeadCue = cue, Sight = 100, Turning = 60, Strides = true };

	static BossManner Titan( string idle, string dead, params BossAct[] acts ) => new( idle, acts ) { DeadEffect = dead, DeadCue = "", Sight = 400, Turning = 20, Rest = 3, Strides = true };

	public static BossManner Of( string name ) => name switch
	{
		// ------------------------------------------------------------ enemies
		"wolf" => Small( "Idling", "ef_en_man01_dead01", "enm_wolf01_explosion",
			new( "Attack" ) { From = 6, To = 20, Mark = "dive", Lasts = 0.7f, Bones = ["Head"], Reach = 1.6f, Attack = "wolf_dive", Cue = "enm_wolf01_attack01_crouch", HitCue = "enm_wolf01_attack01_jump" },
			new( "Claw" ) { To = 6, Mark = "claw", Lasts = 0.9f, Bones = ["FrontToe_L", "FrontToe_R", "Head"], Reach = 1.6f, Attack = "wolf_claw_1" } ) with
			{ Damage = ["DamageF"], Dead = ["Dead01"], WalkState = "RunLoop", Turning = 300, Rest = 1 },

		"eagle" => Small( "fly_loop", "ef_en_bird01_dead01", "enm_bird01_explosion",
			new( "attack01_start", "attack01_loop", "attack01_end" ) { From = 8, Main = 1, Loop = 0.7f, Bones = ["Eff_Muzzle"], Attack = "bird_shot", HitCue = "enm_bird01_beam",
				Shot = Ball( "bird_shot", "ef_en_bird01_energyball01", "ef_en_bird01_beam01_hit01", 40, 3 ) },
			new( "rush_start", "rush_loop" ) { From = 4, To = 40, Main = 1, Loop = 1, Rush = 30, RushAt = "birdParam.chargeParam.speed", Bones = ["Head", "Hips"], Reach = 1.5f, Attack = "bird_charge", HitCue = "enm_bird01_attack" } ) with
			{ Flies = true, Dead = ["dead"] },

		// Throws its helmet: in the clip for that the rest of it can't be seen.
		"shell" => Small( "idle_loop", "ef_en_defender01_dead01", "",
			new BossAct( "atk_ready_start", "atk_ready_loop", "atk_shot_start", "atk_shot_loop", "atk_shot_end" ) { To = 30, Main = 2, Mark = "boomerang", Loop = 1.6f, Bones = ["Head"], HitCue = "enm_defender_boomerang_tf", SpeedAt = "commonParams.shieldBoomerangSpeed",
				Shot = new() { Attack = "defender_boomerang", Speed = 6, Life = 4, Turn = 60, Radius = 0.6f, Wide = 6, Model = "enemy/defender01/enm_defender01.vmdl", Machine = "enm_defender01", State = "boomerang" } } ) with
			{ Dead = ["dead"], WalkState = "move_battle_f_loop", Turning = 90 },

		"banger" => Small( "IDLE", "ef_en_bommer01_dead01", "enm_bommer_explosion",
			new( "RUSH_READY_START", "RUSH_READY_LOOP", "RUSH_LOOP", "RUSH_END" ) { From = 5, To = 35, Main = 2, Loop = 2, Rush = 20, Bones = ["Hips"], Reach = 1.8f, Attack = "bommer_body_attack" },
			new( "BOMB_SPIN_START", "BOMB_SPIN_LOOP", "BOMB_SPIN_END" ) { To = 5, Main = 2, Mark = "debris", Loop = 2, Shock = 8, ShockEffect = "ef_en_bommer01_explosion01_ge01", Attack = "bommer_rotate_attack" } ) with
			{ WalkState = "MOVE_F" },

		"bubble" => Small( "idle_loop", "ef_en_bubble01_dead01", "enm_bubble_explosion",
			new BossAct( "guard_start", "guard_loop", "guard_end" ) { To = 15, Main = 1, Loop = 2, Bones = ["Hips"], Reach = 4, Attack = "bubble_blitzprotection", Cue = "enm_bubble_barrier_pre", HitCue = "enm_bubble_barrier" } ) with
			{ Flies = true },

		"balloon" => Small( "idle_loop", "ef_en_aquaball01_dead01", "enm_aquaball_dead" ) with { Flies = true, Sight = 10, SightAt = "commonParam.battleDistance" },
		"capture" => Small( "idle_loop", "ef_en_robber01_dead01", "" ) with { Flies = true, Dead = ["dead"] },
		"jumper" => Small( "idle_loop", "ef_en_jumper01_dead01", "enm_jumper_explosion" ) with { Dead = ["dead"] },
		"umbrella" => Small( "idle_loop", "ef_en_umbrella01_dead01", "enm_umbrella_dead", new BossAct( "spin_guard_start", "spin_guard_loop", "spin_guard_end" ) { To = 6, Main = 1, Loop = 2.3f, Bones = ["Head"], Reach = 1.8f } ) with
			{ Sight = 26, SightAt = "closeDistance" },
		"sniper" => Small( "idle_battle_loop", "ef_en_sniper01_dead01", "enm_sniper_explosion",
			new BossAct( "attack_beam" ) { From = 6, Bones = ["Eff_Muzzle"], Attack = "sniper_shot", HitCue = "enm_sniper_shot01", SpeedAt = "levelParams[0].common.snipeShotSpeed",
				Shot = Ball( "sniper_shot", "ef_en_sniper01_beam01_bullet01", "ef_en_sniper01_beam01_hit01", 80, 2, 0.3f ) } ) with
			{ Sight = 100, SightAt = "commonParams.eyesightDistanceBattle", Turning = 35, Dead = ["dead"] },

		// ------------------------------------------------------------ enemies of Cyber Space
		"eggrobo" => Small( "GUN_IDLE_GND", "ef_en_eggrobo_dead01", "enm_eggrobo_explosion",
			new BossAct( "GUN_SHOT_START_GND", "GUN_SHOT_LOOP_GND", "GUN_SHOT_RECOIL_GND", "GUN_SHOT_END_GND" ) { Main = 2, Loop = 0.8f, Bones = ["Eff_Laser"], SpeedAt = "laserParam.speed", LifeAt = "laserParam.lifeTime",
				Shot = Ball( "", "ef_en_eggrobo_bullet01", "ef_en_eggrobo_bullet01_hit01", 5, 5, 0.3f ) with { TrailNose = Nose.X } } ) with { Turning = 180, Rest = 1 },
		"eggrobo_missile" => Small( "MISSILE_IDLE_GND", "ef_en_eggrobo_dead01", "enm_eggrobo_explosion",
			new BossAct( "MISSILE_SHOT_START_GND", "MISSILE_SHOT_LOOP_GND", "MISSILE_SHOT_RECOIL_GND", "MISSILE_SHOT_END_GND" ) { Main = 2, Loop = 0.8f, Bones = ["Hand_L", "Hand_R"], SpeedAt = "missileParam.speed", LifeAt = "missileParam.lifeTime",
				Shot = new() { Attack = "", Speed = 2, Life = 5, Turn = 60, Radius = 0.4f, Blast = 2, Model = "enemy/eggrobo/enm_eggrobomissile.vmdl", ModelNose = Nose.X, Trail = "ef_en_eggrobo_missile_burner01", TrailNose = Nose.X, TrailNode = "Eff_Jet", HitEffect = "ef_en_eggrobo_missile_exp01", HitSound = "enm_eggrobo_missile_explosion" } } ) with { Turning = 180, Rest = 1 },
		"motobug" => Small( "idle_loop", "ef_en_motora_dead01", "enm_motora_explosion",
			new BossAct( "charge_up_start", "charge_up_loop", "rush_start", "rush_loop", "brake" ) { From = 2, To = 30, Main = 3, Loop = 1, Rush = 5, RushAt = "rushSpeed", Bones = ["Body"], Reach = 1.3f, Cue = "enm_motora_dash_charge", HitCue = "enm_motora_dash" } ) with { Turning = 90 },
		"buzzbomber" or "buzzer" => Small( "hovering", "ef_en_beeton_dead01", "enm_beeton_explosion",
			new BossAct( "hovering_to_atk", "hovering_atk_ready", "atk_to_hovering" ) { Main = 2, Loop = 1, Bones = ["Eff_Shot"], SpeedAt = "attackParam.bulletSpeed", Cue = "enm_beeton_charge", HitCue = "enm_beeton_shoot",
				Shot = Ball( "", "ef_en_beeton_bullet01", "ef_en_beeton_bullet01_hit01", 10, 5, 0.3f ) } ) with { Flies = true },
		"crabmeat" => Small( "idle", "ef_en_ganigani_dead01", "enm_ganigani_explosion",
			new BossAct( "shot_side_kamae_s", "shot_side_kamae_loop", "shot_side", "shot_side_kamae_e" ) { From = 4, Main = 2, Loop = 1, Bones = ["Hand_L", "Hand_R"], Shots = 2, Pause = 0.1f, SpeedAt = "shot.speed", Cue = "enm_ganigani_charge", HitCue = "enm_ganigani_missile_shoot",
				Shot = new() { Attack = "", Speed = 2, Life = 5, Turn = 40, Radius = 0.3f, Blast = 2, Model = "enemy/ganigani/enm_ganigani_missile.vmdl", ModelNose = Nose.X, Trail = "ef_en_ganigani_missile_burner01", TrailNose = Nose.X, HitEffect = "ef_en_ganigani_missile_exp01", HitSound = "enm_ganigani_missile_explosion" } },
			new BossAct( "atk_near" ) { To = 4, Bones = ["Hand_L", "Hand_R"], Reach = 1 } ) with { Sight = 20, SightAt = "shot.searchRadius" },
		"chopper" => Small( "swim", "ef_en_batabata_dead01", "enm_batabata_explosion", new BossAct( "attack" ) { To = 2, Bones = ["Head"], Reach = 0.8f } ) with { Flies = true },
		"grabber" => Small( "fv_idling", "ef_en_grabber_dead01", "enm_grabber_explosion",
			new BossAct( "fv_start_charge", "fv_charge", "fv_shoot", "fv_idle_after_shoot" ) { Main = 2, Loop = 1, Bones = ["Eff_ShotPoint"], HitCue = "enm_grabber_shoot",
				Shot = Ball( "", "ef_en_grabber_bullet01", "ef_en_grabber_bullet01_hit01", 10, 4, 0.3f ) } ) with { Flies = true, Rest = 1 },
		"spiny" => Small( "idle", "ef_en_lander_dead01", "enm_lander_explosion",
			new BossAct( "shot_ready_s", "shot_ready_loop", "shot" ) { Main = 2, Loop = 0.5f, Bones = ["Eff_ShotPoint"], HitCue = "enm_lander_shoot", SpeedAt = "shot.speed",
				Shot = Ball( "", "ef_en_lander_bullet01", "ef_en_lander_bullet01_hit01", 1.5f, 5, 0.3f ) } ) with { Damage = ["damage"], Sight = 20, SightAt = "shot.searchRadius" },
		"spinner" => Small( "IDLE", "ef_en_spinnerI_dead01", "", new BossAct( "START", "LOOP", "END" ) { To = 8, Main = 1, Loop = 3, Bones = ["Hips"], Reach = 1.9f } ) with { Damage = ["DAMAGE"], Dead = ["DEAD"], Sight = 30 },
		"cyber_tank" => Small( "idle", "ef_en_tank01_explosion01", "obj_tank_exp",
			new BossAct( "maingun_fire" ) { From = 8, Mark = "fire", Bones = ["Eff_MainGun"], HitCue = "obj_tank_cannon",
				Shot = new() { Attack = "", Speed = 80, Life = 3, Radius = 0.3f, Blast = 3, HitEffect = "ef_en_tank01_gunhit01", HitSound = "obj_tank_cannon_exp" } } ) with { Sight = 80, Turning = 30, Rest = 5 },
		"cyber_helicopter" => Small( "idle_loop", "ef_en_helicopter01_explosion01", "obj_helicopter_exp" ) with { Flies = true, Sight = 30, SightAt = "eyesightParam.distance" },

		// ------------------------------------------------------------ guardians
		"ninja" or "shinobi" or "kunoichi" or "master_ninja" or "master_ninja_plus" => Big( "mbo_blade01", "idle", "miniboss_blade01_explosion",
			Slash( "attack01", "dash_attack_2", "blade_atk_1", 6, 25 ), Slash( "attack04", "v_attack", "blade_slash_vertical", 0, 14 ), Slash( "attack05", "h_attack", "blade_slash_horizontal", 0, 14 ),
			new( "attack02_start", "attack02_charge", "attack02_end" ) { From = 4, To = 20, Main = 2, Lasts = 0.5f, Bones = ["Eff_Blade_L", "Eff_Blade_R"], Reach = 2.5f, Attack = "blade_charge_atk1" } ) with
			{ Damage = ["damage_f"], Dead = ["dead"], WalkState = "walk_loop", Turning = 180, Rest = 1.5f },

		// In the game it also tears itself loose, comes down on whoever is below and throws bombs.
		"tower" or "excavator" or "red_pillar" or "silver_hammer" or "silver_hammer_2" => Big( "mbo_daruma01", "open_loop", "miniboss_daruma01_explosion",
			new BossAct( "open_loop" ) { From = 3, Loop = 3.5f, Bones = ["Head"], Shots = 12, Pause = 0.28f, Low = (15, 2), HitCue = "miniboss_daruma01_missile", SpeedAt = "commonParam.shot.speed", LifeAt = "commonParam.shot.lifeTime",
				Shot = Ball( "daruma_shot", "ef_mbo_daruma01_bulletfiring01", "ef_mbo_daruma01_bullethit01", 80, 2.6f, 0.75f ) with { HitSound = "miniboss_daruma01_missile_exp" } } ) with
			{ Damage = ["damage_f"], Rest = 3 },

		"caterpillar" or "caterpillar_2" => Big( "mbo_charger01", "idle_loop", "miniboss_charger01_explosion",
			new( "attack01_f" ) { To = 14, Lasts = 1.5f, Bones = ["Hips"], Reach = 6, Attack = "charger_low_tackle" },
			new( "laser_start", "laser_loop", "laser_end" ) { From = 10, Main = 1, Loop = 2, Bones = ["Hips"], Shots = 5, Pause = 0.35f, HitCue = "miniboss_charger01_laser_s", SpeedAt = "commonParam.followLaser[0].moveSpeed", LifeAt = "commonParam.followLaser[0].lifeTime",
				Shot = Ball( "charger_laser", "ef_mbo_charger01_energyball01", "ef_mbo_charger01_energyball01_hit01", 30, 2, 1 ) } ) with
			{ Damage = ["damage_big_f_addStb"], Dead = ["dead"], Turning = 40 },

		"spider" or "spider_plus" => Big( "mbo_spider01", "idle", "miniboss_spider01_explosion",
			Kick( "attack01_front_l", "attackFL", "FrontToe_L" ), Kick( "attack01_front_r", "attackFR", "FrontToe_R" ), Kick( "attack01_back_l", "attackBL", "BackToe_L" ), Kick( "attack01_back_r", "attackBR", "BackToe_R" ),
			new( "attack02" ) { From = 12, Mark = "shot", Bones = ["Eff_Muzzle_L", "Eff_Muzzle_R"], Shots = 4, Pause = 0.25f,
				Shot = Ball( "spider_shot", "ef_mbo_spider01_energyball01", "ef_mbo_spider01_energyball01_hit01", 30, 5, 1 ) },
			new( "attack03" ) { To = 40, Mark = "wave", Shock = 30, Attack = "spider_wave" } ) with
			{ Damage = ["damage_f"], Dead = ["dead"], WalkState = "walk_loop", Turning = 45 },

		"asura" => Big( "mbo_ashura01", "idle", "miniboss_asura_explosion", Slam( "l", "Eff_Hand_L" ), Slam( "r", "Eff_Hand_R" ), Slam( "c", "Eff_Hand_C" ) ) with { DeadEffect = "ef_mbo_ashura01_arm_exp01", Dead = ["dead"], Turning = 20, Sight = 150 },

		"squid" => Big( "mbo_flyer01", "idle_near_loop", "miniboss_flyer01_explosion",
			new( "shot_ready_start", "shot_ready_loop", "shot_loop", "shot_end" ) { From = 8, Main = 2, Mark = "attack", Loop = 1.5f, Bones = ["Eff_Muzzle_L", "Eff_Muzzle_R"], Shots = 4, Pause = 0.3f, HitCue = "miniboss_flyer01_shot", SpeedAt = "commonParam.watch.shot.speed", LifeAt = "commonParam.watch.shot.lifeTime",
				Shot = Ball( "flyer_watch_shot", "ef_mbo_flyer01_bullet01", "ef_mbo_flyer01_bullet_hit01", 35, 2.5f, 0.8f ) },
			new( "attack_near01" ) { To = 14, Mark = "attack", Lasts = 0.5f, Bones = ["Eff_Muzzle_L", "Eff_Muzzle_R", "Head"], Reach = 5, Attack = "flyer_near" } ) with
			{ Flies = true, Dead = ["dead"] },

		"shark" => Big( "mbo_skier01", "MOVE_LOOP", "miniboss_skier_explosion_dead",
			new( "MISSILE_START", "MISSILE_LOOP", "MISSILE_END" ) { From = 12, Main = 1, Loop = 2, Bones = ["Eff_Muzzle_L", "Eff_Muzzle_R"], Shots = 4, Pause = 0.4f, HitCue = "miniboss_skier_bomb_shot",
				Shot = new() { Attack = "skier_missile_explode", Speed = 40, Life = 5, Turn = 40, Radius = 0.5f, Blast = 4, Model = "miniboss/skier01/mbo_skier01_missile.vmdl", ModelNose = Nose.Y, Trail = "ef_mbo_skier01_missilesmoke01", TrailNode = "Eff_jet", HitEffect = "ef_mbo_skier01_missile_exp01", HitSound = "miniboss_skier_bomb_explosion" } },
			new( "ATK_DIVE_START", "ATK_DIVE_END" ) { To = 20, Mark = "AttackJumpOut", Lasts = 1.5f, Bones = ["Head2", "Hips"], Reach = 5, Attack = "skier_jumpout_attack" } ) with
			{ Damage = ["DAMAGE_START"], Dead = ["DEAD"] },

		"strider" => Big( "mbo_strider01", "idle_loop", "miniboss_strider_dead",
			new BossAct( "bullet_start", "bullet_loop", "bullet_end" ) { Main = 1, Loop = 2.5f, Bones = ["Eff_Laser1", "Eff_Laser4", "Eff_Laser7", "Eff_Laser10"], Shots = 5, Pause = 0.45f, HitCue = "miniboss_strider_shot",
				Shot = Ball( "strider_crawling_shot", "ef_mbo_strider01_bullet_red01", "ef_mbo_strider01_redb_hit01", 60, 6, 2 ) } ) with
			{ DeadEffect = "ef_mbo_strider01_redb_hit01", Turning = 0, Sight = 300 },

		"sumo" => Big( "mbo_sumo01", "idle_battle_loop", "miniboss_sumo_explosion",
			Puck( "throw_single_l", "L" ), Puck( "throw_single_r", "R" ),
			new( "throw_multi" ) { To = 10, Mark = "damage_fore_L", Lasts = 0.6f, Bones = ["ForeArm3_L", "ForeArm3_R"], Reach = 4, Attack = "sumo_hit_arm_throw_multi" } ) with
			{ Damage = ["crouch_end"], Dead = ["dead"], WalkState = "walk_loop" },

		"ghost" => Big( "mbo_tracker01", "IDLE", "miniboss_tracker_explosion",
			new( "ATTACK_SPELL" ) { From = 6, After = 0.8f, Bones = ["Eff_Muzzle"], Shots = 3, Pause = 0.5f, SpeedAt = "bullet.speed", LifeAt = "bullet.life",
				Shot = Ball( "tracker_direct_attack", "ef_mbo_tracker01_blball01", "ef_mbo_tracker01_debuff01_hit01", 25, 3, 0.8f ) with { Turn = 280, TurnTime = 1 } },
			new( "ATTACK01" ) { To = 14, After = 0.6f, Lasts = 1, Bones = ["TentacleA5_L", "TentacleB5_L", "TentacleA5_R", "TentacleB5_R"], Reach = 3, Attack = "tracker_direct_attack" } ) with
			{ Damage = ["DAMAGE_F"], Dead = ["DEAD"], Flies = true },

		"tank" or "tank_plus" => Big( "mbo_tyrant01", "idle_loop", "miniboss_tyrant_dead_explosion",
			new( "shot_ground_start", "shot_ground_loop", "shot_ground_end" ) { From = 6, Main = 1, Loop = 2, Bones = ["Eff_BodyEye1_L", "Eff_BodyEye1_R"], Shots = 8, Pause = 0.2f, SpeedAt = "attackParam.circleBullet.speed",
				Shot = Ball( "tyrant_machine_gun", "ef_mbo_tyrant01_bullet01", "ef_mbo_tyrant01_bullet_hit01", 15, 5, 0.6f ) },
			new( "burner_spin_ground_start", "burner_spin_ground_loop", "burner_spin_ground_end" ) { To = 14, Main = 1, Loop = 2, Bones = ["Eff_BodyEye1_L", "Eff_BodyEye1_R", "Eff_BodyEye2_L", "Eff_BodyEye2_R"], Reach = 6, Attack = "tyrant_roulette_burner" } ) with
			{ Dead = ["dead"] },

		"fortress" => Big( "mbo_warship01", "fly_loop", "miniboss_warship_explosion",
			new( "bomb_start", "bomb_loop", "bomb_end" ) { Main = 1, Loop = 2.5f, Bones = ["Eff_Shot"], Shots = 4, Pause = 0.6f, HitCue = "miniboss_warship_bombing", SpeedAt = "attackStateParam.bombDropSpeed",
				Shot = Ball( "warship_bomb_shot", "ef_mbo_warship01_bomb01", null, 38, 6, 2 ) with { Blast = 5, HitSound = "miniboss_warship_bombing_exp" } },
			new( "shot_start", "shot_loop", "shot_end" ) { Main = 1, Loop = 2.5f, Bones = ["Eff_Muzzle"], Shots = 6, Pause = 0.35f,
				Shot = Ball( "warship_bullet", "ef_mbo_warship01_bullet01", null, 60, 6, 1.5f ) with { TrailNose = Nose.X } } ) with
			{ DeadEffect = "ef_mbo_warship01_bomb01_muzzleflash01", Flies = true, Turning = 10, Sight = 400 },

		// ------------------------------------------------------------ titans
		"giganto" => Titan( "idle", "ef_bo_giant01_damage_explode01", Blow( "attack_lefthand_01", "Attack_LeftHand", "Hand_L" ), Blow( "attack_righthand_01", "Attack_RightHand", "Hand_R" ),
			Blow( "attack_lefthand_03", "Attack_LeftHand", "Hand_L" ), Blow( "attack_righthand_03", "Attack_RightHand", "Hand_R" ) ),
		"supreme" => Titan( "idle", "ef_bo_rifle01_bit_large_laser01_hit01", Blow( "attack_lefthand_01", "Attack_LeftHand", "Hand_L" ), Blow( "attack_righthand_01", "Attack_RightHand", "Hand_R" ),
			Blow( "attack_lefthand_03", "Attack_LeftHand", "Hand_L" ), Blow( "attack_righthand_03", "Attack_RightHand", "Hand_R" ) ),
		"supreme_beast" => Titan( "Idle", "ef_bo_rifle01_bit_large_laser01_hit01", Blow( "atk_crow01", "Attack_RightHand", "Hand_R" ),
			new BossAct( "atk_laser01_arm_c" ) { From = 60, Mark = "shot", Bones = ["Eff_HandLaser_C"], Shots = 3, Pause = 0.3f,
				Shot = Ball( "", "ef_bo_riflebeast_attack_hominglaser01", "ef_bo_riflebeast_attack_hominglaser01_hit01", 120, 5, 3 ) with { Turn = 30 } } ),
		"wyvern" => Titan( "move01_loop", "ef_bo_dragon01_missile01_hit01", Blow( "attack_scratch01_l", "scratch_l", "HandA_L" ),
			new BossAct( "attack_light_scratch01_l" ) { To = 80, Mark = "light_scratch", Lasts = 0.5f, Bones = ["HandA_L", "HandA_R"], Reach = 18, Attack = "" } ) with { Flies = true, Strides = false },
		"knight" => Titan( "battle1_idle", "ef_bo_knight01_missile01_hit01", Blow( "battle1_sword_vert", "attack", "Hand_R" ) with { Reach = 45 }, Blow( "battle1_sword_side", "attack", "Hand_R" ) with { Reach = 45 },
			new BossAct( "slam_start" ) { To = 100, Mark = "attack", Shock = 60, ShockEffect = "ef_bo_knight01_attack_slam01" } ),
		"the_end" => Titan( "idle_loop", "ef_bo_end01_laser01_hit01" ) with { Flies = true },
		_ => null,
	};

	static BossAct Slash( string state, string mark, string attack, float from, float to ) => new( state ) { From = from, To = to, Mark = mark, Lasts = 0.4f, Bones = ["Eff_Blade_L", "Eff_Blade_R"], Reach = 2.5f, Attack = attack };

	static BossAct Kick( string state, string mark, string toe ) => new( state ) { To = 24, Mark = mark, Lasts = 0.4f, Bones = [toe], Reach = 5, Attack = "spider_kick" };

	static BossAct Slam( string arm, string hand ) => new( $"slam_{arm}_start", $"slam_{arm}_loop", $"slam_{arm}_attack", $"slam_{arm}_keep", $"slam_{arm}_end" ) { To = 60, Main = 2, After = 0.8f, Lasts = 0.4f, Bones = [hand], Reach = 12, Attack = "asura_slam", HitCue = "miniboss_asura_arm_attack" };

	static BossAct Puck( string state, string side ) => new( state )
	{
		From = 8, Mark = "throw_puck", Bones = [$"ForeArm3_{side}"], HitCue = "miniboss_sumo_puck_throw", SpeedAt = "levelBand[0].hpRateParams[0].puck.speed", LifeAt = "levelBand[0].hpRateParams[0].puck.lifeTime",
		Shot = new() { Attack = "sumo_puck_explode", Speed = 20, Life = 5, Radius = 1, Blast = 5, Model = $"miniboss/sumo01/mbo_sumo01_bomb_{side}.vmdl", HitEffect = "ef_mbo_sumo01_mine01_exp01_01", HitSound = "miniboss_sumo_puck_explosion" },
	};

	/// <summary>A titan's fist. The table of attacks has no row for it, so it counts as the least there is.</summary>
	static BossAct Blow( string state, string mark, string hand ) => new( state ) { To = 90, Mark = mark, Lasts = 0.5f, Bones = [hand], Reach = 22, Attack = "" };
}
