namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>A cue together with the sheet it is in.</summary>
public readonly struct AcbCueRef
{
	public readonly AcbCueSheet Sheet;
	public readonly AcbCue Cue;
	public AcbCueRef( AcbCueSheet sheet, AcbCue cue ) { Sheet = sheet; Cue = cue; }
	public bool IsValid => Sheet != null && Cue != null;
	public override string ToString() => IsValid ? $"{Sheet.Path}:{Cue.Name}" : "(none)";
}

/// <summary>
/// Every cue sheet of a game. SxSG keeps its .acb/.awb files loose under <c>sound/</c> (75 sheets, 10 stream banks) and
/// <c>dlc/</c> (15 sheets, 5 stream banks), next to the single <c>sound/boot_sound/Miller_Shadow_SE.acf</c>.
/// <para>
/// The game plays cues by name and searches every loaded sheet (hh::snd::SoundManagerCri), so <see cref="FindCue"/>
/// looks a name up across all sheets, case-insensitively. Names are unique except for voice lines kept per language
/// and in DLC copies; those resolve to, in order: the preferred <see cref="Language"/> (or a sheet without a language),
/// a sheet that isn't an ad-lib take, a base-game sheet over a DLC one, then path order.
/// </para>
/// <para>
/// Sonic Frontiers has more doubles: its four playable characters' sheets (<c>se_rangers_player_sonic</c>, <c>_amy</c>,
/// <c>_tails</c>, <c>_knuckles</c>) use the same cue names, so ask for those with the sheet (<see cref="FindCue(string, string)"/>).
/// </para>
/// Thread-safe after <see cref="Scan"/> (except setting <see cref="Language"/>).
/// </summary>
public sealed class AcbLibrary
{
	public IGameFiles Files { get; }
	public IReadOnlyList<AcbCueSheet> Sheets => sheets;

	/// <summary>Sheets or stream banks that failed to load ("path: message").</summary>
	public IReadOnlyList<string> Errors => errors;

	/// <summary>The project's .acf, or null when none was found.</summary>
	public AcfConfig Config { get; private set; }

	/// <summary>Preferred voice language (<c>en</c>, <c>ja</c>, <c>de</c>, <c>es</c>, <c>fr</c>, <c>it</c>).</summary>
	public string Language { get; set; } = "en";

	/// <summary>HCA key for decoding (0 = unencrypted, right for both games).</summary>
	public ulong Key { get; set; }

	readonly List<AcbCueSheet> sheets = new();
	readonly List<string> errors = new();
	readonly Dictionary<string, AcbCueSheet> byPath = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<AcbCueSheet>> byHeaderName = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<AcbCueRef>> cues = new( StringComparer.OrdinalIgnoreCase );

	AcbLibrary( IGameFiles files ) => Files = files;

