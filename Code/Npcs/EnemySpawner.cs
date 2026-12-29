using System;

namespace HedgehogEngine2;

/// <summary>
/// A place of a stage where an enemy appears: when a player comes near, or when another object of the stage says so. A stage
/// has hundreds of them, so they have no update of their own; <see cref="EnemySpawnSystem"/> looks at a few in every step.
/// </summary>
[Title( "Enemy Spawner" ), Category( "Hedgehog Engine 2" ), Icon( "pin_drop" )]
public sealed class EnemySpawner : StageGimmick
{
	/// <summary>The enemy, by its name in the spawn menu.</summary>
	[Property] public string Kind { get; set; }

	/// <summary>The one that lives at the moment.</summary>
	public HedgehogNpc Living { get; private set; }

	/// <summary>
	/// Turns a placed object into the place of an enemy, if its class is one. Call it once for every placement, with the
	/// distances the placement has (metres).
	/// </summary>
	public static EnemySpawner Attach( StageObject info, float? range = null, float? slack = null )
	{
		if ( NpcCatalogue.Of( info.Game, info.Class, info.Values ) is not { } kind ) return null;
		var spawner = info.GameObject.AddComponent<EnemySpawner>();
		spawner.Kind = kind.Name;
		spawner.Range = range ?? 100;
		spawner.Slack = MathF.Max( slack ?? 20, 5 );
		return spawner;
	}

	bool loading, called, beaten;
	float backAt;
	/// <summary>The clean-ups it knows of.</summary>
	int cleaned;

	/// <summary>Metres at which it appears, and how much further away it is taken out again.</summary>
	[Property] public float Range { get; set; } = 100;
	[Property] public float Slack { get; set; } = 20;

	/// <summary>It waits for a signal before it does anything.</summary>
	bool Waits => P.Flag( "eventDriven" ) || P.Flag( "isEventDriven" ) || P.Flag( "IsEventOn" );

	protected override void OnEnabled() => EnemySpawnSystem.Get( Scene ).Add( this );

	protected override void OnDisabled()
	{
		base.OnDisabled();
		EnemySpawnSystem.Get( Scene )?.Remove( this );
		if ( Living.IsValid() ) Living.GameObject.Destroy();
		Living = null;
	}

	/// <summary>One look at the players. Host only.</summary>
	internal void Look( List<Vector3> players, int cleanUps )
	{
		if ( loading || !Active ) return;
		// After a clean-up its enemy comes again, whether it was beaten before or only taken away with the rest.
		if ( cleaned != cleanUps )
		{
			cleaned = cleanUps;
			if ( !Living.IsValid() ) Living = null;
			(beaten, IsOn) = (false, false);
		}
		// Still remembered but gone: somebody else removed it, as with a remover tool. That counts as beaten.
		if ( Living is not null && !Living.IsValid() ) Beaten();
		if ( beaten )
		{
			if ( Time.Now < backAt ) return;
			(beaten, IsOn) = (false, false);
		}
		var here = Living.IsValid() ? Living.WorldPosition : WorldPosition;
		float nearest = float.MaxValue;
		foreach ( var at in players ) nearest = MathF.Min( nearest, MathF.Min( at.DistanceSquared( here ), at.DistanceSquared( WorldPosition ) ) );
		float near = Range * M, far = (Range + Slack) * M;
		if ( Living.IsValid() )
		{
			if ( nearest > far * far ) { Living.GameObject.Destroy(); Living = null; }
			return;
		}
		if ( nearest > near * near || Waits && !called ) return;
		Appear();
	}

