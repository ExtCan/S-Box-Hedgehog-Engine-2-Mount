using System;

namespace HedgehogEngine2;

/// <summary>
/// The NPCs of Sonic Frontiers. Guardians, titans, Koco and friends are called as in the game's own texts. Its texts have no
/// names for the small enemies: those are the ones players know them by.
/// </summary>
static class FrontiersCatalogue
{
	public const string Game = "sonicfrontiers";
	const string Enemies = "Sonic Frontiers enemies", Cyber = "Sonic Frontiers enemies of Cyber Space", Guardians = "Sonic Frontiers guardians", Titans = "Sonic Frontiers titans",
		Friends = "Sonic Frontiers characters", Kocos = "Sonic Frontiers Koco";

	public static IEnumerable<NpcKind> Kinds() => EnemyKinds().Concat( CyberKinds() ).Concat( GuardianKinds() ).Concat( TitanKinds() ).Concat( FriendKinds() ).Concat( KocoKinds() ).Select( k => k with { Game = Game } );

	/// <summary>
	/// Everyone whose fights are described in <see cref="FrontiersManners"/>. The stage is the one with the most of them.
	/// </summary>
	static NpcKind Fighter( string name, string title, string group, string archive, string model, string config, string from, string stage ) => new( name, title, group, archive, model, typeof( Boss ) )
	{
		Config = config, Class = from, Stage = stage, Idle = BossManner.Of( name ).Idle, Floats = BossManner.Of( name ).Flies, Extra = BossManner.Models( name ), Effects = BossManner.Effects( name ),
	};

	static IEnumerable<NpcKind> EnemyKinds()
	{
		// From island to island they get another look and more health.
		NpcKind Soldier( string name, string title, int look, int level, string stage ) => new( name, title, Enemies, $"enemy/man0{look}", $"enm_man0{look}", typeof( Man ) )
		{
			Config = "enemy/enemycommon/enm_jellyman", Class = "Jellyman", Level = level, Stage = stage, Machine = "enm_man01", Skeleton = "enm_man01", Idle = "Idling", Short = "man01", Solid = (0.45f, 1.3f, 1.1f),
			Effects = ["ef_en_man01_dead01", "ef_en_man01_wave01_body01", "ef_en_man01_damage_hit01"],
		};
		yield return Soldier( "soldier", "Soldier", 1, 1, "w1r03" );
		yield return Soldier( "soldier_20", "Soldier (Level 20)", 2, 20, "w2r01" );
		yield return Soldier( "soldier_40", "Soldier (Level 40)", 3, 40, "w3r01" );
		yield return Soldier( "soldier_60", "Soldier (Level 60)", 4, 60, "w1r04" );

		NpcKind Small( string name, string title, string archive, string config, string from, string stage ) => Fighter( name, title, Enemies, $"enemy/{archive}", $"enm_{archive}", $"enemy/{archive}/{config}", from, stage );
		yield return Small( "wolf", "Wolf", "wolf01", null, "Wolf", "w1r04" ) with { Config = "enemy/wolfcommon/enm_wolf", Machine = "enm_wolf01", Skeleton = "enm_wolf01", Solid = (0.7f, 0, 0.75f) };
		yield return Small( "eagle", "Eagle", "bird01", "enm_bird01", "Bird", "w3r01" ) with { Solid = (0.8f, 0, 0.4f) };
		yield return Small( "shell", "Shell", "defender01", "enm_defender01", "Defender", "w1r03" );
		yield return Small( "banger", "Banger", "bommer01", "enm_bommer01", "Bommer", "w1r03" );
		yield return Small( "bubble", "Bubble", "bubble01", "enm_bubble01", "Bubble", "w1r03" ) with
		{
			Model = "enm_bubble01_core", Machine = "enm_bubble01_core",
		};
		yield return Small( "balloon", "Balloon", "aquaball01", "enm_aquaball01", "Aquaball", "w1r04" );
		yield return Small( "capture", "Capture", "robber01", "enm_robber", "Robber", "w2r01" ) with { Solid = (0.9f, 0, 0.7f), Above = 4 }; // the middle one of its 14 places on the islands
		yield return Small( "jumper", "Jumper", "jumper01", "enm_jumper01", "Jumper", "w2r01" );
		yield return Small( "sniper", "Sniper", "sniper01", "enm_sniper", "Sniper", "w2r01" ) with { Solid = (1, 1, 1.5f) };
		yield return Small( "umbrella", "Umbrella", "umbrella01", "enm_umbrella", "Umbrella", "w2r01" ) with { Solid = (0.8f, 1.8f, 1.8f) };
		yield return new( "cyclone", "Cyclone", Enemies, "enemy/twister01", "enm_twister01", typeof( Twister ) )
		{
			Config = "enemy/twister01/enm_twister01", Class = "Twister", Stage = "w3r01", Idle = "IDLE", Floats = true, Solid = (1.6f, 0, 0),
		};
	}

