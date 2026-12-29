using System;

namespace HedgehogEngine2;

/// <summary>One NPC of the spawn menu.</summary>
/// <param name="Name">What our code and saved scenes call it.</param>
/// <param name="Title">Name in the menu: what the English texts of the Sonic games, or else those who play them, call it.</param>
/// <param name="Group">Heading in the menu.</param>
/// <param name="Archive">Archive with its files.</param>
/// <param name="Model">Model in that archive.</param>
/// <param name="Type">The component that is its brain.</param>
sealed record NpcKind( string Name, string Title, string Group, string Archive, string Model, Type Type )
{
	/// <summary>The game it is from.</summary>
	public string Game { get; init; } = "shadowgenerations";

	/// <summary>State machine, when it isn't called like the model.</summary>
	public string Machine { get => machine ?? Model; init => machine = value; }
	readonly string machine;

	/// <summary>
	/// Its prefab. The menu shows the file's name until it has built the entry, and with the picture at hand it never does. A plus
	/// sign isn't sure to come through as a part of a path, so it is written out.
	/// </summary>
	public string File => $"entities/npcs/{Title.Replace( ' ', '_' ).Replace( "+", "_Plus" )}.prefab";

	/// <summary>File with its fixed values: archive and name.</summary>
	public string Config { get; init; }

	/// <summary>The game's class of it in the stages, and a setting that tells this kind from the others of the class.</summary>
	public string Class { get; init; }
	public string Like { get; init; }

	/// <summary>A stage whose usual settings the spawned one gets.</summary>
	public string Stage { get; init; }

	/// <summary>Part of its effect and cue names.</summary>
	public string Short { get => shortName ?? Archive[(Archive.LastIndexOf( '/' ) + 1)..]; init => shortName = value; }
	readonly string shortName;

	/// <summary>Clip it rests in.</summary>
	public string Idle { get; init; } = "idle_loop";

	/// <summary>A weapon in its hand: a model of its own that sits on a bone of the body.</summary>
	public string Weapon { get; init; }
	public string WeaponBone { get; init; } = "HandItem_R";

	/// <summary>What its lines are called, with a place for the number, and the numbers there can be: first, last, step.</summary>
	public string Voice { get; init; }
	public (int, int, int) VoiceNumbers { get; init; } = (0, 995, 5);

	/// <summary>Whose motions it uses when it has none of its own.</summary>
	public string Skeleton { get; init; } = "";

	/// <summary>How a character that is no enemy behaves.</summary>
	public CharacterManner Manner { get; init; } = new();

	/// <summary>More models it needs later, such as its rockets.</summary>
	public string[] Extra { get; init; } = [];

	/// <summary>Its body in metres, when the game's file describes none that fits a single capsule: radius, length between the ends' centres, height of the middle.</summary>
	public (float Radius, float Length, float Middle)? Solid { get; init; }

	/// <summary>Its origin is in its middle instead of at its feet.</summary>
	public bool Floats { get; init; }

	/// <summary>Metres over the ground at which the game has it hover, for one whose arms would be in the ground where it is put down.</summary>
	public float Above { get; init; }

	/// <summary>Further models it is made of, such as what it stands on: each with a state machine of its own or none, and how many metres up. One with its own machine is worn by it.</summary>
	public (string Model, string Machine, float Height)[] Under { get; init; } = [];
	/// <summary>Metres from its feet up to its own model, when it stands on others.</summary>
	public float Raised { get; init; }

	/// <summary>Health, when the game's file has none.</summary>
	public float Health { get; init; }

	/// <summary>Effects of its fights that aren't called like it: read ahead, like those that are.</summary>
	public string[] Effects { get; init; } = [];

	/// <summary>What its file calls the health, and how much of it counts here.</summary>
	public string HealthAt { get; init; } = "maxHealthPoint";
	public float HealthShare { get; init; } = 1;

	/// <summary>For those that change from island to island: the level from which on a placed one is this kind.</summary>
	public int Level { get; init; }

	/// <summary>Health in its file. Some have a row for every level: the last one that isn't above the level counts.</summary>
	public float HealthIn( StageParameters config, float level, float otherwise )
	{
		string row = "";
		for ( int i = 0; level > 0 && config.Has( $"levelParams[{i}].level" ); i++ )
			if ( config.Number( $"levelParams[{i}].level" ) <= level ) row = $"levelParams[{i}].";
		var name = config.Values.Keys.FirstOrDefault( k => k.StartsWith( row ) && k.EndsWith( HealthAt, StringComparison.OrdinalIgnoreCase ) ) ?? "";
		return config.Number( name, otherwise / HealthShare ) * HealthShare;
	}

