namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// The game's level list (ResMasterLevel v0, <c>master.mlevel</c> inside the PACx file <c>hedgehog/level/master.levels</c>):
/// every loadable "level", the resources (archives and loose files) it loads and the levels it depends on. A stage is
/// played by loading its level(s) with all dependencies first, so this is the exact set of archives behind a map.
/// Which levels a stage uses comes from the stage table (<c>stagedata.lua</c>, see <see cref="StageLevels"/>).
/// BINA v2 container; offsets relative to the data start:
/// <code>
/// MasterLevelData   +0x00 "LMEH"  +0x04 u32 version (0)  +0x08 i32 levelCount  +0x10 LevelData** levels
/// LevelData (0x28)  +0x00 char* name  +0x08 i32 resourceCount  +0x0C i32 dependencyCount  +0x10 ResourceData** resources
///                   +0x18 DependencyData** dependencies  +0x20 bool isPublic  +0x21 bool hasResources
/// ResourceData      +0x00 char* path (relative to the data root)  +0x08 char* resourceType ("" in all)  +0x10 u64 0
/// DependencyData    +0x00 char* levelName  +0x08 u64 0
/// </code>
/// </summary>
public sealed class MasterLevel
{
	/// <summary>"LMEH" as a little-endian u32.</summary>
	public const uint Magic = 0x48454D4C;

	/// <summary>Archive holding the level list, by <see cref="PacArchive.Key"/>.</summary>
	public const string ArchiveKey = "hedgehog/level/master.levels";

	/// <summary>Name of the level list inside that archive.</summary>
	public const string FileName = "master.mlevel";

	public uint Version { get; }
	public IReadOnlyList<MasterLevelInfo> Levels => levels;

	/// <summary>Data-relative positions of every non-null pointer field read (for <see cref="BinaRelocations.Compare"/>).</summary>
	public IReadOnlyList<long> PointerFields { get; }

	public BinaFile Bina { get; }

	readonly List<MasterLevelInfo> levels;
	readonly Dictionary<string, MasterLevelInfo> byName = new( StringComparer.OrdinalIgnoreCase );

	MasterLevel( uint version, List<MasterLevelInfo> levels, IReadOnlyList<long> pointers, BinaFile bina )
	{
		Version = version;
		this.levels = levels;
		PointerFields = pointers;
		Bina = bina;
		foreach ( var level in levels ) byName.TryAdd( level.Name, level );
		foreach ( var level in levels )
		{
			var resolved = new List<MasterLevelInfo>( level.Dependencies.Count );
			foreach ( var name in level.Dependencies )
				if ( byName.TryGetValue( name, out var dep ) ) resolved.Add( dep );
			level.DependencyLevels = resolved;
		}
	}

	/// <summary>A level by name (case-insensitive), or null.</summary>
	public MasterLevelInfo Get( string name ) => name != null && byName.TryGetValue( name, out var level ) ? level : null;

	/// <summary>Reads <c>master.mlevel</c> from the game's archives, or returns null if the archive is missing.</summary>
	public static MasterLevel Load( PacLibrary library )
	{
		var entry = library.Get( ArchiveKey )?.Find( FileName );
		return entry == null ? null : Read( entry.Read() );
	}

