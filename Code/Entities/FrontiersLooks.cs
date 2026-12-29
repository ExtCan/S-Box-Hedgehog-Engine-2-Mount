using System;

namespace HedgehogEngine2;

// What only Sonic Frontiers has, and how it looks.
static partial class ObjectLooks
{
	static void Frontiers( string type, StageParameters p, ObjectFiles files, Func<string, float, float, float, string, LookPart> add )
	{
		string common = files.IsIsland ? "cmnisl_obj_" : "cmn_obj_";
		LookPart Add( string name, float x = 0, float y = 0, float z = 0, string part = null ) => add( name, x, y, z, part );

		switch ( type )
		{
			case "AirFloor" or "AirFloorNoID":
				Add( p.Text( "modelType" ) switch
				{
					"MODEL_AMY" => "isl_obj_airfloor_amy", "MODEL_KNUCKLES" => "isl_obj_airfloor_knuckles", "MODEL_TAILS" => "isl_obj_airfloor_tails", "MODEL_AMY_TIMESTOP" => "cmnisl_obj_amyfloor", _ => "isl_obj_airfloor",
				} + "ABC"[Choice( p.Text( "size" ), "SMALL", "MIDDLE", "LARGE" )] );
				break;
			case "AirCube":
			{
				var (cube, size, count) = Cube( p, files );
				var model = cube.Text( "basicParam.modelName" );
				// A row is the same block several times over, so that all of them share one model.
				for ( int x = 0; x < count.X; x++ )
					for ( int y = 0; y < count.Y; y++ )
						for ( int z = 0; z < count.Z; z++ )
							Add( model, x * size.X, y * size.Y, z * size.Z );
				break;
			}
			case "NormalFloorL": Add( $"w6_obj_floorL0{Choice( p.Text( "sizeType" ), "SizeType_5x15", "SizeType_5x25", "SizeType_10x30", "SizeType_10x50" ) + 1}" ); break;
			case "FloatIsland": Add( "w1_obj_floatisland" + "ABC"[Choice( p.Text( "size" ), "SMALL", "MIDDLE", "LARGE" )] ); break;

			case "SpringClassic": if ( p.Flag( "isVisible" ) ) Add( $"{common}springC_{(p.Is( "visual", "Yellow" ) ? "yellow" : "red")}" ); break;
			// Its two ends; the line between them is made along its path.
			case "ElectricLine":
				Add( "cmnisl_obj_electricline02", part: "Head" );
				Add( "cmnisl_obj_electricline02", part: "Tail" );
				break;
			case "ExDashRing": Add( "cmnisl_obj_exdashring" ); break;
			case "TwoWayGrindBooster": Add( "cmnisl_obj_twowaygrindbooster" ); break;
			case "BoardingJumpBoard":
			{
				var size = p.Is( "size", "SIZE_S" ) || !p.Has( "size" ) ? 'S' : p.Is( "size", "SIZE_L" ) ? 'L' : 'M';
				var own = "w9_obj_boardingjumpboard_" + char.ToLowerInvariant( size );
				// Like the other ramps, see there.
				Add( files.Model( own ) is null ? "cmn_obj_boardingjumpboard_" + size : own, z: size switch { 'S' => 0.78f, 'L' => 2.604f, _ => 1.2f } ).Turn = ObjectLooks.About;
				break;
			}

			case "RedRing": Add( p.Is( "modelType", "TRANSLUCENT" ) ? "cmn_obj_redring_hide" : "cmn_obj_redring" ); break;
			case "FishCoin": Add( "isl_obj_fishcoin" ); break;
			case "MusicMemory": Add( "cmnisl_obj_musicmemory" ); break;
			case "NitroBottle": Add( "cmncyb_obj_nitrobottle" ); break;
			case "SequenceItem": Add( "isl_obj_" + Token( files.World ) ); break;
			case "PortalBit": Add( "isl_obj_portalbit" + (files.World is "w2" or "w3" ? "_" + files.World : "01") ); break;

			case "Portal":
			{
				var land = files.World is "w2" or "w3" ? "_" + files.World : "";
				Add( "isl_obj_portal" + land );
				Add( "isl_obj_portal_decal" + land );
				break;
			}
			// Four layers of one tangle.
			case "PortalGate":
				for ( int i = 1; i <= 4; i++ ) Add( $"cmncyb_obj_portalgate{i}" );
				break;
			// The same mark with a letter on it, S to D, is for those who have a rank there.
			case "ActionChain": Add( "cmnisl_obj_actionchain_start" ); break;
		}
	}

	/// <summary>What the friend of an island remembers by: Amy's hearts, Knuckles' medals, Tails' wrenches. The first world is Amy's.</summary>
	public static string Token( string world ) => world switch { "w2" => "medal", "w3" => "spanner", _ => "heart" };

	/// <summary>
	/// A floating block: the settings file of the prop it is, its size in metres (X, Y, Z), and how many of them stand side by
	/// side. A row grows from the place of its first block to the left, up and forward; every block stands on its place.
	/// </summary>
	public static (StageParameters File, System.Numerics.Vector3 Size, System.Numerics.Vector3 Count) Cube( StageParameters p, ObjectFiles files )
	{
		var file = files.Gismo( p.Text( "type" ) switch
		{
			"CubeB" => "cmnisl_gismo_aircubeB", "CubeC" => "cmnisl_gismo_aircubeC", "CubeD" => "cmnisl_brk_nonbreakable", "CubeA3x3" => "cmnisl_gismo_aircubeA3x3", "CubeA4x4" => "cmnisl_gismo_aircubeA4x4", _ => "cmnisl_gismo_aircubeA",
		} );
		int Along( string axis ) => Math.Max( 1, p.Whole( axis, 1 ) );
		return (file, new( file.Number( "collision.width" ), file.Number( "collision.height" ), file.Number( "collision.depth" ) ), new( Along( "numX" ), Along( "numY" ), Along( "numZ" ) ));
	}
}
