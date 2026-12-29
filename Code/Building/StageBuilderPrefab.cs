using System;
using Sandbox.Mounting;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	partial void RegisterBuildingTools( MountContext context )
	{
		var loader = new StageBuilderLoader();
		// The spawn menu lists what a mount has by these tags. As a weapon it goes straight into the player's hands, and it is also
		// among the game's entities, where someone who builds a stage looks for its parts.
		loader.Tags.Add( "weapon" );
		loader.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, "entities/tools/Stage_Builder.prefab", loader );
	}
}

/// <summary>Makes the <see cref="StageBuilder"/> for the menu. What lies in the world is one of the game's rings.</summary>
sealed class StageBuilderLoader : ResourceLoader<He2Mount>
{
	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		Model model = null;
		foreach ( var name in new[] { "cmn_obj_ring", "cmn_obj_ringrare", "cmn_obj_superring" } )
			if ( model is null && host.Library.FindAll( name + ".model" ) is { Count: > 0 } found && host.GetByPath( host.Asset( MountPaths.Of( found[0], ".vmdl" ) ) ) is { } loader ) model = await loader.GetOrCreate() as Model;
		await GameTask.MainThread();

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Stage Builder" ).WithMetadata( "Group", "Building" );
		if ( model is not null ) builder.WithMetadata( "PreviewModel", model.Name );
		using ( builder.Scope() )
		{
			Sandbox.Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Stage Builder" );
			root.NetworkMode = NetworkMode.Object;
			var shown = new GameObject( root, true, "Shown" );
			if ( model is not null ) shown.AddComponent<ModelRenderer>().Model = model;
			var solid = root.AddComponent<BoxCollider>();
			solid.Scale = new Vector3( 10, 24, 24 );
			root.AddComponent<Rigidbody>();
			var tool = root.AddComponent<StageBuilder>();
			(tool.Game, tool.Shown, tool.DisplayName) = (host.Ident, shown, "Stage Builder");
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		LevelPortal.Forget();
		base.Shutdown();
	}
}
