using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// Whom he hurts, and what happens when others hurt him.
public sealed partial class PlayableCharacter : Component.IDamageable.IEvents
{
	const float Reach = ShadowMotion.AttackReach * He2Space.Scale;

	readonly HashSet<GameObject> struck = new();
	string striking;
	bool charged;

	StageParameters Table => NpcFiles.Config( Host, "character/playercommon/" + Kit.Numbers );

	/// <summary>Everything he touches while he attacks is hit once, until the attack is over.</summary>
	void Strike()
	{
		// A stomp and a boost still count in the step that ends them on what they hit.
		var tag = !motion.Attacking && State != MoveState.StompLand && !charged ? null : State switch
		{
			MoveState.Homing or MoveState.JumpDash => HomingTags.Homing,
			MoveState.Stomp or MoveState.StompLand => HomingTags.Stomp,
			MoveState.Slide => HomingTags.Slide,
			MoveState.Jump or MoveState.DoubleJump or MoveState.Spin or MoveState.SpinDash => HomingTags.Spin,
			_ => HomingTags.Boost,
		};
		if ( tag != striking ) struck.Clear();
		striking = tag;
		if ( tag is null ) return;
		foreach ( var thing in Scene.FindInPhysics( new Sphere( Middle, Reach ) ) )
			if ( thing.GetComponentInParent<IDamageable>() is Component { Active: true } victim && world.CanHarm( victim )
				&& (tag != HomingTags.Boost || victim is not HedgehogNpc || Kit.BoostHurts( mode )) ) Hit( victim, tag );
	}

	void Hit( Component victim, string tag )
	{
		if ( !struck.Add( victim.GameObject ) ) return;
		var at = victim.GameObject.GetBounds().ClosestPoint( Middle );
		var entry = AttackName( tag );
		Harm( victim.GameObject, tag, at );
		if ( Table.Text( entry + "hitEffectName" ) is { Length: > 0 } effect ) Burst( effect, at );
		if ( Table.Text( entry + "hitCameraShakeName" ) is { Length: > 0 } shake ) StageCameras.Director( GameObject )?.Shake( shake );
	}

	/// <summary>The attack's place in the game's table.</summary>
	string AttackName( string tag ) => "common.attack." + tag switch
	{
		HomingTags.Homing => "homingAttack", HomingTags.Stomp => "stomping", HomingTags.Slide => "sliding",
		HomingTags.Boost => "boostAttack", HomingTags.Spear => "chaosSpear", _ => State == MoveState.SpinDash ? "spinDash" : "spinAttack",
	} + ".";

	/// <summary>Only the host counts health in a networked game.</summary>
	[Rpc.Host( NetFlags.OwnerOnly )]
	internal void Harm( GameObject victim, string tag, Vector3 at )
	{
		if ( !victim.IsValid() || victim.GetComponent<IDamageable>() is not { } life ) return;
		// A spear only stuns the strong ones, who take no harm from its tag themselves; for the rest it counts like any hit.
		float rate = Table.Number( AttackName( tag ) + "damageRate" );
		if ( rate <= 0 ) rate = Table.Number( AttackName( tag ) + "damageRateManual", 1 );
		var hit = new DamageInfo( Table.Number( "common.attack.common.offensive.pointMin", 10 ) * rate, GameObject, GameObject ) { Origin = Middle, Position = at };
		hit.Tags.Add( tag );
		life.OnDamage( hit );
	}

	/// <summary>The homing attack arrived.</summary>
	void Arrive( MotionTarget target )
	{
		var aimed = target.Id as IHomingTarget;
		aimed?.OnHomingHit( GameObject );
		var thing = aimed?.GameObject ?? (target.Id as Component)?.GameObject;
		if ( thing.IsValid() && thing.GetComponentInParent<IDamageable>() is Component victim ) Hit( victim, HomingTags.Homing );
	}

	// ---------------------------------------------------------------- Chaos Spears

	void Throw( MotionTarget target )
	{
		var thing = (target.Id as IHomingTarget)?.GameObject ?? (target.Id as Component)?.GameObject;
		var from = Middle + Up * 0.2f * He2Space.Scale + Facing * 0.4f * He2Space.Scale;
		var aim = target.Id is null ? default : MotionSpace.Units( target.Position );
		ThrowSpear( from, target.Id is null ? Facing : (aim - from).Normal, thing, thing.IsValid() ? thing.WorldTransform.PointToLocal( aim ) : default );
	}

