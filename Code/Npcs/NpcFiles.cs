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
	static readonly Dictionary<string, Dictionary<string, EnemyAttack>> attacks = new();

	/// <summary>The game somebody is from.</summary>
	public static He2Mount MountOf( NpcKind kind ) => He2Mount.Find( kind?.Game ?? "shadowgenerations" );

	/// <summary>What was read from a file, by game and place.</summary>
	static string Key( He2Mount mount, string path ) => $"{mount?.Ident}:{path}";

	/// <summary>Forgets what was read from one game.</summary>
	public static void Clear( He2Mount mount )
	{
		void Drop<T>( Dictionary<string, T> of ) { foreach ( var key in of.Keys.Where( k => k.StartsWith( Key( mount, "" ) ) ).ToList() ) of.Remove( key ); }
		lock ( configs ) Drop( configs );
		Drop( effects );
		Drop( models );
		attacks.Remove( mount.Ident );
	}

	/// <summary>A parameter file as readable values: <c>enemy/eggpawn/enm_eggpawn</c>. Any thread.</summary>
	public static StageParameters Config( He2Mount mount, string path )
	{
		if ( mount?.Library is not { } library || string.IsNullOrEmpty( path ) ) return none;
		lock ( configs )
		{
			var key = Key( mount, path );
			if ( configs.TryGetValue( key, out var known ) ) return known;
			int cut = path.LastIndexOf( '/' );
			StageParameters read = none;
			try
			{
				if ( library.Get( path[..cut] )?.Find( path[(cut + 1)..], "rfl" ) is { } entry ) read = new StageParameters( StageParameters.Write( RflFile.Read( entry, mount.Templates ).Root ) );
				else Log.Warning( $"{path}.rfl is missing" );
			}
			catch ( Exception e ) { Log.Warning( $"{path}.rfl: {e.Message}" ); }
			return configs[key] = read;
		}
	}
	static readonly StageParameters none = new( "" );

	/// <summary>The effects the clips of a state machine start, or null.</summary>
	public static EffdbFile Effects( He2Mount mount, PacArchive home, string machine )
	{
		if ( home is null || string.IsNullOrEmpty( machine ) ) return null;
		var key = Key( mount, home.Key + "/" + machine );
		if ( effects.TryGetValue( key, out var known ) ) return known;
		EffdbFile read = null;
		try { if ( mount.Library.Resolve( home, machine, "effdb" ) is { } entry ) read = EffdbFile.Read( entry.Read() ); }
		catch ( Exception e ) { Log.Warning( $"{key}.effdb: {e.Message}" ); }
		return effects[key] = read;
	}

	/// <summary>A model that was loaded together with the NPC, or null: nothing may wait for a file in the middle of a fight.</summary>
	public static Model Loaded( He2Mount mount, string path ) => models.TryGetValue( Key( mount, path ), out var model ) && model.IsValid() ? model : null;
	static readonly Dictionary<string, Model> models = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Loads models ahead for <see cref="Loaded"/>. Main thread.</summary>
	public static async Task Preload( He2Mount mount, IEnumerable<string> paths )
	{
		foreach ( var path in paths )
			if ( Loaded( mount, path ) is null && mount.GetByPath( mount.Asset( path ) ) is { } loader && await loader.GetOrCreate() is Model model )
				models[Key( mount, path )] = model;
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
	public static EnemyAttack Attack( He2Mount mount, string name )
	{
		if ( mount is null ) return new EnemyAttack( 1, 0, 0 );
		if ( !attacks.TryGetValue( mount.Ident, out var known ) && mount.Library?.Archives.Select( a => a.Find( "enemy_attack_database", "rfl" ) ).FirstOrDefault( e => e is not null ) is { } table )
		{
			var read = new Dictionary<string, EnemyAttack>( StringComparer.OrdinalIgnoreCase );
			// Sonic Frontiers counts in Rings: twenty for the smallest blow.
			float point = mount.Game == He2Game.Frontiers ? 20 : 1;
			foreach ( var row in Rows( RflFile.Read( table, mount.Templates ).Root ) )
				if ( row.Get( "name" ) is string { Length: > 0 } key )
					read.TryAdd( key, new EnemyAttack( row.Get( "damage" ) is int d ? d / point : 0, row.GetFloat( "velocityX" ), row.GetFloat( "velocityY" ) ) );
			attacks[mount.Ident] = known = read;
		}
		return known is not null && known.TryGetValue( name ?? "", out var attack ) ? attack : new EnemyAttack( 1, 0, 0 );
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
