namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// The stage table: <c>script/script_resident.pac</c> → <c>stagedata.lua</c> + <c>stagedata_dlcadd.lua</c>, global
/// <c>stages = { {...}, ... }</c> (Shift-JIS text; only comments are non-ASCII). Rows are sorted by stage_no (stable;
/// rows without one, the event stage w01m15, last). SxSG has 54 rows: 53 playable (stage_no 0..52) plus w01m15. Sonic
/// Frontiers has 67: only its six islands have a stage_no (its cyberspace has its own numbers), two names occur twice, and
/// two rows are islands that never made it into the game.
/// </summary>
public sealed class StageTable
{
	/// <summary>Archive holding the stage scripts, by <see cref="PacArchive.Key"/>.</summary>
	public const string ArchiveKey = "script/script_resident";

	public IReadOnlyList<StageRow> Rows { get; }

	/// <summary>
	/// The stages a player can enter, each name once: in SxSG the rows with a stage_no (the stage select's 53 entries), in
	/// Sonic Frontiers, which doesn't number most of its stages, every row.
	/// </summary>
	public IReadOnlyList<StageRow> Playable { get; }

	readonly Dictionary<string, StageRow> byName = new( StringComparer.OrdinalIgnoreCase );

	StageTable( List<StageRow> rows )
	{
		Rows = rows;
		foreach ( var row in rows )
			if ( row.Name != null ) byName.TryAdd( row.Name, row );
		bool numbered = !rows.Any( r => r.CyberStageNo != null );
		Playable = rows.Where( r => numbered ? r.StageNo != null : r.Name != null && byName[r.Name] == r ).ToList();
	}

	/// <summary>A row by stage code (case-insensitive), or null.</summary>
	public StageRow Find( string name ) => name != null && byName.TryGetValue( name, out var row ) ? row : null;

	/// <summary>Parses stage scripts (file name, bytes), in load order.</summary>
	public static StageTable Read( IEnumerable<KeyValuePair<string, byte[]>> scripts )
	{
		var rows = new List<StageRow>();
		var errors = new List<string>();
		int read = 0;
		foreach ( var script in scripts )
		{
			try
			{
				var stages = LuaTableParser.Global( LuaTableParser.Parse( script.Value ), "stages" );
				if ( stages.Kind != LuaValueKind.Table ) throw new InvalidDataException( "no 'stages' table" );
				foreach ( var item in stages.Table.Items )
					if ( item.Kind == LuaValueKind.Table ) rows.Add( new StageRow( item.Table, script.Key ) );
				read++;
			}
			// One broken script costs its own rows, not the others'
			catch ( Exception e ) { errors.Add( $"{script.Key}: {e.Message}" ); }
		}
		if ( read == 0 && errors.Count > 0 ) throw new InvalidDataException( string.Join( "; ", errors ) );
		return new StageTable( rows.OrderBy( r => r.StageNo ?? 999 ).ToList() ) { Errors = errors };
	}

	/// <summary>Scripts that couldn't be read ("file: message"); their rows are missing.</summary>
	public IReadOnlyList<string> Errors { get; private init; }

	/// <summary>
	/// Reads every <c>stagedata*.lua</c> of <see cref="ArchiveKey"/> in archive order, or returns null if the archive
	/// is missing.
	/// </summary>
	public static StageTable Load( PacLibrary library )
	{
		var archive = library.Get( ArchiveKey );
		if ( archive == null ) return null;
		var scripts = new List<KeyValuePair<string, byte[]>>();
		foreach ( var entry in archive.Entries )
			if ( string.Equals( entry.Ext, "lua", StringComparison.OrdinalIgnoreCase ) && entry.Name.StartsWith( "stagedata", StringComparison.OrdinalIgnoreCase ) )
			{
				// A script whose bytes can't be had is as broken as one that can't be parsed
				byte[] bytes;
				try { bytes = entry.Read(); }
				catch ( Exception ) { bytes = Array.Empty<byte>(); }
				scripts.Add( new KeyValuePair<string, byte[]>( entry.FileName, bytes ) );
			}
		return Read( scripts );
	}
}

/// <summary>
/// One row of the stage table. Field meanings from the script's own header. The
/// three resource codes default as the game does: stage → name, path → stage → name, gedit → name.
/// </summary>
public sealed class StageRow
{
	public StageRow( LuaTable fields, string source )
	{
		Fields = fields;
		Source = source;
	}

	/// <summary>Every field as parsed (including ones this class has no property for).</summary>
	public LuaTable Fields { get; }

	/// <summary>Script file the row came from (<c>stagedata.lua</c> or <c>stagedata_dlcadd.lua</c>).</summary>
	public string Source { get; }

	/// <summary>Stage code, the unique id menus and saves use (e.g. <c>w01a11</c>).</summary>
	public string Name => Fields["name"].AsString;

	/// <summary>The <c>stage</c> field as written (null if absent).</summary>
	public string StageField => Fields["stage"].AsString;

	/// <summary>The <c>path</c> field as written (null if absent).</summary>
	public string PathField => Fields["path"].AsString;

