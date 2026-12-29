using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>Why a placed object has no model.</summary>
enum ObjectKind
{
	/// <summary>Something to look at.</summary>
	Visible,
	/// <summary>Works unseen: volumes, cameras, paths, sound sources.</summary>
	Unseen,
	/// <summary>Drawn by the effect system.</summary>
	Effect,
	/// <summary>An enemy, boss or character, which its own part of the mount places.</summary>
	Character,
	/// <summary>Nobody looked at this class yet.</summary>
	Unknown,
}

/// <summary>One model of an object. The place is in the game's axes and metres, relative to the object.</summary>
sealed class LookPart
{
	public string Model;
	public System.Numerics.Vector3 Position;
	/// <summary>Turns in degrees about X, Y and Z, applied Z first like the game's placements.</summary>
	public System.Numerics.Vector3 Turn;
	public System.Numerics.Vector3 Scale = System.Numerics.Vector3.One;
	/// <summary>Name of the child object, for behaviour that moves the part.</summary>
	public string Name;
	/// <summary>Reshapes the model, see <see cref="ShapedModel"/>.</summary>
	public string Shape;
	/// <summary>Mount path of the solid shape the game made for the model, or null.</summary>
	public string Collision;

	/// <summary>Where the part is, seen from its object.</summary>
	public Transform Place => He2Space.Transform( Position, ObjectTransform.EulerToQuaternion( Turn * (MathF.PI / 180) ), Scale );

	public bool IsPlain => Position == default && Turn == default && Scale == System.Numerics.Vector3.One;
}

/// <summary>Finds the files an object needs: in the archives of its stage, or in the whole game for the spawn menu.</summary>
sealed class ObjectFiles( He2Mount host, Func<string, string> model, Func<string, string, PacEntry> find, string world, System.Numerics.Vector3[] floorSizes )
{
	readonly Dictionary<string, StageParameters> gismos = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Mount path of a model, or null.</summary>
	public string Model( string name ) => model( name );

	/// <summary>Mount path of the solid shape that belongs to a model (or has the name itself), or null.</summary>
	public string Collision( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var entry = find( name + "_col", "btmesh" ) ?? find( name, "btmesh" ) ?? find( "col_" + name, "btmesh" );
		return entry is null || !ObjectCollisionLoader.IsObject( entry ) ? null : host.Asset( ObjectCollisionLoader.PathOf( entry ) );
	}

	/// <summary>The settings file of a Gismo, the game's data-driven props; empty when it has none.</summary>
	public StageParameters Gismo( string name )
	{
		if ( gismos.TryGetValue( name, out var known ) ) return known;
		var text = find( name, "gismod" ) is { } entry ? StageParameters.Write( RflFile.Read( entry, host.Templates ).Root ) : "";
		return gismos[name] = new StageParameters( text );
	}

	/// <summary>
	/// Whether common objects look the way they do on islands. Shadow Generations says so in each object's settings; Sonic
	/// Frontiers doesn't, there an island's archives just have no other models.
	/// </summary>
	public bool IsIsland => isIsland ??= Model( "cmn_obj_dashpanel" ) is null;
	bool? isIsland;

	/// <summary>The world the stage belongs to: <c>w01</c> to <c>w20</c>.</summary>
	public string World => world;

	/// <summary>Floor sizes A to J (X, Y, Z in metres), from the game's <c>obj_floor.rfl</c>.</summary>
	public System.Numerics.Vector3[] FloorSizes => floorSizes;
}

/// <summary>
/// Which models an object of the game consists of, by class and settings. Model names and the choices between them are the
/// ones the game itself uses for them.
/// </summary>
static partial class ObjectLooks
{
	/// <summary>Rings float half a metre above their place; the game's code adds this, no file has it.</summary>
	public const float RingHeight = 0.5f;

	/// <summary>The same for the ring at the goal.</summary>
	public const float GoalHeight = 1.6f;

	/// <summary>How far below the end of its wire an up reel's handle is held, from the game's code.</summary>
	public const float HandleHeight = 1.1f;
	/// <summary>How much longer than its length says the wire of a pulley is that hangs in the air, metres.</summary>
	public const float AirWire = 2;
	/// <summary>A Pulley's stand is on the edge of a roof with its wheel out over it: that far behind the object hangs the wire, in front of the wall. Metres.</summary>
	public const float WireBehind = 0.5f;

