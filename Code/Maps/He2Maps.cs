using System;
using System.Diagnostics;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	partial void RegisterMaps( MountContext context )
	{
		RegisterCollision( context );

		var stages = StageTable.Load( Library );
		var levels = MasterLevel.Load( Library );
		if ( stages is null || levels is null ) return;
		foreach ( var error in stages.Errors ) Log.Warning( $"stage table: {error}" );

		var texts = GameText.Load( Library );
		foreach ( var row in stages.Playable )
		{
			// Challenge and hard runs name the stage whose ground they are played on.
			var dressing = stages.Find( row.ResourceCode ) ?? row;
			context.Add( ResourceType.Scene, $"maps/{row.Name}", new He2StageLoader( row, dressing, levels, StageTitles.Of( row, texts ) ) );
			RegisterStageLight( context, row, levels );
		}
	}
}

/// <summary>A stage of the game as a scene: scenery, collision, light and air, then its objects.</summary>
sealed class He2StageLoader( StageRow row, StageRow dressing, MasterLevel levels, string title ) : SceneLoader<He2Mount>
{
	public override string Title => title;

	StageBuild stage, lit;
	StageScenery scenery;
	StageCollision collision;
	StageLight light;
	StageStart start;
	StageSectorData sectors;
	bool objectsReady;

	/// <summary>The textures made for the stage's light, to give back with its scene.</summary>
	List<Texture> made = new();

	/// <summary>How many built scenes share the light textures of a stage.</summary>
	static readonly Dictionary<string, int> sharing = new();
	bool counted;

	/// <summary>
	/// Reads the stage and loads its models first, then builds the scene in one go: waiting for a model while building would
	/// hang the engine whenever the map itself is loaded with <c>await</c>.
	/// </summary>
	protected override async Task<object> LoadAsync()
	{
		var clock = Stopwatch.StartNew();
		var models = new List<string>();
		stage = await GameTask.RunInThreadAsync( () =>
		{
			var build = StageBuild.Open( Host, row, levels );
			lit = dressing.Name == row.Name ? build : build.As( dressing );
			// Each part is read on its own, so one that can't be read leaves a hole and not an empty map.
			scenery = Read( "scenery", () => new StageScenery( build ) );
			collision = Read( "collision", () => new StageCollision( build ) );
			light = Read( "light", () => new StageLight( lit ) );
			start = Read( "start", () => new StageStart( build, title, light?.Settings ) );
			sectors = Read( "sectors", () => new StageSectorData( build ) );
			models.AddRange( light?.Textures ?? [] );
			models.AddRange( scenery?.Models ?? [] );
			models.AddRange( collision?.Models ?? [] );
			int own = models.Count;
			try { Host.ListStageObjectModels( build, models ); }
			catch ( Exception e ) { Log.Warning( $"{row.Name}: listing the objects' models failed: {e}" ); }
			// Without the list, placing objects would wait for models and hang.
			objectsReady = models.Count > own;
			return build;
		} );
		var read = clock.ElapsedMilliseconds;
		await GameTask.MainThread();
		await stage.Load( models );
		var own = $"{StageLightLoader.PathOf( dressing )}.vtex/";
		made = models.Where( p => p.Contains( own ) ).Distinct().Select( stage.LoadedTexture ).Where( t => t is not null ).ToList();
		var loaded = clock.ElapsedMilliseconds;
		try { return await base.LoadAsync(); }
		finally
		{
			Log.Info( $"{row.Name} ({title}): read in {read} ms, {models.Distinct().Count()} models and textures in {loaded - read} ms, scene in {clock.ElapsedMilliseconds - loaded} ms" );
			(stage, lit, scenery, collision, light, start, sectors) = (null, null, null, null, null, null, null);
		}

		T Read<T>( string name, Func<T> read ) where T : class
		{
			try { return read(); }
			catch ( Exception e )
			{
				Log.Warning( $"{row.Name}: reading the {name} failed: {e}" );
				return null;
			}
		}
	}

	/// <summary>
	/// The engine has let the built scene go (the game ends or the mount is switched off). The light fields and cubes made
	/// for the stage are used by nothing but such scenes, so they are given back unless one still shows them; loading the
	/// stage again makes them anew. Models and materials stay: others may hold them.
	/// </summary>
	protected override void OnSceneUnloaded()
	{
		if ( !counted ) return;
		counted = false;
		if ( --sharing[dressing.Name] > 0 ) return;
		var used = new HashSet<Texture>();
		foreach ( var scene in LiveScenes )
		{
			used.UnionWith( scene.GetAllComponents<EnvmapProbe>().Select( p => p.Texture ) );
			used.UnionWith( scene.GetAllComponents<IndirectLightVolume>().SelectMany( v => new[] { v.IrradianceTexture, v.DistanceTexture, v.RelocationTexture } ) );
		}
		foreach ( var texture in made )
			if ( texture.IsValid() && !used.Contains( texture ) ) texture.Dispose();
		made = new();
	}

	protected override void BuildScene()
	{
		stage.Root = new GameObject( true, row.Name );
		lit.Root = stage.Root;
		if ( !counted )
		{
			counted = true;
			sharing[dressing.Name] = sharing.GetValueOrDefault( dressing.Name ) + 1;
		}
		stage.Root.Scene.NavMesh.DeferGeneration = true;
		stage.Root.AddComponent<StageNavigation>();
		Part( "scenery", () => scenery?.Place() );
		Part( "collision", () => collision?.Place() );
		Part( "light", () => light?.Place() );
		Part( "light culling", () => stage.Root.AddComponent<StageFieldCulling>() );
		Part( "start", () => start?.Place( dressing.Name ) );
		if ( objectsReady ) Part( "objects", () => Host.PlaceStageObjects( stage ) );
		Part( "cameras", () => StageCameras.Place( stage ) );
		Part( "music", PlaceMusic );
		Part( "sectors", () => sectors?.Place( stage.Root ) );
		// Last: it looks for ground among everything placed.
		Part( "spawn point", () => StageSpawn.Place( stage.Root ) );

		// One broken part leaves a hole, not an empty map.
		void Part( string name, Action build )
		{
			try { build(); }
			catch ( Exception e ) { Log.Warning( $"{row.Name}: building the {name} failed: {e}" ); }
		}
	}

	void PlaceMusic()
	{
		if ( He2Music.StageCue( Host, row ) is not { } cue ) return;
		var music = stage.Root.AddComponent<StageMusic>();
		music.Game = Host.Ident;
		music.Cue = cue;
	}
}
