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
		// Sonic is safe for a moment after each hit, and what fights him in Sonic Frontiers counts on it: a beam or a row of
		// balls would take anyone else's whole health at once.
		if ( by.Info?.Game == FrontiersCatalogue.Game )
		{
			if ( by.Struck.TryGetValue( who, out var since ) && since < StageRules.Of( NpcFiles.MountOf( by.Info ) ).SafeTime ) return false;
			by.Struck[who] = 0;
		}
		var at = who.GetBounds().Center;
		var away = (at - from).WithZ( 0 ).Normal;
		victim.OnDamage( new DamageInfo( attack.Damage * damagePerPoint, by.GameObject, by.GameObject ) { Origin = from, Position = at } );
		by.Push( who, away * attack.Back * M + Vector3.Up * attack.Up * M );
		return true;
	}
}