	/// <summary>
	/// Opens every <c>*.acb</c> under <paramref name="folders"/> (default <c>sound</c> and <c>dlc</c>) and the first
	/// <c>*.acf</c> in that order (a DLC may bring an older copy). Each sheet maps to its stream bank through its StreamAwbHash name (<c>&lt;name&gt;.awb</c> beside it).
	/// <paramref name="parallelFor"/> runs a body for 0..n-1, possibly concurrently; null runs it in sequence.
	/// </summary>
	public static AcbLibrary Scan( IGameFiles files, Action<int, Action<int>> parallelFor = null, params string[] folders )
	{
		if ( folders == null || folders.Length == 0 ) folders = new[] { "sound", "dlc" };
		var lib = new AcbLibrary( files );
		var paths = new List<string>();
		var acfs = new List<string>();
		foreach ( var folder in folders )
		{
			paths.AddRange( files.FindFiles( folder, "*.acb", true ) );
			acfs.AddRange( files.FindFiles( folder, "*.acf", true ).OrderBy( p => p, StringComparer.OrdinalIgnoreCase ) );
		}
		paths = paths.Select( p => p.Replace( '\\', '/' ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		paths.Sort( StringComparer.OrdinalIgnoreCase );

		var opened = new AcbCueSheet[paths.Count];
		var failures = new string[paths.Count];
		void OpenOne( int i )
		{
			try { opened[i] = AcbCueSheet.Open( files, paths[i] ); }
			catch ( Exception ex ) { failures[i] = $"{paths[i]}: {ex.Message}"; }
		}
		if ( parallelFor != null ) parallelFor( paths.Count, OpenOne );
		else for ( int i = 0; i < paths.Count; i++ ) OpenOne( i );

		for ( int i = 0; i < paths.Count; i++ )
		{
			if ( failures[i] != null ) lib.errors.Add( failures[i] );
			if ( opened[i] == null ) continue;
			foreach ( var w in opened[i].Warnings ) lib.errors.Add( $"{paths[i]}: {w}" );
			lib.Add( opened[i] );
		}
		if ( acfs.Count > 0 )
		{
			try { lib.Config = AcfConfig.Open( files, acfs[0].Replace( '\\', '/' ) ); }
			catch ( Exception ex ) { lib.errors.Add( $"{acfs[0]}: {ex.Message}" ); }
		}
		return lib;
	}

	/// <summary>A library over sheets opened elsewhere (tests, sheets from archives).</summary>
	public static AcbLibrary FromSheets( IGameFiles files, IEnumerable<AcbCueSheet> list, AcfConfig config = null )
	{
		var lib = new AcbLibrary( files ) { Config = config };
		foreach ( var sheet in list ) lib.Add( sheet );
		return lib;
	}

	void Add( AcbCueSheet sheet )
	{
		sheets.Add( sheet );
		byPath.TryAdd( sheet.FileName, sheet );
		byPath.TryAdd( sheet.Path, sheet );
		if ( !string.IsNullOrEmpty( sheet.Name ) )
		{
			// Language copies share their Header name (vo_miller_shadow_en/_ja... are all "vo_miller_shadow").
			if ( !byHeaderName.TryGetValue( sheet.Name, out var list ) ) byHeaderName[sheet.Name] = list = new List<AcbCueSheet>( 1 );
			list.Add( sheet );
		}
		foreach ( var cue in sheet.Cues )
		{
			if ( string.IsNullOrEmpty( cue.Name ) ) continue;
			if ( !cues.TryGetValue( cue.Name, out var list ) ) cues[cue.Name] = list = new List<AcbCueRef>( 1 );
			list.Add( new AcbCueRef( sheet, cue ) );
		}
	}

	/// <summary>
	/// A sheet by path (<c>sound/.../x.acb</c>), file name (<c>se_miller_enemy00_common</c>, <c>vo_miller_shadow_ja</c>) or
	/// Header name (<c>vo_miller_shadow</c>: the copy in the preferred <see cref="Language"/>); null if unknown.
	/// </summary>
	public AcbCueSheet GetSheet( string nameOrPath )
	{
		if ( string.IsNullOrEmpty( nameOrPath ) ) return null;
		string key = nameOrPath.Replace( '\\', '/' ).TrimStart( '/' );
		if ( byPath.TryGetValue( key, out var sheet ) ) return sheet;
		if ( key.EndsWith( ".acb", StringComparison.OrdinalIgnoreCase ) && byPath.TryGetValue( key[..^4], out sheet ) ) return sheet;
		if ( byHeaderName.TryGetValue( key, out var list ) ) return Preferred( list, s => s ).First();
		// A partial path such as "w09_sound/se_miller_event".
		string suffix = "/" + (key.EndsWith( ".acb", StringComparison.OrdinalIgnoreCase ) ? key : key + ".acb");
		return sheets.Find( s => s.Path.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) );
	}

	/// <summary>Every sheet that has a cue with this name, best match first (see the class remarks).</summary>
	public IReadOnlyList<AcbCueRef> FindAllCues( string name )
	{
		if ( name == null || !cues.TryGetValue( name, out var list ) ) return Array.Empty<AcbCueRef>();
		return list.Count == 1 ? list : Preferred( list, r => r.Sheet ).ToList();
	}

	/// <summary>Preferred language (or none), then not ad-lib, then base game, then path.</summary>
	IEnumerable<T> Preferred<T>( IEnumerable<T> items, Func<T, AcbCueSheet> sheetOf )
	{
		string language = Language;
		return items.OrderBy( x => sheetOf( x ).Language == null || string.Equals( sheetOf( x ).Language, language, StringComparison.OrdinalIgnoreCase ) ? 0 : 1 )
			.ThenBy( x => sheetOf( x ).IsAdlib ? 1 : 0 )
			.ThenBy( x => sheetOf( x ).IsDlc ? 1 : 0 )
			.ThenBy( x => sheetOf( x ).Path, StringComparer.OrdinalIgnoreCase );
	}

	/// <summary>The cue the game would play for a name, or an invalid ref when no sheet has it.</summary>
	public AcbCueRef FindCue( string name )
	{
		var all = FindAllCues( name );
		return all.Count > 0 ? all[0] : default;
	}

	/// <summary>A cue by name within one sheet first (as a sound source tied to a sheet would), then anywhere.</summary>
	public AcbCueRef FindCue( string name, string preferredSheet )
	{
		var sheet = GetSheet( preferredSheet );
		var cue = sheet?.FindCue( name );
		return cue != null ? new AcbCueRef( sheet, cue ) : FindCue( name );
	}

	/// <summary>The playback plan of a cue by name (searched across all sheets), or null when no sheet has it.</summary>
	public CuePlan Plan( string name )
	{
		var r = FindCue( name );
		return r.IsValid ? r.Sheet.GetPlan( r.Cue ) : null;
	}

	/// <summary>The cue an action is aimed at: in the sheet it names, else in the one it comes from. Older sheets name it by id only.</summary>
	public AcbCueRef TargetOf( AcbCueSheet from, AcbAction action )
	{
		var sheet = string.IsNullOrEmpty( action.TargetAcbName ) || action.TargetAcbName == from.Name ? from : GetSheet( action.TargetAcbName );
		return new AcbCueRef( sheet, sheet?.FindCue( action.TargetName ) ?? sheet?.CueById( action.TargetId ) );
	}

	/// <summary>Decodes a plan voice's waveform with the library's key (see <see cref="AcbCueSheet.DecodeWaveform"/>).</summary>
	public HcaAudio Decode( CuePlanVoice voice, bool stopAtLoopEnd = false ) => voice.Decode( Key, stopAtLoopEnd );

	/// <summary>Every distinct cue name across all sheets.</summary>
	public IEnumerable<string> CueNames => cues.Keys;

	public override string ToString() => $"{sheets.Count} cue sheets, {cues.Count} cue names, {errors.Count} errors";
}