	public static ObjectKind KindOf( string type )
	{
		if ( type.EndsWith( "Volume" ) || type.EndsWith( "Trigger" ) || type.StartsWith( "Camera" ) || type.StartsWith( "Path" ) || type.StartsWith( "Sound" ) || type.Contains( "Locator" ) || type.Contains( "AutoRun" ) )
			return type.StartsWith( "Particle" ) ? ObjectKind.Effect : ObjectKind.Unseen;
		return type switch
		{
			"BlockObject" or "EventCondition" or "TerrainBlock" or "StartPosition" or "ResultPosition" or "GFieldBox" or "SampleShape" or "BlockCollider" or "Note"
				or "VATParameterVolume" or "Territory" or "TerrainPath" or "LimitEdgeJumpCollision" or "FallLocator" or "LRInputSwapVolume" or "BombEvent" or "DiEventStarter"
				or "EventPlayTest" or "CharacterModelPreview" or "BossModelPreview" or "EventFinishCameraApplier" or "BossCameraRailForwardView" or "PBDFinalPointGenerator" or "PBDFinalDoomsEyeFloorGenerator"
				or "MPLFakerGenerator" or "BeesGenerator" or "AmoebaTargetGenerator" or "AmoebaBlockGenerator" or "PBDSafeArea" or "DistSpaceExitSoundPlayer" or "RailSwitchPathController"
				or "PBDMeteoriteHockeyWall" or "PBDFireBeamTarget" or "PBDMeteoBeamPlace" => ObjectKind.Unseen,
			"Particle" or "PointLight" or "Flaming" or "EffectPhotonDashPath" or "PhotonDashRing" or "MOLPhotonDashRing" or "SmallBattery" or "DoomsEyeFloorEffectObject" or "CoreMachoTornado"
				or "WhiteSpaceParticleVolume" or "BrokenBattery" or "AmoebaSwamp" or "ChainBooster" => ObjectKind.Effect,
			"Beetle" or "GunHunter" or "EggFlapper" or "EggGunner" or "Man" or "EggpawnFc" or "EggPawn" or "Twister" or "Chaospillar" or "Chaosfly" or "Chaosflycell" or "EggFlyer" or "Soldier"
				or "BeetonFC" or "Rhinoliner" or "DoomsEye" or "Comet" or "EggTank" or "Motora" or "EggGuardian" or "GunHelicopterSmall" or "GunHelicopterBig" or "Flash" or "CoreMacho" or "Salvo"
				or "Rouge" or "OrbotCubot" or "Omega" or "Maria" or "Gerald" or "Big" or "Biolizard" or "BiolizardIkura" or "BiolizardEngine" or "Metaloverload" or "MOLEnemy" or "MOLMine" or "Mephiles"
				or "Perfectblackdoom" or "PerfectblackdoomFinal" or "DeathEggRobot" or "DeathEggRobotFar" or "BossStageVortex" => ObjectKind.Character,
			_ => ObjectKind.Unknown,
		};
	}

	/// <summary>Half a turn about the upright. Dash panels, ramps and some others are made looking back at whoever comes, and the game's code turns them round.</summary>
	public static System.Numerics.Vector3 About => new( 0, 180, 0 );

