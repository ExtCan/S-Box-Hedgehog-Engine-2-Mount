using System;

namespace HedgehogEngine2;

/// <summary>Gives a placed object its solid shape, its trigger and the component that makes it work.</summary>
sealed partial class StageBehaviours( StageObject info, List<(LookPart Part, GameObject Holder)> parts, ObjectFiles files, Func<string, Model> load )
{
	const float M = He2Space.Scale;
	readonly GameObject go = info.GameObject;
	readonly StageParameters p = info.Values;

	/// <summary>Metres in the game's axes to units in this engine's.</summary>
	static Vector3 Size( float x, float y, float z ) => new Vector3( z, x, y ) * M;
	static Vector3 Size( System.Numerics.Vector3 v ) => Size( v.X, v.Y, v.Z );

	public void Add()
	{
		switch ( info.Class )
		{
			case "Ring": Pickup( StageItem.Ring, 1, "obj_ring", 180 ); break;
			case "SuperRing": Pickup( StageItem.Ring, 10, "obj_superring", 180 ); break;
			case "CollectionBoxGear": Pickup( StageItem.Gear, 1, "obj_collectionboxgear", 90 ); Mover( "pathMovement." ); break;
			case "TimeRecover" or "WhiteSpaceClock": Pickup( StageItem.Time, 1, info.Class == "TimeRecover" ? "obj_timerecover" : "se_ws_challenge_addtime", 90 ); break;
			case "Bolt": Pickup( StageItem.Bolt, 1, "obj_collectionboxgear", 90 ); break;
			case "CollectionPoster": Pickup( StageItem.Poster, 1, "obj_collectionboxgear", 0 ); break;
			case "BossGateKey" or "LargeCrest" or "DGear": Pickup( StageItem.Other, 1, "obj_ws_item_get", 90 ); break;

			case "ItemBox":
				Ball( p.Number( "collisionRadius", 0.8f ), y: 0.5f );
				go.AddComponent<BurstGimmick>();
				break;
			case "Balloon":
				// Sizes from the game's code.
				Ball( 0.7f * (p.Is( "dimension", "DIM_SV" ) ? 1.3f : p.Is( "dimension", "DIM_FV_LARGE" ) ? 3.75f : 1.5f) );
				go.AddComponent<BurstGimmick>();
				Mover( "" );
				break;

			case "Spring" or "SpringEgg" or "WhiteSpaceSpring" or "IslandSpring":
			{
				var at = p.Vector( "colliPositionOffset", new( 0, 0.35f, 0 ) );
				Ball( p.Number( "colliRadius", 0.7f ), at.X, at.Y, at.Z );
				go.AddComponent<SpringGimmick>();
				break;
			}
			case "WideSpring": Trigger( 2.9f, 0.7f, 0.7f, y: 0.4f ); go.AddComponent<SpringGimmick>(); break;
			case "TrapSpring": Ball( 0.7f, y: 0.35f ); go.AddComponent<TrapSpringGimmick>(); break;
			case "DashPanel" or "DashRoller":
			{
				var s = p.Vector( "collisionScale", System.Numerics.Vector3.One );
				Trigger( 2 * s.X, 1 * s.Y, 2.7f * s.Z, y: 0.5f );
				go.AddComponent<DashGimmick>();
				break;
			}
			case "DashRing" or "MOLAttackChanceRing" or "PBDAttackChanceRing":
			{
				var s = p.Vector( "collisionScale", System.Numerics.Vector3.One );
				// The game uses a flat cylinder of these sizes.
				Trigger( 3.4f * s.X, 3.4f * s.Y, 0.96f * s.Z );
				go.AddComponent<DashGimmick>();
				Mover( "pathMovement." );
				break;
			}
			case "GrindBooster" or "GrindBoosterW2":
			{
				// The sizes are half extents: the arrow on the rail is about as long as twice the last one.
				var s = p.Vector( "collisionSize", new( 0.25f, 0.5f, 0.75f ) );
				Trigger( 2 * MathF.Max( s.X, 0.5f ), 2 * s.Y, 2 * s.Z, y: s.Y );
				go.AddComponent<GrindBoosterGimmick>();
				break;
			}
			case "JumpBoard" or "JumpBoardSurf" or "JumpBoardW6":
				Solid();
				Around( parts.FirstOrDefault().Part, 4 );
				go.AddComponent<JumpBoardGimmick>();
				break;
			case "Fan":
				Solid();
				Trigger( p.Number( "rangeX", 4.5f ), p.Number( "length", 20 ), p.Number( "rangeZ", 4.5f ), y: p.Number( "length", 20 ) / 2 );
				go.AddComponent<FanGimmick>();
				break;

			case "NormalFloor" or "DistortionNormalFloor" or "WhiteSpaceNormalFloor":
				Floor( ObjectLooks.FloorSize( info.Class, p, files ) );
				break;
			case "GravityFloor":
			{
				var size = info.Values.Text( "visual" ) switch { "Floor10m" => 10f, "Floor15m" => 15f, _ => 5f };
				Floor( new( size, 1, size ) );
				break;
			}
			case "ThroughFloor": Solid(); Moving(); go.AddComponent<OneWayGimmick>(); break;
			case "AmoebaFloor" or "DoomsEyeFloor" or "DoomsEyeRoad" or "PBDFinalDoomsEyeRoad":
				Solid();
				Moving();
				break;
			case "AirWall" or "AirWallNoID": Solid(); Moving(); break;
			// Sonic Frontiers' cars can move by themselves.
			case "Car" when p.Has( "moveType" ): Solid(); Moving(); break;
			case "MovingPillar": Solid(); go.AddComponent<PillarGimmick>(); break;
			case "KdvPillar" or "Slope" or "Car" or "Train" or "SignBoard" or "AmoebaPipe" or "BioMetalBox" or "RocketRadi"
				or "StageGate" or "BossGate" or "ChallengeGate" or "ChallengeGateEclipse" or "DPowerSealedStand" or "DoomZoneSwitch" or "AmoebaPassBox" or "WhiteSpaceGrating" or "MissionRing" or "MissionClock"
				or "MPLStageWall" or "MPLBombPillar" or "PBDFloorBlock" or "Grating" or "CrushingWallFrame" or "SubBattery" or "GravityCylinderWall" 
				or "WallJumpBlock" or "GrindFloor" or "BigCannon" or "CollectionBike":
				Solid();
				break;

			// On the way
			case "UpDownGondola": Solid(); Loose(); go.AddComponent<GondolaGimmick>(); break;
			case "CrushingWall": Solid(); Loose(); go.AddComponent<CrushingWallGimmick>(); break;
			case "OgreTrain":
				Solid();
				Loose();
				Around( parts.FirstOrDefault().Part, 0.5f );
				go.AddComponent<TrainGimmick>();
				break;
			case "WindRoad": go.AddComponent<WindRoadGimmick>().Ribbon = files.Model( "w03_obj_windroad" ); break;
			case "WindRoadSwitch":
			{
				// Sizes from the game's code; the arm itself is left open.
				var wheel = go.AddComponent<PinwheelGimmick>();
				wheel.Ball = parts.FirstOrDefault().Part?.Model is { } model && load( model ) is { } pinwheel ? pinwheel.GetBoneTransform( "ball02" ).Position : Size( 0, 2.75f, 0 );
				var ball = go.AddComponent<SphereCollider>();
				(ball.Radius, ball.Center, ball.IsTrigger) = (0.65f * M, wheel.Ball, true);
				var pillar = go.AddComponent<CapsuleCollider>();
				(pillar.Start, pillar.End, pillar.Radius, pillar.Static) = (Size( 0, 0.75f, 0 ), Size( 0, 4.05f, 0 ), 0.75f * M, true);
				break;
			}
			case "GFieldBox": go.AddComponent<GravityField>(); break;
			case "Eagle": Ball( p.Number( "collisionRadius", 1.5f ) ); go.AddComponent<EagleGimmick>(); break;
			case "Geyser":
			{
				float high = GeyserGimmick.HeightOf( p );
				Trigger( 2 * GeyserGimmick.Radius, high, 2 * GeyserGimmick.Radius, y: high / 2 );
				go.AddComponent<GeyserGimmick>();
				break;
			}
			case "JumpRope":
				Trigger( p.Number( "ropeDistance", 10 ), 0.6f, 0.8f, y: 0.2f );
				go.AddComponent<RopeModel>().Length = p.Number( "ropeDistance", 10 );
				go.AddComponent<JumpRopeGimmick>();
				break;
			case "RailSwitch": Volume(); go.AddComponent<RailSwitchGimmick>(); break;
			case "RailSwitchSign": go.AddComponent<RailSwitchGimmick>(); break;
			case "RailSwitchPathController":
			{
				var rails = go.AddComponent<RailSwitchGimmick>();
				(rails.BlueRail, rails.RedRail) = (files.Model( "w02_obj_grindrail_b_b01" ), files.Model( "w02_obj_grindrail_b_r01" ));
				break;
			}
			case "JumpSelector": Ball( p.Number( "collisionRadius", 0.75f ) ); go.AddComponent<JumpSelectorGimmick>(); break;
			case "GravityCylinder": Solid(); Loose(); go.AddComponent<DrumGimmick>(); break;
			case "SewagePipe":
				Solid();
				Trigger( 3, 3, p.Number( "drainDistance", 4.5f ), z: p.Number( "drainDistance", 4.5f ) / 2 );
				go.AddComponent<SewageGimmick>();
				break;
			case "PhotonDashRing" or "MOLPhotonDashRing": Trigger( 3.4f, 3.4f, 0.96f ); go.AddComponent<DashGimmick>(); break;

			// Throwing and burning
			case "SmallBattery" or "BigBattery": Solid(); go.AddComponent<MissileGimmick>(); break;
			case "RollingRockGenerater": Solid(); go.AddComponent<RocksGimmick>(); break;
			case "CoreMachoTornado":
			{
				// The whirl's own width is only in its effect; two metres around the middle is an estimate.
				var tube = go.AddComponent<HullCollider>();
				(tube.Type, tube.Radius, tube.Height, tube.Center, tube.IsTrigger) = (HullCollider.PrimitiveType.Cylinder, 2 * M, 10 * M, Size( 0, 5, 0 ), true);
				go.AddComponent<TornadoGimmick>();
				Mover( "" );
				break;
			}
			case "DamageTubeVolume":
				Trigger( p.Number( "width" ) + 1, p.Number( "width" ) + 1, p.Number( "height" ) );
				go.AddComponent<DamageTubeGimmick>();
				break;
			case "Flaming":
			{
				var half = p.Vector( "startExtents", new( 1, 1, 1 ) );
				Trigger( 2 * half.X, 2 * half.Y, 2 * half.Z );
				go.AddComponent<FlamesGimmick>();
				break;
			}
			case "BombEvent": go.AddComponent<ShellGimmick>(); break;

			// Spaces that do something to players
			case "AutorunVolume": Volume(); go.AddComponent<AutorunGimmick>(); break;
			case "AutorunTrigger":
			{
				var at = p.Vector( "passPlane.offset" );
				Trigger( p.Number( "passPlane.width", 5 ), p.Number( "passPlane.height", 5 ), 0.5f, at.X, at.Y, at.Z );
				go.AddComponent<AutorunGimmick>();
				break;
			}
			case "SteeringAssistVolume": Volume(); go.AddComponent<SteeringGimmick>(); break;
			case "PlayerInputVolume" or "HoldPlayerVolume": Volume(); go.AddComponent<ControlGimmick>(); break;
			case "PlayerAbilityVolume" or "TimeStopBanVolume" or "DWingBanVolume" or "WallBreakawayVolume": Volume(); go.AddComponent<AbilityGimmick>(); break;
			case "LimitEdgeJumpCollision":
			{
				var size = p.Vector( "collisionSize", System.Numerics.Vector3.One );
				Trigger( size.X, size.Y, size.Z );
				go.AddComponent<EdgeJumpGimmick>();
				break;
			}
			case "LayerVolume" or "LayerTrigger": Volume(); go.AddComponent<LayerGimmick>(); break;
			case "InputGuideVolume": Volume(); go.AddComponent<InputGuideGimmick>(); break;
			case "VibrationVolume": Volume(); go.AddComponent<VibrationGimmick>(); break;
			case "ChangeBGMTrigger": Volume(); go.AddComponent<MusicGimmick>(); break;
			case "ConversationVolume" or "MultipleConversationVolume": Volume(); go.AddComponent<VoiceGimmick>(); break;
			case "ChangeSEAisacVolume": Volume(); go.AddComponent<EchoGimmick>(); break;
			case "OneShotSoundTrigger":
			{
				float d = p.Number( "depth" );
				Trigger( p.Number( "width" ), p.Number( "height" ), MathF.Max( d, 0.5f ), z: p.Is( "basePoint", "BASE_Z_PLANE" ) ? d / 2 : 0 );
				go.AddComponent<SoundTriggerGimmick>();
				break;
			}
			case "SoundSourcePoint" or "SoundSourcePath": go.AddComponent<SoundSourceGimmick>(); break;
			case "SoundSourceVolume":
			{
				var sound = go.AddComponent<SoundSourceGimmick>();
				var (size, at) = Space( "volumeTrigger." );
				(sound.Centre, sound.Extents) = (Size( at ), Size( size ) / 2);
				break;
			}

			// Solid things nobody sees
			case "TerrainBlock":
				if ( p.Flag( "EnableSolid" ) ) Block( new( p.Number( "BlockWidth", 1 ), p.Number( "BlockHeight", 1 ), p.Number( "BlockDepth", 1 ) ), y: -p.Number( "BlockHeight", 1 ) / 2 );
				break;
			case "BlockCollider":
			{
				var at = p.Vector( "offset" );
				Block( p.Vector( "extents", System.Numerics.Vector3.One ), at.X, at.Y, at.Z );
				if ( !p.Flag( "collidesWithCamera" ) ) go.Tags.Add( "playerclip" );
				break;
			}

			// Motions of their own
			case "SwitchableMotionObject": Solid(); go.AddComponent<MotionGimmick>(); break;
			case "OgreTrainGoal": Solid(); go.AddComponent<MotionGimmick>().Cue = "obj_z02_ogretrain2_fall"; break;
			case "OldCastleDoor":
			{
				Solid();
				var door = go.AddComponent<MotionGimmick>();
				(door.Cue, door.Opens) = ("obj_z03_oldcastledoor_open", true);
				break;
			}
			case "Alert": go.AddComponent<AlarmGimmick>(); break;
			case "Manhole":
			{
				Solid();
				Trigger( 3, 2, 3 );
				var cover = go.AddComponent<MotionGimmick>();
				(cover.On, cover.Off, cover.Cue, cover.Effects, cover.ByTouch, cover.Opens) = ("open", "close", "obj_z20_grating", "ef_w20_manhole_hibana01", true, true);
				break;
			}
			case "CollectionItemBox":
				Solid();
				Ball( 2.5f, y: 0.5f );
				go.AddComponent<GearBoxGimmick>();
				break;
			case "HintRing":
			{
				var (size, at) = (p.Vector( "box", new( 2, 2, 2 ) ), p.Vector( "offset" ));
				Trigger( size.X, size.Y, size.Z, at.X, at.Y, at.Z );
				go.AddComponent<HintGimmick>();
				break;
			}
			case "PointLight": Lamp(); break;
			case "BrokenBattery": go.AddComponent<EffectGimmick>().Effects = "ef_ob_bigbattery_collapse01"; break;

			case "Gismo": Gismo(); break;
			case "DestructibleWall" or "WhiteSpaceDestructibleWall":
				Breakable( "obj_z04_destructiblewall_break", p.Number( "maxHp", 1 ) );
				Block( new( p.Number( "Width", 16 ), p.Number( "Height", 8 ), p.Number( "Depth", 1 ) ), y: p.Number( "Height", 8 ) / 2 );
				break;
			// The game makes both of simple boxes; one runs through between the legs of a scaffold. Their rails are their own.
			case "DestructibleFloorWithPiller":
			{
				float tall = p.Is( "height", "HEIGHT_10M" ) ? 10 : p.Is( "height", "HEIGHT_5M" ) ? 5 : 3;
				Block( new( 2.4f, 0.5f, 5 ), y: -0.25f );
				if ( p.Flag( "isEnablePillerCollision" ) )
					for ( int leg = 0; leg < 4; leg++ ) Block( new( 0.3f, tall * 0.75f, 0.3f ), leg < 2 ? -0.8f : 0.8f, -0.5f - tall / 2, leg % 2 == 0 ? -2.3f : 2.3f );
				if ( p.Is( "type", "RAIL" ) ) Rail( 0, 0.35f, 5 );
				var it = Breakable( CanCollapse( p ) ? "obj_z02_destructiblefloor2_break" : "obj_z02_destructiblebridge_break", p.Flag( "isDestroyableStomping" ) ? 1 : Never );
				if ( RiddenDown( p ) ) it.OnStep = MathF.Max( p.Number( "waitTimeRidePlayer" ), 0.01f );
				(it.OnSignal, it.PieceGravity, it.PieceLife) = (MathF.Max( p.Number( "waitlTimeEvent" ), 0 ), 20, 5);
				break;
			}
			case "DestructibleBridge":
				Block( new( 5, 0.3f, 5 ) );
				for ( int rail = -1; rail <= 1; rail++ ) Rail( rail * 2.25f, 0.5f, 5 );
			{
				var it = Breakable( "obj_z02_destructiblebridge_break", Never );
				(it.OnSignal, it.PieceGravity, it.PieceLife) = (MathF.Max( p.Number( "waitTime" ), 0 ), 20, 5);
				break;
			}
			case "DeathEggRobotFloor":
			{
				Solid();
				var it = Breakable( "obj_z04_deatheggrobot_rubble_break", 100 );
				if ( p.Is( "breakableType", "ALWAYS" ) ) (it.OnStep, it.OnSignal) = (0.01f, 0);
				break;
			}
			case "CircuitBreaker" or "Meteorite" or "StainedGlass" or "DeathEggRobotRubble" or "DSurfSpinBreak":
				Solid();
				Breakable( info.Class switch { "CircuitBreaker" => "obj_z02_circuitbreaker_break", "Meteorite" => "obj_z01_meteorite_break", "StainedGlass" => "obj_z03_stainedglass_break", "DSurfSpinBreak" => "obj_surfspin_object", _ => "obj_z04_deatheggrobot_rubble_break" }, 1 ).OnTouch = info.Class is "StainedGlass" or "DSurfSpinBreak";
				// Players hover beside walls too, so running into it is noticed by a space around it.
				if ( info.Class is "StainedGlass" or "DSurfSpinBreak" ) Around( parts.FirstOrDefault().Part, 1.2f );
				break;
			case "SpearTarget" or "AmoebaTarget" or "AmoebaTargetGenerator":
				Ball( p.Number( "radius", 1 ), trigger: false );
				// Amoeba targets grow back.
				Breakable( info.Class == "SpearTarget" ? "obj_speartarget_exp" : "obj_amoebatarget_exp", 1 ).Respawn = info.Class == "SpearTarget" ? 0 : p.Number( "respawnTime" );
				if ( info.Class == "AmoebaTargetGenerator" ) { Loose(); go.AddComponent<GeneratedGimmick>(); }
				else Mover( "" );
				break;
			case "AmoebaBlockGenerator":
			{
				var size = p.Vector( "blockSize", System.Numerics.Vector3.One );
				Block( size );
				Stretch( Size( size ) );
				Loose();
				go.AddComponent<GeneratedGimmick>();
				break;
			}

			case "Thorn":
			{
				var size = p.Vector( "size" );
				Trigger( size.X, 0.6f, size.Y, y: 0.3f );
				go.AddComponent<SpikesGimmick>();
				break;
			}
			case "ThornBall":
				// Smaller than it looks, as in the game's code.
				Ball( 0.7f * p.Number( "collisionRate", 1 ) );
				go.AddComponent<HazardGimmick>();
				if ( !p.Is( "type", "TYPE_NORMAL" ) ) go.AddComponent<BallMotionGimmick>();
				break;
			case "RotateThornBall":
				foreach ( var (part, _) in parts.Where( x => x.Part.Model?.Contains( "thornballrotB" ) == true ) ) Ball( 0.98f, part.Position.X, part.Position.Y, part.Position.Z );
				go.AddComponent<HazardGimmick>();
				go.AddComponent<BallMotionGimmick>();
				break;
			case "ThornCylinder" or "GrindThorn":
				Around( parts.FirstOrDefault().Part, 0 );
				go.AddComponent<HazardGimmick>();
				break;
			case "Bomb":
				Ball( 0.86f );
				go.AddComponent<HazardGimmick>().BlastRadius = p.Number( "explosionRadius", 5 ) * M;
				break;
			case "LaserFence":
				Trigger( 0.4f, p.Number( "laserLength" ), 0.4f, y: p.Number( "laserLength" ) / 2 );
				go.AddComponent<LaserGimmick>();
				break;
			case "GuideLaserFence":
				if ( !p.Flag( "isDamageFence" ) ) break;
				Trigger( p.Number( "laserLength" ), p.Number( "laserHeight" ), 0.2f, y: p.Number( "laserHeight" ) / 2 );
				go.AddComponent<HazardGimmick>();
				break;
			case "DamageSetVolume": Volume(); go.AddComponent<HazardGimmick>(); break;
			case "FallDeadTrigger" or "FallDeadVolume": Volume(); go.AddComponent<FallGimmick>(); break;

			case "SwitchVolume": Volume(); go.AddComponent<SwitchGimmick>(); break;
			case "SwitchUsual" or "WhiteSpaceSwitchUsual" or "SwitchSetLayer":
				Solid();
				Trigger( 1.2f, 0.5f, 1.2f, y: 0.45f );
				go.AddComponent<SwitchGimmick>();
				break;
			case "SpearSwitch" or "WhiteSpaceSpearSwitch":
				Ball( 0.8f, y: 0.9f );
				go.AddComponent<SwitchGimmick>();
				break;
			case "EventCondition": go.AddComponent<EventConditionGimmick>(); break;
			case "BlockObject":
			{
				var at = p.Vector( "collisionOffset" );
				var box = go.AddComponent<BoxCollider>();
				(box.Scale, box.Center, box.Static) = (Size( p.Vector( "size" ) ), Size( at ), true);
				go.AddComponent<BlockGimmick>();
				// Only stops shots and looks, not bodies.
				if ( !p.Is( "action", "ACT_TERRAIN" ) ) box.IsTrigger = true;
				break;
			}
			case "Door" or "BigDoor" or "SmallDoor":
			{
				Solid();
				var at = p.Vector( "openColliderOffsetPos" );
				if ( p.Flag( "isOpenCollider" ) || info.Class != "Door" )
					Trigger( p.Number( "openColliderWidth", 6 ), p.Number( "openColliderHeight", 6 ), p.Number( "openColliderDepth", 6 ), at.X, at.Y, at.Z );
				go.AddComponent<DoorGimmick>().Travel = Vector3.Up * Height();
				break;
			}
			case "DoorSV":
			{
				Solid();
				var at = p.Vector( "openColliderOffsetPos" );
				Trigger( p.Number( "openColliderWidth", 3 ), p.Number( "openColliderHeight", 4 ), p.Number( "openColliderDepth", 30 ), at.X, at.Y, at.Z );
				go.AddComponent<DoorGimmick>().Travel = Vector3.Up * Height() * (p.Flag( "isOpenUp" ) ? 1 : -1);
				break;
			}
			case "PointMarker":
			{
				var at = p.Vector( "passPlane.offset" );
				float height = p.Number( "passPlane.height", 5 );
				Trigger( p.Number( "passPlane.width", 5 ), height, 0.5f, at.X, at.Y, at.Z ); // the offset is that of its middle: 20 m high goes with 10 m up
				go.AddComponent<CheckpointGimmick>();
				break;
			}
			case "GoalRing":
			{
				var size = p.Vector( "collisionSize", new( 3, 3, 3 ) );
				Trigger( size.X, size.Y, size.Z, y: ObjectLooks.GoalHeight );
				go.AddComponent<GoalGimmick>();
				break;
			}

			case "UpReel" or "WhiteSpaceUpReel" or "UpReelRadi":
			{
				bool air = info.Class == "UpReelRadi";
				Ball( p.Number( "radius", 0.8f ), y: -p.Number( "length" ) - ObjectLooks.HandleHeight - (air ? ObjectLooks.AirWire : 0), z: air ? 0 : -ObjectLooks.WireBehind );
				go.AddComponent<UpReelGimmick>();
				break;
			}
			case "Pulley": Ball( 1, y: -PulleyGimmick.Bar ); go.AddComponent<PulleyGimmick>(); break;
			case "Pole":
			{
				var size = p.Vector( "collisionSize", new( 1, 0.6f, 0.4f ) );
				var at = p.Vector( "colloffset" );
				Trigger( size.X * 2, size.Y * 2, size.Z * 2, at.X, at.Y, at.Z );
				go.AddComponent<PoleGimmick>();
				break;
			}
			case "LargePole":
			{
				// As long as its model, and as thick as the other poles.
				Around( parts.FirstOrDefault().Part, 0.8f );
				go.AddComponent<PoleGimmick>();
				break;
			}
			case "SpringPole": Trigger( 0.6f, 0.6f, 2.6f, z: -1.3f ); go.AddComponent<SpringPoleGimmick>(); break;

			default: if ( He2Mount.Find( info.Game )?.Game == He2Game.Frontiers ) Frontiers(); break;
		}
		// Fixed shapes tell nobody what ran into them, and can't go along with what they are fixed to.
		if ( go.GetComponent<BreakableGimmick>( true ).IsValid() || p.Flag( "isConstrain" ) ) Loose();
		// The rest only waits to be called.
		if ( (p.Flag( "isHideUntilEvent" ) || p.Flag( "isWaitAppear" ) || p.Is( "eventDriven", "EVENT_HIDE" )) && !go.GetComponent<StageGimmick>( true ).IsValid() ) go.AddComponent<AppearGimmick>();
	}

