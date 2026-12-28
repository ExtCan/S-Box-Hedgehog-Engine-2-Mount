using System;

namespace HedgehogEngine2;

/// <summary>How enemies hurt others.</summary>
static class EnemyHits
{
	const float M = He2Space.Scale;

	/// <summary>
	/// A character of the game loses rings and is thrown back by its own rules; anyone else loses health and gets the push
	/// the attack has in the game.
	/// </summary>
	public static bool Hit( HedgehogEnemy by, GameObject who, EnemyAttack attack, Vector3 from, float damagePerPoint )
	{
		if ( who.GetComponentInParent<IStageActor>() is { } actor ) return actor.Damage( by.GameObject );
		if ( who.GetComponentInChildren<Component.IDamageable>() is not { } victim ) return false;
		var at = who.GetBounds().Center;
		var away = (at - from).WithZ( 0 ).Normal;
		victim.OnDamage( new DamageInfo( attack.Damage * damagePerPoint, by.GameObject, by.GameObject ) { Origin = from, Position = at } );
		by.Push( who, away * attack.Back * M + Vector3.Up * attack.Up * M );
		return true;
	}
}
