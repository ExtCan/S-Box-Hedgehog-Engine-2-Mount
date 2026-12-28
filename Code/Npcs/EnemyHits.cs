using System;

namespace HedgehogEngine2;

/// <summary>How enemies hurt others.</summary>
static class EnemyHits
{
	const float M = He2Space.Scale;

	/// <summary>
	/// Who is hurt when this is touched: the nearest object at or above it that takes damage, or null. A map keeps all it has
	/// under one root, so looking further down from there would hurt something that was never touched.
	/// </summary>
	public static GameObject Victim( GameObject touched ) =>
		touched.IsValid() && touched.GetComponentInParent<Component.IDamageable>() is Component found ? found.GameObject : null;

	/// <summary>
	/// A character of the game loses rings and is thrown back by its own rules; anyone else loses health and gets the push
	/// the attack has in the game.
	/// </summary>
	public static bool Hit( HedgehogEnemy by, GameObject who, EnemyAttack attack, Vector3 from, float damagePerPoint )
	{
		if ( who.GetComponentInParent<IStageActor>() is { } actor ) return actor.Damage( by.GameObject );
		if ( who.GetComponentInParent<Component.IDamageable>() is not { } victim ) return false;
		var at = who.GetBounds().Center;
		var away = (at - from).WithZ( 0 ).Normal;
		victim.OnDamage( new DamageInfo( attack.Damage * damagePerPoint, by.GameObject, by.GameObject ) { Origin = from, Position = at } );
		by.Push( who, away * attack.Back * M + Vector3.Up * attack.Up * M );
		return true;
	}
}