	/// <summary>It moves, so its shapes must be able to.</summary>
	void Loose()
	{
		foreach ( var collider in go.GetComponentsInChildren<Collider>( true ) ) collider.Static = false;
	}

	/// <summary>A light the designers put there. Brightness and falloff as those of the stage's own lights.</summary>
	void Lamp()
	{
		var lamp = go.AddComponent<PointLight>();
		const float unit = 1 / (4 * MathF.PI * MathF.PI);
		lamp.LightColor = new Color( p.Number( "colorR" ) * unit, p.Number( "colorG" ) * unit, p.Number( "colorB" ) * unit );
		lamp.Radius = p.Number( "attenuationRadius", 20 ) * M;
		lamp.Attenuation = MathF.Pow( 100 / M, 2 );
		lamp.Shadows = p.Flag( "enableShadow" );
	}

	void Pickup( StageItem item, int amount, string cue, float spin )
	{
		Ball( MathF.Max( StageRules.Of( go ).RingReach / M, p.Number( "collisionRadius" ) ), y: item == StageItem.Ring ? ObjectLooks.RingHeight : 0 );
		var it = go.AddComponent<PickupGimmick>();
		(it.Item, it.Amount, it.Cue, it.Spin) = (item, amount, cue, spin);
	}

	void Mover( string prefix )
	{
		var type = p.Text( prefix + "moveType" );
		bool turns = p.Number( prefix + "rotSpeed" ) != 0 || p.Number( prefix + "rotSpeedEvent" ) != 0;
		if ( type is "" or "MOVE_NONE" or "FIXED" && !turns ) return;
		go.AddComponent<MoverGimmick>().Prefix = prefix;
		foreach ( var collider in go.GetComponentsInChildren<Collider>( true ) ) collider.Static = false;
	}