	/// <summary>The <c>gedit</c> field as written (null if absent).</summary>
	public string GeditField => Fields["gedit"].AsString;

	/// <summary>Code of the stage resources (terrain, collision, lights): <c>stage</c>, default <see cref="Name"/>.</summary>
	public string ResourceCode => NonEmpty( StageField ) ?? Name;

	/// <summary>Code of the path resources (.path in its <c>_misc</c>): <c>path</c>, default <see cref="ResourceCode"/>.</summary>
	public string PathCode => NonEmpty( PathField ) ?? ResourceCode;

	/// <summary>Code of the object layout (<c>gedit/&lt;code&gt;_gedit.pac</c>): <c>gedit</c>, default <see cref="Name"/>.</summary>
	public string GeditCode => NonEmpty( GeditField ) ?? Name;

	/// <summary>
	/// Code of the stage whose <c>_misc</c> holds the collision. The harder cyberspace stages of Sonic Frontiers (attribute
	/// changeNewCol) wear the scenery of an older one but have ground of their own.
	/// </summary>
	public string CollisionCode => HasAttr( "changeNewCol" ) ? Name : ResourceCode;

	/// <summary>
	/// Whether a file of the stage counts in this row: some rows of Sonic Frontiers do without the deadly ground, the invisible
	/// walls or the rails of the stage they are made from.
	/// </summary>
	public bool Uses( string file, string extension ) => extension switch
	{
		"btmesh" => !(HasAttr( "deleteFalldeadCol" ) && file.EndsWith( "_falldead_col", StringComparison.OrdinalIgnoreCase ))
			&& !(HasAttr( "deleteAirwallCol" ) && file.EndsWith( "_airwall_col", StringComparison.OrdinalIgnoreCase )),
		"path" => !(HasAttr( "deleteGrindrail" ) && file.EndsWith( "_gr_path", StringComparison.OrdinalIgnoreCase )),
		_ => true,
	};

	/// <summary>Unique sequential number, 0-based; null for the event stage w01m15.</summary>
	public int? StageNo => Fields["stage_no"].AsInt;

	/// <summary>
	/// Attributes. SxSG: pointcloud, autosave, whitespace (hub), boss, usespeedlinefolloweffect, iblCaptureWithSvCol. Sonic
	/// Frontiers: cyber (cyberspace), heightfield and navmesh (islands), extra (the last chapter's), battlerush, bossrush,
	/// mastertrial, minigame (fishing), hacking, lastboss, tutorial, sideview, boarding, lava, deleteFalldeadCol,
	/// deleteAirwallCol, deleteGrindrail, changeNewCol, and the characters one can play as.
	/// </summary>
	public string[] Attrs => Fields.Strings( "attrs" );

	public bool HasAttr( string attr ) => Array.IndexOf( Attrs, attr ) >= 0;

	/// <summary>Number of a cyberspace stage of Sonic Frontiers, 0-based; null for everything else.</summary>
	public int? CyberStageNo => Fields["cyber_stage_no"].AsInt;

	/// <summary>What the results call a cyberspace stage of Sonic Frontiers: 1-1.</summary>
	public string CyberName => Fields["cyber_name"].AsString;

	/// <summary>BGM cue name (null = the default rule).</summary>
	public string Bgm => Fields["bgm"].AsString;

	/// <summary>Time limit in seconds, if any.</summary>
	public double? TimeLimit => Fields["timelimit"].AsNumber;

	/// <summary>Length of the start noise effect in seconds (default 2.0).</summary>
	public double NoiseTime => Fields["noisetime"].AsNumber ?? 2.0;

	/// <summary>Clear condition: goal or time (null = default).</summary>
	public string Clear => Fields["clear"].AsString;

	/// <summary>Up to 5 missions: goal, rank, nodamage, ring, redring.</summary>
	public string[] Mission => Fields.Strings( "mission" );

	/// <summary>Rings needed for the ring mission.</summary>
	public double? RingMission => Fields["ring_mission"].AsNumber;

	/// <summary>Rank thresholds in seconds for S, A, B, C, D.</summary>
	public double[] Rank => Fields.Numbers( "rank" );

	/// <summary>Result-screen stage name (provisional); see <see cref="LuaValue.Raw"/> for non-ASCII text.</summary>
	public string StageName => Fields["stage_name"].AsString;

	/// <summary>Scene parameter (NeedleFxSceneData) name to use.</summary>
	public string SceneParamName => Fields["scene_param_name"].AsString;

	/// <summary>Stage to search the scene parameters in (development only).</summary>
	public string SceneParamStage => Fields["scene_param_stage"].AsString;

	/// <summary>Scene parameter slot to start in.</summary>
	public int? DefaultSceneParamNo => Fields["default_scene_param_no"].AsInt;

	/// <summary>Death height (Y); overrides the scene parameters' stageConfig.common.deadline.</summary>
	public double? DeadHeight => Fields["deadheight"].AsNumber;

	static string NonEmpty( string s ) => string.IsNullOrEmpty( s ) ? null : s;

	public override string ToString() => $"{StageNo} {Name} (stage {ResourceCode}, path {PathCode}, gedit {GeditCode})";
}
