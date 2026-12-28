namespace HedgehogEngine2.Formats;

using System;
using System.IO;
using System.IO.Compression;
using System.Text;

/// <summary>
/// The reflection templates of SONIC X SHADOW GENERATIONS (exe 0x6751AAA1), compiled into the mount: 1299 classes, the
/// 613 gedit object types, 3 component types, the 87 known .rfl files and the 3 REF2 resource types with a fixed root
/// class. The data lives in <c>SxsgTemplates.g.cs</c>, which is generated; it
/// is decoded and parsed once, on first use, and shared. Thread-safe.
/// </summary>
public static partial class SxsgTemplates
{
	static readonly object gate = new();
	static RflTemplates cached;

	/// <summary>
	/// The parsed templates. The first call decodes and parses them (tens of milliseconds). The cached instance remembers
	/// the hash of the text it came from: hotload keeps the static cache, but <see cref="TextSha256"/> (a constant compiled
	/// into this method) and the packed text (a property) come from the new code, so a regenerated data file is noticed
	/// and parsed again.
	/// </summary>
	public static RflTemplates Get()
	{
		lock ( gate )
		{
			if ( cached == null || cached.TextHash != TextSha256 )
				cached = RflTemplates.Parse( Text(), TextSha256 );
			return cached;
		}
	}

	/// <summary>Drops the parsed templates (they are parsed again on the next <see cref="Get"/>).</summary>
	public static void Reset()
	{
		lock ( gate )
		{
			cached = null;
		}
	}

	/// <summary>The uncompressed template text (format: <see cref="RflTemplates.Parse"/>).</summary>
	public static string Text()
	{
		var deflated = Convert.FromBase64String( string.Concat( Packed ) );
		using var inflater = new DeflateStream( new MemoryStream( deflated ), CompressionMode.Decompress );
		using var text = new MemoryStream( deflated.Length * 6 );
		inflater.CopyTo( text );
		return Encoding.UTF8.GetString( text.GetBuffer(), 0, (int)text.Length );
	}
}