	/// <summary>
	/// Reads a <c>master.mlevel</c> file. Throws <see cref="InvalidDataException"/> for damaged files and
	/// <see cref="NotSupportedException"/> for other versions and big-endian or non-v2 BINA containers.
	/// </summary>
	public static MasterLevel Read( byte[] file )
	{
		var bina = BinaRelocations.ReadChecked( file );
		var reader = new RflReader( null, bina );
		var d = bina.Data;
		int b = bina.DataStart;
		if ( bina.StringTableOffset < 0x18 || BitConverter.ToUInt32( d, b ) != Magic ) throw new InvalidDataException( "not a ResMasterLevel (no LMEH)" );
		uint version = BitConverter.ToUInt32( d, b + 4 );
		if ( version != 0 ) throw new NotSupportedException( $"ResMasterLevel version {version} is not supported" );
		int count = BitConverter.ToInt32( d, b + 8 );
		long array = reader.ReadPointer( 0x10 );
		if ( count < 0 || count > 1 << 20 || count > 0 && array == 0 ) throw new InvalidDataException( $"bad level array (pointer 0x{array:X}, count {count})" );

		var list = new List<MasterLevelInfo>( Math.Min( count, 4096 ) );
		for ( int i = 0; i < count; i++ )
		{
			long l = reader.ReadPointer( array + 8L * i );
			int at = Check( reader, l, 0x22, $"level {i}" );
			long name = reader.ReadPointer( l );
			int resourceCount = BitConverter.ToInt32( d, at + 8 );
			int dependencyCount = BitConverter.ToInt32( d, at + 0x0C );
			long resources = reader.ReadPointer( l + 0x10 );
			long dependencies = reader.ReadPointer( l + 0x18 );
			var level = new MasterLevelInfo
			{
				Index = i,
				Name = name != 0 ? reader.ReadString( name ) : "",
				IsPublic = d[at + 0x20] != 0,
				HasResources = d[at + 0x21] != 0,
			};
			if ( resourceCount < 0 || resourceCount > 1 << 16 || dependencyCount < 0 || dependencyCount > 1 << 16
				|| resourceCount > 0 && resources == 0 || dependencyCount > 0 && dependencies == 0 )
				throw new InvalidDataException( $"level {level.Name}: {resourceCount} resources, {dependencyCount} dependencies" );

			var res = new List<MasterLevelResource>( resourceCount );
			for ( int k = 0; k < resourceCount; k++ )
			{
				long r = reader.ReadPointer( resources + 8L * k );
				int rat = Check( reader, r, 0x18, $"level {level.Name} resource {k}" );
				long path = reader.ReadPointer( r );
				long type = reader.ReadPointer( r + 8 );
				res.Add( new MasterLevelResource
				{
					Level = level,
					Path = path != 0 ? reader.ReadString( path ) : "",
					ResourceType = type != 0 ? reader.ReadString( type ) : "",
					Unknown = BitConverter.ToUInt64( d, rat + 0x10 ),
				} );
			}
			level.Resources = res;

			var deps = new List<string>( dependencyCount );
			for ( int k = 0; k < dependencyCount; k++ )
			{
				long dep = reader.ReadPointer( dependencies + 8L * k );
				Check( reader, dep, 0x10, $"level {level.Name} dependency {k}" );
				long depName = reader.ReadPointer( dep );
				deps.Add( depName != 0 ? reader.ReadString( depName ) : "" );
			}
			level.Dependencies = deps;
			list.Add( level );
		}
		return new MasterLevel( version, list, reader.Pointers, bina );
	}

	/// <summary>
	/// The levels to load for <paramref name="roots"/>, dependencies before the levels needing them (depth-first, each
	/// dependency list in stored order, each level once). Unknown names are skipped.
	/// </summary>
	public List<MasterLevelInfo> LoadOrder( IEnumerable<string> roots )
	{
		var order = new List<MasterLevelInfo>();
		var seen = new HashSet<MasterLevelInfo>();
		foreach ( var name in roots )
			Visit( Get( name ), order, seen, 0 );
		return order;
	}

