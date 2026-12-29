namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// The archives one stage loads, grouped by role. Paths are game-relative archive paths as
/// master.levels stores them (<c>stage/w01a11/w01a11_misc.pac</c>, <c>EffectCommon.pac</c>). Within a group, and for
/// <see cref="All"/>, earlier archives win when several hold the same <c>name.ext</c>.
/// </summary>
public sealed class StageArchiveSet
{
	/// <summary>The stage code asked for (a stage-table name or a bare level name).</summary>
	public string Code { get; init; }

	/// <summary>Code of the terrain/collision/light level (stage table <c>stage</c>, default <see cref="Code"/>).</summary>
	public string ResourceCode { get; init; }

	/// <summary>Code whose level supplies the .path files (stage table <c>path</c>, default <see cref="ResourceCode"/>).</summary>
	public string PathCode { get; init; }

	/// <summary>Code of the object layout (stage table <c>gedit</c>, default <see cref="Code"/>).</summary>
	public string GeditCode { get; init; }

	/// <summary>The stage level's dependency closure, level first (pre-order, stored order, each once).</summary>
	public IReadOnlyList<string> StageLevels { get; init; }

	/// <summary>Archives of <see cref="StageLevels"/>: terrain (point clouds, models, btmesh, lights, probes, light field),
	/// <c>_misc</c> (paths, fxcol), sky, world common and floor objects.</summary>
	public IReadOnlyList<string> StageArchives { get; init; }

	/// <summary>Archives of the path level when <see cref="PathCode"/> differs from <see cref="ResourceCode"/> (w02c11,
	/// w05c11); empty otherwise, the paths then come from <see cref="StageArchives"/>.</summary>
	public IReadOnlyList<string> PathArchives { get; init; }

	/// <summary>
	/// Archives with the row's own collision when it wears another stage's scenery (<see cref="StageRow.CollisionCode"/>);
	/// empty otherwise, the collision then comes from <see cref="StageArchives"/>.
	/// </summary>
	public IReadOnlyList<string> CollisionArchives { get; init; }

	/// <summary>Object layout archives: the <c>&lt;gedit&gt;_gedit</c> level's, else <c>gedit/&lt;gedit&gt;_gedit.pac</c>.</summary>
	public IReadOnlyList<string> GeditArchives { get; init; }

	/// <summary>Archives of the always-loaded <c>resident</c> level (common objects, player, enemies, effects).</summary>
	public IReadOnlyList<string> ResidentArchives { get; init; }

	/// <summary>
	/// Archives no level of the stage leads to but the game's program loads: <c>ObjectIsland.pac</c> (models of island objects)
	/// when it exists, and in Sonic Frontiers what a kind of stage needs, like the Koco of an island.
	/// </summary>
	public IReadOnlyList<string> IslandArchives { get; init; }

	/// <summary>Archives listed by a level but absent from the game.</summary>
	public IReadOnlyList<string> Missing { get; init; }

	/// <summary>
	/// Whether the game has the stage at all: Sonic Frontiers' table still lists islands that were cut, with nothing but the
	/// common archives left of them.
	/// </summary>
	public bool Exists
	{
		get
		{
			foreach ( var pac in StageArchives )
				if ( pac.StartsWith( $"stage/{ResourceCode}/", StringComparison.OrdinalIgnoreCase ) && !Missing.Contains( pac, StringComparer.OrdinalIgnoreCase ) ) return true;
			return false;
		}
	}

	/// <summary>Every archive once, in priority order: stage, path, collision, gedit, resident, island.</summary>
	public IReadOnlyList<string> All
	{
		get
		{
			var all = new List<string>();
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var group in new[] { StageArchives, PathArchives, CollisionArchives, GeditArchives, ResidentArchives, IslandArchives } )
				foreach ( var pac in group )
					if ( seen.Add( pac ) ) all.Add( pac );
			return all;
		}
	}
}

