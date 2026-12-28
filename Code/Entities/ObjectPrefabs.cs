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
	public static IEnumerable<ObjectSpawn> All()
	{
		yield return new( "Ring", "Ring", "w01a11" );
		yield return new( "SuperRing", "Super Ring", "w01a11" );
		yield return new( "ItemBox", "Item Box", "w01a11", "visual=Normal" );
		yield return new( "Balloon", "Balloon", "w20c11" );
		yield return new( "Spring", "Spring", "w01a11", "visual=Normal" );
		yield return new( "Spring", "Floating Spring", "w09a10", "visual=Sky" );
		yield return new( "SpringEgg", "Egg Spring", "w09a10" );
		yield return new( "WideSpring", "Wide Spring", "w01a11" );
		yield return new( "SpringPole", "Spring Pole", "w04a20" );
		yield return new( "DashPanel", "Dash Panel", "w01a11", "visual=DashPanel" );
		yield return new( "DashRoller", "Dash Roller", "w04a10" );
		yield return new( "DashRing", "Dash Ring", "w01a11", "visual=DashRing" );
		yield return new( "DashRing", "Rainbow Ring", "w01a11", "visual=RainbowRing" );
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
}

public abstract partial class He2Mount
{
	void RegisterObjectSpawns( MountContext context )
	{
		foreach ( var spawn in ObjectSpawns.All() )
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
		var (parameters, parts, files) = await GameTask.RunInThreadAsync( () => Prepare( host ) );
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
			(info.Class, info.ObjectId, info.Parameters) = (spawn.Class, Guid.NewGuid(), parameters);
			StageObjects.Dress( info, parts, files, path => path is not null && models.TryGetValue( path, out var model ) ? model : null );
			MenuPicture.Arrange( root, spawn.Picture );
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}

	/// <summary>Finds the usual settings and the files. Any thread.</summary>
	(string Parameters, List<LookPart> Parts, ObjectFiles Files) Prepare( He2Mount host )
	{
		var layers = host.Library.Get( $"gedit/{spawn.Stage}_gedit" )?.OfExtension( "gedit" ).ToList() ?? new();
		var set = ObjectWorldSet.Read( layers, SxsgTemplates.Get(), ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) );
		var usual = set.Objects().Where( o => o.Type == spawn.Class && o.Parameters is not null ).Select( o => StageParameters.Write( o.Parameters ) )
			.Where( t => spawn.Like is null || ("\n" + t).Contains( "\n" + spawn.Like ) )
			.Select( Alone ).GroupBy( t => t ).OrderByDescending( g => g.Count() ).FirstOrDefault()?.Key ?? "";

		var world = spawn.Stage[..3];
		var archives = new[] { $"stage/{world}_common", $"stage/{world}_floor", "stage/ObjectStage", "ObjectCommon" }.Select( host.Library.Get ).Where( a => a is not null )
			.Concat( host.Library.Archives ).ToList();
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