	/// <summary>The parts of an object; empty when it has nothing to see or none of its models is in the files.</summary>
	public static List<LookPart> Of( string type, StageParameters p, ObjectFiles files )
	{
		var parts = new List<LookPart>();
		LookPart Add( string name, float x = 0, float y = 0, float z = 0, string part = null )
		{
			var path = files.Model( name );
			var made = new LookPart { Model = path, Collision = files.Collision( name ), Position = new( x, y, z ), Name = part };
			if ( path is not null ) parts.Add( made );
			return made;
		}

		// White Space has its own copy of several objects that look the same.
		if ( type.StartsWith( "WhiteSpace" ) && type is "WhiteSpaceSpring" or "WhiteSpaceUpReel" or "WhiteSpaceSwitchUsual" ) type = type["WhiteSpace".Length..];

		bool island = files.IsIsland || p.Is( "visual", "ISL" ) || p.Is( "type", "ISL" ) || p.Is( "modelType", "Isl" );
		string cmn = island ? "cmnisl_obj_" : "cmn_obj_";
		string w = files.World;

		switch ( type )
		{
			case "Ring": if ( !p.Is( "visibility", "Invisible" ) ) Add( "cmn_obj_ring", y: RingHeight ); break;
			case "SuperRing": if ( !p.Is( "visibility", "Invisible" ) ) Add( "cmn_obj_superring", y: RingHeight ); break;
			case "MissionRing": Add( "w09_obj_missionswitch_ring" ); break;
			case "MissionClock": Add( "w09_obj_missionswitch_clock" ); break;

			case "NormalFloor" or "DistortionNormalFloor" or "WhiteSpaceNormalFloor": Floor( type, p, files, Add ); break;
			case "GravityFloor":
			{
				int size = Choice( p.Text( "visual" ), "Floor5m", "Floor10m", "Floor15m" );
				Add( $"w01_obj_gfloor0{size + 1}" );
				Walls( p, new( 5 * (size + 1), 2, 5 * (size + 1) ), $"w01_obj_gfloor0{size + 1}_handrail", 5 * (size + 1), Add );
				break;
			}
			case "ThroughFloor": Add( ThroughFloorModel( p, files ) ); break;
			case "AmoebaFloor":
			{
				int size = Choice( p.Text( "sizeType" ), "SIZE_A", "SIZE_B" ) + 1;
				var front = p.Flag( "isAmoebaFront" ) && size == 1 ? "_b" : "";
				Add( $"w05_obj_poisonfloor0{size}{front}" );
				if ( p.Flag( "isFrontWall" ) ) Add( $"w05_obj_poisonfloor0{size}{front}_wall" );
				break;
			}

			case "Gismo":
			{
				var model = files.Gismo( p.Text( "name" ) ).Text( "basicParam.modelName", p.Text( "name" ) );
				Add( model );
				break;
			}

			case "DashRing":
				Add( Choice( p.Text( "visual" ), "DashRing", "RainbowRing", "WaterDashRing", "WaterDashRingSV", "IslDashRing", "IslRainbowRing" ) switch
				{
					0 => cmn + "dashring", 1 => cmn + "rainbowring", 2 or 3 => "cmn_obj_waterdashring", 4 => "cmnisl_obj_dashring", 5 => "cmnisl_obj_rainbowring", _ => "",
				} );
				break;
			case "MOLAttackChanceRing" or "PBDAttackChanceRing": Add( "cmn_obj_rainbowring" ); break;
			case "DashPanel":
				if ( p.Flag( "isVisible" ) || !p.Has( "speed" ) )
					Add( p.Text( "visual" ).StartsWith( "WaterDashRing" ) ? "cmn_obj_waterdashring_arch" : cmn + "dashpanel" ).Turn = About;
				break;
			case "DashRoller": if ( p.Flag( "isVisible" ) ) Add( cmn + "dashroller" + (p.Is( "visual", "GR" ) ? "_GR" : p.Is( "visual", "SV" ) ? "_SV" : "") ).Turn = About; break;
			case "Spring" or "IslandSpring":
				if ( !p.Flag( "isVisible" ) ) break;
				if ( p.Is( "visual", "Sky" ) )
				{
					Add( cmn + "springair_bottom" );
					Add( cmn + "springair_top", part: "Spring" );
				}
				else if ( p.Is( "visual", "Water" ) ) Add( "cmn_obj_waterspring" );
				else Add( cmn + "spring" );
				break;
			// Sonic Frontiers, whose have no type, has no other model for those in the air.
			case "SpringEgg": if ( p.Flag( "isVisible" ) ) Add( p.Is( "visual", "Sky" ) && p.Has( "type" ) && !island ? "cmn_obj_springeggair" : cmn + "springegg" ); break;
			case "WideSpring": if ( p.Flag( "isVisible" ) || !p.Values.ContainsKey( "isVisible" ) ) Add( cmn + "widespring" ); break;
			case "SpringPole": Add( cmn + "springpole" ); break;
			case "TrapSpring": Add( p.Is( "visual", "WaterTrapSpring" ) ? "cmn_obj_watertrapspring" : "cmn_obj_trapspring" ); break;
			// A ramp begins where its object is and rises from there: the game moves the models forward by about half their length.
			case "JumpBoard":
			{
				var (size, forward) = p.Text( "size" ) switch { "SIZE_S" => ("S", 0.78f), "SIZE_L" => ("L", 2.604f), _ => ("M", 1.2f) };
				Add( cmn + "jumppanel30" + size, z: forward ).Turn = About;
				break;
			}
			case "JumpBoardSurf":
			{
				var ramp = Add( "cmn_obj_waterjumpboard", z: 2.604f );
				(ramp.Turn, ramp.Scale) = (About, new( 1.5f ));
				break;
			}
			case "JumpBoardW6": Add( "w06_obj_ds_jumpboard" ).Turn = new( 30, 180, 0 ); break; // a level plate, tilted
			case "JumpSelector": Add( cmn + "jumpselector" ); break;
			case "GrindBooster": if ( p.Flag( "isVisible" ) ) Add( cmn + "grindbooster" ); break;
			case "GrindBoosterW2": if ( p.Flag( "isVisible" ) ) Add( island ? "cmnisl_obj_grindbooster" : "w02_obj_grindbooster_railcanyon" ); break;

			case "Bomb": Add( "cmn_obj_bomb" ); break;
			case "ThornBall": Add( w == "w09" ? "cmn_obj_thornball_ws" : "cmn_obj_thornball" ); break;
			case "RotateThornBall": RotatingBalls( p, Add ); break;
			case "ThornCylinder": Add( "cmn_obj_thorncylinder" ); break;
			case "GrindThorn": Add( "cmn_obj_thorngrind" ); break;
			case "Thorn":
			{
				var (size, gap) = (p.Vector( "size" ), p.Vector( "interval", new( 1, 0.5f, 0 ) ));
				var paving = FormattableString.Invariant( $"stagger {size.X} {size.Y} {MathF.Max( gap.X, 0.1f )} {MathF.Max( gap.Y, 0.1f )}" );
				Add( "cmn_obj_thornpanel" ).Shape = paving;
				Add( "cmn_obj_thorn", part: "Spikes" ).Shape = paving;
				break;
			}
			// Sonic Frontiers' model is only the socket. Its beam is an effect, which the object plays itself.
			case "LaserFence" when !p.Has( "visual" ): Add( cmn + "laserfence" ); break;
			case "LaserFence":
			{
				// One model of the game, here as two: the beam goes on and off, its socket stays.
				var length = FormattableString.Invariant( $"stretch RangeAdjust 2 {p.Number( "laserLength", 2 )}" );
				Add( cmn + "laserfence" ).Shape = length + " _body";
				Add( cmn + "laserfence", part: "Laser" ).Shape = length + " _laser";
				break;
			}
			case "GuideLaserFence": Beacons( p, Add ); break;

			case "Balloon":
			{
				char colour = p.Text( "balloonColor" ) switch { "COLOR_RED" => 'R', "COLOR_BLUE" => 'B', "COLOR_YELLOW" => 'Y', "COLOR_GREEN" => 'G', _ => '-' };
				Add( colour == '-' ? "cmn_obj_balloon02" : cmn + "balloon" + colour );
				break;
			}
			case "ItemBox":
			{
				bool sky = p.Is( "visual", "Sky" );
				Add( sky ? "cmn_obj_itemboxfloat" : "cmn_obj_itemboxground" );
				Add( p.Is( "item", "Ring_10" ) ? "cmn_obj_panelring10" : p.Is( "item", "Ring_20" ) ? "cmn_obj_panelring20" : "cmn_obj_panellightg", 0, sky ? 0.72f : 0.81f, 0, "Item" );
				break;
			}
			case "PointMarker":
			{
				bool side = p.Text( "StageType" ).StartsWith( "SIDEVIEW" );
				float half = p.Number( "Width" ); // from the middle to each post
				if ( side ) Add( cmn + "pointmarkerSV", 0.5f ).Turn = About;
				else
				{
					// The lamps look at each other, with the laser between them.
					Add( cmn + "pointmarkerL", -half, part: "Left" );
					Add( cmn + "pointmarkerR", half, part: "Right" );
					Add( cmn + "pointlaser", part: "Laser" ).Scale = new( half * 2, 1, 1 );
				}
				break;
			}
			case "GoalRing": Add( "cmn_obj_goalring", y: GoalHeight ); break;
			case "HintRing": Add( "cmn_obj_hintring" ); break;
			case "UpReel":
			{
				float length = p.Number( "length" );
				// The game's code turns the stand round and moves it back. The wire comes off its wheel, and the handle hangs under
				// the end of the wire by its hook.
				Add( cmn + "upreel_stand", 0, 0, -WireBehind ).Turn = new( 0, 180, 0 );
				Add( cmn + "upreel_handle", 0, -length - HandleHeight, -WireBehind, "Handle" );
				Add( cmn + "upreel_wire", 0, -length, -WireBehind, "Wire" ).Shape = FormattableString.Invariant( $"stretch Cos_top 0 {length}" );
				break;
			}
			case "UpReelRadi":
			{
				float length = p.Number( "length" );
				Add( "w06_obj_ds_upreel_body" ).Turn = About;
				Add( "w06_obj_ds_upreel_handle", 0, -length - AirWire - HandleHeight, 0, "Handle" );
				Add( "w06_obj_ds_upreel_wire", 0, -length - AirWire, 0, "Wire" ).Shape = FormattableString.Invariant( $"stretch Cos_top 0 {length + AirWire}" );
				break;
			}
			case "Pulley": Add( cmn + "pulley", part: "Handle" ); break;
			case "PulleyColumn":
			{
				Add( cmn + "pulleystandA" ).Turn = About;
				int height = p.Whole( "height" );
				for ( int i = 0; i < height; i++ ) Add( cmn + "pulleystandB", 0, -2.65f - i ).Turn = About;
				Add( cmn + "pulleystandC", 0, -2.15f - height ).Turn = About;
				break;
			}
			case "Pole":
			{
				var kind = p.Is( "type", "SV" ) ? "pole_svA" : "pole_fvA";
				Add( cmn + kind );
				break;
			}
			case "LargePole": Add( "w06_obj_ds_bar" ); break;
			case "WallJumpBlock":
			{
				float width = p.Number( "width" ), height = p.Number( "height" );
				Add( cmn + "walljumpblock03" ).Shape = FormattableString.Invariant( $"tile 1 {MathF.Max( 1, MathF.Round( height / 0.8f ) )} {MathF.Max( 1, MathF.Round( width / 0.8f ) )} 0 0.8 0.8" );
				break;
			}
			case "Fan":
				if ( p.Is( "model", "BIG" ) ) Add( "w02_obj_bigfan" );
				else
				{
					Add( cmn + (p.Is( "place", "IN_AIR" ) ? "fan_fly" : "fan_ground") );
					Add( cmn + "fan_top", part: "Blades" );
				}
				break;
			// Sonic Frontiers has no second, lit model for it. Its button goes down in a motion.
			case "SwitchUsual" when !p.Has( "visual" ): Add( cmn + (island ? "switchusual" : "switch"), part: "Button" ); break;
			case "SwitchUsual" or "SwitchSetLayer":
				Add( island ? "cmnisl_obj_switchusual" : "cmn_obj_switch", part: "Off" );
				if ( !island ) Add( "cmn_obj_switch_on", part: "On" );
				break;
			case "SpearSwitch": Add( "cmn_obj_spearswitch" ); break;
			case "WhiteSpaceSpearSwitch": Add( "w09_obj_speardoor_switch" ); break;
			case "SpearTarget": Add( "cmn_obj_chaossprobj" ); break;
			case "AmoebaTarget" or "AmoebaTargetGenerator" or "AmoebaBlockGenerator": Add( "cmn_obj_amebaobj" ); break;
			case "DSurfSpinBreak": Add( "cmn_brk_surfspinbox" ); break;
			case "CollectionBoxGear": Add( "cmn_obj_gearkey" + (p.Is( "visual", "Blue" ) ? "b" : p.Is( "visual", "Green" ) ? "g" : "y") ); break;
			case "TimeRecover" or "WhiteSpaceClock":
				Add( "cmn_obj_timer_" + (p.Text( type == "TimeRecover" ? "colorType" : "type" ) switch { "Blue" => "05s", "Yellow" => "10s", "Red" => "20s", _ => "01s" }) );
				break;
			// Sonic Frontiers' walls are 5, 10 or 20 metres wide.
			case "AirWall" or "AirWallNoID" when p.Has( "wallType" ):
				Add( "cmnisl_obj_airwall" + Choice( p.Text( "wallType" ), "NORMAL_WALL", "PARKOUR_WALL", "AMY_WALL", "KNUCKLES_WALL", "TAILS_WALL" ) switch { 0 => "01_", 1 => "02_", 2 => "_amy", 3 => "_knuckles", _ => "_tails" }
					+ "ABC"[Choice( p.Text( "size" ), "SMALL", "MIDDLE", "LARGE" )] );
				break;
			case "AirWall":
				Add( $"cmnisl_obj_wallclimb0{(p.Is( "genreType", "FRONTSIDE" ) ? 2 : p.Is( "genreType", "FRONT" ) ? 3 : 1)}_{(p.Is( "sizeType", "SMALL" ) ? 'a' : 'b')}" );
				break;

			// Space Colony ARK
			case "Door" or "DoorSV":
				if ( type == "DoorSV" ) Add( "w01_obj_speardoor_sv", part: "Leaf" );
				else Add( part: "Leaf", name: w == "w09" ? p.Flag( "bIsWhiteSpaceBlackColor" ) ? "w09_obj_speardoor_black" : "w09_obj_speardoor" : "w01_obj_speardoor" );
				break;
			case "Meteorite": Add( p.Is( "sizeType", "SMALL" ) ? "w01_obj_meteorite_s" : "w01_obj_meteorite_m" ); break;
			case "SubBattery": Add( "w01_obj_subbattery" ); break;
			case "SmallBattery":
			{
				Add( "w01_obj_screwmissile_box" ).Scale = Even( p.Number( "visual_scale", 1 ) );
				Add( "w01_obj_screwmissile", part: "Shot" ).Scale = Even( p.Number( "small_missile_visual_scale", 1 ) );
				break;
			}
			case "BigBattery":
				Add( "w01_obj_bigbattery" ).Scale = Even( p.Number( "visual_scale", 1 ) );
				Add( "w01_obj_arkturret_missile", part: "Shot" ).Scale = Even( p.Number( "big_missile_visual_scale", 1 ) );
				break;
			case "Alert": Add( "w01_obj_alert" ); break;
			case "GravityCylinder": Add( p.Is( "heightType", "HEIGHT_24m" ) ? "w01_obj_gcylinder_b" : "w01_obj_gcylinder_a" ); break;
			case "GravityCylinderWall":
				if ( p.Is( "type", "Obstacle" ) )
					Add( $"w01_obj_gcylinderfence_{(p.Is( "obstacleParam.radType", "RADIUS_2m" ) ? 'b' : 'a')}{p.Text( "obstacleParam.angleType", "ANGLE_90" ).Replace( "ANGLE_", "" )}" );
				else Add( "w01_obj_gcylinderwall_" + (p.Is( "ratGuardParam.radType", "RADIUS_2m" ) ? p.Is( "ratGuardParam.ratGuardType", "HALF" ) ? 'c' : 'a' : p.Is( "ratGuardParam.ratGuardType", "HALF" ) ? 'd' : 'b') );
				break;

			// Rail Canyon
			case "DestructibleFloorWithPiller":
			{
				var tall = p.Is( "height", "HEIGHT_10M" ) ? "10m" : p.Is( "height", "HEIGHT_5M" ) ? "5m" : "3m";
				// "02" has a rail along the top, "B" is the one that can break. Both kinds of models lie across the way.
				Add( $"w02_brk_scaffold0{(p.Is( "type", "RAIL" ) ? 2 : 1)}{(StageBehaviours.CanCollapse( p ) ? 'B' : 'A')}_{tall}" ).Turn = new( 0, -90, 0 );
				break;
			}
			case "DestructibleBridge":
				Add( $"w02_brk_breakablebridge_0{Choice( p.Text( "type" ), "RAIL", "FLOOR", "ALL", "ALL_20M", "ALL_30M" ) + 1}", y: 0.5f ).Turn = new( 0, 90, 0 );
				break;
			case "BigDoor": Add( p.Is( "modelType", "BIGDOOR02" ) ? "w02_obj_bigdoor_02" : "w02_obj_bigdoor_01", part: "Leaf" ); break;
			case "SmallDoor": Add( "w02_obj_smalldoor", part: "Leaf" ); break;
			case "BigCannon": Add( "w02_obj_bigcannon" ); break;
			case "GrindFloor": Add( "w02_obj_grindfloor" ); break;
			case "CircuitBreaker":
				Add( "w02_brk_circuitbreaker_base" );
				Add( "w02_brk_circuitbreaker", part: "Breaker" );
				break;
			case "RailSwitch":
				Add( "w02_obj_railswitch_switch_b", part: "Blue" );
				Add( "w02_obj_railswitch_switch_r", part: "Red" );
				Add( "w02_obj_railswitch_switch_glass" );
				break;
			case "RailSwitchSign":
				Add( "w02_obj_railswitch_sign_b", part: "Blue" ).Turn = new( 0, 0, SignTurn( p.Text( "signDirBlue" ) ) );
				Add( "w02_obj_railswitch_sign_r", part: "Red" ).Turn = new( 0, 0, SignTurn( p.Text( "signDirRed" ) ) );
				Add( "w02_obj_railswitch_sign_glass" );
				break;
			case "OgreTrain":
			{
				var large = p.Flag( "isHuge" ) ? "_large" : "";
				Add( "w02_obj_ogre_train_a" + large );
				break;
			}
			case "OgreTrainGoal": Add( "w02_obj_ogre_train_large_goal" ); break;

			// Kingdom Valley
			case "KdvPillar": Add( "w03_obj_kdvpillar" ); break;
			case "MovingPillar": Add( $"w03_obj_movingpillar0{SizeIndex( p ) + 1}" ); break;
			case "StainedGlass": Add( "w03_brk_stainedglass" ); break;
			case "OldCastleDoor": Add( "w03_obj_door" ); break;
			case "Eagle": Add( "w03_obj_eagle" ); break;
			case "WindRoad":
				// The two ends, which the road puts where its path begins and stops.
				Add( "w03_obj_windroad_start", part: "Start" );
				Add( "w03_obj_windroad_end", part: "End" );
				break;
			case "WindRoadSwitch": Add( "w03_obj_windswitch" ); break;

			// Sunset Heights
			case "DeathEggRobotFloor":
			{
				// Sizes A to F are the same three floors, first solid then ready to fall.
				int size = SizeIndex( p );
				var name = $"w04_obj_DeathEggRobotFloor0{size % 3 + 1}A_";
				if ( Add( name + (size < 3 ? "a" : "b") ).Model is null ) Add( name + "b" );
				break;
			}
			case "DeathEggRobotRubble": Add( p.Is( "modelType", "MT_Rubble" ) ? "w04_obj_DeathEggRoboRubbleB" : "w04_obj_DeathEggRoboRubbleA" ); break;
			case "Geyser": Add( "w04_obj_geyser" ); break;
			case "SewagePipe":
				Add( "w04_obj_sewer" );
				Add( "w04_obj_sewer_cap", part: "Cap" );
				break;

			// Chaos Island
			case "CrushingWall": Add( "w05_obj_crushingwall" + (char)('A' + Choice( p.Text( "sizePattern" ), "Pattern1", "Pattern2", "Pattern3", "Pattern4", "Pattern5", "Pattern6" )) ); break;
			case "CrushingWallFrame": Add( "w05_obj_crushingwallframe" + p.Text( "modelType" ).Replace( "Frame", "" ).Replace( "Dbl", "_dbl" ) ); break;
			case "UpDownGondola": Add( "w05_obj_updownfloor_" + (char)('A' + SizeIndex( p )) ); break;
			case "AmoebaPipe":
			{
				var shape = p.Is( "model", "RightAngle" ) ? 'L' : 'I';
				Add( $"w05_obj_amebapipe_{shape}_0{Choice( p.Text( "size" ), "Small", "Normal", "Big" ) + 1}" );
				break;
			}
			case "Grating": Add( $"w05_obj_grating0{Choice( p.Text( "type" ), "Small", "Normal", "Big" ) + 1}" ); break;
			case "RollingRockGenerater":
				Add( "w05_obj_rollingrockgenerater" );
				// The rock is two metres across; its setting is the size it should have.
				Add( "w05_obj_rollingrock", part: "Shot" ).Scale = Even( p.Number( "size", 2 ) / 2 );
				break;
			case "BioMetalBox": Add( "w05_obj_biometalboxA" ); break;

			// Radical Highway
			case "SignBoard":
			{
				bool b = p.Values.Values.Any( v => v is "TYPE_B" or "B" );
				Add( b ? "w06_ds_obj_GuideBoardB" : "w06_ds_obj_GuideBoardA" );
				break;
			}
			case "RocketRadi": Add( "w06_obj_ds_rocket_base" ); Add( "w06_obj_ds_rocket", part: "Rocket" ); break;
			case "DoomsEyeFloor":
			{
				// Thirteen sizes named by two letters: aa ab ac ba bb bc ca cb cc da db ea eb.
				int size = p.Text( "sizeType", "SIZE_A" ) is { Length: 6 } s ? s[5] - 'A' : 0;
				var code = size < 9 ? $"{(char)('a' + size / 3)}{(char)('a' + size % 3)}" : $"{(char)('d' + (size - 9) / 2)}{(char)('a' + (size - 9) % 2)}";
				Add( "ds_obj_damage_obj_" + code );
				break;
			}
			case "DoomsEyeRoad":
			{
				int size = SizeIndex( p );
				Add( size == 6 ? "w02_obj_ds_road_move" : $"w02_obj_ds_road_damage_{(char)('a' + size)}" );
				break;
			}
			case "SwitchableMotionObject":
				Add( "ds_obj_smo_" + (p.Text( "modelType" ) switch
				{
					"DS_BUILDING_A" => "bldg_a", "DS_BUILDING_D" => "bldg_d", "DS_BUILDING_E" => "bldg_e", "DS_GATE" => "gate", "DS_GROUND_BUILDING_A" => "ground_bldg_a", "DS_JUMP_RAMP" => "jump",
					"DS_SHAKE_FLOOR_A" => "shake_floor_a", "DS_SHAKE_FLOOR_B" => "shake_floor_b", "DS_TUBE_DAMAGE" => "tube_damage_a", "DS_CLASH_A" => "crash_obj_a", "DS_CLASH_B" => "crash_obj_b",
					"DS_CLASH_C" => "crash_obj_c", "DS_TUBE_TERRAIN_01" => "tube_01", "DS_TUBE_TERRAIN_02" => "tube_02", "DS_TUBE_TERRAIN_03" => "tube_03", _ => "",
				}) );
				break;

			// Tokyo
			case "Car" when p.Has( "carType" ): Add( "w9_obj_car_" + "abc"[Choice( p.Text( "carType" ), "MINIVAN", "HATCHBACK", "VAN" )] ); break;
			case "Car":
			{
				var name = Choice( p.Text( "sizeType" ), "SIZE_A", "SIZE_B", "SIZE_C", "SIZE_D", "SIZE_E", "SIZE_F", "SIZE_G" ) switch
				{ 0 => "w20_obj_car_a", 1 => "w20_brk_car_b", 2 => "w20_obj_car_c", 3 => "w20_obj_car_d", 4 => "w20_obj_truck", 5 => "w20_obj_bus", _ => "w20_obj_carriertruck" };
				Add( name );
				Add( name + "_light", part: "Lights" );
				break;
			}
			case "Slope": Add( p.Is( "type", "SLOPE_5M" ) ? "w20_obj_slope_a" : "w20_obj_slope_b" ); break;
			case "Train": Add( "w20_obj_trainrump" ); break;
			case "Manhole": Add( "w20_obj_manhole" ); break;
			case "CollectionPoster": Add( $"w20_obj_postersymbol0{Math.Clamp( p.Whole( "no", p.Whole( "posterID", 1 ) ), 1, 6 )}" ); break;

			// White Space
			case "CollectionItemBox": Add( "w09_obj_gearbox" + (p.Is( "type", "Blue" ) ? "b" : p.Is( "type", "Green" ) ? "g" : "y") ); break;
			case "Bolt": Add( "w09_obj_bolt01" ); break;
			case "BossGateKey": Add( "w09_obj_bosskey" ); break;
			case "BossGate": Add( "w09_obj_bossgate" ); break;
			case "ChallengeGate": Add( "w09_obj_challengeactgate" ); break;
			case "ChallengeGateEclipse": Add( "w09_obj_challengeactgate_eclipse" ); break;
			case "ChallengeGateMissionNotes": Add( "w09_obj_soundpiece_" + (p.Text( "notesColor" ).Contains( "Yellow" ) ? "yellow" : "blue") ); break;
			case "StageGate": Add( $"w09_obj_stagegate_zone0{Choice( p.Text( "zoneID" ), "SpaceColonyARK", "RailCanyon", "KingdomValley", "City", "ChaosIsland" ) + 1}" ); break;
			case "DGear": Add( "w09_obj_gearskil" + (p.Text( "type" ) switch { "Blow" => "blw", "Surf" => "srf", "Amoeba" => "amb", "Wing" => "wig", _ => "spr" }) ); break;
			case "DPowerSealedStand": Add( "w09_obj_dpowerbox" ); break;
			case "LargeCrest": Add( "w09_obj_large_crest_01" ); break;
			case "DoomZoneSwitch": Add( "w09_obj_doomzone_switch_base" ); Add( "w09_obj_doomzone_switch" ); Add( "w09_obj_doomzone_switch_eye" ); break;
			case "AmoebaPassBox": Add( p.Is( "m_type", "TOPGRATING" ) ? "w09_obj_amoebapassbox02" : "w09_obj_amoebapassbox01" ); break;
			case "WhiteSpaceGrating": Add( Choice( p.Text( "type" ), "Arch", "Square", "BetweenPillar" ) switch { 0 => "w09_obj_amoebapass", 1 => "w09_obj_amoebapass01", _ => "w09_obj_amoebapass02" } ); break;
			case "CollectionBike": Add( "w09_obj_bike" ); break;
			case "CollectionFlicky": Add( "w09_obj_flicky" ); break;
			case "DestructibleWall" or "WhiteSpaceDestructibleWall": Add( w == "w04" ? "w04_obj_destructiblewallFV" : $"{w}_obj_destructiblewall_01" ); break;

			// Bosses
			case "MPLStageWall":
				for ( int i = 1; i <= 6; i++ ) Add( $"w13_obj_wall0{i}" );
				break;
			case "MPLBombPillar": Add( "w13_brk_bombpillar_base" ); Add( "w13_brk_bombpillar", part: "Pillar" ); break;
			case "PBDFloorBlock": Add( "w14_obj_bigshadowfloor01a" ); break;
			case "PBDFinalDoomsEyeRoad": Add( $"w14_obj_steeltunnel{Math.Clamp( p.Whole( "no", 1 ), 1, 14 ):00}a" ); break;

			default: Frontiers( type, p, files, Add ); break;
		}
		return parts;
	}

