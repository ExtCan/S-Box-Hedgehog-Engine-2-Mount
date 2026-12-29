namespace HedgehogEngine2;

/// <summary>
/// The space round a tower or a puzzle of an island: whoever falls to their death in it comes back at its foot. Those without a
/// place of their own lead to where one comes back to after any other fall.
/// </summary>
[Title( "Return Volume" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "undo" )]
public sealed class ReturnGimmick : StageGimmick
{
	protected override void Touched( IStageActor who )
	{
		foreach ( var id in P.Ids( "returnPoint" ) )
			if ( StageEvents.Get( Scene ).Find( id ) is { } place && place.IsValid() ) who.FallsLead( place.WorldTransform );
	}

	protected override void Left( IStageActor who ) => who.FallsLead( null );
}

/// <summary>Puts a thing that was taken back in its place after a while.</summary>
[Title( "Refill" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "restore" )]
public sealed class RefillGimmick : StageGimmick
{
	float backAt = float.PositiveInfinity;

	internal override bool Busy => !float.IsPositiveInfinity( backAt );

	protected override void Touched( IStageActor who )
	{
		if ( who.Collects && !Busy ) backAt = Time.Now + P.Number( "respawnTime" );
	}

	protected override void OnFixedUpdate()
	{
		if ( Time.Now < backAt ) return;
		backAt = float.PositiveInfinity;
		GetComponent<PickupGimmick>()?.Signal( StageSignal.On );
	}
}