	void Moving()
	{
		Mover( "" );
		if ( !p.Flag( "isFall" ) ) return;
		go.AddComponent<FallingGimmick>();
		foreach ( var collider in go.GetComponentsInChildren<Collider>( true ) ) collider.Static = false;
	}

	/// <summary>A floor's top is at the object; its handrails are solid too.</summary>
	void Floor( System.Numerics.Vector3 size )
	{
		Block( size, y: -size.Y / 2 );
		foreach ( var (part, holder) in parts.Where( x => x.Part.Name == "Rail" ) ) Shape( holder, part.Model );
		Moving();
	}

	void Gismo()
	{
		var file = files.Gismo( p.Text( "name" ) );
		float w = file.Number( "collision.width" ), h = file.Number( "collision.height" ), d = file.Number( "collision.depth" );
		var at = file.Vector( "collision.shapeOffset" );
		float y = at.Y + (file.Is( "collision.basePoint", "BASE_Y_PLANE" ) ? h / 2 : 0);
		switch ( file.Text( "collision.shape" ) )
		{
			case "SHAPE_MESH": Shape( go, files.Collision( file.Text( "collision.meshName" ) ) ); break;
			case "SHAPE_NONE" or "": break;
			case "SHAPE_CYLINDER":
			{
				var tube = go.AddComponent<HullCollider>();
				(tube.Type, tube.Radius, tube.Height, tube.Center, tube.Static) = (HullCollider.PrimitiveType.Cylinder, w * M / 2, h * M, Size( at.X, y, at.Z ), true);
				break;
			}
			default: Block( new( w, h, d ), at.X, y, at.Z ); break;
		}

		bool hit = file.Is( "reactionDamage.killData.killType", "KILL_TYPE_BREAK" ), touch = file.Is( "reactionEnter.killData.killType", "KILL_TYPE_BREAK" );
		if ( hit || touch )
		{
			var reaction = hit ? "reactionDamage." : "reactionEnter.";
			var it = Breakable( file.Text( reaction + "soundData.cueName" ), 1 );
			it.OnTouch = touch;
			it.PieceLife = file.Number( reaction + "killData.debrisData.lifeTime", 1 );
			it.PieceGravity = file.Number( reaction + "killData.debrisData.gravity", 10 );
			it.PieceImpulse = file.Number( reaction + "killData.debrisData.impulseScale", 0.5f );
		}
		if ( !p.Flag( "isMovable" ) ) return;
		foreach ( var collider in go.GetComponents<Collider>() ) collider.Static = false;
		var body = go.AddComponent<Rigidbody>();
		body.LinearDamping = file.Number( "rigidBody.physicsParam.linearDamping" );
		body.AngularDamping = file.Number( "rigidBody.physicsParam.angularDamping" );
	}