	/// <summary>Places in the settings where the body of this kind is described; the first one that is there counts.</summary>
	public string Body { get; init; } = "collisionParam.blockCollisionParam";
}

static class NpcCatalogue
{
	public const string Enemies = "Shadow Generations enemies", Bosses = "Shadow Generations bosses", Characters = "Shadow Generations characters";

	static List<NpcKind> all;
	public static IReadOnlyList<NpcKind> All => all ??= [.. EnemyKinds(), .. BossKinds(), .. CharacterKinds(), .. FrontiersCatalogue.Kinds()];

	public static NpcKind Find( string name ) => All.FirstOrDefault( k => string.Equals( k.Name, name, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>The kind that a placed object of a game is: of its class, and with the setting or level that tells it from others of that class.</summary>
	public static NpcKind Of( string game, string type, StageParameters settings )
	{
		if ( string.IsNullOrEmpty( type ) ) return null;
		NpcKind any = null;
		foreach ( var kind in All )
		{
			if ( kind.Class != type || kind.Game != game ) continue;
			any ??= kind;
			if ( kind.Like is null && kind.Level > 0 && settings.Number( "level" ) >= kind.Level ) any = kind;
			if ( kind.Like?.Split( '=' ) is [var name, var value] && settings.Is( name, value ) ) return kind;
		}
		return any;
	}

	public static void Clear() => all = null;

	static IEnumerable<NpcKind> EnemyKinds()
	{
		NpcKind Pawn( string name, string title, string weapon, string type ) => new( name, title, Enemies, "enemy/eggpawn", "enm_eggpawn", typeof( EggPawn ) )
		{
			Machine = weapon ?? "enm_eggpawn", Weapon = weapon is null ? null : $"enemy/eggpawn/{weapon}.vmdl",
			Config = "enemy/eggpawn/enm_eggpawn", Class = "EggPawn", Like = type, Stage = "w02a10",
			Extra = weapon == "enm_eggpawn_cannon" ? ["enemy/eggpawn/enm_eggpawn_cannon_missile.vmdl"] : [],
		};
		yield return Pawn( "eggpawn", "Egg Pawn", null, "pawnType=NORMAL" );
		yield return Pawn( "eggpawn_lance", "Egg Pawn (Spear)", "enm_eggpawn_lance", "pawnType=LANCE" );
		yield return Pawn( "eggpawn_cannon", "Egg Pawn (Bazooka)", "enm_eggpawn_cannon", "pawnType=CANNON" );

		NpcKind Beetle( string name, string title, string archive, string model, string type, string machine ) => new( name, title, Enemies, archive, model, typeof( Beetle ) )
		{
			Config = "enemy/monobeetle/enm_beetle", Class = "Beetle", Like = type, Stage = type switch { "beetleType=GUNBEETLE" => "w01a11", "beetleType=SPARKBEETLE" => "w01h21", _ => "w01a20" }, Machine = machine, Idle = "Idle_Loop", Body = "commonParams.collisionParam.blockCollisionParam",
		};
		yield return Beetle( "beetle", "Mono Beetle", "enemy/monobeetle", "enm_monobeetle", "attackParam", "enm_monobeetle" );
		yield return Beetle( "beetle_spark", "Spark Beetle", "enemy/monobeetle", "enm_monobeetle", "beetleType=SPARKBEETLE", "enm_monobeetle" );
		yield return Beetle( "beetle_gun", "Gun Beetle", "enemy/gunbeetle", "enm_gunbeetle", "beetleType=GUNBEETLE", "enm_gunbeetle" );
		yield return Beetle( "beetle_doom", "Corrupted Beetle", "enemy/monobeetle", "enm_monobeetle_doom", "attackParam", "enm_monobeetle" );

		NpcKind Hunter( string name, string title, string model ) => new( name, title, Enemies, "enemy/gunhunter", model, typeof( GunHunter ) )
		{
			Config = "enemy/gunhunter/enm_gunhunter", Class = "GunHunter", Stage = "w01a11", Machine = "enm_gunhunter",
		};
		yield return Hunter( "gunhunter", "Gun Hunter", "enm_gunhunter" );
		yield return Hunter( "gunhunter_doom", "Corrupted Gun Hunter", "enm_gunhunter_doom" );

		yield return new( "egggunner", "Egg Gunner", Enemies, "enemy/egggunner", "enm_egggunner", typeof( EggGunner ) )
		{
			Config = "enemy/egggunner/enm_egggunner", Class = "EggGunner", Like = "modelType=GUNNER", Stage = "w03a10", Idle = "idle_ground_loop", Extra = ["enemy/egggunner/enm_egggunner_rocket.vmdl"],
		};
		yield return new( "eggstinger", "Egg Stinger", Enemies, "enemy/eggstinger", "enm_eggstinger", typeof( EggGunner ) )
		{
			Config = "enemy/egggunner/enm_egggunner", Class = "EggGunner", Like = "modelType=STINGER", Stage = "w03a10", Idle = "idle_ground_loop", Machine = "enm_egggunner", Extra = ["enemy/eggstinger/enm_eggstinger_missile.vmdl"],
		};

		NpcKind Flapper( string name, string title, string archive, string type ) => new( name, title, Enemies, $"enemy/{archive}", $"enm_{archive}", typeof( EggFlapper ) )
		{
			Config = "enemy/eggflapper/enm_eggflapper", Class = "EggFlapper", Like = $"actionType={type}", Stage = "w02h11", Idle = "IDLE",
			Extra = type == "Cannon" ? ["enemy/eggflappercan/enm_eggflappercan_missile.vmdl"] : [],
		};
		yield return Flapper( "eggflapper", "Egg Flapper", "eggflapper", "Normal" );
		yield return Flapper( "eggflapper_cannon", "Cannon Flapper", "eggflappercan", "Cannon" ) with { Stage = "w00r08" };
		yield return Flapper( "eggflapper_needle", "Needle Flapper", "eggflapperndl", "Needle" );
		yield return Flapper( "eggflapper_thunder", "Laser Flapper", "eggflappertnd", "Thunder" );

		NpcKind Small( string name, string title, string archive, string model, Type type, string config, string from, string stage ) => new( name, title, Enemies, $"enemy/{archive}", model, type )
		{
			Config = $"enemy/{archive}/{config}", Class = from, Stage = stage, Machine = $"enm_{archive}",
		};
		yield return Small( "eggflyer", "Egg Flyer", "eggflyer", "enm_eggflyer", typeof( EggFlyer ), "enm_eggflyer", "EggFlyer", "w00r08" );
		yield return Small( "twister", "Cyclone", "twister", "enm_twister", typeof( Twister ), "enm_twister", "Twister", "w05c22" ) with { Floats = true };
		yield return Small( "beeton", "Buzz Bomber", "beetonfc", "enm_beetonfc01", typeof( Beeton ), "enemybeetonfc", "BeetonFC", "w04a10" );
		yield return Small( "eggpawn_gun", "Egg Pawn (Gun)", "eggpawnfc", "enm_eggpawnfc01", typeof( EggPawnGun ), "eggpawnfc", "EggpawnFc", "w04a10" ) with { Like = "shotType=SHOT_ONE_HAND" };
		yield return Small( "eggpawn_guns", "Egg Pawn (2 Guns)", "eggpawnfc", "enm_eggpawnfc02", typeof( EggPawnGun ), "eggpawnfc", "EggpawnFc", "w04a10" ) with { Like = "shotType=SHOT_BOTH_HANDS" };
		yield return Small( "eggtank", "Egg Tank", "eggtankfc", "enm_eggtankfc", typeof( EggTank ), "enm_eggtankfc", "EggTank", "w04a10" ) with { Extra = ["enemy/eggtankfc/enm_eggtankfc_bullet.vmdl"] };
		yield return Small( "motora", "Moto Bug", "motorafc", "enm_motorafc", typeof( Motora ), "enm_motorafc", "Motora", "w04a20" );
		yield return Small( "eggguardian", "Egg Guardian", "eggguardian", "enm_eggguardian", typeof( EggGuardian ), "enm_eggguardian", "EggGuardian", "w03a10" ) with
		{
			Idle = "IDLE", Extra = ["enemy/eggguardian/enm_eggguardian_punch_l.vmdl", "enemy/eggguardian/enm_eggguardian_punch_r.vmdl"],
		};
		yield return Small( "rhinoliner", "Rhinoliner", "rhinoliner", "enm_rhinoliner", typeof( Rhinoliner ), "enm_rhinoliner", "Rhinoliner", "w02a10" ) with { Extra = ["enemy/rhinoliner/enm_rhinoliner_bomb.vmdl"] };

		yield return Small( "chaospillar", "P-1 Artificial Chaos", "chaospillar", "enm_chaospillar", typeof( ChaosPillar ), "enm_chaospillar", "Chaospillar", "w01c11" ) with { Like = "chaospillarType=Normal" };
		yield return Small( "chaospillar_guard", "Shielded Artificial Chaos", "chaospillar", "enm_chaospillar", typeof( ChaosPillar ), "enm_chaospillar", "Chaospillar", "w01h11" ) with { Like = "chaospillarType=Guard" };
		// Its file measures the ball from the helmet. This is the same ball, from the middle it is placed by.
		var ball = (Radius: 1.2f, Length: 0f, Middle: -0.3f);
		yield return Small( "chaosfly", "P-100 Artificial Chaos", "chaosfly", "enm_chaosfly", typeof( ChaosFly ), "enm_chaosfly", "Chaosfly", "w01h11" ) with { Like = "chaosflyType=Normal", Solid = ball };
		yield return Small( "chaosfly_split", "Splitting Artificial Chaos", "chaosfly", "enm_chaosfly", typeof( ChaosFly ), "enm_chaosfly", "Chaosfly", "w00r08" ) with { Like = "chaosflyType=Division", Solid = ball };
		yield return Small( "chaosflycell", "Cell (Artificial Chaos)", "chaosflycell", "enm_chaosflycell", typeof( ChaosFlyCell ), "", "Chaosflycell", "w00r08" ) with { Config = "enemy/chaosfly/enm_chaosfly", Body = "cellCollisionParam.blockCollisionParam" };

		yield return Small( "doom_soldier", "Black Warrior", "dsoldier", "enm_dsoldier", typeof( DoomSoldier ), "enm_dsoldier", "Soldier", "w01h21" ) with { Idle = "IDLE", Weapon = "enemy/dsoldier/enm_dsoldier_sword.vmdl", WeaponBone = "Cos_Weapon_R" };
		yield return Small( "doom_comet", "Black Wall", "dcomet", "enm_dcomet", typeof( DoomComet ), "enm_dcomet", "Comet", "w01h21" ) with { Idle = "IDLE" };
		yield return Small( "doom_salvo", "Black Salvo", "dsalvo", "enm_dsalvo", typeof( DoomSalvo ), "enm_dsalvo", "Salvo", "w03a10" ) with { Idle = "IDLE", Floats = true };
		yield return Small( "doom_flash", "Black Flash", "dflash", "enm_dflash", typeof( DoomFlash ), "enm_dflash", "Flash", "w04a10" ) with { Idle = "IDLE", Extra = ["enemy/dflash/enm_dflashfake.vmdl"] };
		yield return Small( "doom_core", "Black Macho Core", "dcore", "enm_dcore", typeof( DoomCore ), "enm_dcore", "CoreMacho", "w06a20" ) with { Idle = "IDLE" };
		yield return Small( "doomseye", "Doom's Eye", "doomseye", "enm_doomseye", typeof( DoomsEye ), "", "DoomsEye", "w02a10" ) with { Config = null, Idle = "IDLE", Solid = (1, 0, 0) };

		yield return Small( "man", "Soldier", "man", "enm_man01", typeof( Man ), "enm_man", "Man", "w05a10" ) with { Like = "type=Normal", Machine = "enm_man01", Idle = "Idling", Short = "man01", Solid = (0.45f, 1.3f, 1.1f) };
		yield return Small( "man_red", "Red Soldier", "man", "enm_man02", typeof( Man ), "enm_man", "Man", "w05a10" ) with { Like = "type=Red", Machine = "enm_man01", Idle = "Idling", Short = "man01", Solid = (0.45f, 1.3f, 1.1f) };

		// Of the DLC that follows the film
		NpcKind Helicopter( string size, string title, float radius, string from ) => new( $"gunhelicopter{size}", title, Enemies, $"dlc/dlcmov/enemy/gunhelicopter{size}", $"enm_gunhelicopter{size}", typeof( GunHelicopter ) )
		{
			Config = $"dlc/dlcmov/enemy/gunhelicopter{size}/enm_gunhelicopter{size}", Class = from, Stage = "w20a10", Extra = [$"dlc/dlcmov/enemy/gunhelicopter{size}/enm_gunhelicopter{size}_missile.vmdl"], Solid = (radius, 0, 2.6f),
		};
		yield return Helicopter( "small", "G.U.N. Helicopter", 2, "GunHelicopterSmall" );
		yield return Helicopter( "big", "Big G.U.N. Helicopter", 2.6f, "GunHelicopterBig" );
	}

	static IEnumerable<NpcKind> BossKinds()
	{
		// Health is that of the first phase in their files.
		NpcKind Boss( string name, string title, string archive, string from, float health, float radius, float length, float middle ) => new( name, title, Bosses, $"boss/{archive}", $"bos_{name}", typeof( Boss ) )
		{
			Class = from, Idle = BossManner.Of( name ).Idle, Health = health, Solid = (radius, length, middle), Extra = BossManner.Models( name ), Floats = BossManner.Of( name ).Flies,
		};
		yield return Boss( "biolizard", "Biolizard", "biolizard", "Biolizard", 160, 9, 0, 10 );
		yield return Boss( "metaloverload", "Metal Overlord", "metaloverload", "Metaloverload", 1100, 7, 0, 0 );
		yield return Boss( "mephiles", "Mephiles", "mephiles", "Mephiles", 1200, 0.35f, 0.5f, 0.6f );
		yield return Boss( "mephilesdemon", "Monstrous Mephiles", "mephiles", null, 1200, 6, 8, 10 );
		yield return Boss( "mephilesmini", "Mephiles' Shadow", "mephiles", null, 1, 0.35f, 0.3f, 0.5f );
		yield return Boss( "perfectblackdoom", "Neo Devil Doom", "perfectblackdoom", "Perfectblackdoom", 590, 9, 10, 0 );
		yield return Boss( "devildoom", "Devil Doom", "devildoom", null, 650, 7, 10, 0 );
	}

	static IEnumerable<NpcKind> CharacterKinds()
	{
		NpcKind Friend( string name, string title, string voice ) => new( name, title, Characters, $"character/{name}", $"chr_{name}", typeof( FriendlyCharacter ) ) { Voice = voice is null ? null : "vo_ws_{0:000}_" + voice };
		yield return Friend( "rouge", "Rouge", "rg" );
		yield return Friend( "omega", "Omega", "og" );
		yield return Friend( "maria", "Maria", "ma" );
		yield return Friend( "gerald", "Gerald", "ge" );
		yield return Friend( "big", "Big", "bg" );
		yield return Friend( "orbot", "Orbot", "or" );
		yield return Friend( "cubot", "Cubot", "cu" );
		// He hears people out with his arms crossed. The machine has gestures for him too, but those are Sonic's.
		var shadow = new CharacterManner
		{
			Acts = ["IDLE_ACT00", "IDLE_ACT01", "IDLE_ACT02"], Speech = ("WS_TALK_HEAR_START", "WS_TALK_HEAR_LOOP", "WS_TALK_HEAR_END"), Gestures = [], Flinch = "BATTLE_DAMAGE",
			Mouth = "ev_talk01_loop",
		};
		yield return Friend( "shadow", "Shadow", "sd" ) with { Idle = "STAND", Manner = shadow };
		// This half of the game has clips of Sonic but no state machine and no voice: they are in Shadow's archive, under his name.
		yield return Friend( "sonic", "Sonic", null ) with
		{
			Machine = "none", Skeleton = "chr_shadow", Idle = "rot_idle_loop_01", Manner = new()
			{
				Acts = ["idle_act06", "idle_act07", "idle_act08_sv", "idle_act09_sv"], Speech = ("ev_hear01_start", "ev_hear01_loop", "ev_hear01_end"), Gestures = ["ev_yes", "ev_no"], Flinch = "s_damage",
			},
		};
		// In his machine the states for listening are empty, but Shadow's clips fit him too.
		yield return new( "movshadow", "Movie Shadow", Characters, "dlc/dlcmov/character/movshadow", "chr_movshadow", typeof( FriendlyCharacter ) )
		{
			Idle = "STAND", Voice = "vo_z20_{0:000}_sd_dlc", VoiceNumbers = (100, 740, 10),
			Manner = shadow with { Speech = ("chr_shadow@ws_talk_hear_start", "chr_shadow@ws_talk_hear_loop", "chr_shadow@ws_talk_hear_end"), Flinch = "chr_shadow@s_damage", Mouth = "dlc/dlcmov/event/scene/mov_res_d_010/chr_movshadow@result_d_start" },
		};
		// His own machine is empty: he moves as Shadow does.
		yield return new( "terios", "Terios", Characters, "dlc/dlcddx/dlc_terios", "chr_terios", typeof( FriendlyCharacter ) ) { Machine = "chr_shadow", Skeleton = "chr_shadow", Idle = "STAND", Manner = shadow };
	}
}
