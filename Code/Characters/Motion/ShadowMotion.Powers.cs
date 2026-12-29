namespace HedgehogEngine2.Characters;

using System;
using System.Collections.Generic;
using System.Numerics;
using static MotionMath;

public sealed partial class ShadowMotion
{
	/// <summary>Full boost gauge.</summary>
	public const float BoostGaugeMax = 100;
	/// <summary>Rings that fly out at once at most, and the fewest a hit costs (from the game's program).</summary>
	const int RingsThrown = 20;

	readonly List<MotionTarget> locked = new();

	bool boostFromAir;
	float boostTime, boostSlow, boostSpeed, stopWait, safeTime, spearWait, spearHeld;
	Vector3 checkpoint = Vector3.Zero, checkpointFacing = Vector3.UnitZ;

	/// <summary>0 to <see cref="BoostGaugeMax"/>.</summary>
	public float BoostGauge { get; set; } = BoostGaugeMax;
	/// <summary>0 to timestop.gaugeMax; the stage's items fill it.</summary>
	public float ChaosGauge { get; set; }
	public int Rings { get; set; }
	public bool Boosting { get; private set; }
	public bool TimeStopped { get; private set; }
	/// <summary>Nothing hurts him for a moment after a hit.</summary>
	public bool Safe => safeTime > 0;
	/// <summary>What the Chaos Spears are locked on to while the button is held.</summary>
	public IReadOnlyList<MotionTarget> Locked => locked;

	/// <summary>Takes rings; every one fills the boost gauge a little. Nothing else does by itself.</summary>
	public void AddRings( int amount )
	{
		Rings = Math.Clamp( Rings + amount, 0, rules.Frontiers?.RingCapacity ?? (int)rules.Common.CapacityRings );
		BoostGauge = Math.Clamp( BoostGauge + amount * rules.Boost.RecoveryByRing, 0, BoostGaugeMax );
	}

	/// <summary>Begins a boost on the ground if the button asks for it.</summary>
	bool StartBoost()
	{
		if ( Boosting || (pressAge[2] > rules.Common.PriorityInputTime) || !Control || OnAmoeba || !Can( MotionAbilities.Boost ) ) return false;
		if ( BoostGauge <= 0 || burntOut )
		{
			if ( Pressed( MotionButtons.Boost ) ) Tell( MotionEventKind.Sound, "sd_boost_fail" );
			return false;
		}
		if ( !Pressed( MotionButtons.Boost ) ) return false;
		BoostGauge = MathF.Max( BoostGauge - rules.Boost.InitialConsumption, 0 );
		Boosting = true;
		(boostFromAir, boostTime, boostSlow) = (false, 0, 0);
		if ( State != MoveState.Grind )
		{
			var wish = Wish();
			if ( wish != Vector3.Zero && Velocity.Length() < rules.Jog.StartSpeed ) heading = Vector3.Normalize( wish );
			Velocity = heading * MathF.Max( Velocity.Length(), rules.Boost.StartSpeed );
		}
		Tell( MotionEventKind.Sound, "sd_boost_run" );
		Tell( MotionEventKind.Effect, "ef_sd_boost01" );
		return true;
	}

	void EndBoost() => Boosting = false;

	/// <summary>Sticky ground that doesn't let him boost.</summary>
	bool OnAmoeba => Grounded && (groundFlags & GroundFlags.Amoeba) != 0;

	void StepBoost( float dt )
	{
		if ( rules.Frontiers is not null )
		{
			StepFrontiersBoost( dt );
			return;
		}
		if ( !Boosting ) return;
		BoostGauge = MathF.Max( BoostGauge - rules.Boost.ConsumptionSpeed * dt, 0 );
		boostTime += dt;
		// Stuck against something: over, but not in the first moment on the ground or while he gets faster.
		float speed = Velocity.Length();
		boostSlow = Grounded && sinceLanding > 0.2f && speed < rules.Boost.EndSpeed && speed <= boostSpeed ? boostSlow + dt : 0;
		boostSpeed = speed;
		if ( BoostGauge <= 0 || OnAmoeba || (held & MotionButtons.Boost) == 0 || boostSlow > rules.Boost.EndSpeedTime ) EndBoost();
	}