	BreakableGimmick Breakable( string cue, float health )
	{
		var it = go.AddComponent<BreakableGimmick>();
		(it.Pieces, it.Whole, it.Cue, it.Health) = (parts.LastOrDefault().Part?.Model, parts.LastOrDefault().Holder, cue, health);
		it.PieceLife = p.Number( "lifeTime", p.Number( "debrisLifeTime", 1 ) );
		it.PieceGravity = p.Number( "gravity", p.Number( "debrisGravity", 10 ) );
		// The names are in the game's code, by class.
		it.Effects = info.Class switch
		{
			"DestructibleFloorWithPiller" => CanCollapse( p ) ? "ef_w02_scaffold_break01" : "ef_w02_scaffold_break02",
			"DestructibleBridge" => "ef_w02_scaffold_break01",
			"DeathEggRobotFloor" => "ef_ob_deatheggrobofc_explosion01",
			"DeathEggRobotRubble" => "ef_ob_deatheggroborubble_break01",
			"Meteorite" => "ef_ob_meteorite01_break01",
			"StainedGlass" => "ef_ob_stainedglass_break01",
			"DSurfSpinBreak" => "ef_ob_surfspinbox_break01",
			"SpearTarget" => "ef_ob_chaossprobj_break01",
			"AmoebaTarget" or "AmoebaTargetGenerator" => "ef_bo_devildoom_amoebaobj01_exp01",
			_ => null,
		};
		return it;
	}

