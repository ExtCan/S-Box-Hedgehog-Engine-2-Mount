using System;
using HedgehogEngine2.Formats.AnimGraph;
using Sandbox.Mounting;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	/// <summary>
	/// The bodies the game has for its playable characters: prefab, title, model, and whose moves he makes where his own files
	/// have none. The menu shows the prefab's file name until it has built it, so that has to tell him from the one who only
	/// stands about.
	/// </summary>
	IEnumerable<(string Name, string Title, string Model, string Moves)> Playable() => Game == He2Game.Frontiers ?
	[
		("play_as_sonic", "Sonic", "character/sonic/chr_sonic", ""),
		("play_as_amy", "Amy", "character/amyP/chr_amyP", ""),
		("play_as_knuckles", "Knuckles", "character/knucklesP/chr_knucklesP", ""),
		("play_as_tails", "Tails", "character/tailsP/chr_tailsP", ""),
	] : Game != He2Game.ShadowGenerations ? [] :
	[
		("play_as_shadow", "Shadow", "character/shadow/chr_shadow", ""),
		("play_as_movie_shadow", "Movie Shadow", "dlc/dlcmov/character/movshadow/chr_movshadow", ""),
		// He has a body, a ball and quills of his own, but only three clips: his limbs are Shadow's, bone for bone.
		("play_as_terios", "Terios", "dlc/dlcddx/dlc_terios/chr_terios", "chr_shadow"),
	];

	partial void RegisterCharacters( MountContext context )
	{
		foreach ( var (name, title, model, moves) in Playable() )
		{
			int cut = model.LastIndexOf( '/' );
			if ( Library.Get( model[..cut] )?.Find( model[(cut + 1)..], "model" ) is null ) continue;
			var loader = new CharacterPrefabLoader( title, model, moves );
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
sealed class CharacterPrefabLoader( string title, string character, string moves ) : ResourceLoader<He2Mount>
{
	/// <summary>Effects of moves he can't do here; reading them all ahead would only cost memory.</summary>
	static readonly string[] elsewhere = ["dsurf", "dwing", "dameba", "dblow", "dslash", "skill", "rush", "boarding", "encircle", "parry", "waterf", "diveflame", "skier", "w09", "w1_"];

	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		var path = character + ".vmdl";
		// What he turns into is loaded with him: later there is no time to wait.
		var kit = CharacterKit.Of( host.Ident, character );
		await NpcFiles.Preload( host, new[] { path, (kit.Ball?.Model ?? character + "spin") + ".vmdl" }.Where( p => host.GetByPath( host.Asset( p ) ) is not null ) );
		if ( NpcFiles.Loaded( host, path ) is not { } model ) return null;
		int cut = character.LastIndexOf( '/' );
		var home = host.Library.Get( character[..cut] );
		var machine = moves.Length > 0 ? moves : character[(cut + 1)..];
		var names = new[] { machine, kit.Ball?.Machine ?? machine + "_spin" }.Select( m => NpcFiles.Effects( host, home, m ) ).Where( f => f is not null )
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
		(motion.Renderer, motion.StartWith, motion.Machine, motion.Skeleton) = (renderer, "STAND", moves, moves);

		var solid = root.AddComponent<CapsuleCollider>();
		(solid.Radius, solid.Start, solid.End) = (0.3f * M, Vector3.Up * 0.3f * M, Vector3.Up * 0.9f * M);
		var mass = root.AddComponent<Rigidbody>();
		mass.EnableImpactDamage = false;
		mass.Locking = new PhysicsLock { Pitch = true, Roll = true };

		var stand = root.AddComponent<CharacterStand>();
		(stand.Title, stand.Game, stand.Character, stand.Moves) = (title, host.Ident, character, moves);
		MenuPicture.Arrange( root, renderer );
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
