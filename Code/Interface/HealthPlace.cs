namespace HedgehogEngine2.Interface;

/// <summary>
/// The sandbox writes the player's health where Shadow has his boost gauge, and he has no health, only rings. It is taken off the
/// screen as long as somebody asks for that in every picture, and comes back by itself whatever way that ends.
/// </summary>
[Hide]
sealed class HealthPlace : Component
{
	/// <summary>The sandbox's own class can't be seen from here, only its name.</summary>
	const string Health = "Vitals";

	Component health;
	RealTimeSince asked;

	public static HealthPlace Take( Scene scene )
	{
		if ( scene.GetAllComponents<PanelComponent>().FirstOrDefault( p => p.GetType().Name == Health ) is not { } health ) return null;
		var place = health.GameObject.GetOrAddComponent<HealthPlace>();
		place.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		place.health = health;
		place.Ask();
		return place;
	}

	public void Ask()
	{
		asked = 0;
		if ( health.IsValid() && health.Enabled ) health.Enabled = false;
	}

	protected override void OnUpdate()
	{
		if ( asked > 0.3f ) Destroy();
	}

	protected override void OnDestroy()
	{
		if ( health.IsValid() ) health.Enabled = true;
	}
}
