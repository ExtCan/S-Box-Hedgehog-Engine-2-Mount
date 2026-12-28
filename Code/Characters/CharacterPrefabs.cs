using System;
using HedgehogEngine2.Formats.AnimGraph;
using Sandbox.Mounting;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	/// <summary>
	/// The bodies the game has for its playable character: prefab, title, model. The menu shows the prefab's file name until it
	/// has built it, so that has to tell him from the Shadow who only stands about.
	/// </summary>
	static readonly (string Name, string Title, string Model)[] playable =
	[
		("play_as_shadow", "Shadow", "character/shadow/chr_shadow"),
		("play_as_movie_shadow", "Movie Shadow", "dlc/dlcmov/character/movshadow/chr_movshadow"),
	];

	partial void RegisterCharacters( MountContext context )
	{
		if ( Ident != "shadowgenerations" ) return;
		foreach ( var (name, title, model) in playable )
		{
			int cut = model.LastIndexOf( '/' );
			if ( Library.Get( model[..cut] )?.Find( model[(cut + 1)..], "model" ) is null ) continue;
			var loader = new CharacterPrefabLoader( title, model );
			// The spawn menu lists what a mount has by these tags: npc, weapon or item. Any other tag and nobody finds him.
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/characters/{name}.prefab", loader );
		}
	}

	partial void ShutdownCharacters()
	{
		PlayableCharacter.Forget();
		StageSurfaces.Forget();
	}
}

/// <summary>Builds a character to stand in the world and be played.</summary>
sealed class CharacterPrefabLoader( string title, string character ) : ResourceLoader<He2Mount>
{
	/// <summary>Effects of moves he can't do here; reading them all ahead would only cost memory.</summary>
	static readonly string[] elsewhere = ["dsurf", "dwing", "dameba", "dblow", "dslash", "skill", "rush", "boarding", "climb", "encircle", "parry", "waterf", "diveflame", "skier", "w09", "w1_"];

	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		var path = character + ".vmdl";
		// What he turns into is loaded with him: later there is no time to wait.
		await NpcFiles.Preload( host, new[] { path, character + "spin.vmdl" }.Where( p => host.GetByPath( host.Asset( p ) ) is not null ) );
		if ( NpcFiles.Loaded( host, path ) is not { } model ) return null;
		int cut = character.LastIndexOf( '/' );
		var home = host.Library.Get( character[..cut] );
		var names = new[] { character[(cut + 1)..], character[(cut + 1)..] + "_spin" }.Select( m => NpcFiles.Effects( host, home, m ) ).Where( f => f is not null )
			.SelectMany( f => f.EmitterSets ).SelectMany( s => s.Emitters ).Select( e => e.EffectName ).Concat( ["ef_sd_cspear01", "ef_sd_cspear01_shot01", "ef_sd_cspear01_hit01", "ef_pl_hit01_atk01"] )
			.Where( n => !string.IsNullOrEmpty( n ) && !elsewhere.Any( n.Contains ) && He2Effects.Exists( host, home, n ) ).Distinct().ToArray();
		try { await He2Effects.Preload( host, home, names ); }
		catch ( Exception e ) { Log.Warning( $"{title}: his effects can't be read ahead: {e.Message}" ); }
		await GameTask.MainThread();

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", $"Play as {title}" ).WithMetadata( "Group", "Playable Characters" )
			.WithMetadata( "PreviewModel", model.Name );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			Build( host, model );
		}
		return prefab = builder.Create();
	}

	void Build( He2Mount host, Model model )
	{
		const float M = He2Space.Scale;
		var root = new GameObject( true, title );
		root.Tags.Add( "npc" );
		root.NetworkMode = NetworkMode.Object;

		var shown = new GameObject( root, true, "model" );
		var renderer = shown.AddComponent<SkinnedModelRenderer>();
		(renderer.Model, renderer.UseAnimGraph) = (model, false);
		var motion = shown.AddComponent<HedgehogAnimator>();
		(motion.Renderer, motion.StartWith) = (renderer, "STAND");

		var solid = root.AddComponent<CapsuleCollider>();
		(solid.Radius, solid.Start, solid.End) = (0.3f * M, Vector3.Up * 0.3f * M, Vector3.Up * 0.9f * M);
		var mass = root.AddComponent<Rigidbody>();
		mass.EnableImpactDamage = false;
		mass.Locking = new PhysicsLock { Pitch = true, Roll = true };

		var stand = root.AddComponent<CharacterStand>();
		(stand.Title, stand.Game, stand.Character) = (title, host.Ident, character);
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
