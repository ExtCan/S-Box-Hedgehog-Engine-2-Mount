namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.IO;

/// <summary>
/// A plain 2D texture whose mip levels are read when something needs them: from its streaming package, or from the archive
/// when it is stored whole. It holds no pixels, except the smallest levels until <see cref="DropSmall"/>. Thread-safe.
/// </summary>
public sealed class TextureLevels
{
	const int LargestHeader = 148;

	public string Name { get; }
	public DdsFormat Format => header.Format;
	public int Width => header.Width;
	public int Height => header.Height;
	public int MipCount => header.MipCount;
	/// <summary>The levels come from a streaming package, not from the archive.</summary>
	public bool IsStreamed => package != null;

	readonly PacEntry file;
	readonly DdsFile header;
	readonly NtspPackage package;
	readonly NtspEntry streamed;
	byte[][] small;

	TextureLevels( PacEntry file, DdsFile header, NtspPackage package, NtspEntry streamed )
	{
		(Name, this.file, this.header, this.package, this.streamed) = (file.Name, file, header, package, streamed);
	}

	/// <summary>
	/// Reads only what describes the texture. Null when it can't be handed over level by level: cubes, arrays, volumes and
	/// formats that have to be decoded first. Those are read whole with <see cref="TextureResolver.Resolve(PacEntry)"/>.
	/// </summary>
	public static TextureLevels Open( TextureResolver resolver, PacEntry file )
	{
		var data = file.Read( 0, LargestHeader );
		DdsFile header;
		NtspPackage package = null;
		NtspEntry streamed = null;
		if ( DdsFile.IsDds( data ) ) header = DdsFile.ReadHeader( data );
		else
		{
			(var stub, package, streamed) = resolver.Locate( file.Name, file.Read(), file.ToString() );
			header = stub.Header;
		}
		bool plain = header.Kind == TextureKind.Texture2D && header.SliceCount == 1 && header.Format.SboxImageFormat() != null && header.Format != DdsFormat.BC6H_SF16;
		return plain ? new TextureLevels( file, header, package, streamed ) : null;
	}

	/// <summary>Bytes of a level (0 is the largest).</summary>
	public int LevelSize( int mip ) => header.MipSize( mip );

	/// <summary>Reads as many of the smallest levels as fit in <paramref name="bytes"/>, so that handing them over needs no file.</summary>
	public void ReadSmall( int bytes )
	{
		int first = MipCount - 1, sum = LevelSize( first );
		while ( first > 0 && sum + LevelSize( first - 1 ) <= bytes ) sum += LevelSize( --first );
		var levels = new byte[MipCount][];
		using var reader = Read();
		for ( int mip = first; mip < MipCount; mip++ ) reader.Level( mip, levels[mip] = new byte[LevelSize( mip )] );
		small = levels;
	}

	/// <summary>Lets go of what <see cref="ReadSmall"/> read; later reads take it from the file again.</summary>
	public void DropSmall() => small = null;

	/// <summary>
	/// Reads several levels, opening a streaming package once for all of them. (A texture stored in an archive is read
	/// through the archive level by level.)
	/// </summary>
	public Reader Read() => new( this );

	public sealed class Reader : IDisposable
	{
		readonly TextureLevels levels;
		readonly byte[][] small;
		Stream stream;

		internal Reader( TextureLevels levels ) => (this.levels, small) = (levels, levels.small);

		/// <summary>One level into <paramref name="destination"/>, which must have its size.</summary>
		public void Level( int mip, Span<byte> destination )
		{
			var of = levels;
			if ( small?[mip] is { } kept ) kept.CopyTo( destination );
			else if ( of.package != null ) of.package.ReadMip( stream ??= of.package.OpenRead(), of.streamed, mip, destination );
			else
			{
				var data = of.file.Read( of.header.SubresourceOffset( 0, mip ), of.LevelSize( mip ) );
				if ( data.Length != destination.Length ) throw new EndOfStreamException( $"{of.file}: level {mip} has {data.Length} bytes, not {destination.Length}" );
				data.CopyTo( destination );
			}
		}

		public void Dispose() => stream?.Dispose();
	}
}