	static IEnumerable<NpcKind> CyberKinds()
	{
		// Most of them have no file with values: one point of health, like all of the kind.
		NpcKind Small( string name, string title, string archive, string from, string stage, (float, float, float) solid ) => Fighter( name, title, Cyber, $"enemy/{archive}", $"enm_{archive}", null, from, stage ) with { Solid = solid };
		yield return Small( "eggrobo", "Eggrobo", "eggrobo", "EggRobo", "w6d22", (1.1f, 0.5f, 1.35f) ) with { Model = "enm_eggroboA", Machine = "enm_eggroboA", Config = "enemy/eggrobo/enm_eggroboA" };
		yield return Small( "eggrobo_missile", "Eggrobo (Missiles)", "eggrobo", "EggRobo", "w7d22", (1.1f, 0.5f, 1.35f) ) with { Like = "attackParam.weaponType=Missile", Model = "enm_eggroboB", Machine = "enm_eggroboA", Skeleton = "enm_eggroboA", Config = "enemy/eggrobo/enm_eggroboA" };
		yield return Small( "motobug", "Moto Bug", "motora", "Motora", "w6d01", (0.9f, 0.2f, 1) );
		yield return Small( "buzzbomber", "Buzz Bomber", "beeton", "Beeton", "w6d21", (0.6f, 0, -0.1f) );
		// No stage has it, so it gets the settings of the one it shares everything with.
		yield return Small( "buzzer", "Buzzer", "beeton", "Beeton", "w6d21", (0.6f, 0, -0.1f) ) with { Model = "enm_stinger", Machine = "enm_beeton", Skeleton = "enm_beeton" };
		yield return Small( "crabmeat", "Crabmeat", "ganigani", "Ganigani", "w6d06", (0.9f, 0, 0.9f) );
		yield return Small( "chopper", "Chopper", "batabata", "Batabata", "w6d06", (0.55f, 0, 0.25f) );
		yield return Small( "grabber", "Grabber", "grabber", "Grabber", "w7d03", (0.8f, 0.8f, 0.6f) );
		yield return Small( "spiny", "Spiny", "lander", "Lander", "w7d22", (0.8f, 0, 0.8f) );
		yield return Small( "spinner", "Spinner", "spinnerI", null, null, (0.85f, 0, 0.85f) );
		yield return Small( "cyber_tank", "Tank (Cyber Space)", "tank01", "Tank", "w9d21", (2.7f, 0, 2.7f) );
		yield return Small( "cyber_helicopter", "Helicopter", "helicopter01", "Helicopter", "w9d21", (2.6f, 0, 3) ) with { Config = "enemy/helicopter01/enm_helicopter", Machine = "none" };
	}

