using System;

namespace HedgehogEngine2;

// What only Sonic Frontiers has, and what it does.
sealed partial class StageBehaviours
{
	void Frontiers()
	{
		switch ( info.Class )
		{
			case "AirFloor" or "AirFloorNoID":
				Solid();
				Mover( "" );
				if ( !p.Flag( "isFall" ) && !p.Flag( "isPlayMovingSE" ) && !p.Is( "eventDriven", "EVENT_HIDE" ) ) break;
				Loose();
				go.AddComponent<AirFloorGimmick>();
				break;
			case "AirCube":
			{
				var (_, size, count) = ObjectLooks.Cube( p, files );
				// One box for the whole row.
				Block( size * count, (count.X - 1) * size.X / 2, count.Y * size.Y / 2, (count.Z - 1) * size.Z / 2 );
				if ( p.Flag( "movable" ) ) Loose();
				break;
			}
			case "NormalFloorL" or "FloatIsland": Solid(); break;

			case "SpringClassic": Ball( 0.7f ); go.AddComponent<SpringGimmick>(); break;
			case "ExDashRing":
			{
				float across = 2 * p.Number( "passPlane.radius", 5 );
				var (s, at) = (p.Vector( "collisionScale", System.Numerics.Vector3.One ), p.Vector( "passPlane.offset" ));
				Trigger( across * s.X, across * s.Y, 1 * s.Z, at.X, at.Y, at.Z );
				go.AddComponent<DashGimmick>();
				break;
			}
			case "ElectricLine": go.AddComponent<PowerLineGimmick>().Piece = files.Model( "cmnisl_obj_electricline01" ); break;
			case "TwoWayGrindBooster": Trigger( 1, 1, 1.5f, y: 0.5f ); go.AddComponent<GrindBoosterGimmick>(); break;
			case "BoardingJumpBoard":
				Solid();
				Around( parts.FirstOrDefault().Part, 4 );
				go.AddComponent<JumpBoardGimmick>();
				break;

			case "RedRing": Treasure( "obj_redring", "ef_ob_redstarring_get01" ); Mover( "pathMovement." ); break;
			case "FishCoin": Treasure( "obj_minigame_coin", "ef_ob_fishcoin_get01", "ef_ob_fishcoin01" ); break;
			case "NitroBottle":
				Treasure( "sys_upd_cyber_nitrobottle_get", "ef_ob_nitrobottle_get01" );
				if ( p.Number( "respawnTime" ) > 0 ) go.AddComponent<RefillGimmick>();
				break;
			case "MusicMemory": Treasure( "obj_isl_obj_get", "ef_ob_musicmemory_get01", "ef_ob_musicmemory_standby01" ); break;
			case "SequenceItem":
			{
				var token = ObjectLooks.Token( files.World );
				Treasure( "obj_isl_obj_get", $"ef_ob_{token}_get01", $"ef_ob_{token}_seed01" );
				break;
			}
			case "PortalBit":
			{
				int land = files.World switch { "w2" => 2, "w3" => 3, _ => 1 };
				Treasure( "obj_portal_bit", $"ef_ob_portalbit_get{land:00}", $"ef_ob_portalbit_standby{land:00}" );
				break;
			}

			case "Portal": Solid(); Glow( "ef_ob_portal_sphere_normal_b" ); break;
			case "PortalGate":
				if ( p.Flag( "isGoal" ) )
				{
					Ball( 1.5f );
					go.AddComponent<GoalGimmick>();
				}
				Glow( "ef_ob_portalgate_def01", "obj_portalgate" );
				break;
			case "GoalTrigger": Volume(); go.AddComponent<GoalGimmick>(); break;
			case "ActionChain":
				Trigger( 3, 4, 3, y: 1 );
				go.AddComponent<ActionChainGimmick>();
				Glow( "ef_ob_chainbooster_info01", "obj_actionchain_pin" );
				break;

			case "FlaggedSwitchVolume": Volume(); go.AddComponent<SwitchGimmick>(); break;
			case "FallReturnVolume": Volume(); go.AddComponent<ReturnGimmick>(); break;
		}
	}

	/// <summary>Something to find: its sound and effect when it is taken, and the effect that shows where it is.</summary>
	void Treasure( string cue, string taken, string waiting = null )
	{
		Pickup( StageItem.Other, 1, cue, 90 );
		go.GetComponent<PickupGimmick>().Effects = taken;
		if ( waiting is not null ) Glow( waiting );
	}

	void Glow( string effect, string hum = null )
	{
		var it = go.AddComponent<GlowGimmick>();
		(it.Effects, it.Hum) = (effect, hum);
	}
}