	/// <summary>The scale settings a few classes have for the whole object.</summary>
	public static System.Numerics.Vector3 ScaleOf( string type, StageParameters p )
	{
		if ( type is "DestructibleWall" or "WhiteSpaceDestructibleWall" ) return p.Vector( "scale", System.Numerics.Vector3.One );
		var name = type is "NormalFloor" or "ThroughFloor" or "GravityFloor" or "AmoebaFloor" or "DistortionNormalFloor" or "WhiteSpaceNormalFloor" or "Slope" ? "modelScale"
			: type is "Gismo" or "Balloon" or "SwitchableMotionObject" or "SpearSwitch" or "Door" or "StageGate" or "BossGate" or "CollectionItemBox" or "AirCube" or "PortalGate" ? "scale" : null;
		float scale = name is null ? 1 : p.Number( name, 1 );
		return new( scale, scale, scale );
	}

	/// <summary>Position of a name in a list of choices, 0 when it is none of them.</summary>
	static int Choice( string value, params string[] names ) => Math.Max( 0, Array.FindIndex( names, n => string.Equals( n, value, StringComparison.OrdinalIgnoreCase ) ) );

	/// <summary>0 for SIZE_A, 1 for SIZE_B...</summary>
	public static int SizeIndex( StageParameters p ) => p.Text( "sizeType" ) is { Length: 6 } s && s.StartsWith( "SIZE_" ) ? s[5] - 'A' : 0;

