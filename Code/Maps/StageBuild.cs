using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	/// <summary>
	/// Fills a map with the objects its design files place (rings, springs, enemies...). Called on the main thread while the
	/// map's scene is being built, after its scenery. Implemented by the entities feature.
	/// </summary>
	partial void PlaceObjects( StageBuild stage );

	internal void PlaceStageObjects( StageBuild stage ) => PlaceObjects( stage );

	/// <summary>
	/// Names the models (mount paths) <see cref="PlaceObjects"/> will put on its objects, so they load together with the
	/// scenery. <c>Model.Load</c> can't wait for a model while a scene is built from an async load: the engine then hangs.
	/// Called on a worker thread.
	/// </summary>
	partial void ListObjectModels( StageBuild stage, ICollection<string> models );

	internal void ListStageObjectModels( StageBuild stage, ICollection<string> models ) => ListObjectModels( stage, models );
}

/// <summary>A map while it is being built: which stage it is, the archives the game loads for it, and where its objects go.</summary>
sealed class StageBuild
{
	public He2Mount Host { get; }

	/// <summary>The stage's row in the game's stage table.</summary>
	public StageRow Row { get; }

	/// <summary>The archives the game loads for the stage, by role.</summary>
	public StageArchiveSet Archives { get; }

	/// <summary>The loaded archives, in the order files are looked up.</summary>
	public IReadOnlyList<PacArchive> Loaded { get; }

	/// <summary>Parent of everything in the scene.</summary>
	public GameObject Root { get; set; }

	readonly Dictionary<string, PacEntry> files;

	/// <summary>The stage with the archives the game would load for it.</summary>
	public static StageBuild Open( He2Mount host, StageRow row, MasterLevel levels ) => new( host, row, Compose( host, row, levels ) );

	/// <summary>The archives the game would load for a stage.</summary>
	public static StageArchiveSet Compose( He2Mount host, StageRow row, MasterLevel levels ) => StageComposition.Compose( row,
		name => levels.Get( name )?.Dependencies,
		name => levels.Get( name )?.Resources.Select( r => r.Path ),
		path => host.Library.Get( path ) is not null );

	public StageBuild( He2Mount host, StageRow row, StageArchiveSet archives )
	{
		Host = host;
		Row = row;
		Archives = archives;
		Loaded = archives.All.Select( host.Library.Get ).Where( a => a is not null ).ToList();
		(files, models, textures) = (new( StringComparer.OrdinalIgnoreCase ), new(), new());
		foreach ( var archive in Loaded )
			foreach ( var entry in archive.Entries )
				files.TryAdd( $"{entry.Name}.{entry.Ext}", entry );
	}

	StageBuild( StageBuild of, StageRow row )
	{
		(Host, Row, Archives, Loaded) = (of.Host, row, of.Archives, of.Loaded);
		(files, models, textures) = (of.files, of.models, of.textures);
	}

	/// <summary>
	/// The same stage under another row of the stage table: the same files and loaded models, but the row's name. Challenge
	/// and hard runs play on another stage's ground and have no light, sky or settings of their own; those files carry the
	/// other stage's name.
	/// </summary>
	public StageBuild As( StageRow row ) => new( this, row );

	/// <summary>Reads one file of the stage. A damaged or unexpected one costs only itself: it is logged and left out.</summary>
	public T Read<T>( PacEntry entry, Func<byte[], T> read ) where T : class
	{
		try { return read( entry.Read() ); }
		catch ( Exception e )
		{
			Log.Warning( $"{Row.Name}: {entry.Name}.{entry.Ext} can't be read and is left out: {e.Message}" );
			return null;
		}
	}

	/// <summary>A file of the stage by name; the first loaded archive that has it wins, as in the game.</summary>
	public PacEntry Find( string name, string extension ) =>
		!string.IsNullOrEmpty( name ) && files.TryGetValue( $"{name}.{extension}", out var entry ) ? entry : null;

	/// <summary>The mount path of a model of the stage by name (scenery first when asked for), or null.</summary>
	public string ModelPath( string name, bool sceneryFirst = false )
	{
		var model = Find( name, "model" );
		var scenery = Find( name, "terrain-model" );
		var entry = sceneryFirst ? scenery ?? model : model ?? scenery;
		if ( entry is null ) return null;
		bool renamed = entry == scenery && entry.Archive.Find( name, "model" ) is not null;
		return Host.Asset( MountPaths.Of( entry, renamed ? "_terrain.vmdl" : ".vmdl" ) );
	}

	/// <summary>
	/// Every file of a type in the stage's archives that counts in this row of the stage table; a name twice counts once, as in
	/// <see cref="Find"/>.
	/// </summary>
	public List<PacEntry> OfExtension( string extension ) =>
		Loaded.SelectMany( a => a.OfExtension( extension ) ).Where( e => Find( e.Name, extension ) == e && Row.Uses( e.Name, extension ) ).ToList();

	readonly Dictionary<string, Model> models;
	readonly Dictionary<string, Texture> textures;

	/// <summary>A model loaded for this map by mount path, or null.</summary>
	public Model LoadedModel( string path ) => path is not null && models.TryGetValue( path, out var model ) ? model : null;

	/// <summary>A texture loaded for this map by mount path, or null.</summary>
	public Texture LoadedTexture( string path ) => path is not null && textures.TryGetValue( path, out var texture ) ? texture : null;

	/// <summary>
	/// Loads models and textures by mount path, all at the same time, for <see cref="LoadedModel"/> and
	/// <see cref="LoadedTexture"/>. Start it on the main thread.
	/// </summary>
	public async Task Load( IEnumerable<string> paths )
	{
		var wanted = paths.Distinct().Where( p => !models.ContainsKey( p ) && !textures.ContainsKey( p ) ).ToList();
		var loaded = await GameTask.WhenAll( wanted.Select( Load ) );
		for ( int i = 0; i < wanted.Count; i++ )
		{
			if ( loaded[i] is Model { IsValid: true } model ) models[wanted[i]] = model;
			if ( loaded[i] is Texture { IsValid: true } texture ) textures[wanted[i]] = texture;
		}

		// The engine hands a loader's exception to whoever asks while it is still loading; one bad file must not stop the rest.
		async Task<object> Load( string path )
		{
			try { return Host.GetByPath( path ) is { } loader ? await loader.GetOrCreate() : null; }
			catch ( Exception e ) when ( e is not OperationCanceledException ) { return null; }
		}
	}
}