	/// <summary>Solid the way the game made each part; parts without a shape of their own use the outline of their model.</summary>
	void Solid()
	{
		foreach ( var (part, holder) in parts )
			if ( part.Shape is null ) Shape( holder, part.Collision ?? part.Model );
	}

	void Shape( GameObject on, string model )
	{
		if ( model is null || load( model ) is not { } shape ) return;
		var collider = on.AddComponent<ModelCollider>();
		(collider.Model, collider.Static) = (shape, on.Name != "Leaf");
	}

	/// <summary>A solid box; size and centre in metres.</summary>
	void Block( System.Numerics.Vector3 size, float x = 0, float y = 0, float z = 0 )
	{
		var box = go.AddComponent<BoxCollider>();
		(box.Scale, box.Center, box.Static) = (Size( size ), Size( x, y, z ), true);
	}

	void Trigger( float width, float height, float depth, float x = 0, float y = 0, float z = 0 )
	{
		var box = go.AddComponent<BoxCollider>();
		(box.Scale, box.Center, box.IsTrigger) = (Size( width, height, depth ), Size( x, y, z ), true);
	}

	void Ball( float radius, float x = 0, float y = 0, float z = 0, bool trigger = true )
	{
		var ball = go.AddComponent<SphereCollider>();
		(ball.Radius, ball.Center, ball.IsTrigger) = (radius * M, Size( x, y, z ), trigger);
	}

