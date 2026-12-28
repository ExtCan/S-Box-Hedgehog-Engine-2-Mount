namespace HedgehogEngine2.Formats;

using System.Collections.Generic;
using System.IO;

/// <summary>
/// Read-only access to one game's data folder (for Shadow Generations, <c>image/x64/raw</c>). Paths are relative to that
/// folder and use '/' separators. In s&amp;box this wraps the Steam app's <c>BaseFileSystem</c>; the harness wraps a
/// physical directory. Implementations must allow concurrent calls from several threads.
/// </summary>
public interface IGameFiles
{
	bool FileExists( string path );
	long FileSize( string path );

	/// <summary>A new seekable read-only stream. The caller disposes it.</summary>
	Stream OpenRead( string path );

	/// <summary>Files under <paramref name="folder"/> matching a simple wildcard pattern, as paths relative to the data root.</summary>
	IEnumerable<string> FindFiles( string folder, string pattern, bool recursive );
}

/// <summary>Stream helpers shared by the readers.</summary>
public static class StreamUtil
{
	/// <summary>Fills <paramref name="destination"/> from <paramref name="offset"/>, or throws at end of file.</summary>
	public static void ReadExactly( Stream stream, long offset, System.Span<byte> destination )
	{
		stream.Position = offset;
		int done = 0;
		while ( done < destination.Length )
		{
			int n = stream.Read( destination.Slice( done ) );
			if ( n <= 0 ) throw new EndOfStreamException( $"Wanted {destination.Length} bytes at 0x{offset:X}, got {done}" );
			done += n;
		}
	}

	public static byte[] ReadRange( IGameFiles files, string path, long offset, int count )
	{
		var data = new byte[count];
		using var s = files.OpenRead( path );
		ReadExactly( s, offset, data );
		return data;
	}

	public static byte[] ReadAll( IGameFiles files, string path )
	{
		using var s = files.OpenRead( path );
		var data = new byte[s.Length];
		ReadExactly( s, 0, data );
		return data;
	}
}
