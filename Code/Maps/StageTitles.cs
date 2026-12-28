using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>The game's English texts by key, from its <c>.cnvrs-text</c> sheets.</summary>
sealed class GameText
{
	readonly Dictionary<string, string> texts = new();

	public string this[string key] => texts.GetValueOrDefault( key );

	/// <summary>Reads the sheets stage names are in.</summary>
	public static GameText Load( PacLibrary library )
	{
		var result = new GameText();
		result.Add( library.Get( "text/text_common_en" )?.Find( "Common", "cnvrs-text" ) );
		result.Add( library.Get( "text/text_common_en" )?.Find( "Challenge", "cnvrs-text" ) );
		result.Add( library.Get( "dlc/dlcmov/text/dlcmov_text_en" )?.Find( "DLC_ADD", "cnvrs-text" ) );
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
			texts[key] = new string( letters );
		}
	}
}

/// <summary>What the game calls its stages.</summary>
static class StageTitles
{
	/// <summary>"SPACE COLONY ARK ACT 1", challenges with their own name after it; the stage's code when it has none.</summary>
	public static string Of( StageRow row, GameText texts )
	{
		// Codes read w<world><kind><act><number>: a acts, b bosses (number 1: hard), c challenges, h hard challenges.
		var code = row.Name;
		if ( code.Length != 6 ) return code;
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
		// The hub's name only occurs inside longer texts.
		if ( code.StartsWith( "w09" ) ) return "WHITE SPACE";
		if ( world is null ) return code;

		var title = code.StartsWith( "w20" ) ? world : $"{world} {texts[$"COMMON_STAGE_ACT{act}"]}";
		return kind switch
		{
			'b' => number == '1' ? $"{world} {texts["COMMON_STAGE_HARD"]}" : world,
			'c' => $"{title}: {texts[code.StartsWith( "w20" ) ? $"CHALLENGE_NEWDLC_A{act}C{number}_TITLE" : $"CHALLENGE_Z{code[2]}A{act}C{number}_TITLE"]}",
			'h' => $"{title}: {texts[$"CHALLENGE_Z{code[2]}A{act}C1_TITLE_HARD"]}",
			_ => title,
		};
	}
}
