namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;

/// <summary>
/// Which object layers of a stage (its .gedit files) are there when a player arrives. Both games switch layers by name while
/// one plays: Shadow Generations has "disable" ones, Sonic Frontiers names many more after what they are for.
/// </summary>
public static class StageLayers
{
	/// <summary>Whether a layer is on from the start.</summary>
	public static bool StartsOn( StageRow row, string layer )
	{
		// The game switches these on when something happens.
		if ( Contains( layer, "disable" ) || Contains( layer, "_event" ) ) return false;
		// Help for the easy difficulty, and balloons for the game's birthday.
		if ( Ends( layer, "_easy" ) || Ends( layer, "_birthday" ) ) return false;
		// How a titan first shows up plays once, before the titan itself is there; the numbered ones are the parts of its fight.
		if ( Contains( layer, "_plan_boss_" ) && (Ends( layer, "_firstcontact" ) || Number( layer ) is not null) ) return false;
		// The training rooms all lie in the same place, one for each lesson: the first is an empty one. Fishing has a scene for
		// every island, with a Sonic in each.
		if ( Contains( layer, "_obj_area" ) && (row.HasAttr( "tutorial" ) || row.HasAttr( "minigame" )) ) return Number( layer ) == (row.HasAttr( "tutorial" ) ? 1 : 0);
		// The waves of a battle rush come one after another.
		return Wave( row, layer ) is null or 0;
	}

	/// <summary>Which wave of a battle or boss rush a layer is, from 0; null if it isn't one.</summary>
	public static int? Wave( StageRow row, string layer ) =>
		(row.HasAttr( "battlerush" ) || row.HasAttr( "bossrush" )) && Contains( layer, "_plan_action_" ) ? Number( layer ) : null;

	static bool Contains( string layer, string part ) => layer.Contains( part, StringComparison.OrdinalIgnoreCase );
	static bool Ends( string layer, string part ) => layer.EndsWith( part, StringComparison.OrdinalIgnoreCase );

	/// <summary>The number a name ends in.</summary>
	static int? Number( string layer )
	{
		int digits = layer.Length;
		while ( digits > 0 && char.IsAsciiDigit( layer[digits - 1] ) ) digits--;
		return int.TryParse( layer.AsSpan( digits ), out int number ) ? number : null;
	}
}
