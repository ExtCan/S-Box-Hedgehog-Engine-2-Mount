namespace HedgehogEngine2;

/// <summary>
/// The end of an ordinary player in a stage: below its death height or in one of its death areas they die, and the game
/// mode brings them back as it always does. One who can't die is carried to the spawn point. Characters of the game go back
/// to their checkpoint themselves, and whoever flies with noclip is left alone.
/// </summary>
public sealed class StageDeaths : GameObjectSystem<StageDeaths>
{
	/// <summary>Where each player was a step ago, and when they were last killed (0: they are alive).</summary>
	readonly Dictionary<PlayerController, (Vector3 At, float Killed)> seen = new();

	// Ahead of what carries a fallen player back to a checkpoint.
	public StageDeaths( Scene scene ) : base( scene ) => Listen( Stage.StartFixedUpdate, 1, Look, "Stage deaths" );

	void Look()
	{
		if ( !Networking.IsHost || StageInfo.Of( Scene ) is null ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( player.GameObject.GetComponent<PlayableCharacter>().IsValid() || player.Mode?.GetType().Name == "NoclipMoveMode" )
			{
				seen.Remove( player );
				continue;
			}
			var at = player.WorldPosition;
			bool known = seen.TryGetValue( player, out var last );
			// Many death areas are thin shells: the way since the last step is swept, unless they were carried off.
			var from = known && last.At.Distance( at ) < 20 * He2Space.Scale ? last.At : at;
			bool dead = StageVolume.Hit( Scene, from, at, player.BodyRadius, StageVolumeKind.Death, out bool fell ).IsValid() || fell;
			if ( !dead )
				seen[player] = (at, 0);
			else if ( !known || last.Killed == 0 )
			{
				seen[player] = (at, Time.Now);
				var fall = new DamageInfo( 100000, player.GameObject, null ) { Position = at };
				foreach ( var target in player.GameObject.GetComponents<Component.IDamageable>().ToArray() ) target.OnDamage( fall );
			}
			else if ( Time.Now > last.Killed + 1.5f && !player.IsProxy && Scene.GetAllComponents<SpawnPoint>().FirstOrDefault() is { } spawn )
			{
				player.WorldPosition = spawn.WorldPosition;
				player.Transform.ClearInterpolation();
				if ( player.Body.IsValid() ) player.Body.Velocity = 0;
				seen[player] = (spawn.WorldPosition, 0);
			}
			else
				seen[player] = (at, last.Killed);
		}
	}
}