/// <summary>
/// Stage composition over delegates, so any master.levels source works (the Reflection folder's <c>MasterLevel</c>:
/// dependencies = <c>LevelInfo.Dependencies</c>, resources = the <c>LevelResource.Path</c>s). With these rules every
/// point-cloud instance of every stage of the table resolves.
/// </summary>
public static class StageComposition
{
	/// <summary>The boot-time level every stage runs on top of.</summary>
	public const string ResidentLevel = "resident";

	/// <summary>Archive with the island-object models (not referenced by any level).</summary>
	public const string IslandArchive = "ObjectIsland.pac";

	/// <summary>
	/// Pre-order dependency closure: the level, then each dependency's closure in stored order, each level once.
	/// Unknown names are kept (the game lists a few levels it never defines); <paramref name="dependencies"/> may
	/// return null for them.
	/// </summary>
	public static List<string> LevelClosure( string root, Func<string, IEnumerable<string>> dependencies )
	{
		var order = new List<string>();
		var seen = new HashSet<string>( StringComparer.Ordinal );
		Visit( root, dependencies, order, seen, 0 );
		return order;
	}

	static void Visit( string level, Func<string, IEnumerable<string>> dependencies, List<string> order, HashSet<string> seen, int depth )
	{
		if ( string.IsNullOrEmpty( level ) || !seen.Add( level ) ) return;
		if ( depth > 256 ) throw new InvalidDataException( $"level dependencies nested deeper than 256 at {level}" );
		order.Add( level );
		var deps = dependencies( level );
		if ( deps == null ) return;
		foreach ( var dep in deps ) Visit( dep, dependencies, order, seen, depth + 1 );
	}

