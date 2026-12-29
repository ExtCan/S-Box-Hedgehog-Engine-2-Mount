namespace HedgehogEngine2.Formats;

/// <summary>
/// The reflection templates of Sonic Frontiers (exe 0x676BAE3A): the classes its object and settings files hold, the 536
/// gedit object types, 3 component types, 259 known .rfl files and the resource types with a fixed root class. The game's
/// files don't name their classes (no layout hash), so the file map decides. Works like <see cref="SxsgTemplates"/>; left
/// out is what only an editor would show (captions, widgets, ranges, C++ names).
/// </summary>
public static partial class FrontiersTemplates
{
	static readonly object gate = new();
	static RflTemplates cached;

	/// <summary>The parsed templates, parsed once and shared (see <see cref="SxsgTemplates.Get"/> for the hash).</summary>
	public static RflTemplates Get()
	{
		lock ( gate )
		{
			if ( cached == null || cached.TextHash != TextSha256 )
				cached = RflTemplates.Parse( Text(), TextSha256 );
			return cached;
		}
	}

	/// <summary>The uncompressed template text (format: <see cref="RflTemplates.Parse"/>).</summary>
	public static string Text() => RflTemplates.Unpack( Packed );
}
