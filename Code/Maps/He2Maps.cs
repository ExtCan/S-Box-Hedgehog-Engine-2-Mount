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

		var texts = GameText.Load( this );
		foreach ( var row in stages.Playable )
		{
			if ( !StageBuild.Compose( this, row, levels ).Exists ) continue;
			// Challenge and hard runs name the stage whose ground they are played on.
			var dressing = stages.Find( row.ResourceCode ) ?? row;
			context.Add( ResourceType.Scene, $"maps/{row.Name}", new He2StageLoader( row, dressing, levels, Game == He2Game.Frontiers ? StageTitles.OfFrontiers( row, dressing, texts ) : StageTitles.Of( row, texts ) ) );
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
	string tune;
	bool objectsReady;

	/// <summary>The stage's settings, which more than its light needs.</summary>
	RflObject Settings => light?.Settings ?? StageLight.SettingsOf( lit );

	/// <summary>The textures made for the stage's light, to give back with its scene.</summary>
	List<Texture> made = new();

	/// <summary>How many built scenes share the light textures of a stage of a game.</summary>
	static readonly Dictionary<string, int> sharing = new();
	string Shared => $"{Host.Ident}/{dressing.Name}";
	bool counted;

	/// <summary>
	/// Reads the stage and loads its models first, then builds the scene in one go: waiting for a model while building would
	/// hang the engine whenever the map itself is loaded with <c>await</c>.
	/// </summary>
	protected override async Task<object> LoadAsync()
	{
		var clock = Stopwatch.StartNew();
		var models = new List<string>();
		StageSteps.Begin( row.Name, "reading", first: true );
		stage = await GameTask.RunInThreadAsync( async () =>
		{
			var build = StageBuild.Open( Host, row, levels );
			lit = dressing.Name == row.Name ? build : build.As( dressing );
			// Each part is read on its own, so one that can't be read leaves a hole and not an empty map, and whoever waits for a
			// worker gets a turn between two of them: for an island all of it takes seconds.
			await GameTask.Yield();
			// An island is too large for models that stay for good: it makes its own as one comes near them.
			if ( !StreamedScenery.IsIsland( row ) ) scenery = Read( "scenery", () => new StageScenery( build ) );
			await GameTask.Yield();
			collision = Read( "collision", () => new StageCollision( build ) );
			await GameTask.Yield();
			light = Read( "light", () => new StageLight( lit ) );
			await GameTask.Yield();
			start = Read( "start", () => new StageStart( build, title, Settings ) );
			sectors = Read( "sectors", () => new StageSectorData( build ) );
			tune = Read( "music", () => MusicFile( build ) );
			await GameTask.Yield();
			models.AddRange( light?.Textures ?? [] );
			models.AddRange( scenery?.Models ?? [] );
			models.AddRange( collision?.Models ?? [] );
			// Without the list, placing objects would wait for models and hang. An empty list is fine: some stages have only starts
			// and cameras.
			objectsReady = false;
			if ( StageSteps.LeavesOut( "objects" ) ) return build;
			try
			{
				Host.ListStageObjectModels( build, models );
				objectsReady = true;
			}
			catch ( Exception e ) { Log.Warning( $"{row.Name}: listing the objects' models failed: {e}" ); }
			return build;
		} );
		var read = clock.ElapsedMilliseconds;
		await GameTask.MainThread();
		StageSteps.Begin( row.Name, "loading models and textures" );
		await stage.Load( models );
		var own = $"{StageLightLoader.PathOf( dressing )}.vtex/";
		made = models.Where( p => p.Contains( own ) ).Distinct().Select( stage.LoadedTexture ).Where( t => t is not null ).ToList();
		var loaded = clock.ElapsedMilliseconds;
		try { return await base.LoadAsync(); }
		finally
		{
			Log.Info( $"{row.Name} ({title}): read in {read} ms, {models.Distinct().Count()} models and textures in {loaded - read} ms, scene in {clock.ElapsedMilliseconds - loaded} ms" );
			(stage, lit, scenery, collision, light, start, sectors, tune) = (null, null, null, null, null, null, null, null);
		}

		T Read<T>( string name, Func<T> read ) where T : class
		{
			if ( StageSteps.LeavesOut( name ) ) return null;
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
		if ( --sharing[Shared] > 0 ) return;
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
			sharing[Shared] = sharing.GetValueOrDefault( Shared ) + 1;
		}
		stage.Root.Scene.NavMesh.DeferGeneration = true;
		stage.Root.AddComponent<StageNavigation>();
		Part( "scenery", () => scenery?.Place() );
		Part( "streamed scenery", () => StreamedScenery.Place( stage ) );
		Part( "ground look", () => He2Ground.Place( stage, Settings ) );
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
		Part( "sleeping objects", () => StageClock.Rest( stage.Root ) );

		// One broken part leaves a hole, not an empty map.
		void Part( string name, Action build )
		{
			if ( StageSteps.LeavesOut( name ) ) return;
			StageSteps.Begin( row.Name, $"placing the {name}" );
			try { build(); }
			catch ( Exception e ) { Log.Warning( $"{row.Name}: building the {name} failed: {e}" ); }
		}
	}

	void PlaceMusic()
	{
		// The modes of Sonic Frontiers have cues of their own; otherwise a stage's cue has the stage's name.
		var names = new[]
		{
			row.HasAttr( "lastboss" ) ? "bgm_lastboss" : row.HasAttr( "hacking" ) ? "bgm_hacking" : null,
			row.HasAttr( "minigame" ) ? "bgm_fishing" : null,
			row.HasAttr( "mastertrial" ) ? $"bgm_kodamaexpert_{row.Name}" : null,
		};
		var cue = names.FirstOrDefault( n => n is not null && He2Audio.Find( Host, n ).IsValid ) ?? He2Music.StageCue( Host, row ) ?? tune;
		if ( cue is null ) return;
		var music = stage.Root.AddComponent<StageMusic>();
		music.Game = Host.Ident;
		music.Cue = cue;
	}

	/// <summary>
	/// The music an island of Sonic Frontiers begins with: the first in its list of what plays when. The first island's cues
	/// don't have its name.
	/// </summary>
	static string MusicFile( StageBuild stage ) => stage.Find( $"{stage.Row.ResourceCode}_bgm", "rfl" ) is { } file
		&& RflFile.Read( file, stage.Host.Templates ).Root.GetArray( "changeBgmInfo" ).FirstOrDefault() is RflObject first ? first.GetString( "cueName" ) : null;
}