	/// <summary>A trigger around a model with half of <paramref name="more"/> metres to spare on every side.</summary>
	void Around( LookPart part, float more )
	{
		if ( part?.Model is null || load( part.Model ) is not { } shape ) return;
		var bounds = shape.Bounds.Transform( part.Place );
		var box = go.AddComponent<BoxCollider>();
		(box.Scale, box.Center, box.IsTrigger) = (bounds.Size + more * M, bounds.Center, true);
	}

	/// <summary>A straight rail of the object's own, along the way it faces. Several objects in a row make one long rail.</summary>
	void Rail( float x, float y, float length )
	{
		var rail = new GameObject( go, true, "Rail" );
		var path = rail.AddComponent<StagePath>( false );
		path.Kind = StagePathKind.Grind;
		path.Points = [Size( x, y, -length / 2 ), Size( x, y, length / 2 )];
		path.Ups = [Vector3.Up, Vector3.Up];
		path.Enabled = true;
	}

	/// <summary>Whether a scaffold can be brought down by whoever is on it; others only fall when something of the stage says so.</summary>
	internal static bool CanCollapse( StageParameters p ) => RiddenDown( p ) || p.Flag( "isDestroyableStomping" );
	static bool RiddenDown( StageParameters p ) => p.Is( "destFlag", "RIDE_PLAYER" ) || p.Is( "destFlag", "ALL" );

