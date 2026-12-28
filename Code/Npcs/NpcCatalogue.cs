using System;

namespace HedgehogEngine2;

/// <summary>One NPC of the spawn menu.</summary>
/// <param name="Name">Name of the prefab.</param>
/// <param name="Title">Name in the menu.</param>
/// <param name="Group">Heading in the menu.</param>
/// <param name="Archive">Archive with its files.</param>
/// <param name="Model">Model in that archive.</param>
/// <param name="Type">The component that is its brain.</param>
sealed record NpcKind( string Name, string Title, string Group, string Archive, string Model, Type Type )
{
	/// <summary>State machine, when it isn't called like the model.</summary>
	public string Machine { get => machine ?? Model; init => machine = value; }
	readonly string machine;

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

	/// <summary>Beginning of the states it passes the time with.</summary>
	public string IdleActs { get; init; } = "idle_act";

	/// <summary>More models it needs later, such as its rockets.</summary>
	public string[] Extra { get; init; } = [];

	/// <summary>Its body in metres, when the game's file describes none that fits a single capsule: radius, length between the ends' centres, height of the middle.</summary>
	public (float Radius, float Length, float Middle)? Solid { get; init; }

	/// <summary>Its origin is in its middle instead of at its feet.</summary>
	public bool Floats { get; init; }

	/// <summary>Health, when the game's file has none.</summary>
	public float Health { get; init; }

	/// <summary>Places in the settings where the body of this kind is described; the first one that is there counts.</summary>
	public string Body { get; init; } = "collisionParam.blockCollisionParam";
}

static class NpcCatalogue
{
	public const string Enemies = "Shadow Generations enemies", Bosses = "Shadow Generations bosses", Characters = "Shadow Generations characters";

	static List<NpcKind> all;
	public static IReadOnlyList<NpcKind> All => all ??= [.. EnemyKinds(), .. BossKinds(), .. CharacterKinds()];

