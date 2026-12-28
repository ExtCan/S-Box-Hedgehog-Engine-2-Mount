namespace HedgehogEngine2;

/// <summary>What happens to a character whose homing attack arrives.</summary>
public enum HomingBounce
{
	/// <summary>High up and a little ahead: enemies and most things.</summary>
	Normal,
	/// <summary>Lower and further: the game's weak bounce.</summary>
	Weak,
	/// <summary>None. The target throws the character itself, like a spring does.</summary>
	None,
}

/// <summary>
/// Something the homing attack and Chaos Spears can aim for. Put it on a component of the enemy or object; it is found by
/// itself while the component is active. Harm doesn't come through here: the attacker calls
/// <see cref="Component.IDamageable.OnDamage"/> on the same object, with the attack's name among the damage tags
/// (see <see cref="HomingTags"/>). Things that are only damageable can be aimed for as well, at the middle of their body.
/// </summary>
public interface IHomingTarget
{
	GameObject GameObject { get; }

	/// <summary>Where to fly to, in the world. Asked for every step, so it may move.</summary>
	Vector3 HomingPoint { get; }

	/// <summary>False while it can't be aimed for: beaten, hidden, guarded, not awake yet.</summary>
	bool CanBeTargeted { get; }

	HomingBounce Bounce => HomingBounce.Normal;

	/// <summary>The homing attack arrived; called once, on the attacker's machine, before the damage.</summary>
	void OnHomingHit( GameObject attacker ) { }
}

/// <summary>Damage tags of the characters' attacks, so that whoever is hit can react to each in its own way.</summary>
public static class HomingTags
{
	public const string Homing = "homing", Spin = "spin", Stomp = "stomp", Slide = "slide", Boost = "boost", Spear = "chaosspear";
}