	static IEnumerable<NpcKind> GuardianKinds()
	{
		// Those with several looks keep their machine, values and effects in an archive they share.
		NpcKind Guardian( string name, string title, string archive, string from, string stage, (float, float, float) solid ) => Fighter( name, title, Guardians, $"miniboss/{archive}", $"mbo_{archive}", $"miniboss/{archive}/miniboss_{archive}", from, stage ) with { Solid = solid };
		NpcKind Shared( string name, string title, string kind, int look, int level, string stage, (float, float, float) solid ) => Guardian( name, title, $"{kind}0{look}", char.ToUpperInvariant( kind[0] ) + kind[1..], stage, solid ) with
		{
			Machine = $"mbo_{kind}01", Skeleton = $"mbo_{kind}01", Config = $"miniboss/{kind}common/miniboss_{kind}01", Level = level,
		};
		// On the last island they are stronger, with a file of their own. The game writes a plus sign after three of their names and has none for the rest.
		NpcKind Stronger( NpcKind kind ) => kind with { Config = kind.Config[..^1] + "2", Like = "enable3rdParameter=true", Stage = "w1r06" };
		yield return Shared( "ninja", "Ninja", "blade", 1, 1, "w1r03", (0.9f, 2.8f, 2.3f) );
		yield return Shared( "shinobi", "Shinobi", "blade", 2, 20, "w3r01", (0.9f, 2.8f, 2.3f) );
		yield return Shared( "kunoichi", "Kunoichi", "blade", 3, 40, "w1r04", (0.9f, 2.8f, 2.3f) );
		yield return Shared( "master_ninja", "Master Ninja", "blade", 4, 60, "w1r04", (0.9f, 2.8f, 2.3f) );
		yield return Stronger( Shared( "master_ninja_plus", "Master Ninja+", "blade", 4, 60, null, (0.9f, 2.8f, 2.3f) ) );
		// A foot of 3 m in a wreath, four pieces of 2 m and a head on them, by its file. In the game the pieces are knocked out one by one; here only the head counts.
		NpcKind Tower( string name, string title, int look, int level, string stage ) => Shared( name, title, "daruma", look, level, stage, (2, 9.5f, 6.8f) ) with
		{
			Model = $"mbo_daruma0{look}_head", Machine = "mbo_daruma01_head", Skeleton = "mbo_daruma01_head", HealthAt = ".commonConfig.maxHealthPoint", Raised = 11,
			Under = [($"mbo_daruma0{look}_base", null, 0), ($"mbo_daruma0{look}_ring", "mbo_daruma01_ring", 0), .. Enumerable.Range( 0, 4 ).Select( i => ($"mbo_daruma0{look}_body", "mbo_daruma01_body", 3 + i * 2f) )],
		};
		yield return Tower( "tower", "Tower", 1, 1, "w1r03" );
		yield return Tower( "excavator", "Excavator", 2, 20, "w3r01" );
		yield return Tower( "red_pillar", "Red Pillar", 3, 40, "w1r04" );
		yield return Tower( "silver_hammer", "Silver Hammer", 4, 60, "w1r04" );
		yield return Stronger( Tower( "silver_hammer_2", "Strong Silver Hammer", 4, 60, null ) );
		yield return Shared( "caterpillar", "Caterpillar", "charger", 1, 1, "w1r04", (4, 0, 4) );
		yield return Stronger( Shared( "caterpillar_2", "Strong Caterpillar", "charger", 1, 20, null, (4, 0, 4) ) );
		yield return Shared( "spider", "Spider", "spider", 1, 1, "w3r01", (4, 0, 7.6f) );
		yield return Stronger( Shared( "spider_plus", "Spider+", "spider", 4, 1, null, (4, 0, 7.6f) ) );
		yield return Guardian( "asura", "Asura", "ashura01", "Ashura", "w1r03", (10, 45, 33) );
		yield return Guardian( "squid", "Squid", "flyer01", "Flyer", "w3r01", (6, 0, 2) );
		yield return Guardian( "shark", "Shark", "skier01", "Skier", "w2r01", (4, 0, 3) );
		yield return Guardian( "strider", "Strider", "strider01", "Strider", "w2r01", (25, 0, 230) );
		yield return Guardian( "sumo", "Sumo", "sumo01", "Sumo", "w2r01", (3.5f, 1.5f, 4.3f) );
		yield return Guardian( "ghost", "Ghost", "tracker01", "Tracker", "w1r04", (1.2f, 2.8f, -1.6f) ) with { Above = 6 }; // its file's chaseHeight
		yield return Guardian( "tank", "Tank", "tyrant01", "Tyrant", "w2r01", (4, 0, 4) );
		yield return Stronger( Guardian( "tank_plus", "Tank+", "tyrant01", "Tyrant", null, (4, 0, 4) ) );
		yield return Guardian( "fortress", "Fortress", "warship01", "Warship", "w3r01", (15, 0, 0) );
	}