	async void Appear()
	{
		loading = true;
		try
		{
			var made = await NpcFiles.Spawn( NpcFiles.MountOf( NpcCatalogue.Find( Kind ) ), Scene, Kind, WorldTransform.WithScale( 1 ), GetComponent<StageObject>().Parameters, npc =>
			{
				if ( npc is HedgehogEnemy enemy ) enemy.Marker = this;
				// A saved game keeps the place only, which makes its enemy anew.
				npc.GameObject.Flags |= GameObjectFlags.NotSaved;
			} );
			// The stage may have been left, or the player gone, in the meantime.
			if ( !this.IsValid() || !Active ) { if ( made.IsValid() ) made.GameObject.Destroy(); return; }
			if ( made is null ) { (beaten, backAt) = (true, float.MaxValue); return; }
			Living = made;
			EnemySpawnSystem.Get( Scene ).Appeared();
			Wake();
		}
		catch ( Exception e )
		{
			// Not again every tenth of a second.
			(beaten, backAt) = (true, float.MaxValue);
			Log.Warning( $"{Kind} can't appear: {e.Message}" );
		}
		finally { loading = false; }
	}

	/// <summary>Those that lead the player or ride a rail wait for the word even when they are there.</summary>
	void Wake()
	{
		if ( !called ) return;
		if ( Living is DoomsEye eye ) eye.Wake();
		else if ( Living is Rhinoliner train ) train.Wake();
		else if ( Living is GunHelicopter helicopter ) helicopter.Wake();
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On )
		{
			called = true;
			if ( Living.IsValid() ) Wake();
			return;
		}
		called = false;
		if ( signal == StageSignal.Off && Living.IsValid() ) { Living.GameObject.Destroy(); Living = null; }
	}

	/// <summary>Classes that have no switch for coming back: they do when their time isn't -1.</summary>
	static readonly HashSet<string> TimeDecides = ["Comet", "CoreMacho", "EggFlapper", "EggGuardian", "Flash", "GunHelicopterBig", "GunHelicopterSmall", "Salvo", "Soldier"];

	/// <summary>Its enemy went away by itself, at the end of its path: nothing follows, and the stage isn't told.</summary>
	internal void Gone()
	{
		Living = null;
		(beaten, backAt) = (true, float.MaxValue);
	}

	/// <summary>Its enemy was beaten: tells the stage, and counts the time until the next one if there is one.</summary>
	internal void Beaten()
	{
		Living = null;
		beaten = true;
		float wait = P.Number( "respawnTime", -1 );
		bool returns = P.Flag( "isRespawn" ) || P.Flag( "doesRespawn" ) || wait > 0 && TimeDecides.Contains( GetComponent<StageObject>().Class );
		backAt = returns ? Time.Now + MathF.Max( wait, 0 ) : float.MaxValue;
		Fire();
	}
}

/// <summary>Goes round the places of the enemies, a few in every step.</summary>
public sealed class EnemySpawnSystem : GameObjectSystem<EnemySpawnSystem>
{
	/// <summary>Seconds until every place has been looked at once.</summary>
	const float Round = 0.4f;

	readonly List<EnemySpawner> places = new();
	readonly List<Vector3> players = new();
	int next, cleanUps;
	float due;

	/// <summary>
	/// The sandbox's clean-up takes away everything that came after the map, and tells only its own game about it. This empty
	/// object goes with the rest, which is how a stage notices.
	/// </summary>
	GameObject loose;

	public EnemySpawnSystem( Scene scene ) : base( scene ) => Listen( Stage.StartFixedUpdate, 5, Step, "Stage enemies" );

	internal void Add( EnemySpawner place ) => places.Add( place );
	internal void Remove( EnemySpawner place ) => places.Remove( place );

	/// <summary>An enemy is there. The empty object has to be newer than every one of them, or it might stay when they go.</summary>
	internal void Appeared()
	{
		if ( loose.IsValid() ) loose.Destroy();
		else if ( loose is not null ) cleanUps++;
		loose = new GameObject( Scene, true, "Stage enemies" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
	}

	void Step()
	{
		if ( places.Count == 0 || Scene.IsEditor || !Networking.IsHost ) return;
		due = MathF.Min( due + places.Count * Time.Delta / Round, places.Count );
		if ( due < 1 ) return;
		if ( loose is not null && !loose.IsValid() ) (loose, cleanUps) = (null, cleanUps + 1);
		players.Clear();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) players.Add( player.WorldPosition );
		for ( ; due >= 1 && places.Count > 0; due-- )
		{
			next = (next + 1) % places.Count;
			places[next].Look( players, cleanUps );
		}
	}
}
