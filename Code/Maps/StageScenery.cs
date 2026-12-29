using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>Places the models of a stage's point clouds (<c>.pcmodel</c>): ground, buildings, sky.</summary>
sealed class StageScenery
{
	readonly record struct Placement( PointCloudInstance Instance, string Model, PointCloudModelUse Use );

	readonly StageBuild stage;
	readonly List<PacEntry> clouds;
	readonly List<Placement>[] placed;

	/// <summary>The models to load before placing.</summary>
	public IEnumerable<string> Models => placed.SelectMany( p => p ).Select( p => p.Model );

	/// <summary>Reads the placements; any thread.</summary>
	public StageScenery( StageBuild stage )
	{
		this.stage = stage;
		clouds = stage.OfExtension( "pcmodel" );
		placed = new List<Placement>[clouds.Count];
		Sandbox.Utility.Parallel.For( 0, clouds.Count, i =>
		{
			placed[i] = new();
			foreach ( var instance in stage.Read( clouds[i], d => PointCloud.Read( d ) )?.Instances ?? [] )
			{
				var use = LevelResources.ModelUse( instance.ResourceName );
				if ( use == PointCloudModelUse.Occluder ) continue;
				if ( stage.ModelPath( instance.ResourceName, sceneryFirst: true ) is { } path ) placed[i].Add( new( instance, path, use ) );
			}
		} );
	}

	public void Place()
	{
		var scenery = new GameObject( stage.Root, true, "Scenery" );
		for ( int i = 0; i < clouds.Count; i++ )
		{
			if ( placed[i].Count == 0 ) continue;
			var section = new GameObject( scenery, true, clouds[i].Name );
			foreach ( var (instance, path, use) in placed[i] )
			{
				if ( stage.LoadedModel( path ) is not { } model ) continue;
				var go = new GameObject( section, true, instance.Name )
				{
					WorldTransform = He2Space.Transform( instance.Position, instance.Orientation, instance.Scale ),
				};
				var renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = model;
				// Detailed models that have a simple shadow caster beside them cast none themselves.
				renderer.RenderType = use == PointCloudModelUse.ShadowOnly || OnlyCasts( model ) ? ModelRenderer.ShadowRenderType.ShadowsOnly
					: instance.ResourceName.Contains( "_noshadow" ) ? ModelRenderer.ShadowRenderType.Off
					: ModelRenderer.ShadowRenderType.On;
			}
		}
	}

	/// <summary>
	/// Whether a model is one of those simple shadow casters: not all have a name that says so, but all have a material
	/// made for it. Drawn, they would lie as black patches on and in the detailed model.
	/// </summary>
	static bool OnlyCasts( Model model ) =>
		model.Materials.Any( m => m.IsValid() && m.Name.Contains( "shadow_mat", StringComparison.OrdinalIgnoreCase ) );
}