	static IEnumerable<NpcKind> TitanKinds()
	{
		// Only Super Sonic fights them in the game, and his blows count twenty times as much.
		NpcKind Titan( string name, string title, string archive, string config, string from, string stage, (float, float, float) solid ) => Fighter( name, title, Titans, $"boss/{archive}", $"boss_{archive}", $"boss/{archive}/{config}", from, stage ) with
		{
			Solid = solid, HealthAt = "status.healthPoint", HealthShare = 1 / 20f,
		};
		yield return Titan( "giganto", "Giganto", "giant01", "boss_giant", "Giant", "w1r03", (18, 100, 75) );
		yield return Titan( "wyvern", "Wyvern", "dragon01", "boss_dragon", "Dragon", "w2r01", (18, 0, 0) );
		yield return Titan( "knight", "Knight", "knight01", "boss_knight01", "Knight", "w3r01", (18, 170, 110) );
		yield return Titan( "supreme", "Supreme", "rifle01", "boss_rifle", "Rifle", "w1r04", (22, 200, 135) );
		yield return Titan( "supreme_beast", "Supreme (2nd Form)", "riflebeast", "boss_rifle_beast", null, null, (25, 80, 75) );
		yield return Titan( "the_end", "The End", "the_end01", "boss_the_end", null, null, (38, 0, 0) );
	}

	static IEnumerable<NpcKind> FriendKinds()
	{
		// Their lines are called by the scene and not by who speaks, so they answer with gestures.
		var manner = new CharacterManner
		{
			Acts = ["relax", "relax_bangs", "lookaround", "idle02", "idle03"], Gestures = ["yes", "no", "talk", "happy", "think", "surprise"], Flinch = "surprise",
		};
		NpcKind Friend( string name, string title, string stage = null ) => new( name, title, Friends, $"character/{name}", $"chr_{name}", typeof( FriendlyCharacter ) ) { Idle = "idle", Manner = manner, Stage = stage };
		yield return Friend( "amy", "Amy" );
		yield return Friend( "knuckles", "Knuckles" );
		yield return Friend( "tails", "Tails" );
		yield return Friend( "sage", "Sage" ) with { Manner = new() { Acts = ["item"], Gestures = ["item"], Flinch = "" } };
		// He sits in his flying machine, whose bottom is 1.2 m under him.
		yield return Friend( "eggman", "Eggman" ) with { Archive = "character/eggmanT", Model = "chr_eggmanT", Raised = 1.5f, Manner = new() { Acts = [], Gestures = [], Flinch = "" } };
		yield return Friend( "big_fishing", "Big" ) with { Archive = "character/big", Model = "chr_big", Machine = "chr_big_fishing", Idle = "idle_loop", Manner = new() { Acts = ["idle_1", "idle_2", "idle_3"], Gestures = ["reaction"], Flinch = "reaction2" } };
	}

