using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>The game's English texts by key, from its <c>.cnvrs-text</c> sheets.</summary>
sealed class GameText
{
	readonly Dictionary<string, string> texts = new();

	public string this[string key] => texts.GetValueOrDefault( key );

	/// <summary>Reads the sheets a game's stage names are in.</summary>
	public static GameText Load( He2Mount mount )
	{
		(string Archive, string Sheet)[] sheets = mount.Game == He2Game.Frontiers
			? [("text/text_common_en", "Glossary"), ("text/text_common_en", "ui_Menu"), ("text/text_common_en", "ui_Hud"),
				("text/text_objective_en", "Notice"), ("text/text_dlc_common_en", "TutorialText")]
			: [("text/text_common_en", "Common"), ("text/text_common_en", "Challenge"), ("dlc/dlcmov/text/dlcmov_text_en", "DLC_ADD")];
		var result = new GameText();
		foreach ( var (archive, sheet) in sheets ) result.Add( mount.Library.Get( archive )?.Find( sheet, "cnvrs-text" ) );
		return result;
	}

	void Add( PacEntry sheet )
	{
		if ( sheet is null ) return;
		var bina = BinaFile.Read( sheet.Read() );
		var r = bina.Reader();
		int count = r.U16( bina.DataStart + 2 );
		r.Position = bina.DataStart + 8;
		int entries = r.Offset64();
		for ( int i = 0; i < count; i++ )
		{
			r.Position = entries + i * 0x30 + 8;
			var key = r.StringOffset64();
			r.Position += 8;
			int text = r.Offset64();
			int length = r.I32();
			if ( key is null || text == 0 ) continue;
			var letters = new char[length];
			for ( int c = 0; c < length; c++ ) letters[c] = (char)r.U16( text + c * 2 );
			// Some begin with the name of an icon, closed by a zero.
			texts[key] = new string( letters )[(Array.LastIndexOf( letters, '\0' ) + 1)..].TrimStart();
		}
	}
}

/// <summary>What the game calls its stages.</summary>
static class StageTitles
{
	/// <summary>
	/// A stage of Sonic Frontiers: "Kronos Island", "Cyber Space 1-1", "Kronos Island Battle Rush". The game shows only the
	/// number of a cyberspace stage, and calls the place Cyber Space in its other texts. <paramref name="ground"/> is the
	/// stage whose scenery it uses, which may be itself. The stage's code when the game has no name for it.
	/// </summary>
	public static string OfFrontiers( StageRow row, StageRow ground, GameText texts )
	{
		if ( row.CyberName is { } number ) return $"Cyber Space {number}";
		// The islands in the order one visits them. The last chapter goes back to the last of them.
		var island = texts[$"gls_island_{row.StageNo + 1}"] ?? texts[$"gls_island_{ground.StageNo + 1}"];
		if ( row.HasAttr( "battlerush" ) ) return $"{island} {texts["menu_title_choice_battlerush_stagetitle"]}";
		// Three titans one after another, for the one who has passed the four trials.
		if ( row.HasAttr( "bossrush" ) ) return $"{texts["tu1000dlc_240"]} ({texts[$"hud_enemy_boss{ground.StageNo + 1}"]})";
		if ( row.HasAttr( "mastertrial" ) ) return texts[$"tu1000dlc_2{row.Name[^1] - '2'}0"];
		if ( row.HasAttr( "extra" ) && island is not null ) return $"{island} ({texts["tu1000dlc_250"]})";
		return island ?? texts[
			row.HasAttr( "lastboss" ) ? "hud_enemy_boss5"
			: row.HasAttr( "hacking" ) ? "menu_mapicon_hack"
			: row.HasAttr( "minigame" ) ? "menu_mapicon_fish"
			: row.HasAttr( "tutorial" ) ? "nt_practice_100" : ""] ?? row.Name;
	}

	/// <summary>
	/// "SPACE COLONY ARK ACT 1", in the capitals of the game's own labels. A challenge has its own name first and the stage
	/// in brackets: map pickers cut long titles off, and all the runs of one stage would read the same. The stage's code
	/// when the game has no name for it.
	/// </summary>
	public static string Of( StageRow row, GameText texts )
	{
		// Codes read w<world><kind><act><number>: a acts, b bosses (number 1: hard), c challenges, h hard challenges.
		var code = row.Name;
		if ( code.Length != 6 ) return code;
		// The hub has no label, only sentences name it.
		if ( code.StartsWith( "w09" ) ) return "White Space";
		char kind = code[3], act = code[4], number = code[5];
		var world = texts[code[..3] switch
		{
			"w01" => "COMMON_STAGE_SPACECOLONYARK",
			"w02" => "COMMON_STAGE_RAILCANYON",
			"w03" => "COMMON_STAGE_KINGDOMVALLEY",
			"w04" => "COMMON_STAGE_CITY",
			"w05" => "COMMON_STAGE_CHAOSISLAND",
			"w06" => "COMMON_STAGE_RADICALHIGHWAY",
			"w11" => "COMMON_STAGE_BOSSBIOLIZARD",
			"w12" => "COMMON_STAGE_BOSSMETALOVERLOAD",
			"w13" => "COMMON_STAGE_BOSSMEPHILES",
			"w14" => "COMMON_STAGE_BOSSPERFECTBLACKDOOM",
			"w20" => "COMMON_NEWDLC_STAGE_EXTRASTAGE_1",
			_ => "",
		}];
		if ( world is null ) return code;

		var hard = texts["COMMON_STAGE_HARD"] ?? "(HARD)";
		if ( kind == 'b' ) return number == '1' ? $"{world} {hard}" : world;

		// The DLC's texts begin with "[Extra]" and leave out the space after it.
		bool extra = code.StartsWith( "w20" );
		var stage = extra ? Spaced( world ) : $"{world} {texts[$"COMMON_STAGE_ACT{act}"]}";
		if ( kind is not ('c' or 'h') ) return stage;

		var name = texts[$"CHALLENGE_{(extra ? "NEWDLC_" : $"Z{code[2]}")}A{act}C{number}_TITLE{(kind == 'h' ? "_HARD" : "")}"];
		if ( name is null ) return $"{stage} {code}";
		name = Spaced( name );
		// The game writes it at the end, where it would be cut off.
		if ( kind == 'h' ) name = $"{hard} {name.Replace( hard, "" ).Trim()}";
		// Once is enough.
		return $"{name} ({stage[(stage.IndexOf( ']' ) + 1)..].Trim()})";
	}

	static string Spaced( string title ) => title.Replace( "]", "] " ).Replace( "]  ", "] " );
}
