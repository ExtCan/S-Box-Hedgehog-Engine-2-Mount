using System;
using System.Diagnostics;
using Sandbox.Diagnostics;

namespace HedgehogEngine2;

/// <summary>
/// For finding out why a stage takes long or never opens: on demand a line in the log when a step of making it begins, so that
/// the last one names the step that doesn't end, and a way to leave parts of it out.
/// </summary>
static class StageSteps
{
	/// <summary>
	/// Parts by the names they have in the log, or how those end: "scenery" is the streamed one too. It counts for a stage that is
	/// built anew: the engine keeps a built one until the game that uses it ends.
	/// </summary>
	[ConVar( "he2_stage_without", Help = "What stages of Hedgehog Engine 2 do without that are built from now on, for example: objects, scenery, ground look, collision, light, music, navigation." )]
	public static string Without { get; set; } = "";

	/// <summary>Off for players: a stage then has one line in the log, with how long it took.</summary>
	[ConVar( "he2_stage_log", Help = "Writes a line into the log when a step of making a stage of Hedgehog Engine 2 begins, with the time and the memory of the whole program." )]
	public static bool Detailed { get; set; }

	public static bool LeavesOut( string part ) =>
		Without?.Split( ',' ).Any( name => name.Trim() is { Length: > 0 } end && part.EndsWith( end, StringComparison.OrdinalIgnoreCase ) ) == true;

	static readonly Stopwatch clock = Stopwatch.StartNew();

	/// <summary>
	/// Writes down that a step begins, if that is wanted; any thread. The time counts from the <paramref name="first"/> step of the stage that was
	/// built last. The memory is that of the whole program at its last frame, so it stands still while a scene is built in one go.
	/// </summary>
	public static void Begin( string stage, string step, bool first = false )
	{
		if ( first ) clock.Restart();
		if ( Detailed ) Log.Info( $"{stage}: {clock.Elapsed.TotalSeconds:0.00} s, {PerformanceStats.ApproximateProcessMemoryUsage / (1024 * 1024)} MB: {step}" );
	}

	/// <summary>Does something that holds up the picture, and writes down what took longer than a frame should, if that is wanted.</summary>
	public static T Timed<T>( string stage, string step, Func<T> act )
	{
		var begin = clock.Elapsed;
		var made = act();
		if ( Detailed && (clock.Elapsed - begin).TotalMilliseconds is > 8 and var took ) Begin( stage, $"{took:0} ms for {step}" );
		return made;
	}
}
