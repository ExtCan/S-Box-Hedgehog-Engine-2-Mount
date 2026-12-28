using System;
using HedgehogEngine2.Formats;
using Sandbox.Mounting;
using Sandbox.Npcs.Layers;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	partial void RegisterNpcs( MountContext context )
	{
		if ( Ident != "shadowgenerations" ) return;
		foreach ( var kind in NpcCatalogue.All )
		{
			if ( Library.Get( kind.Archive )?.Find( kind.Model, "model" ) is null ) continue;
			var loader = new NpcPrefabLoader( kind );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{kind.Name}.prefab", loader );
		}
	}

	partial void ShutdownNpcs()
	{
		NpcCatalogue.Clear();
		FriendlyCharacter.Clear();
		NpcFiles.Clear();
	}
}

/// <summary>Builds one NPC for the spawn menu, with the settings the game's stages use most for its kind.</summary>
sealed class NpcPrefabLoader( NpcKind kind ) : ResourceLoader<He2Mount>
{
	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		var settings = await GameTask.RunInThreadAsync( () => Usual( host ) );
		await GameTask.MainThread();
		var path = $"{kind.Archive}/{kind.Model}.vmdl";
		await NpcFiles.Preload( host, kind.Extra.Prepend( path ).Append( kind.Weapon ).Concat( kind.Type.IsAssignableTo( typeof( HedgehogEnemy ) ) ? EnemyPieces.Models( host ) : [] ).Where( p => p is not null ) );
		if ( NpcFiles.Loaded( host, path ) is not { } model ) return null;
		// An explosion that has to be read first comes too late.
		var home = host.Library.Get( kind.Archive );
		try { await He2Effects.Preload( host, home, [.. home.OfExtension( "cemt" ).Select( e => e.Name ).Where( n => n.StartsWith( $"ef_en_{kind.Short}_", StringComparison.OrdinalIgnoreCase ) )] ); }
		catch ( Exception e ) { Log.Warning( $"{kind.Name}: its effects can't be read ahead: {e.Message}" ); }
		await GameTask.MainThread();

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", kind.Group )
			.WithMetadata( "PreviewModel", model.Name ).WithMetadata( "PreviewSequence", kind.Idle );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			Build( host, kind, model, settings );
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}

	/// <summary>Puts an NPC together in the active scene.</summary>
	static GameObject Build( He2Mount host, NpcKind kind, Model model, string settings )
	{
		const float M = He2Space.Scale;
		var root = new GameObject( true, kind.Title );
		root.Tags.Add( "npc" );
		root.NetworkMode = NetworkMode.Object;

		var shown = new GameObject( root, true, "model" );
		var renderer = shown.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var motion = shown.AddComponent<HedgehogAnimator>();
		(motion.Renderer, motion.Machine, motion.Skeleton, motion.StartWith) = (renderer, kind.Machine, kind.Skeleton, kind.Idle);

		// Radius, distance between the ends' centres, and middle, in the game's metres.
		var config = NpcFiles.Config( host, kind.Config );
		var body = kind.Solid is not null ? null : config.Values.Keys.FirstOrDefault( k => k.EndsWith( kind.Body + ".collisionRadius", StringComparison.OrdinalIgnoreCase ) )?[..^".collisionRadius".Length];
		float radius = config.Number( config.Ending( ".colliderRadius" ) ), length = config.Number( config.Ending( ".colliderHeight" ) );
		if ( kind.Solid is { } solidity ) (radius, length) = (solidity.Radius, solidity.Length);
		// No body in its file: one around the model. The arms are spread there, so its depth counts.
		else if ( radius <= 0 && body is null ) (radius, length) = (Math.Clamp( model.Bounds.Size.x / M / 2, 0.25f, 1.5f ), MathF.Max( 0, model.Bounds.Size.z / M - Math.Clamp( model.Bounds.Size.x / M, 0.5f, 3 ) ));
		var middle = new System.Numerics.Vector3( 0, kind.Solid?.Middle ?? (kind.Floats ? 0 : radius + length / 2), 0 );
		if ( body is not null ) (radius, length, middle) = (config.Number( body + ".collisionRadius", 0.4f ), config.Number( body + ".collisionHeight" ), config.Vector( body + ".collisionPosOffset" ));
		var size = new Vector3( radius * M, (length + radius * 2) * M, middle.Y * M );

		var solid = new GameObject( root, true, "body" );
		var capsule = solid.AddComponent<CapsuleCollider>();
		var center = He2Space.Position( middle );
		(capsule.Radius, capsule.Start, capsule.End) = (radius * M, center - Vector3.Up * length * M / 2, center + Vector3.Up * length * M / 2);

		var mass = root.AddComponent<Rigidbody>();
		mass.MotionEnabled = false;
		mass.EnableImpactDamage = false;
		mass.Locking = new PhysicsLock { Pitch = true, Roll = true };

		ModelRenderer weapon = null;
		if ( kind.Weapon is not null && NpcFiles.Loaded( host, kind.Weapon ) is { } held )
		{
			weapon = new GameObject( root, true, "weapon" ).AddComponent<ModelRenderer>();
			weapon.Model = held;
		}

		if ( kind.Type.IsAssignableTo( typeof( HedgehogEnemy ) ) ) root.AddComponent<SensesLayer>();

		var npc = (HedgehogNpc)root.Components.Create( TypeLibrary.GetType( kind.Type ) );
		(npc.Kind, npc.Parameters, npc.Motion, npc.Renderer, npc.DisplayName, npc.Size, npc.Weapon) = (kind.Name, settings, motion, renderer, kind.Title, size, weapon);
		npc.EyeHeight = size.z + size.y * 0.25f;
		npc.Health = npc.MaxHealth = kind.Health > 0 ? kind.Health : MathF.Max( 1, config.Number( config.Ending( "maxHealthPoint" ), kind.Group == NpcCatalogue.Characters ? 100 : 1 ) );
		return root;
	}

	/// <summary>The settings most placements of this kind have in its stage, without what ties them to that place. Any thread.</summary>
	string Usual( He2Mount host )
	{
		if ( kind.Class is null || kind.Stage is null ) return "";
		NpcFiles.Config( host, kind.Config );
		var layers = host.Library.Get( $"gedit/{kind.Stage}_gedit" )?.OfExtension( "gedit" ).ToList() ?? new();
		var set = ObjectWorldSet.Read( layers, SxsgTemplates.Get(), ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) );
		var usual = set.Objects().Where( o => o.Type == kind.Class && o.Parameters is not null ).Select( o => StageParameters.Write( o.Parameters ) )
			.Where( t => kind.Like is null || ("\n" + t).Contains( "\n" + kind.Like ) ).Select( Alone )
			.GroupBy( t => t ).OrderByDescending( g => HedgehogEnemy.Sight( new StageParameters( g.Key ), none ).Range > 0 ).ThenByDescending( g => g.Count() ).FirstOrDefault()?.Key;
		if ( usual is null ) Log.Warning( $"{kind.Name}: no {kind.Class} with {kind.Like} in {kind.Stage}" );
		return usual ?? "";
	}

	static readonly string[] tied = ["moveType=", "destOffset=", "pathName=", "eventDriven=", "eventAttack=", "doesSleep=", "appearType=", "actions[", "isEventDriven=", "isRespawn=", "doesRespawn="];

	// Some only wait for a signal and see nothing: of no use on their own.
	static readonly StageParameters none = new( "" );

	/// <summary>Leaves out ways to walk, signals to wait for and the like: it works on its own.</summary>
	static string Alone( string text ) =>
		string.Join( '\n', text.Split( '\n' ).Where( line => line.Length > 0 && !tied.Any( t => line.StartsWith( t, StringComparison.OrdinalIgnoreCase ) || line.Contains( "." + t, StringComparison.OrdinalIgnoreCase ) ) ) );
}