	void StepPowers( float dt )
	{
		if ( rules.Frontiers is not null )
		{
			StepFrontiersPowers();
			return;
		}
		bool able = Control && State is not (MoveState.Damage or MoveState.Dead or MoveState.Ride);

		if ( TimeStopped )
		{
			// Nothing drains at first, then a share of the full gauge every second. The game counts in whole numbers.
			if ( stopWait > 0 ) stopWait -= dt;
			else ChaosGauge -= rules.TimeStop.ConsumptionSpeed * rules.TimeStop.GaugeMax * dt;
			if ( ChaosGauge < 1 ) ResumeTime();
		}
		else if ( able && ChaosGauge >= rules.TimeStop.GaugeMax && Can( MotionAbilities.ChaosControl ) && Pressed( MotionButtons.ChaosControl ) )
		{
			TimeStopped = true;
			stopWait = rules.TimeStop.StartMargin;
			Tell( MotionEventKind.TimeStopped );
			if ( Grounded && State == MoveState.Stand ) Tell( MotionEventKind.Action, "TIMESTOP_START" );
			Tell( MotionEventKind.Sound, "sd_timestop_in" );
		}

		var spear = rules.Spear;
		spearWait = MathF.Max( spearWait - dt, 0 );
		if ( !able )
		{
			locked.Clear();
			spearHeld = 0;
			return;
		}
		if ( Can( MotionAbilities.ChaosSpear ) && (held & MotionButtons.ChaosSpear) != 0 )
		{
			// Held: one more target every tenth of a second.
			spearHeld += dt;
			if ( spearHeld >= spear.LockonInterval * (locked.Count + 1) && locked.Count < (int)spear.MaxLockon
				&& FindTarget( spear.LockonRangeMax, HomingAngle, locked, out var next ) ) locked.Add( next );
		}
		else if ( spearHeld > 0 && spearWait <= 0 )
		{
			if ( locked.Count == 0 )
			{
				FindTarget( spear.LockonRangeMax, HomingAngle, null, out var only );
				locked.Add( only );
			}
			foreach ( var target in locked ) events.Add( new() { Kind = MotionEventKind.Spear, Target = target } );
			Tell( MotionEventKind.Action, State switch
			{
				MoveState.Stand => "SHOT_CHAOSSPEAR_STAND",
				MoveState.Grind => "SHOT_CHAOSSPEAR_GRIND",
				_ => Grounded ? "SHOT_CHAOSSPEAR_RUN" : "SHOT_CHAOSSPEAR_JUMP",
			} );
			Tell( MotionEventKind.Sound, locked.Count > 1 ? "sd_multi_spear_fire" : "sd_chaos_spear_fire" );
			locked.Clear();
			(spearHeld, spearWait) = (0, spear.Interval);
		}
	}

	void ResumeTime()
	{
		if ( !TimeStopped ) return;
		TimeStopped = false;
		ChaosGauge = 0;
		Tell( MotionEventKind.TimeResumed );
		Tell( MotionEventKind.Sound, "sd_timestop_out" );
	}

	/// <summary>A hit from somewhere. False if it doesn't count: just hit before, already beaten, or on his way to hit somebody.</summary>
	public bool Damage( Vector3 from )
	{
		if ( Safe || State is MoveState.Damage or MoveState.Dead or MoveState.Homing ) return false;
		var away = Unit( Flat( Position - from, WorldUp ), -Facing );
		bool dead = Rings <= 0;
		if ( Grounded || Riding ) LeaveGround( Vector3.Zero );
		rail = null;
		EndBoost();
		ResumeTime();
		noControl = 0;
		heading = -away;
		Velocity = dead ? away * rules.Dead.HorzSpeed + WorldUp * rules.Dead.VertSpeed : away * rules.Damage.HorzSpeed + WorldUp * rules.Damage.VertSpeed;
		if ( dead )
		{
			Enter( MoveState.Dead, "DEAD", "sd_damage" );
			Tell( MotionEventKind.Died );
			return true;
		}
		int lost = Rings <= RingsThrown ? Rings : Math.Max( RingsThrown, Rings * 8 / 10 );
		Rings -= lost;
		safeTime = rules.Damage.InvincibleTime;
		Enter( MoveState.Damage, "DAMAGE", "sd_damage" );
		Tell( MotionEventKind.Sound, "obj_ringspread" );
		Tell( MotionEventKind.RingsLost, null, Math.Min( lost, RingsThrown ) );
		return true;
	}

	void StepDamage( float dt )
	{
		var rule = rules.Damage;
		if ( Grounded )
		{
			// How he gets up again isn't readable; this is the length of the clip of the landing.
			Velocity = Vector3.Zero;
			MoveOnGround( dt );
			if ( !Grounded ) FallOff();
			else if ( StateTime >= 0.5f )
			{
				Tell( MotionEventKind.Action, "DAMAGE_STANDUP" );
				Enter( MoveState.Stand );
			}
			return;
		}
		var level = Flat( Velocity, WorldUp );
		Velocity = Unit( level, Vector3.Zero ) * MathF.Max( level.Length() - rule.DeceleForce * dt, 0 ) + WorldUp * Rise( Velocity );
		Pull( AirGravity * rule.GravityScale, dt );
		if ( MoveInAir( dt ) )
		{
			Velocity = Vector3.Zero;
			Enter( MoveState.Damage, "DAMAGE_LAND" );
		}
		else if ( StateTime >= rule.TransitFallTime ) Enter( MoveState.Fall, "FALL" );
	}

	void StepDead( float dt )
	{
		if ( Grounded )
		{
			Velocity = Vector3.Zero;
			return;
		}
		Pull( AirGravity, dt );
		MoveInAir( dt );
	}

	/// <summary>Something else takes him over: a boost, Chaos Control and marked spear targets are dropped without a word.</summary>
	public void LetGo()
	{
		if ( TimeStopped ) (TimeStopped, ChaosGauge) = (false, 0);
		Boosting = false;
		locked.Clear();
		spearHeld = 0;
	}

	/// <summary>Remembers where to come back to.</summary>
	public void Checkpoint( Vector3 position, Vector3 facing ) => (checkpoint, checkpointFacing) = (position, facing);

	/// <summary>Out of the stage, or beaten: back to the last checkpoint.</summary>
	public void Respawn()
	{
		ResumeTime();
		Teleport( checkpoint, checkpointFacing );
		safeTime = rules.Damage.InvincibleTime;
	}
}