	static System.Numerics.Vector3 Even( float scale ) => new( scale, scale, scale );

	static float SignTurn( string direction ) => direction switch { "Left" => 90, "Down" => 180, "Right" => -90, _ => 0 };

	public static string ThroughFloorModel( StageParameters p, ObjectFiles files )
	{
		int size = Choice( p.Text( "visual" ), "Floor2m", "Floor3m", "Floor5m" ) + 1;
		var name = $"{files.World}_obj_throughfloor0{size}A";
		return files.Model( name ) is null ? $"w01_obj_throughfloor0{size}A" : name;
	}

	/// <summary>Size of a floor in metres (X, Y, Z); its top is at the object.</summary>
	public static System.Numerics.Vector3 FloorSize( string type, StageParameters p, ObjectFiles files )
	{
		int index = type == "DistortionNormalFloor" ? Choice( p.Text( "visual" ), "Floor5x5x2m", "Floor10x10x2m", "Floor5x5x5m" ) : SizeIndex( p );
		return files.FloorSizes[Math.Clamp( index, 0, files.FloorSizes.Length - 1 )];
	}

	static void Floor( string type, StageParameters p, ObjectFiles files, Func<string, float, float, float, string, LookPart> add )
	{
		var look = type == "DistortionNormalFloor" ? "ds" : type == "WhiteSpaceNormalFloor"
			? p.Text( "modelType" ) switch { "SpaceColonyARK" => "w01", "RailCanyon" => "w02", "KingdomValley" => "w03", "City" => "w04", "ChaosIsland" => "w05", "RadicalHighway" => "ds", _ => "w09" }
			: files.World switch { "w06" => "ds", "w00" => "w01", var other => other };

		int size = Math.Max( 0, Array.IndexOf( files.FloorSizes, FloorSize( type, p, files ) ) );
		var name = $"{look}_obj_floor0{size + 1}A";
		if ( files.Model( name ) is null ) name = $"w01_obj_floor0{size + 1}A";
		add( name, 0, 0, 0, null );

		var extent = FloorSize( type, p, files );
		bool large = extent.X > 5;
		Walls( p, extent, $"{name[..name.IndexOf( "_obj" )]}_obj_floor0{(large ? 2 : 1)}A_handrail", large ? 10 : 5, add );
	}