	/// <summary>The .pac resources of <paramref name="levels"/> in order, each once.</summary>
	public static List<string> ArchivesOf( IEnumerable<string> levels, Func<string, IEnumerable<string>> resources )
	{
		var result = new List<string>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var level in levels )
		{
			var list = resources( level );
			if ( list == null ) continue;
			foreach ( var path in list )
				if ( path != null && path.EndsWith( ".pac", StringComparison.OrdinalIgnoreCase ) && seen.Add( path ) ) result.Add( path );
		}
		return result;
	}

	/// <summary>Expands a stage-table row (see <see cref="StageRow"/> for the code defaults).</summary>
	public static StageArchiveSet Compose( StageRow row, Func<string, IEnumerable<string>> dependencies,
		Func<string, IEnumerable<string>> resources, Func<string, bool> archiveExists ) =>
		Compose( row.Name, row.ResourceCode, row.PathCode, row.GeditCode, row.CollisionCode, LevelsByKind( row ), dependencies, resources, archiveExists );

	/// <summary>
	/// Levels of Sonic Frontiers that no other level mentions: its program picks them by the kind of stage. The big ones, the
	/// common objects of islands and of cyberspace, aren't among them: the stages' own levels lead there. Shadow Generations
	/// has no such kinds.
	/// </summary>
	static List<string> LevelsByKind( StageRow row )
	{
		var levels = new List<string>();
		if ( row.HasAttr( "minigame" ) ) levels.AddRange( ["w2_common", "w3_common", "w9_common", "fishing", "gameparam_misc"] );
		else if ( row.HasAttr( "heightfield" ) )
		{
			// Every island has its own kind of Koco.
			levels.AddRange( ["kodamacommon", row.StageNo switch { 1 => "kodamaB", 2 => "kodamaC", _ => "kodamaA" }] );
			levels.AddRange( row.HasAttr( "extra" ) ? ["stage_islandobject_extra"] : ["kodamacrown"] );
			if ( row.StageNo == 4 ) levels.Add( "stage_islandobject_extra_w1r04" );
		}
		if ( row.HasAttr( "hacking" ) ) levels.Add( "hackingparam_misc" );
		if ( row.HasAttr( "mastertrial" ) ) levels.AddRange( ["mastertrial_misc", "kodamaexpert"] );
		if ( row.HasAttr( "bossrush" ) ) levels.AddRange( ["bossrush_misc", "kodamaexpertking"] );
		return levels;
	}

	/// <summary>
	/// Expands stage codes into archives. <paramref name="dependencies"/> and <paramref name="resources"/> describe
	/// master.levels (null for unknown levels); <paramref name="archiveExists"/> tells whether an archive path exists.
	/// Null codes default like the stage table: resource → code, path → resource, gedit → code.
	/// </summary>
	public static StageArchiveSet Compose( string code, string resourceCode, string pathCode, string geditCode,
		Func<string, IEnumerable<string>> dependencies, Func<string, IEnumerable<string>> resources, Func<string, bool> archiveExists ) =>
		Compose( code, resourceCode, pathCode, geditCode, null, [], dependencies, resources, archiveExists );

	static StageArchiveSet Compose( string code, string resourceCode, string pathCode, string geditCode, string collisionCode, IEnumerable<string> added,
		Func<string, IEnumerable<string>> dependencies, Func<string, IEnumerable<string>> resources, Func<string, bool> archiveExists )
	{
		if ( dependencies == null ) throw new ArgumentNullException( nameof( dependencies ) );
		if ( resources == null ) throw new ArgumentNullException( nameof( resources ) );
		if ( archiveExists == null ) throw new ArgumentNullException( nameof( archiveExists ) );
		resourceCode = string.IsNullOrEmpty( resourceCode ) ? code : resourceCode;
		pathCode = string.IsNullOrEmpty( pathCode ) ? resourceCode : pathCode;
		geditCode = string.IsNullOrEmpty( geditCode ) ? code : geditCode;

		var stageLevels = LevelClosure( resourceCode, dependencies );
		var stage = ArchivesOf( stageLevels, resources );
		var path = string.Equals( pathCode, resourceCode, StringComparison.Ordinal )
			? new List<string>()
			: ArchivesOf( LevelClosure( pathCode, dependencies ), resources );
		var collision = string.IsNullOrEmpty( collisionCode ) || string.Equals( collisionCode, resourceCode, StringComparison.Ordinal )
			? new List<string>()
			: ArchivesOf( [collisionCode + "_misc"], resources );
		var gedit = ArchivesOf( LevelClosure( geditCode + "_gedit", dependencies ), resources );
		if ( gedit.Count == 0 && archiveExists( $"gedit/{geditCode}_gedit.pac" ) ) gedit.Add( $"gedit/{geditCode}_gedit.pac" );
		var resident = ArchivesOf( LevelClosure( ResidentLevel, dependencies ), resources );
		var island = archiveExists( IslandArchive ) ? new List<string> { IslandArchive } : new List<string>();
		foreach ( var level in added )
			foreach ( var pac in ArchivesOf( LevelClosure( level, dependencies ), resources ) )
				if ( !stage.Contains( pac ) && !island.Contains( pac ) && archiveExists( pac ) ) island.Add( pac );

		var missing = new List<string>();
		foreach ( var group in new[] { stage, path, collision, gedit, resident } )
			foreach ( var pac in group )
				if ( !archiveExists( pac ) && !missing.Contains( pac ) ) missing.Add( pac );

		return new StageArchiveSet
		{
			Code = code,
			ResourceCode = resourceCode,
			PathCode = pathCode,
			GeditCode = geditCode,
			StageLevels = stageLevels,
			StageArchives = stage,
			PathArchives = path,
			CollisionArchives = collision,
			GeditArchives = gedit,
			ResidentArchives = resident,
			IslandArchives = island,
			Missing = missing,
		};
	}

	/// <summary>
	/// Indexes files by <c>name.ext</c> (case-insensitive) with the first occurrence winning, the game's rule when
	/// several loaded archives hold the same file. Feed it entries archive by archive in priority order.
	/// </summary>
	public static Dictionary<string, T> FirstWins<T>( IEnumerable<T> entries, Func<T, string> fileName )
	{
		var index = new Dictionary<string, T>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entry in entries )
		{
			var name = fileName( entry );
			if ( name != null ) index.TryAdd( name, entry );
		}
		return index;
	}
}
