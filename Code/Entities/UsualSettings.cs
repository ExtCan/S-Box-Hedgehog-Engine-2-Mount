using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// Somebody who wants to start with what the game's designers gave most of its kind: the stage to look in, the class, a setting
/// that tells the kind from others of the class, what is left out of the text, and, if not all are of the same use, how good one is.
/// </summary>
sealed record SettingsWish( string Stage, string Class, string Like, Func<string, string> Alone, Func<string, float> Worth = null );

/// <summary>
/// The settings a stage uses most, for what a player puts down from the menu. For its pictures the menu wants a hundred kinds at
/// once, dozens of them from the same island of up to 38,000 objects. So a stage is read once, for everyone in the menu who
/// has it as an example, and of its objects only theirs. What stays in memory are the answers.
/// </summary>
static class UsualSettings
{
	static readonly Dictionary<string, Task<Dictionary<SettingsWish, string>>> stages = new();

	static IEnumerable<SettingsWish> Wishes( He2Mount host ) =>
		NpcCatalogue.All.Where( k => k.Game == host.Ident ).Select( NpcPrefabLoader.WishOf ).Concat( ObjectSpawns.Of( host.Game ).Select( ObjectPrefabLoader.WishOf ) );

	/// <summary>The settings somebody wants, or null if the stage has none like that. Main thread.</summary>
	public static async Task<string> Of( He2Mount host, SettingsWish wish )
	{
		if ( wish.Class is null || wish.Stage is null ) return null;
		var key = $"{host.Ident}:{wish.Stage}";
		// One that was broken off, by leaving the game for example, is of no use to anybody else.
		if ( !stages.TryGetValue( key, out var reading ) || reading.IsCompleted && !reading.IsCompletedSuccessfully )
			stages[key] = reading = GameTask.RunInThreadAsync( () => Read( host, wish.Stage, Wishes( host ).Where( w => w.Stage == wish.Stage ).ToList() ) );
		return (await reading).GetValueOrDefault( wish );
	}

	public static void Clear( He2Mount host )
	{
		foreach ( var key in stages.Keys.Where( k => k.StartsWith( host.Ident + ":" ) ).ToList() ) stages.Remove( key );
	}

	static Dictionary<SettingsWish, string> Read( He2Mount host, string stage, List<SettingsWish> wishes )
	{
		var layers = host.Library.Get( $"gedit/{stage}_gedit" )?.OfExtension( "gedit" ).ToList() ?? new();
		var classes = wishes.Select( w => w.Class ).ToHashSet();
		var set = ObjectWorldSet.Read( layers, host.Templates, ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ), classes.Contains );
		var texts = set.Objects().Where( o => o.Parameters is not null ).GroupBy( o => o.Type ).ToDictionary( g => g.Key, g => g.Select( o => StageParameters.Write( o.Parameters ) ).ToList() );
		var answers = new Dictionary<SettingsWish, string>();
		foreach ( var wish in wishes.Distinct() )
		{
			if ( !texts.TryGetValue( wish.Class, out var all ) ) continue;
			var usual = all.Where( t => wish.Like is null || ("\n" + t).Contains( "\n" + wish.Like ) ).Select( wish.Alone )
				.GroupBy( t => t ).OrderByDescending( g => wish.Worth?.Invoke( g.Key ) ?? 0 ).ThenByDescending( g => g.Count() ).FirstOrDefault();
			if ( usual is not null ) answers[wish] = usual.Key;
		}
		return answers;
	}
}
