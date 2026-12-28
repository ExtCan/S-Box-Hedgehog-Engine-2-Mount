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

		var texts = GameText.Load( Library );
		foreach ( var row in stages.Playable )
		{
			context.Add( ResourceType.Scene, $"maps/{row.Name}", new He2StageLoader( row, levels, StageTitles.Of( row, texts ) ) );
			RegisterStageLight( context, row, levels );
		}
	}
}

/// <summary>A stage of the game as a scene: scenery, collision, light and air, then its objects.</summary>
sealed class He2StageLoader( StageRow row, MasterLevel levels, string title ) : SceneLoader<He2Mount>
{
	public override string Title => title;

	StageBuild stage;
	StageScenery scenery;
	StageCollision collision;
	StageLight light;
	StageStart start;
	bool objectsReady;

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
			scenery = new StageScenery( build );
			collision = new StageCollision( build );
			light = new StageLight( build );
			start = new StageStart( build, title, light.Settings );
			models.AddRange( light.Textures );
			models.AddRange( scenery.Models );
			models.AddRange( collision.Models );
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
		var loaded = clock.ElapsedMilliseconds;
		try { return await base.LoadAsync(); }
		finally
		{
			Log.Info( $"{row.Name} ({title}): read in {read} ms, {models.Distinct().Count()} models and textures in {loaded - read} ms, scene in {clock.ElapsedMilliseconds - loaded} ms" );
			(stage, scenery, collision, light, start) = (null, null, null, null, null);
		}
	}

	protected override void BuildScene()
	{
		stage.Root = new GameObject( true, row.Name );
		stage.Root.Scene.NavMesh.DeferGeneration = true;
		stage.Root.AddComponent<StageNavigation>();
		Part( "scenery", scenery.Place );
		Part( "collision", collision.Place );
		Part( "light", light.Place );
		Part( "start", start.Place );
		if ( objectsReady ) Part( "objects", () => Host.PlaceStageObjects( stage ) );
		Part( "cameras", () => StageCameras.Place( stage ) );
		Part( "music", PlaceMusic );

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
