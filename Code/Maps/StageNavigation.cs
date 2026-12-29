namespace HedgehogEngine2;

/// <summary>
/// Makes the navigation mesh of a stage piece by piece around those who walk: characters and agents. Stages are up to
/// a hundred kilometres wide, so the engine's way of making all of it on loading would never end.
/// </summary>
[Title( "Stage Navigation" ), Category( "Hedgehog Engine 2" ), Icon( "route" )]
public sealed class StageNavigation : Component
{
	/// <summary>How far around each walker there is a mesh.</summary>
	[Property] public float Reach { get; set; } = 3000;

	/// <summary>The engine's own size of a piece.</summary>
	const float Tile = 1024;

	readonly HashSet<(int, int)> asked = new();
	TimeUntil next;

	protected override void OnUpdate()
	{
		if ( !next || !Scene.NavMesh.IsEnabled || StageSteps.LeavesOut( "navigation" ) ) return;
		next = 0.5f;
		foreach ( var agent in Scene.GetAllComponents<NavMeshAgent>() ) Ask( agent.WorldPosition );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Ask( player.WorldPosition );
	}

	/// <summary>Has the mesh around a place made, if it isn't yet.</summary>
	public void Ask( Vector3 around )
	{
		if ( asked.Count == 0 ) StageSteps.Begin( GetComponent<StageInfo>()?.Code, "finding out where one can walk" );
		int reach = (int)(Reach / Tile), x = (int)System.MathF.Floor( around.x / Tile ), y = (int)System.MathF.Floor( around.y / Tile );
		for ( int i = x - reach; i <= x + reach; i++ )
			for ( int j = y - reach; j <= y + reach; j++ )
				if ( asked.Add( (i, j) ) ) Scene.NavMesh.RequestTileGeneration( new Vector3( (i + 0.5f) * Tile, (j + 0.5f) * Tile, around.z ) );
	}
}
