using System;
using System.IO;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Textures;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	partial void RegisterTextures( MountContext context )
	{
		foreach ( var pac in Library.Archives )
			foreach ( var entry in pac.OfExtension( "dds" ) )
				context.Add( ResourceType.Texture, MountPaths.Of( entry, "" ), new He2TextureLoader( entry ) { Flags = ResourceFlags.DeveloperOnly } );
	}

	partial void ShutdownTextures()
	{
		TextureResolver.Forget( Files );
	}

	/// <summary>
	/// The loader of the texture a file in <paramref name="near"/> refers to by name (its own archive, then its parents, then
	/// any), or null when the game doesn't ship it.
	/// </summary>
	public ResourceLoader FindTexture( PacArchive near, string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var entry = Library.Resolve( near, name, "dds" );
		return entry is null ? null : GetByPath( Asset( MountPaths.Of( entry, ".vtex" ) ) );
	}
}

/// <summary>
/// A <c>.dds</c> of an archive: a complete file, or a stub whose pixels are in <c>texture_streaming/*.ntsp</c>. The engine
/// asks for the sizes it draws of a plain texture and lets go of them again, as the game does, so a stage doesn't fill the
/// memory; cubes, arrays and volumes are handed over whole. Reading runs on a worker, so many textures can load at once.
/// The texture itself is made on the main thread: the engine lists every named resource in a dictionary it doesn't lock,
/// and two threads adding to it break it for good.
/// <para>
/// It is named by this loader's path, which is what a saved scene or prefab writes down and finds again in a later session,
/// and made anew each time (see <see cref="He2Mount.TextureName"/>). A texture that can't be read is null, so whatever
/// uses it does without.
/// </para>
/// </summary>
sealed class He2TextureLoader( PacEntry entry ) : ResourceLoader<He2Mount>
{
	protected override async Task<object> LoadAsync()
	{
		// Not thrown on: the engine would hand the exception to every material that waits for the same texture
		try
		{
			var host = Host;
			var levels = await GameTask.RunInThreadAsync( () => He2Textures.OpenLevels( host, entry ) );
			var data = levels is null ? await GameTask.RunInThreadAsync( () => He2Textures.Decode( host, entry ) ) : null;
			await GameTask.MainThread();
			// The game was switched off meanwhile: a texture made now would take the name of the next mount's
			if ( IsShutdown ) return null;
			return levels is null ? He2Textures.Create( data, Path ) : He2Textures.Create( levels, Path );
		}
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			Log.Warning( $"{Path}: {e.GetType().Name}: {e.Message}" );
			return null;
		}
	}
}

/// <summary>Creates s&amp;box textures from the game's.</summary>
static class He2Textures
{
	/// <summary>What each texture field of the surface shader holds when a material has nothing for it: no effect.</summary>
	public static IEnumerable<(string Field, Texture Texture)> Neutral
	{
		get
		{
			var white = Plain( "white", 255, 255, 255, 255 );
			var black = Plain( "black", 0, 0, 0, 255 );
			var flat = Plain( "flat", 128, 128, 255, 255 );
			yield return ("Color", white);
			yield return ("Color2", white);
			yield return ("Prm", Plain( "prm", 41, 51, 0, 255 ));
			yield return ("Prm2", Plain( "prm", 41, 51, 0, 255 ));
			yield return ("Normal", flat);
			yield return ("Normal2", flat);
			yield return ("Glow", black);
			yield return ("AlphaMap", white);
			yield return ("Detail", Plain( "clear", 0, 0, 0, 0 ));
			yield return ("Flow", Plain( "still", 128, 128, 0, 0 ));
		}
	}

	static readonly Dictionary<string, Texture> plain = new();

	static Texture Plain( string name, byte r, byte g, byte b, byte a )
	{
		if ( plain.TryGetValue( name, out var texture ) && texture.IsValid() ) return texture;
		return plain[name] = Texture.Create( 1, 1 ).WithName( $"he2/plain/{name}" ).WithAnonymous( false ).WithData( new[] { r, g, b, a } ).Finish();
	}

	/// <summary>The engine keeps the smallest levels of a streamed texture up to this size and asks for them at once.</summary>
	const int KeptBytes = 64 * 1024;

	/// <summary>A plain texture whose sizes can be read one by one, or null for one that has to be read whole. Safe on any thread.</summary>
	public static TextureLevels OpenLevels( He2Mount host, PacEntry entry )
	{
		var levels = TextureLevels.Open( TextureResolver.For( host.Files ), entry );
		levels?.ReadSmall( KeptBytes );
		return levels;
	}

	/// <summary>A texture that reads its sizes from the game's files when the engine wants them. Main thread only.</summary>
	public static Texture Create( TextureLevels levels, string name )
	{
		if ( !Enum.TryParse<ImageFormat>( levels.Format.SboxImageFormat(), out var format ) )
			throw new NotSupportedException( $"{name}: s&box has no image format for {levels.Format}" );
		var texture = Texture.Create( levels.Width, levels.Height, format ).WithName( name ).WithAnonymous( true ).WithStaticUsage()
			.WithMips( levels.MipCount ).WithMipSource( levels.MipCount, request => Fill( levels, request ) ).Finish();
		levels.DropSmall();
		return texture;
	}

	/// <summary>Called by the engine on its own workers, also while the same texture is being read for something else.</summary>
	static void Fill( TextureLevels levels, TextureMipRequest request )
	{
		using var reader = levels.Read();
		foreach ( var mip in request.Mips ) reader.Level( mip.Level, mip.Data );
	}

	/// <summary>The pixels of a pac entry, ready for the engine. Safe on any thread.</summary>
	public static TextureUploadData Decode( He2Mount host, PacEntry entry )
	{
		var resolved = TextureResolver.For( host.Files ).Resolve( entry );
		return TextureUpload.Build( resolved.Dds, parallelFor: ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) );
	}

	/// <summary>
	/// A texture that can be found by its name: by a saved scene, and by materials when a shader reloads. Main thread only.
	/// </summary>
	public static Texture Create( TextureUploadData data, string name )
	{
		if ( data.SboxFormat is null || !Enum.TryParse<ImageFormat>( data.SboxFormat, out var format ) )
			throw new NotSupportedException( $"{name}: s&box has no image format for {data.Format}" );

		// s&box takes the whole chain only for textures with static usage, smallest mip first (checked in the engine).
		return data.Kind switch
		{
			TextureKind.Cube => Texture.CreateCube( data.Width, data.Height, format )
				.WithName( name ).WithAnonymous( true ).WithStaticUsage().WithMips( data.MipCount ).WithData( data.Data ).Finish(),
			TextureKind.Array => Texture.CreateArray( data.Width, data.Height, data.Slices, format )
				.WithName( name ).WithAnonymous( true ).WithStaticUsage().WithMips( data.MipCount ).WithData( data.Data ).Finish(),
			TextureKind.Volume => Texture.CreateVolume( data.Width, data.Height, data.Depth, format )
				.WithName( name ).WithAnonymous( true ).WithStaticUsage().WithMips( data.MipCount ).WithData( data.Data ).Finish(),
			_ => Texture.Create( data.Width, data.Height, format )
				.WithName( name ).WithAnonymous( true ).WithStaticUsage().WithMips( data.MipCount ).WithData( data.Data ).Finish(),
		};
	}
}
