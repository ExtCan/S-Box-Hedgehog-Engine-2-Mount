using System;
using System.Threading.Tasks;
using HedgehogEngine2.Formats.Interface;
using HedgehogEngine2.Formats.Textures;
using HedgehogEngine2.Interface;

namespace HedgehogEngine2
{
	public abstract partial class He2Mount
	{
		/// <summary>The game's own interface. Read when somebody needs it, and kept as long as the game is mounted.</summary>
		internal InterfaceFiles Interface => interfaceFiles ??= new( this );
		InterfaceFiles interfaceFiles;
	}
}

namespace HedgehogEngine2.Interface
{
	/// <summary>
	/// Projects of a game's interface and the textures they use. Reading runs on a worker and nothing waits for it. The textures are
	/// made here and not by the mount's loader: they are always shown at full size, so there is nothing to stream.
	/// </summary>
	sealed class InterfaceFiles( He2Mount host )
	{
		readonly Dictionary<string, SurfRideProject> projects = new();
		readonly Dictionary<SurfRideTexture, Texture> pictures = new(), silhouettes = new();

		/// <summary>Null until it has been read, or when the game doesn't have it.</summary>
		public Texture Picture( SurfRideTexture texture ) => pictures.TryGetValue( texture, out var picture ) && picture.IsValid() ? picture : null;

		/// <summary>The same picture all in white, for casts that glow. Only there for textures of such casts.</summary>
		public Texture Silhouette( SurfRideTexture texture ) => silhouettes.TryGetValue( texture, out var picture ) && picture.IsValid() ? picture : null;

		/// <summary>A project of an archive such as "ui/ui_gamemodestage", or null.</summary>
		public async Task<SurfRideProject> Open( string archive, string name )
		{
			if ( projects.TryGetValue( name, out var known ) ) return known;
			if ( host.Library.Get( archive )?.Find( name, "swif" ) is not { } entry ) return null;
			return projects[name] = await GameTask.RunInThreadAsync( () => SurfRideProject.Read( entry.Read() ) );
		}

		/// <summary>Reads the textures these layers use, one after the other.</summary>
		public async Task Load( string archive, IEnumerable<SurfRideLayer> layers )
		{
			var wanted = new Dictionary<SurfRideTexture, bool>();
			var seen = new HashSet<SurfRideLayer>();
			foreach ( var layer in layers ) List( layer );

			var home = host.Library.Get( archive );
			foreach ( var (texture, glows) in wanted )
			{
				if ( Picture( texture ) is not null && (!glows || Silhouette( texture ) is not null) ) continue;
				// Some are only there to be replaced, such as the pictures of keys.
				if ( host.Library.Resolve( home, texture.File, "dds" ) is not { } entry ) continue;
				var (data, white) = await GameTask.RunInThreadAsync( () =>
				{
					var read = He2Textures.Decode( host, entry );
					return (read, glows ? White( read ) : null);
				} );
				pictures[texture] = He2Textures.Create( data, $"he2/interface/{host.Ident}/{texture.File}" );
				if ( white is not null ) silhouettes[texture] = Texture.Create( data.Width, data.Height ).WithName( $"he2/interface/{host.Ident}/{texture.File}/white" ).WithData( white ).Finish();
			}

			void List( SurfRideLayer layer )
			{
				if ( layer is null || !seen.Add( layer ) ) return;
				var glowing = layer.Animations.SelectMany( a => a.Tracks ).Where( t => t.Kind is 20 or >= 41 and <= 43 ).Select( t => t.Cast ).ToHashSet();
				for ( int i = 0; i < layer.Casts.Length; i++ )
				{
					var cast = layer.Casts[i];
					List( cast.Layer );
					// A glow goes on to what is inside, so everything that takes it over may need it.
					bool glows = cast.SharesGlow || glowing.Contains( i ) || cast.Start.Glow is { X: > 0 } or { Y: > 0 } or { Z: > 0 };
					foreach ( var part in cast.Parts ?? [] ) Want( part.Texture, glows );
					if ( cast.Writing is null ) continue;
					foreach ( var part in cast.Writing.Font.Letters.Values ) Want( part.Texture, glows );
				}
			}

			void Want( SurfRideTexture texture, bool glows ) => wanted[texture] = glows || wanted.GetValueOrDefault( texture );
		}

		static byte[] White( TextureUploadData data )
		{
			var pixels = TextureDecoder.DecodeRgba8( data.Format, data.Level( 0 ), data.Width, data.Height );
			for ( int i = 0; i < pixels.Length; i += 4 ) pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
			return pixels;
		}
	}
}
