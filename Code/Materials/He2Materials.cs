using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Materials;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	/// <summary>What the game's own shaders sample and read, by shader name.</summary>
	internal ShaderCatalog Shaders { get; private set; }

	partial void RegisterMaterials( MountContext context )
	{
		Shaders = new ShaderCatalog( Library );
		foreach ( var pac in Library.Archives )
			foreach ( var entry in pac.OfExtension( "material" ) )
				context.Add( ResourceType.Material, MountPaths.Of( entry, "" ), new He2MaterialLoader( entry, MeshRenderSlot.Opaque ) );
	}

	partial void ShutdownMaterials()
	{
		Shaders?.Clear();
		Shaders = null;
		He2MaterialMotion.Forget( this );
	}

	/// <summary>
	/// The material a model in <paramref name="near"/> asks for by name, drawn the way its mesh slot says. Main thread
	/// only. Falls back to a plain material when the game doesn't ship it.
	/// </summary>
	public async Task<Material> LoadMaterial( PacArchive near, string name, MeshRenderSlot slot )
	{
		var entry = string.IsNullOrEmpty( name ) ? null : Library.Resolve( near, name, "material" );
		if ( entry is null ) return Material.Load( "materials/default.vmat" );

		var path = Asset( MountPaths.Of( entry, ".vmat" ) );
		if ( slot != MeshRenderSlot.Opaque ) path += $"/{He2MaterialLoader.NameOf( slot )}.vmat";
		return GetByPath( path ) is { } loader && await loader.GetOrCreate() is Material material ? material : Material.Load( "materials/default.vmat" );
	}
}

/// <summary>
/// A <c>.material</c>. The mesh, not the material, says whether it is drawn solid, cut out or see-through, so the other two
/// are children of the solid one: <c>x.vmat/cutout.vmat</c> and <c>x.vmat/transparent.vmat</c>.
/// </summary>
sealed class He2MaterialLoader( PacEntry entry, MeshRenderSlot slot ) : ResourceLoader<He2Mount>
{
	public static string NameOf( MeshRenderSlot slot ) => slot switch
	{
		MeshRenderSlot.Transparent => "transparent",
		MeshRenderSlot.PunchThrough => "cutout",
		MeshRenderSlot.Special => "special",
		_ => "solid",
	};

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Material;
		foreach ( var other in new[] { MeshRenderSlot.Transparent, MeshRenderSlot.PunchThrough, MeshRenderSlot.Special } )
			if ( slot == MeshRenderSlot.Opaque && string.Equals( name, NameOf( other ) + ".vmat", StringComparison.OrdinalIgnoreCase ) )
				return new He2MaterialLoader( entry, other );
		type = ResourceType.None;
		return null;
	}

	/// <summary>A material that can't be read is missing for everyone who asked for it, instead of an exception for some of them.</summary>
	protected override async Task<object> LoadAsync()
	{
		try { return await Make(); }
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			Log.Warning( $"{Path}: {e.GetType().Name}: {e.Message}" );
			return null;
		}
	}

	async Task<Material> Make()
	{
		var host = Host;
		var (look, loops) = await GameTask.RunInThreadAsync( () =>
		{
			var file = MaterialFile.Read( entry.Read(), entry.Name );
			var binding = MaterialBinding.Bind( file, host.Shaders.Get( file.ShaderName ) );
			return (He2Look.Of( binding, slot, host.Game ), He2MaterialMotion.LoopsOf( entry, host.Library ));
		} );

		// Every picture at once, those of flip-books too; each reads and decodes on its own worker.
		var names = look.Textures.Values.Concat( loops.SelectMany( f => f.Textures ) ).Distinct().ToArray();
		var loaded = await GameTask.WhenAll( names.Select( n => host.FindTexture( entry.Archive, n )?.GetOrCreate() ?? GameTask.FromResult<object>( null ) ) );
		var pictures = new Dictionary<string, Texture>();
		for ( int i = 0; i < names.Length; i++ )
			if ( loaded[i] is Texture texture ) pictures[names[i]] = texture;

		var material = Material.Create( Path, "shaders/hedgehog2.shader", false );
		foreach ( var (feature, value) in look.Features )
		{
			// After the game was mounted anew, a copy somebody still draws with (a character's eyes) can keep the last material of this
			// name alive in the engine, and Create hands that one out again. Setting a feature to what it already reads does nothing,
			// and the renderer would never hear of it: eyes turned black. So it is moved away from there first.
			if ( value != 0 && material.GetFeature( feature ) == value ) material.SetFeature( feature, 0 );
			material.SetFeature( feature, value );
		}
		foreach ( var (field, value) in look.Values ) material.Set( field, value );
		foreach ( var (field, texture) in He2Textures.Neutral ) material.Set( field, texture );
		material.Set( "Normal3", material.GetTexture( "Normal2" ) );
		material.Set( "Glow2", material.GetTexture( "Glow" ) );
		foreach ( var (field, name) in look.Textures )
			if ( pictures.TryGetValue( name, out var texture ) ) material.Set( field, texture );

		He2MaterialMotion.Add( material, look, loops, pictures );
		return material;
	}
}