	/// <summary>Every machine flies its own spear; only the thrower's hurts.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ThrowSpear( Vector3 from, Vector3 direction, GameObject target, Vector3 point )
	{
		if ( Host is not null ) ChaosSpear.Throw( this, from, direction, target, point );
	}

	// ---------------------------------------------------------------- what others do to him

	/// <summary>
	/// Harm costs him rings instead of the player's health. Called where health is counted, before anything is taken.
	/// </summary>
	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent e )
	{
		// What is meant to kill for sure (the console, leaving the map) still does.
		// A hit the game has already refused, such as one from a player while that is switched off, costs nothing.
		if ( e.Victim != GameObject || !Active || e.Cancelled || e.DamageInfo.Damage >= 10000 ) return;
		e.Cancelled = true;
		// He never falls too deep, and his own attacks don't hurt.
		if ( e.DamageInfo.Tags.Contains( "fall" ) || e.DamageInfo.Attacker == GameObject || e.DamageInfo.Damage <= 0 ) return;
		// Running into things is what he does all day; only what comes flying at him counts, and of that no splinters: he is in
		// the middle of those whenever he beats a robot.
		if ( e.DamageInfo.Tags.Contains( "impact" ) && !(e.DamageInfo.Attacker?.GetComponentInParent<Rigidbody>() is { } flying && !flying.Tags.Has( "debris" ) && flying.Velocity.Length > flying.MinImpactDamageSpeed) ) return;
		var from = e.DamageInfo.Attacker.IsValid() ? e.DamageInfo.Attacker.WorldPosition : e.DamageInfo.Origin;
		if ( IsProxy ) HurtOwner( from );
		else HurtHere( from );
	}

	bool HurtHere( Vector3 from ) => motion?.Damage( MotionSpace.Metres( from ) ) ?? false;

	bool falls;

	/// <summary>When the player really dies, it is his body that is left lying there and not the one put aside for him.</summary>
	void IDamageable.IEvents.OnDying( IDamageable.DyingEvent e )
	{
		if ( e.Victim != GameObject || !Active || !Body.IsValid() ) return;
		falls = e.CreateRagdoll;
		e.CreateRagdoll = false;
	}

	/// <summary>Every machine lets go of its own picture of him; the player's object goes right after this.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Collapse()
	{
		if ( Application.IsHeadless || !Body.IsValid() ) return;
		Silence();
		if ( Ball.IsValid() ) Ball.Destroy();
		FallenCharacter.Drop( Body, Speed, Controller );
		Body = null;
	}

	/// <summary>Whoever he beats fills his Chaos gauge, by the game's table.</summary>
	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent e )
	{
		if ( e.Victim == GameObject && falls ) Collapse();
		if ( e.DamageInfo.Attacker != GameObject || e.Victim == GameObject || !Kit.Chaos ) return;
		var kind = (e.Victim.GetComponent<HedgehogNpc>()?.Kind ?? "").Replace( "_", "" );
		var table = NpcFiles.Config( Host, "misc/gameparam/light_gauge" );
		float gain = 0;
		for ( int i = 0; kind.Length > 0 && gain == 0 && table.Has( $"data[{i}].name" ); i++ )
			if ( table.Text( $"data[{i}].name" ).Replace( "_", "" ) == kind ) gain = table.Number( $"data[{i}].value" );
		// Those the game doesn't know count like a human soldier of its own.
		for ( int i = 0; gain == 0 && table.Has( $"data[{i}].name" ); i++ )
			if ( table.Text( $"data[{i}].name" ) == "man" ) gain = table.Number( $"data[{i}].value" );
		AddChaos( gain );
	}

	/// <summary>Fills the gauge for Chaos Control: 20 for most enemies, the whole gauge from an item box.</summary>
	[Rpc.Owner]
	public void AddChaos( float amount )
	{
		if ( motion is null || motion.TimeStopped || !Kit.Chaos ) return;
		float full = motion.Rules.TimeStop.GaugeMax, before = motion.ChaosGauge;
		motion.ChaosGauge = MathF.Min( before + amount, full );
		if ( before < full && motion.ChaosGauge >= full )
		{
			Say( "sd_light_gauge_max" );
			Flash( "aura_lightgauge" );
		}
	}

	/// <summary>An effect somewhere, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Burst( string effect, Vector3 at )
	{
		if ( !Application.IsHeadless && Host is { } host && He2Effects.Exists( host, Home, effect ) ) He2Effects.Play( host, Home, effect, new Transform( at ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void DropRings( int count ) => StageRings.Scatter( Scene, Host, Middle, count );
}
