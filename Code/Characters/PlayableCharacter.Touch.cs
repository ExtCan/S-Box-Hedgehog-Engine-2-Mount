namespace HedgehogEngine2;

// Which objects of a stage he runs through. The engine only looks where he is at the end of a tick, more than a metre on.
public sealed partial class PlayableCharacter
{
	readonly HashSet<Collider> touching = new();
	bool wasRiding;
	Collider shape;

	/// <summary>
	/// Tells everything on his way that he is there. The engine tells them as well when it notices; they count both, so
	/// nothing happens twice while the two overlap.
	/// </summary>
	void Touch( Vector3 from, Vector3 to )
	{
		if ( !shape.IsValid() ) shape = GetComponentInChildren<Collider>();
		if ( !shape.IsValid() ) return;
		var now = new HashSet<Collider>();
		foreach ( var hit in Scene.Trace.Sphere( 0.4f * He2Space.Scale, from, to ).HitTriggersOnly().IgnoreGameObjectHierarchy( GameObject ).RunAll() )
			if ( hit.Collider.IsValid() ) now.Add( hit.Collider );

		// Most things leave someone on a rail alone. Off it, those at its end have to see him as if he had just come.
		bool left = wasRiding && !((IStageActor)this).Riding;
		wasRiding = ((IStageActor)this).Riding;
		foreach ( var old in touching )
			if ( old.IsValid() && (left || !now.Contains( old )) ) Tell( old, false );
		foreach ( var thing in now )
		{
			// Twice: the engine has counted him too.
			if ( left ) Tell( thing, false );
			if ( left || !touching.Contains( thing ) ) Tell( thing, true );
		}
		touching.Clear();
		touching.UnionWith( now );
	}

	void Tell( Collider thing, bool comes )
	{
		foreach ( var gimmick in thing.GetComponentsInParent<StageGimmick>() )
		{
			ITriggerListener listener = gimmick;
			if ( comes ) listener.OnTriggerEnter( thing, shape );
			else listener.OnTriggerExit( thing, shape );
		}
	}
}