	/// <summary>Handrails along the edges of a floor. The model lies along X in the middle of the floor.</summary>
	static void Walls( StageParameters p, System.Numerics.Vector3 size, string model, float length, Func<string, float, float, float, string, LookPart> add )
	{
		// Rails sit inside the edge by half their own thickness.
		const float inset = 0.15f;
		float x = size.X / 2 - inset, z = size.Z / 2 - inset;
		if ( p.Flag( "isWallFront" ) ) add( model, 0, 0, z, "Rail" ).Scale = new( size.X / length, 1, 1 );
		if ( p.Flag( "isWallBack" ) )
		{
			var part = add( model, 0, 0, -z, "Rail" );
			(part.Scale, part.Turn) = (new( size.X / length, 1, 1 ), new( 0, 180, 0 ));
		}
		if ( p.Flag( "isWallLeft" ) )
		{
			var part = add( model, x, 0, 0, "Rail" );
			(part.Scale, part.Turn) = (new( size.Z / length, 1, 1 ), new( 0, 90, 0 ));
		}
		if ( p.Flag( "isWallRight" ) )
		{
			var part = add( model, -x, 0, 0, "Rail" );
			(part.Scale, part.Turn) = (new( size.Z / length, 1, 1 ), new( 0, -90, 0 ));
		}
	}

