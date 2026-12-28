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

	/// <summary>Folder holding the game's HE2 data, relative to the install.</summary>
	protected virtual string DataFolder => "image/x64/raw";

	/// <summary>The game's data folder.</summary>
	public IGameFiles Files { get; private set; }

	/// <summary>Every archive of the game, indexed when mounted.</summary>
	public PacLibrary Library { get; private set; }

	/// <summary>A mount:// path for a path relative to this mount, extension included (<c>character/shadow/chr_shadow.vmdl</c>).</summary>
	public string Asset( string relative ) => $"mount://{Ident}/{relative}";

	string session;

	/// <summary>
	/// The engine's name for a texture of this mount, different each time the game is mounted. While anything still uses a
	/// texture, the engine hands it out again to whoever makes one of the same name, and a texture from before the mount was
	/// switched off reads its pixels through files that are closed.
	/// </summary>
	public string TextureName( string relative ) => $"he2/{Ident}/{session}/{relative}";

	/// <summary>The mounted HE2 game with this ident, or null.</summary>
	public static He2Mount Find( string ident ) => Sandbox.Mounting.Directory.Get( ident ) is He2Mount { IsMounted: true } m ? m : null;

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
		session = DateTime.UtcNow.Ticks.ToString( "x" );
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
