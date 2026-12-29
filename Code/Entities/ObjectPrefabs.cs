using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>An object for the spawn menu: which class, how it is called, and where the game uses it.</summary>
/// <param name="Class">The game's class.</param>
/// <param name="Title">Name in the menu: what the English texts of the Sonic games call it, which is often not the class name.</param>
/// <param name="Stage">A stage that has it; the settings used most there become those of the spawned one.</param>
/// <param name="Like">Text the settings must contain, to pick a variant.</param>
/// <param name="Picture">The part its picture in the menu shows, for something too long and thin to be made out as a whole.</param>
sealed record ObjectSpawn( string Class, string Title, string Stage, string Like = null, string Picture = null );

static class ObjectSpawns
{
	public static IEnumerable<ObjectSpawn> Of( He2Game game ) => game switch { He2Game.ShadowGenerations => All(), He2Game.Frontiers => Frontiers(), _ => [] };

	public static IEnumerable<ObjectSpawn> All()
	{
		yield return new( "Ring", "Ring", "w01a11" );
		yield return new( "SuperRing", "Super Ring", "w01a11" );
		yield return new( "ItemBox", "Item Box", "w01a11", "visual=Normal" );
		yield return new( "Balloon", "Balloon", "w20c11", "isHorming=true" ); // the kind a Homing Attack can aim at
		yield return new( "Spring", "Spring", "w01a11", "visual=Normal" );
		yield return new( "Spring", "Floating Spring", "w09a10", "visual=Sky" );
		yield return new( "SpringEgg", "Egg Spring", "w09a10" );
		yield return new( "WideSpring", "Wide Spring", "w01a11" );
		yield return new( "SpringPole", "Spring Pole", "w04a20" );
		yield return new( "TrapSpring", "Trap Spring", "w09a10", "visual=TrapSpring" );
		yield return new( "DashPanel", "Dash Panel", "w01a11", "visual=DashPanel" );
		yield return new( "DashRoller", "Dash Roller", "w04a10" );
		yield return new( "DashRing", "Dash Ring", "w01a11", "visual=DashRing" );
		yield return new( "DashRing", "Rainbow Ring", "w01a11", "visual=RainbowRing" );
		yield return new( "GrindBooster", "Dash Rail", "w01a11", "visual=NORMAL" ); // for the rails players build
		yield return new( "JumpBoard", "Jump Panel", "w01a11" );
		yield return new( "Fan", "Fan", "w09a10" );
		yield return new( "UpReel", "Pulley", "w01a11", Picture: "Handle" );
		yield return new( "NormalFloor", "Small Platform", "w01a11", "sizeType=SIZE_A" );
		yield return new( "NormalFloor", "Large Platform", "w01a11", "sizeType=SIZE_B" );
		yield return new( "ThroughFloor", "One-way Platform", "w04a20" );
		yield return new( "GravityFloor", "Gravity Platform", "w01a11" );
		yield return new( "DestructibleFloorWithPiller", "Scaffold", "w02a20", "type=NORMAL" );
		yield return new( "Gismo", "Wooden Box", "w01a11", "name=w01_brk_woodbox" );
		yield return new( "Gismo", "Steel Container", "w01a11", "name=cmn_obj_ironbox" );
		yield return new( "Gismo", "Barrel", "w02a10", "name=w02_brk_barrel" );
		yield return new( "Meteorite", "Meteorite", "w01a11" );
		yield return new( "Bomb", "Bomb", "w03h11" );
		yield return new( "ThornBall", "Spiked Iron Ball", "w04h11" );
		yield return new( "RotateThornBall", "Spinning Spikes", "w04c12" );
		yield return new( "ThornCylinder", "Spiked Cylinder", "w04a10" );
		yield return new( "Thorn", "Spikes", "w20a10" );
		yield return new( "LaserFence", "Laser Field", "w01a11", "laserLength=8" );
		yield return new( "PointMarker", "Checkpoint", "w01a11", Picture: "Left" );
		yield return new( "GoalRing", "Goal Ring", "w01a11" );
		yield return new( "SwitchUsual", "Switch", "w00r08" );
		yield return new( "Slope", "Ramp", "w20a10" );
		yield return new( "Car", "Car", "w20a10" );
	}