	static IEnumerable<NpcKind> KocoKinds()
	{
		CharacterManner Acts( string flinch, params string[] acts ) => new() { Acts = acts, Speech = ("", "", ""), Gestures = [], Flinch = flinch };
		// Things rather than somebody: they don't look round for whoever comes.
		var thing = Acts( "" ) with { Still = true };
		// Some have a few lines in the language of the Koco.
		NpcKind Koco( string name, string title, string archive, string model, string idle, CharacterManner manner, string voice = null ) => new( name, title, Kocos, $"character/{archive}", $"chr_{model}", typeof( FriendlyCharacter ) )
		{
			Idle = idle, Manner = manner, Voice = voice is null ? null : $"voice_{voice}_{{0:00}}x", VoiceNumbers = (1, 50, 1),
		};
		var small = Acts( "damage1", "idle_1", "idle_2", "idle_3", "idle_4", "idle_5", "idle_6", "idle_7", "roll_1", "roll_2" );
		yield return Koco( "koco", "Koco", "kodamacommon", "kodama01", "idle_loop_1", small, "nk_ko9900" ) with { Class = "Kodama" };
		var old = new CharacterManner { Acts = ["idle_1", "idle_2", "idle_3"], Speech = ("", "", ""), Gestures = ["talk", "yes", "no"], Flinch = "damage" };
		yield return Koco( "koco_elder", "Elder Koco", "kodamaelder", "kodamaelder01", "idle", old, "ek_ko9700" ) with { Class = "KodamaElder", Stage = "w1r03" };
		yield return Koco( "koco_elder_2", "Elder Koco 2", "kodamaelder02", "kodamaelder02", "idle", old, "ek_ko9700" );
		yield return Koco( "koco_hermit", "Hermit Koco", "kodamaster", "kodamaster01", "idle", old, "hk_ko9800" ) with { Class = "KodamaHermit", Stage = "w1r03" };
		yield return Koco( "koco_hermit_2", "Hermit Koco 2", "kodamaster02", "kodamaster02", "idle", old, "hk_ko9800" );
		for ( int look = 1; look <= 4; look++ )
			yield return Koco( $"koco_master_{look}", $"Master Koco {look}", "kodamaexpert", $"kodamaexpert0{look}", "idle_loop", Acts( "" ) ) with { Class = "KodamaMaster" };
		yield return Koco( "koco_master_king", "Master King Koco", "kodamaexpertking", "kodamaexpertking", "idle_loop", Acts( "" ) ) with { Class = "KodamaMasterKing" };
		yield return Koco( "koco_lookout", "Lookout Koco", "kodamatower", "kodamatower", "after_boot_loop", thing ) with { Class = "KodamaTower" };
		yield return Koco( "koco_map", "Map Koco", "kodamamap", "kodamamapA", "stop_loop", thing ) with { Class = "KodamaMap" };
		yield return Koco( "koco_device", "Koco Device", "kodamahack", "kodamahack", "before_access_loop", thing ) with { Class = "TailsKodamaHacking" };
		yield return Koco( "koco_skill", "Skill Piece Koco", "kodamapeddler", "kodamapeddlerA", "before_access_loop", thing ) with { Class = "KodamaPeddler" };
		// Their models are only what they wear; the one of the fourth has him in it.
		for ( int look = 1; look <= 5; look++ )
			yield return Koco( $"koco_new_{look}", $"New Koco {look}", "kodamacommon", look == 4 ? "kodamarare04" : "kodama01", $"idle_rare_{look}", Acts( "" ), "nk_ko9900" ) with { Machine = "chr_kodama01", Skeleton = "chr_kodama01", Class = "KodamaNewForm", Like = $"type=Rare{(char)('A' + look - 1)}", Under = look == 4 ? [] : [($"chr_kodamarare0{look}", "chr_kodama01", 0)] };
		foreach ( var (metal, title, type) in new[] { ("bronze", "Bronze", "Bronze"), ("silver", "Silver", "Silver"), ("gold", "Gold", "Goald") } )
			yield return Koco( $"koco_new_{metal}", $"New Koco ({title})", "kodamacrown", $"kodama{metal}", "idle_loop_1", small ) with { Class = "KodamaNewForm", Like = $"type={type}" };
		// Those of the stories the friends help with.
		foreach ( var (who, voice, placed) in new[] { ("soldier", "sk_ko9200", true), ("disciple", "dk_ko9300", true), ("lover", "lk_ko9100", true), ("mother", "mk_ko9180", true), ("child", "ck_ko9170", false), ("warrior", null, false) } )
			yield return Koco( $"koco_{who}", $"Koco ({char.ToUpperInvariant( who[0] ) + who[1..]})", $"kodama{who}", $"kodama{who}", "idle_loop", Acts( "", "idle_1", "idle_2", "idle_3", "idle_4", "idle_5" ), voice ) with { Class = placed ? "Kodama" + char.ToUpperInvariant( who[0] ) + who[1..] : null };
	}
}