	/// <summary>The resources of <see cref="LoadOrder"/>'s levels, in that order, each path once.</summary>
	public List<MasterLevelResource> Resources( IEnumerable<string> roots )
	{
		var result = new List<MasterLevelResource>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var level in LoadOrder( roots ) )
			foreach ( var r in level.Resources )
				if ( seen.Add( r.Path ) ) result.Add( r );
		return result;
	}

	/// <summary>
	/// The root levels of a playable stage, those that exist: its resource level (terrain, collision, lights, sky, stage
	/// objects), the stage's own level when that is another one (w02c11 and w05c11 keep their own paths there), and its
	/// object layout level <c>&lt;gedit&gt;_gedit</c>. The codes come from the stage table, <c>stagedata.lua</c> in
	/// <c>script/script_resident.pac</c> (fields <c>stage</c> and <c>gedit</c>, both defaulting to the stage code; the Level
	/// topic's <c>StageRow.ResourceCode</c> and <c>StageRow.GeditCode</c>). Challenge acts (e.g. w01c11 → stage w01a11) and
	/// hard boss rematches (wXXb11 → wXXb10) have no terrain level of their own, so without
	/// <paramref name="resourceCode"/> only their object layout is found. The boot-time <c>resident</c> level is not
	/// included. Feed the result to <see cref="LoadOrder"/> or <see cref="Resources"/>.
	/// </summary>
	public List<string> StageLevels( string stage, string resourceCode = null, string geditCode = null )
	{
		var result = new List<string>();
		void AddLevel( string name )
		{
			var level = Get( name );
			if ( level != null && !result.Contains( level.Name ) ) result.Add( level.Name );
		}
		AddLevel( string.IsNullOrEmpty( resourceCode ) ? stage : resourceCode );
		AddLevel( stage );
		AddLevel( (string.IsNullOrEmpty( geditCode ) ? stage : geditCode) + "_gedit" );
		return result;
	}

	static void Visit( MasterLevelInfo level, List<MasterLevelInfo> order, HashSet<MasterLevelInfo> seen, int depth )
	{
		if ( level == null || !seen.Add( level ) ) return;
		if ( depth > 256 ) throw new InvalidDataException( $"level dependencies nested deeper than 256 at {level.Name}" );
		foreach ( var dep in level.DependencyLevels )
			Visit( dep, order, seen, depth + 1 );
		order.Add( level );
	}

	/// <summary>The absolute index of <paramref name="size"/> bytes at a non-null data offset; throws if they leave the data.</summary>
	static int Check( RflReader reader, long offset, int size, string what )
	{
		if ( offset <= 0 || offset > reader.Limit - reader.Base - size ) throw new InvalidDataException( $"{what}: offset 0x{offset:X} is outside the data" );
		return (int)(reader.Base + offset);
	}
}

/// <summary>One level of the <see cref="MasterLevel"/> list.</summary>
public sealed class MasterLevelInfo
{
	public int Index { get; internal set; }

	/// <summary>Level name, e.g. <c>w01a10</c>, <c>w01a10_trr_s00</c>, <c>w01_common</c>, <c>resident</c>.</summary>
	public string Name { get; internal set; }

	/// <summary>True for the 422 levels the game loads by name (stages, events, menus).</summary>
	public bool IsPublic { get; internal set; }

	/// <summary>The stored hasResources flag.</summary>
	public bool HasResources { get; internal set; }

	/// <summary>Files this level loads itself, in stored order.</summary>
	public IReadOnlyList<MasterLevelResource> Resources { get; internal set; }

	/// <summary>Names of the levels this one needs loaded first, in stored order.</summary>
	public IReadOnlyList<string> Dependencies { get; internal set; }

	/// <summary><see cref="Dependencies"/> resolved (names the list lacks are left out).</summary>
	public IReadOnlyList<MasterLevelInfo> DependencyLevels { get; internal set; }

	public override string ToString() => Name;
}

/// <summary>A file a level loads: usually a PACx archive (<c>stage/w01a10/w01a10_trr_s00.pac</c>), sometimes a loose file.</summary>
public sealed class MasterLevelResource
{
	/// <summary>The level listing the resource.</summary>
	public MasterLevelInfo Level { get; internal set; }

	/// <summary>Path relative to the data root, as stored (e.g. <c>stage/w01_common.pac</c>, <c>sound/boot_sound/Miller_Shadow_SE.acf</c>).</summary>
	public string Path { get; internal set; }

	/// <summary>Stored resource type ("" in every Shadow Generations entry).</summary>
	public string ResourceType { get; internal set; }

	/// <summary>Last field of ResourceData (0 in all).</summary>
	public ulong Unknown { get; internal set; }

	/// <summary>True if the path is a .pac archive.</summary>
	public bool IsArchive => Path.EndsWith( ".pac", StringComparison.OrdinalIgnoreCase );

	/// <summary>The <see cref="PacArchive.Key"/> of an archive resource (path without .pac), else null.</summary>
	public string ArchiveKey => IsArchive ? PacArchive.KeyOf( Path ) : null;

	public override string ToString() => Path;
}
