using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>How hard an attack of an enemy hits, from the game's own table.</summary>
/// <param name="Damage">In the game's units: 1 for small robots, 3 for the big ones.</param>
/// <param name="Back">Metres per second away from the attacker.</param>
/// <param name="Up">Metres per second upwards.</param>
readonly record struct EnemyAttack( float Damage, float Back, float Up );

/// <summary>Parameter files the NPCs share, read once.</summary>
static class NpcFiles
{
	static readonly Dictionary<string, StageParameters> configs = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, EffdbFile> effects = new( StringComparer.OrdinalIgnoreCase );
	static Dictionary<string, EnemyAttack> attacks;

	public static He2Mount Mount => He2Mount.Find( "shadowgenerations" );

	public static void Clear()
	{
		lock ( configs ) configs.Clear();
		effects.Clear();
		models.Clear();
		attacks = null;
	}

	/// <summary>A parameter file as readable values: <c>enemy/eggpawn/enm_eggpawn</c>. Any thread.</summary>
	public static StageParameters Config( He2Mount mount, string path )
	{
		if ( mount?.Library is not { } library || string.IsNullOrEmpty( path ) ) return none;
		lock ( configs )
		{
			if ( configs.TryGetValue( path, out var known ) ) return known;
			int cut = path.LastIndexOf( '/' );
			StageParameters read = none;
			try
			{
				if ( library.Get( path[..cut] )?.Find( path[(cut + 1)..], "rfl" ) is { } entry ) read = new StageParameters( StageParameters.Write( RflFile.Read( entry, SxsgTemplates.Get() ).Root ) );
				else Log.Warning( $"{path}.rfl is missing" );
			}
			catch ( Exception e ) { Log.Warning( $"{path}.rfl: {e.Message}" ); }
			return configs[path] = read;
		}
	}
	static readonly StageParameters none = new( "" );

	/// <summary>The effects the clips of a state machine start, or null.</summary>
	public static EffdbFile Effects( He2Mount mount, PacArchive home, string machine )
	{
		if ( home is null || string.IsNullOrEmpty( machine ) ) return null;
		var key = home.Key + "/" + machine;
		if ( effects.TryGetValue( key, out var known ) ) return known;
		EffdbFile read = null;
		try { if ( mount.Library.Resolve( home, machine, "effdb" ) is { } entry ) read = EffdbFile.Read( entry.Read() ); }
		catch ( Exception e ) { Log.Warning( $"{key}.effdb: {e.Message}" ); }
		return effects[key] = read;
	}

	/// <summary>A model that was loaded together with the NPC, or null: nothing may wait for a file in the middle of a fight.</summary>
	public static Model Loaded( He2Mount mount, string path ) => models.TryGetValue( path, out var model ) && model.IsValid() ? model : null;
	static readonly Dictionary<string, Model> models = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Loads models ahead for <see cref="Loaded"/>. Main thread.</summary>
	public static async Task Preload( He2Mount mount, IEnumerable<string> paths )
	{
		foreach ( var path in paths )
			if ( Loaded( mount, path ) is null && mount.GetByPath( mount.Asset( path ) ) is { } loader && await loader.GetOrCreate() is Model model )
				models[path] = model;
		await GameTask.MainThread();
	}

	/// <summary>Puts one of the catalogue into the scene. Its files are read first if nobody has yet.</summary>
	public static async Task<HedgehogNpc> Spawn( He2Mount mount, Scene scene, string name, Transform place, string settings = null, Action<HedgehogNpc> prepare = null )
	{
		if ( NpcCatalogue.Find( name ) is not { } kind || mount?.GetByPath( mount.Asset( kind.File ) ) is not { } loader || await loader.GetOrCreate() is not PrefabFile file ) return null;
		await GameTask.MainThread();
		if ( !scene.IsValid() || !scene.Active ) return null;
		using var _ = scene.Push();
		var go = GameObject.Clone( file, new CloneConfig { StartEnabled = false, Transform = place } );
		if ( go?.GetComponentInChildren<HedgehogNpc>( true ) is not { } npc ) { go?.Destroy(); return null; }
		if ( settings is not null ) npc.Parameters = settings;
		prepare?.Invoke( npc );
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
		return npc;
	}

	/// <summary>An attack by its name in the game's table.</summary>
	public static EnemyAttack Attack( string name )
	{
		if ( attacks is null && Mount?.Library?.Archives.Select( a => a.Find( "enemy_attack_database", "rfl" ) ).FirstOrDefault( e => e is not null ) is { } table )
		{
			var read = new Dictionary<string, EnemyAttack>( StringComparer.OrdinalIgnoreCase );
			foreach ( var row in Rows( RflFile.Read( table, SxsgTemplates.Get() ).Root ) )
				if ( row.Get( "name" ) is string { Length: > 0 } key )
					read.TryAdd( key, new EnemyAttack( row.Get( "damage" ) is int d ? d : 0, row.GetFloat( "velocityX" ), row.GetFloat( "velocityY" ) ) );
			attacks = read;
		}
		return attacks is not null && attacks.TryGetValue( name ?? "", out var attack ) ? attack : new EnemyAttack( 1, 0, 0 );
	}

	/// <summary>Every block within a block, however deep.</summary>
	static IEnumerable<RflObject> Rows( RflObject of )
	{
		foreach ( var field in of.Fields )
			foreach ( var inner in field.Value is object[] list ? list.OfType<RflObject>() : field.Value is RflObject one ? [one] : [] )
			{
				yield return inner;
				foreach ( var deeper in Rows( inner ) ) yield return deeper;
			}
	}

	/// <summary>The first value whose name ends like this: enemies keep the same block at different depths.</summary>
	public static string Ending( this StageParameters values, string ending ) =>
		values.Values.Keys.FirstOrDefault( k => k.EndsWith( ending, StringComparison.OrdinalIgnoreCase ) ) ?? "";
}