	/// <summary>Health of what no attack breaks.</summary>
	const float Never = 1e9f;

	/// <summary>Makes the model fill a box around the object; the size in this engine's units.</summary>
	void Stretch( Vector3 size )
	{
		foreach ( var (part, holder) in parts )
		{
			if ( part.Model is not { } path || load( path ) is not { } model ) continue;
			var bounds = model.Bounds;
			holder.LocalScale = new Vector3( size.x / MathF.Max( bounds.Size.x, 1 ), size.y / MathF.Max( bounds.Size.y, 1 ), size.z / MathF.Max( bounds.Size.z, 1 ) );
			holder.LocalPosition = -bounds.Center * holder.LocalScale;
		}
	}

	float Height() => parts.Count > 0 && parts[0].Part.Model is { } path && load( path ) is { } model ? model.Bounds.Size.z : 4 * M;

	/// <summary>Size and middle of a volume in metres, in the game's axes.</summary>
	(System.Numerics.Vector3 Size, System.Numerics.Vector3 Middle) Space( string set )
	{
		float w = p.Number( set + "CollisionWidth" ), h = p.Number( set + "CollisionHeight" ), d = p.Number( set + "CollisionDepth" );
		var at = p.Vector( set + "CollisionOffset" );
		switch ( p.Text( set + "basePoint" ) )
		{
			case "BASE_Z_PLANE": at.Z += d / 2; break;
			case "BASE_X_PLANE": at.X += w / 2; break;
			case "BASE_Y_PLANE": at.Y += h / 2; break;
		}
		return (new( w, h, d ), at);
	}

	/// <summary>The shape volumes share: a box, ball or cylinder around the object, a box that starts at it, or a tube along a path.</summary>
	void Volume()
	{
		var (size, at) = Space( "volume." );
		switch ( p.Text( "volume.ShapeType" ) )
		{
			case "SHAPE_SPHERE": Ball( size.X, at.X, at.Y, at.Z ); break;
			case "SHAPE_CYLINDER" or "SHAPE_CAPSULE":
			{
				var tube = go.AddComponent<HullCollider>();
				(tube.Type, tube.Radius, tube.Height, tube.Center, tube.IsTrigger) = (HullCollider.PrimitiveType.Cylinder, size.X * M, size.Y * M, Size( at ), true);
				break;
			}
			case "SHAPE_PATH": go.AddComponent<PathVolume>(); break;
			default: Trigger( size.X, size.Y, size.Z, at.X, at.Y, at.Z ); break;
		}
	}
}
