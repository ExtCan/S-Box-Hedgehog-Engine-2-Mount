namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Every PACx archive of one game, with name lookups. The same <c>name.ext</c> can exist in many archives
/// (<c>chr_terios.skl.pxd</c> is in 51), so references resolve within the referencing archive first, then through its
/// parents depth-first in stored order, and only then anywhere in the game.
/// </summary>
public sealed class PacLibrary
{
	public IGameFiles Files { get; }
	public IReadOnlyList<PacArchive> Archives => archives;
	public IReadOnlyList<string> Errors => errors;

	readonly List<PacArchive> archives = new();
	readonly List<string> errors = new();
	readonly Dictionary<string, PacArchive> byKey = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<PacEntry>> byFileName = new( StringComparer.OrdinalIgnoreCase );

	PacLibrary( IGameFiles files ) => Files = files;

	/// <summary>
	/// Opens every PACx archive under <paramref name="folder"/>: all <c>*.pac</c> files plus other files that start with
	/// the PACx signature (<c>hedgehog/level/master.levels</c>). <paramref name="parallelFor"/> runs a body for 0..n-1,
	/// possibly concurrently; null runs it in sequence.
	/// </summary>
	public static PacLibrary Scan( IGameFiles files, string folder = "", Action<int, Action<int>> parallelFor = null )
	{
		var lib = new PacLibrary( files );
		var paths = files.FindFiles( folder, "*.pac", true ).ToList();
		foreach ( var levels in files.FindFiles( folder, "*.levels", true ) )
			if ( PacArchive.IsPacx( files, levels ) ) paths.Add( levels );
		paths.Sort( StringComparer.OrdinalIgnoreCase );

		var opened = new PacArchive[paths.Count];
		var failures = new string[paths.Count];
		void OpenOne( int i )
		{
			try { opened[i] = PacArchive.Open( files, paths[i] ); }
			catch ( Exception ex ) { failures[i] = $"{paths[i]}: {ex.Message}"; }
		}
		if ( parallelFor != null ) parallelFor( paths.Count, OpenOne );
		else for ( int i = 0; i < paths.Count; i++ ) OpenOne( i );

		for ( int i = 0; i < paths.Count; i++ )
		{
			if ( failures[i] != null ) lib.errors.Add( failures[i] );
			if ( opened[i] != null ) lib.Add( opened[i] );
		}
		return lib;
	}

	/// <summary>A library over archives opened elsewhere (tests).</summary>
	public static PacLibrary FromArchives( IGameFiles files, IEnumerable<PacArchive> list )
	{
		var lib = new PacLibrary( files );
		foreach ( var pac in list ) lib.Add( pac );
		return lib;
	}

	void Add( PacArchive pac )
	{
		if ( !byKey.TryAdd( pac.Key, pac ) ) return;
		archives.Add( pac );
		foreach ( var e in pac.Entries )
		{
			if ( !byFileName.TryGetValue( e.FileName, out var list ) )
				byFileName[e.FileName] = list = new List<PacEntry>( 1 );
			list.Add( e );
		}
	}

	/// <summary>An archive by key (<c>character/shadow</c>, backslashes and a .pac suffix are accepted), or null.</summary>
	public PacArchive Get( string key ) => byKey.TryGetValue( PacArchive.KeyOf( key ), out var pac ) ? pac : null;

	/// <summary>Every entry named <c>name.ext</c> across the game.</summary>
	public IReadOnlyList<PacEntry> FindAll( string fileName ) =>
		byFileName.TryGetValue( fileName, out var list ) ? list : Array.Empty<PacEntry>();

	/// <summary>The archive, then its parents depth-first in stored order, each once. Missing parents are skipped.</summary>
	public List<PacArchive> SearchOrder( PacArchive start )
	{
		var order = new List<PacArchive>();
		var seen = new HashSet<PacArchive>();
		void Visit( PacArchive pac )
		{
			if ( pac == null || !seen.Add( pac ) ) return;
			order.Add( pac );
			foreach ( var parent in pac.Parents ) Visit( Get( parent ) );
		}
		Visit( start );
		return order;
	}

	/// <summary>
	/// Resolves a file referenced from <paramref name="near"/>: that archive and its parents first, then archives in the
	/// same folder, then anywhere. Null if the game has no such file.
	/// </summary>
	public PacEntry Resolve( PacArchive near, string fileName )
	{
		if ( near != null )
		{
			foreach ( var pac in SearchOrder( near ) )
				if ( pac.Find( fileName ) is { } hit ) return hit;
		}

		var all = FindAll( fileName );
		if ( all.Count == 0 ) return null;
		if ( near != null )
		{
			string folder = FolderOf( near.Key );
			foreach ( var e in all )
				if ( string.Equals( FolderOf( e.Archive.Key ), folder, StringComparison.OrdinalIgnoreCase ) ) return e;
		}
		return all[0];
	}

	public PacEntry Resolve( PacArchive near, string name, string ext ) => Resolve( near, ext.Length > 0 ? name + "." + ext : name );

	static string FolderOf( string key )
	{
		int slash = key.LastIndexOf( '/' );
		return slash < 0 ? "" : key[..slash];
	}
}
