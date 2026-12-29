using System;
using System.Diagnostics;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// Shared base for every Hedgehog Engine 2 game. Finds the game's data folder, indexes its PACx archives when mounted,
/// then lets each feature register its resources. Features live in their own files as <c>partial</c> parts of this
/// class and implement one of the <c>Register*</c> hooks below; a hook nobody implements compiles away.
/// </summary>
public abstract partial class He2Mount : BaseGameMount
{
	/// <summary>Steam app id of the game.</summary>
	public abstract long AppId { get; }

	public override long? SteamAppId => AppId;

	/// <summary>Which game this is, for format and gameplay differences.</summary>
	public abstract He2Game Game { get; }

	/// <summary>What the fields in this game's object and settings files are called and where they lie: the files don't say it themselves.</summary>
	public RflTemplates Templates => Game == He2Game.Frontiers ? FrontiersTemplates.Get() : SxsgTemplates.Get();

	/// <summary>Folder holding the game's HE2 data, relative to the install.</summary>
	protected virtual string DataFolder => "image/x64/raw";

	/// <summary>The game's data folder.</summary>
	public IGameFiles Files { get; private set; }

	/// <summary>Every archive of the game, indexed when mounted.</summary>
	public PacLibrary Library { get; private set; }

	/// <summary>A mount:// path for a path relative to this mount, extension included (<c>character/shadow/chr_shadow.vmdl</c>).</summary>
	public string Asset( string relative ) => $"mount://{Ident}/{relative}";

	/// <summary>
	/// The name to make a texture of this mount under: its mount path. The engine writes this name into scenes and prefabs,
	/// so it has to be the same in every session. Make the texture <c>WithAnonymous( true )</c> if it reads from the game's
	/// files: otherwise the engine hands out an older one of the same name that is still alive, and one from before the game
	/// was switched off reads through files that are closed.
	/// </summary>
	public string TextureName( string relative ) => Asset( relative.EndsWith( ".vtex" ) ? relative : relative + ".vtex" );

	/// <summary>
	/// The game with this ident, ready to use, or null when it isn't switched on. A game that is switched on but that nothing
	/// has asked for yet is indexed here, which takes a moment the first time.
	/// </summary>
	public static He2Mount Find( string ident )
	{
		if ( Sandbox.Mounting.Directory.Get( ident ) is not He2Mount { IsMounted: true } mount ) return null;
		// The engine counts a game as mounted as soon as it is switched on; asking for its folders makes it index.
		if ( !mount.IsIndexed ) _ = mount.RootFolder;
		return mount.Library is null ? null : mount;
	}

	/// <summary>
	/// What a loader makes, or null when it fails. The engine gives the first caller of a failing loader null, but throws the
	/// loader's exception at everyone who asked while it was still running, so one bad file would take down all that share it.
	/// </summary>
	public static async Task<object> Load( ResourceLoader loader )
	{
		try { return loader is null ? null : await loader.GetOrCreate(); }
		catch ( Exception e ) when ( e is not OperationCanceledException ) { return null; }
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;
		var app = context.GetFileSystem( AppId );
		if ( app is null || !app.DirectoryExists( DataFolder ) ) return;
		Files = new SboxGameFiles( app.CreateSubSystem( DataFolder ) );
		IsInstalled = true;
	}

	protected override Task Mount( MountContext context )
	{
		var sw = Stopwatch.StartNew();
		Library = PacLibrary.Scan( Files, "", ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) );
		foreach ( var error in Library.Errors.Take( 50 ) ) Log.Warning( $"{error}" );
		Log.Info( $"{Title}: indexed {Library.Archives.Count} archives, {Library.Archives.Sum( a => a.Entries.Count )} files in {sw.ElapsedMilliseconds} ms" );

		// Order matters only for readability: loaders resolve each other lazily by path.
		// Each feature is isolated so one failing doesn't take the rest of the game down.
		try { RegisterTextures( context ); } catch ( Exception e ) { Log.Warning( $"Registering textures failed: {e}" ); }
		try { RegisterMaterials( context ); } catch ( Exception e ) { Log.Warning( $"Registering materials failed: {e}" ); }
		try { RegisterModels( context ); } catch ( Exception e ) { Log.Warning( $"Registering models failed: {e}" ); }
		try { RegisterSounds( context ); } catch ( Exception e ) { Log.Warning( $"Registering sounds failed: {e}" ); }
		try { RegisterMaps( context ); } catch ( Exception e ) { Log.Warning( $"Registering maps failed: {e}" ); }
		try { RegisterEntities( context ); } catch ( Exception e ) { Log.Warning( $"Registering entities failed: {e}" ); }
		try { RegisterNpcs( context ); } catch ( Exception e ) { Log.Warning( $"Registering NPCs failed: {e}" ); }
		try { RegisterCharacters( context ); } catch ( Exception e ) { Log.Warning( $"Registering characters failed: {e}" ); }

		Log.Info( $"{Title}: registered {Resources.Count} resources in {sw.ElapsedMilliseconds} ms" );
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		ShutdownFeatures();
		Library = null;
		base.Shutdown();
	}

	// Feature hooks, implemented in the feature folders (Textures/, Materials/, Models/, Audio/, Maps/, Entities/, Npcs/, Characters/).
	partial void RegisterTextures( MountContext context );
	partial void RegisterMaterials( MountContext context );
	partial void RegisterModels( MountContext context );
	partial void RegisterSounds( MountContext context );
	partial void RegisterMaps( MountContext context );
	partial void RegisterEntities( MountContext context );
	partial void RegisterNpcs( MountContext context );
	partial void RegisterCharacters( MountContext context );

	/// <summary>Clears static caches; every feature with static state adds a line to its own <c>partial void Shutdown*</c>.</summary>
	void ShutdownFeatures()
	{
		ShutdownTextures();
		ShutdownMaterials();
		ShutdownModels();
		ShutdownSounds();
		ShutdownMaps();
		ShutdownEntities();
		ShutdownNpcs();
		ShutdownCharacters();
	}

	partial void ShutdownTextures();
	partial void ShutdownMaterials();
	partial void ShutdownModels();
	partial void ShutdownSounds();
	partial void ShutdownMaps();
	partial void ShutdownEntities();
	partial void ShutdownNpcs();
	partial void ShutdownCharacters();
}

/// <summary>Hedgehog Engine 2 games the mount knows about.</summary>
public enum He2Game
{
	ShadowGenerations, // "miller", PACx405
	Frontiers,         // "rangers", PACx403
	Forces,            // "wars", PACx301 inside CRI .cpk
	Origins,           // "hite", PACx403
}

/// <summary><see cref="IGameFiles"/> over the Steam app's read-only file system.</summary>
sealed class SboxGameFiles( BaseFileSystem fs ) : IGameFiles
{
	public bool FileExists( string path ) => fs.FileExists( path );
	public long FileSize( string path ) => fs.FileSize( path );
	public Stream OpenRead( string path ) => fs.OpenRead( path );

	public IEnumerable<string> FindFiles( string folder, string pattern, bool recursive )
	{
		var root = string.IsNullOrEmpty( folder ) ? "/" : folder;
		var prefix = string.IsNullOrEmpty( folder ) ? "" : folder.Trim( '/' ) + "/";
		foreach ( var file in fs.FindFile( root, pattern, recursive ) )
			yield return prefix + file.Replace( '\\', '/' ).TrimStart( '/' );
	}
}