	/// <summary>The same for Sonic Frontiers. Its Action Chain Challenges have a name for most of them.</summary>
	public static IEnumerable<ObjectSpawn> Frontiers()
	{
		yield return new( "Ring", "Ring", "w1r03" );
		yield return new( "SuperRing", "Super Ring", "w1r03" );
		yield return new( "Balloon", "Balloon", "w1r03" );
		yield return new( "Spring", "Spring", "w1r03", "visual=Normal" );
		yield return new( "Spring", "Floating Spring", "w1r03", "visual=Sky" );
		yield return new( "SpringEgg", "Egg Spring", "w3r01" );
		yield return new( "WideSpring", "Wide Spring", "w3r01" );
		yield return new( "SpringPole", "Spring Pole", "w3r01" );
		yield return new( "DashPanel", "Dash Panel", "w1r03" );
		yield return new( "DashRoller", "Dash Roller", "w3r01" );
		yield return new( "DashRing", "Dash Ring", "w1r04", "visual=DashRing" );
		yield return new( "DashRing", "Rainbow Ring", "w1r03", "visual=RainbowRing" );
		yield return new( "JumpBoard", "Jump Panel", "w1r03" );
		yield return new( "JumpSelector", "Dash Selector", "w1r03" );
		yield return new( "Pole", "Horizontal Bar", "w1r03" );
		yield return new( "Fan", "Fan", "w1r04" );
		yield return new( "UpReel", "Pulley", "w1r03", Picture: "Handle" );
		yield return new( "NormalFloor", "Small Platform", "w6d01", "sizeType=SIZE_A" );
		yield return new( "NormalFloor", "Large Platform", "w6d09", "sizeType=SIZE_B" );
		yield return new( "ThroughFloor", "One-way Platform", "w6d05" );
		yield return new( "Gismo", "Wooden Box", "w9d02", "name=w9_brk_woodbox" );
		yield return new( "Gismo", "Steel Container", "w9d03", "name=cmncyb_obj_ironbox" );
		yield return new( "Bomb", "Bomb", "w7d08" );
		yield return new( "ThornBall", "Spiked Iron Ball", "w1r03" );
		yield return new( "RotateThornBall", "Spinning Spikes", "w9d03" );
		yield return new( "ThornCylinder", "Spiked Cylinder", "w1r03" );
		yield return new( "Thorn", "Spikes", "w1r03" );
		yield return new( "LaserFence", "Laser Field", "w1r06" );
		yield return new( "PointMarker", "Checkpoint", "w6d01" );
		yield return new( "SwitchUsual", "Switch", "w1r03" );
		yield return new( "Car", "Car", "w9d02" );
	}
}

public abstract partial class He2Mount
{
	/// <summary>The tools a player builds stages with, see Building.</summary>
	partial void RegisterBuildingTools( MountContext context );

	void RegisterObjectSpawns( MountContext context )
	{
		RegisterBuildingTools( context );
		foreach ( var spawn in ObjectSpawns.Of( Game ) )
		{
			var loader = new ObjectPrefabLoader( spawn );
			loader.Tags.Add( "item" );
			// The menu shows the file's name until it has built the entry, and with the picture at hand it never does.
			context.Add( ResourceType.PrefabFile, $"entities/objects/{spawn.Title.Replace( ' ', '_' )}.prefab", loader );
		}
	}
}

/// <summary>
/// Builds a spawnable object from one of the game's own placements of it, so its speeds and sizes are the usual ones. Ties
/// to other objects of that stage are left out: it works on its own.
/// </summary>
sealed class ObjectPrefabLoader( ObjectSpawn spawn ) : ResourceLoader<He2Mount>
{
	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		var usual = await UsualSettings.Of( host, WishOf( spawn ) ) ?? "";
		var (parameters, parts, files) = await GameTask.RunInThreadAsync( () => Prepare( host, usual ) );
		await GameTask.MainThread();