	/// <summary>A post or hub with one to four arms, each ending in balls.</summary>
	static void RotatingBalls( StageParameters p, Func<string, float, float, float, string, LookPart> add )
	{
		if ( p.Flag( "showCenterObj" ) ) add( p.Is( "placeType", "IN_AIR" ) ? "cmn_obj_thornballrotA2" : "cmn_obj_thornballrotA", 0, 0, 0, null );
		int arms = Math.Clamp( p.Whole( "axisNum", 1 ), 1, 4 );
		for ( int i = 0; i < arms; i++ )
		{
			float radius = p.Number( $"axisParam[{i}].radius", 1 ), turn = i * 360f / arms, angle = turn * MathF.PI / 180;
			int balls = Math.Max( 1, p.Whole( $"axisParam[{i}].ballNum", 1 ) );
			for ( int b = 0; b < balls; b++ )
			{
				float r = radius - b * (1.5f + p.Number( $"axisParam[{i}].ballInterval" ));
				add( "cmn_obj_thornballrotB", MathF.Sin( angle ) * r, 1, MathF.Cos( angle ) * r, "Ball" ).Turn = new( 0, turn, 0 );
			}
			var wire = add( "cmn_obj_thornballrotC", 0, 1, 0, "Ball" );
			(wire.Turn, wire.Shape) = (new( 90, turn, 0 ), FormattableString.Invariant( $"stretch Cos_top 0 {radius - balls * 0.7f}" ));
		}
	}

	/// <summary>Two posts with a number of beams between them.</summary>
	static void Beacons( StageParameters p, Func<string, float, float, float, string, LookPart> add )
	{
		float length = p.Number( "laserLength" ), height = p.Number( "laserHeight" ), first = p.Number( "laserOffsetY" );
		int count = Math.Max( 1, p.Whole( "laserNum", 1 ) );
		foreach ( float side in new[] { 0.5f, -0.5f } )
		{
			var post = add( "cmn_obj_guidebeacon", side * length, 0, 0, "Post" );
			(post.Shape, post.Turn) = (FormattableString.Invariant( $"stretch upper_height 2 {height}" ), new( 0, side > 0 ? 180 : 0, 0 ));
		}
		for ( int i = 0; i < count; i++ )
		{
			var beam = add( "cmn_obj_guidebeacon_laser", length / 2, first + (count > 1 ? i * (height - first) / count : 0), 0, "Laser" );
			(beam.Shape, beam.Turn) = (FormattableString.Invariant( $"stretch RangeAdjust 2 {length}" ), new( 0, 0, 90 ));
		}
	}
}