	public static NpcKind Find( string name ) => All.FirstOrDefault( k => string.Equals( k.Name, name, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>The kind that a placed object is: of its class, and with the setting that tells it from others of that class.</summary>
	public static NpcKind Of( string type, StageParameters settings )
	{
		if ( string.IsNullOrEmpty( type ) ) return null;
		NpcKind any = null;
		foreach ( var kind in All )
		{
			if ( kind.Class != type ) continue;
			any ??= kind;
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
		yield return Pawn( "eggpawn_lance", "Egg Pawn with lance", "enm_eggpawn_lance", "pawnType=LANCE" );
		yield return Pawn( "eggpawn_cannon", "Egg Pawn with cannon", "enm_eggpawn_cannon", "pawnType=CANNON" );

		NpcKind Beetle( string name, string title, string archive, string model, string type, string machine ) => new( name, title, Enemies, archive, model, typeof( Beetle ) )
		{
			Config = "enemy/monobeetle/enm_beetle", Class = "Beetle", Like = type, Stage = type switch { "beetleType=GUNBEETLE" => "w01a11", "beetleType=SPARKBEETLE" => "w01h21", _ => "w01a20" }, Machine = machine, Idle = "Idle_Loop", Body = "commonParams.collisionParam.blockCollisionParam",
		};
		yield return Beetle( "beetle", "Beetle", "enemy/monobeetle", "enm_monobeetle", "attackParam", "enm_monobeetle" );
		yield return Beetle( "beetle_spark", "Spark Beetle", "enemy/monobeetle", "enm_monobeetle", "beetleType=SPARKBEETLE", "enm_monobeetle" );
		yield return Beetle( "beetle_gun", "Gun Beetle", "enemy/gunbeetle", "enm_gunbeetle", "beetleType=GUNBEETLE", "enm_gunbeetle" );
		yield return Beetle( "beetle_doom", "Doom Beetle", "enemy/monobeetle", "enm_monobeetle_doom", "attackParam", "enm_monobeetle" );

		NpcKind Hunter( string name, string title, string model ) => new( name, title, Enemies, "enemy/gunhunter", model, typeof( GunHunter ) )
		{
			Config = "enemy/gunhunter/enm_gunhunter", Class = "GunHunter", Stage = "w01a11", Machine = "enm_gunhunter",
		};
		yield return Hunter( "gunhunter", "Gun Hunter", "enm_gunhunter" );
		yield return Hunter( "gunhunter_doom", "Doom Gun Hunter", "enm_gunhunter_doom" );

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
		yield return Flapper( "eggflapper_cannon", "Egg Flapper with cannon", "eggflappercan", "Cannon" ) with { Stage = "w00r08" };
		yield return Flapper( "eggflapper_needle", "Egg Flapper with spikes", "eggflapperndl", "Needle" );
		yield return Flapper( "eggflapper_thunder", "Egg Flapper with lightning", "eggflappertnd", "Thunder" );

		NpcKind Small( string name, string title, string archive, string model, Type type, string config, string from, string stage ) => new( name, title, Enemies, $"enemy/{archive}", model, type )
		{
			Config = $"enemy/{archive}/{config}", Class = from, Stage = stage, Machine = $"enm_{archive}",
		};
		yield return Small( "eggflyer", "Egg Flyer", "eggflyer", "enm_eggflyer", typeof( EggFlyer ), "enm_eggflyer", "EggFlyer", "w00r08" );
		yield return Small( "twister", "Twister", "twister", "enm_twister", typeof( Twister ), "enm_twister", "Twister", "w05c22" ) with { Floats = true };
		yield return Small( "beeton", "Beeton", "beetonfc", "enm_beetonfc01", typeof( Beeton ), "enemybeetonfc", "BeetonFC", "w04a10" );
		yield return Small( "eggpawn_gun", "Egg Pawn with gun", "eggpawnfc", "enm_eggpawnfc01", typeof( EggPawnGun ), "eggpawnfc", "EggpawnFc", "w04a10" ) with { Like = "shotType=SHOT_ONE_HAND" };
		yield return Small( "eggpawn_guns", "Egg Pawn with two guns", "eggpawnfc", "enm_eggpawnfc02", typeof( EggPawnGun ), "eggpawnfc", "EggpawnFc", "w04a10" ) with { Like = "shotType=SHOT_BOTH_HANDS" };
		yield return Small( "eggtank", "Egg Tank", "eggtankfc", "enm_eggtankfc", typeof( EggTank ), "enm_eggtankfc", "EggTank", "w04a10" ) with { Extra = ["enemy/eggtankfc/enm_eggtankfc_bullet.vmdl"] };
		yield return Small( "motora", "Motora", "motorafc", "enm_motorafc", typeof( Motora ), "enm_motorafc", "Motora", "w04a20" );
		yield return Small( "eggguardian", "Egg Guardian", "eggguardian", "enm_eggguardian", typeof( EggGuardian ), "enm_eggguardian", "EggGuardian", "w03a10" ) with
		{
			Idle = "IDLE", Extra = ["enemy/eggguardian/enm_eggguardian_punch_l.vmdl", "enemy/eggguardian/enm_eggguardian_punch_r.vmdl"],
		};
		yield return Small( "rhinoliner", "Rhinoliner", "rhinoliner", "enm_rhinoliner", typeof( Rhinoliner ), "enm_rhinoliner", "Rhinoliner", "w02a10" ) with { Extra = ["enemy/rhinoliner/enm_rhinoliner_bomb.vmdl"] };

		yield return Small( "chaospillar", "Chaos Pillar", "chaospillar", "enm_chaospillar", typeof( ChaosPillar ), "enm_chaospillar", "Chaospillar", "w01c11" ) with { Like = "chaospillarType=Normal" };
		yield return Small( "chaospillar_guard", "Chaos Pillar with shield", "chaospillar", "enm_chaospillar", typeof( ChaosPillar ), "enm_chaospillar", "Chaospillar", "w01h11" ) with { Like = "chaospillarType=Guard" };
		yield return Small( "chaosfly", "Chaos Fly", "chaosfly", "enm_chaosfly", typeof( ChaosFly ), "enm_chaosfly", "Chaosfly", "w01h11" ) with { Like = "chaosflyType=Normal", Body = "bodyCollisionParam.blockCollisionParam" };
		yield return Small( "chaosfly_split", "Chaos Fly that splits", "chaosfly", "enm_chaosfly", typeof( ChaosFly ), "enm_chaosfly", "Chaosfly", "w00r08" ) with { Like = "chaosflyType=Division", Body = "bodyCollisionParam.blockCollisionParam" };
		yield return Small( "chaosflycell", "Chaos Fly Cell", "chaosflycell", "enm_chaosflycell", typeof( ChaosFlyCell ), "", "Chaosflycell", "w00r08" ) with { Config = "enemy/chaosfly/enm_chaosfly", Body = "cellCollisionParam.blockCollisionParam" };

		yield return Small( "doom_soldier", "Doom Soldier", "dsoldier", "enm_dsoldier", typeof( DoomSoldier ), "enm_dsoldier", "Soldier", "w01h21" ) with { Idle = "IDLE", Weapon = "enemy/dsoldier/enm_dsoldier_sword.vmdl", WeaponBone = "Cos_Weapon_R" };
		yield return Small( "doom_comet", "Doom Comet", "dcomet", "enm_dcomet", typeof( DoomComet ), "enm_dcomet", "Comet", "w01h21" ) with { Idle = "IDLE" };
		yield return Small( "doom_salvo", "Doom Salvo", "dsalvo", "enm_dsalvo", typeof( DoomSalvo ), "enm_dsalvo", "Salvo", "w03a10" ) with { Idle = "IDLE", Floats = true };
		yield return Small( "doom_flash", "Doom Flash", "dflash", "enm_dflash", typeof( DoomFlash ), "enm_dflash", "Flash", "w04a10" ) with { Idle = "IDLE", Extra = ["enemy/dflash/enm_dflashfake.vmdl"] };
		yield return Small( "doom_core", "Doom Core", "dcore", "enm_dcore", typeof( DoomCore ), "enm_dcore", "CoreMacho", "w06a20" ) with { Idle = "IDLE" };
		yield return Small( "doomseye", "Doom's Eye", "doomseye", "enm_doomseye", typeof( DoomsEye ), "", "DoomsEye", "w02a10" ) with { Config = null, Idle = "IDLE", Solid = (1, 0, 0) };

		yield return Small( "man", "Man", "man", "enm_man01", typeof( Man ), "enm_man", "Man", "w05a10" ) with { Like = "type=Normal", Machine = "enm_man01", Idle = "Idling", Short = "man01", Solid = (0.45f, 1.3f, 1.1f) };
		yield return Small( "man_red", "Red Man", "man", "enm_man02", typeof( Man ), "enm_man", "Man", "w05a10" ) with { Like = "type=Red", Machine = "enm_man01", Idle = "Idling", Short = "man01", Solid = (0.45f, 1.3f, 1.1f) };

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
		yield return Boss( "mephilesdemon", "Mephiles the giant", "mephiles", null, 1200, 6, 8, 10 );
		yield return Boss( "mephilesmini", "Mephiles' creature", "mephiles", null, 1, 0.35f, 0.3f, 0.5f );
		yield return Boss( "perfectblackdoom", "Perfect Black Doom", "perfectblackdoom", "Perfectblackdoom", 590, 9, 10, 0 );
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
		yield return Friend( "shadow", "Shadow", "sd" ) with { Idle = "STAND", IdleActs = "IDLE_ACT0" };
		// Two that the game only shows in its films or standing still: they borrow what Shadow does.
		yield return Friend( "sonic", "Sonic", null ) with { Machine = "chr_shadow", Skeleton = "chr_shadow", Idle = "STAND", IdleActs = "IDLE_ACT0" };
		yield return new( "movshadow", "Shadow of the film", Characters, "dlc/dlcmov/character/movshadow", "chr_movshadow", typeof( FriendlyCharacter ) ) { Idle = "STAND", IdleActs = "IDLE_ACT0" };
		yield return new( "terios", "Terios", Characters, "dlc/dlcddx/dlc_terios", "chr_terios", typeof( FriendlyCharacter ) ) { Machine = "chr_shadow", Skeleton = "chr_shadow", Idle = "STAND", IdleActs = "IDLE_ACT0" };
	}
}