		// Everything the object shows or stands on, before the scene is built: nothing may be waited for in there.
		var models = new Dictionary<string, Model>();
		var paths = parts.SelectMany( p => new[] { p.Model, p.Collision } ).Append( spawn.Class == "Gismo" ? files.Collision( files.Gismo( new StageParameters( parameters ).Text( "name" ) ).Text( "collision.meshName" ) ) : null );
		foreach ( var path in paths.Where( p => p is not null ).Distinct() )
			if ( host.GetByPath( path ) is { } loader && await loader.GetOrCreate() is Model model ) models[path] = model;
		await GameTask.MainThread();
		// Ready by now, these show at once too, also in the menu's picture.
		foreach ( var part in parts.Where( p => p.Shape is not null ) ) await ShapedModel.Of( part.Model, part.Shape );
		await GameTask.MainThread();

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", spawn.Title ).WithMetadata( "Group", host.Title );
		if ( parts.Count > 0 ) builder.WithMetadata( "PreviewModel", parts[0].Model );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, spawn.Title );
			var info = root.AddComponent<StageObject>();
			(info.Game, info.Class, info.ObjectId, info.Parameters) = (host.Ident, spawn.Class, Guid.NewGuid(), parameters);
			StageObjects.Dress( info, parts, files, path => path is not null && models.TryGetValue( path, out var model ) ? model : null );
			MenuPicture.Arrange( root, spawn.Picture );
			HeldThing.Add( root );
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}

	internal static SettingsWish WishOf( ObjectSpawn spawn ) => new( spawn.Stage, spawn.Class, spawn.Like, Alone );

	/// <summary>Finds the files for its settings. Any thread.</summary>
	(string Parameters, List<LookPart> Parts, ObjectFiles Files) Prepare( He2Mount host, string usual )
	{
		bool frontiers = host.Game == He2Game.Frontiers;
		// w01 for w01a11, in Sonic Frontiers w6 for w6d01.
		var world = spawn.Stage[..(frontiers ? 2 : 3)];
		string[] near = !frontiers ? [$"stage/{world}_common", $"stage/{world}_floor", "stage/ObjectStage", "ObjectCommon"]
			// Its islands and Cyber Space each have their own looks for the same objects, so the other one's are left out.
			: [$"stage/{world}_common", world is "w1" or "w2" or "w3" ? "stage/IslandObject" : "stage/CyberObject", "CommonObject"];
		var archives = near.Select( host.Library.Get ).Where( a => a is not null ).Concat( frontiers ? [] : host.Library.Archives ).ToList();
		PacEntry Find( string name, string extension ) => string.IsNullOrEmpty( name ) ? null : archives.Select( a => a.Find( name, extension ) ).FirstOrDefault( e => e is not null );
		var files = new ObjectFiles( host, name => Find( name, "model" ) is { } entry ? host.Asset( MountPaths.Of( entry, ".vmdl" ) ) : null, Find, world, StageObjects.FloorSizes( host ) );
		return (usual, ObjectLooks.Of( spawn.Class, new StageParameters( usual ), files ), files);
	}

	/// <summary>Settings without links to other objects and without waiting for a signal.</summary>
	static string Alone( string text )
	{
		var kept = text.Split( '\n' ).Where( line => line.Length > 0 && !line.StartsWith( "actions[" ) && !line.StartsWith( "associativeObjects[" ) && !line.Contains( "ventDriven=" )
			&& !line.StartsWith( "isEventOn=" ) && !line.StartsWith( "isHideUntilEvent=" ) && !line.StartsWith( "visibility=" ) && !line.StartsWith( "isVisible=" ) && !line.Contains( "pathName=" )
			&& !line.StartsWith( "targetList" ) && !line.StartsWith( "moveType=" ) );
		return string.Join( '\n', kept.Append( "isVisible=true" ) ) + "\n";
	}
}
