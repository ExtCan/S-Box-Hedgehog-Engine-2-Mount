namespace HedgehogEngine2.Characters;

using System;
using System.IO;
using HedgehogEngine2.Formats;

/// <summary>
/// Reads the numbers of one struct of the player's parameters. A missing field is an error, never a guess. A game that has
/// some of them elsewhere answers for those itself, with NaN for everything it leaves to the file.
/// </summary>
public readonly struct RuleReader( RflObject root, string prefix, Func<string, float> instead = null )
{
	public float this[string field]
	{
		get
		{
			float value = instead?.Invoke( field ) ?? float.NaN;
			if ( float.IsNaN( value ) ) value = root.GetFloat( prefix + field, float.NaN );
			return float.IsNaN( value ) ? throw new InvalidDataException( $"The player parameters have no {prefix}{field}" ) : value;
		}
	}
}

/// <summary>
/// The numbers of Shadow's movement for one kind of play, from the game's own <c>character/playercommon</c>,
/// <c>player_common.rfl</c>. Metres, seconds, degrees; names as in the file.
/// </summary>
public sealed class ShadowRules
{
	public const string Forward = "forwardView", Side = "sideView", Boss = "boss", WhiteSpace = "whiteSpace";

	/// <param name="root">The contents of player_common.rfl.</param>
	/// <param name="mode">One of <see cref="Forward"/>, <see cref="Side"/>, <see cref="Boss"/>, <see cref="WhiteSpace"/>.</param>
	/// <param name="frontiers">Set for the players of Sonic Frontiers, see <see cref="FrontiersRules.Read"/>.</param>
	public ShadowRules( RflObject root, string mode, FrontiersRules frontiers = null )
	{
		if ( root is null ) throw new ArgumentNullException( nameof( root ) );
		Frontiers = frontiers;
		RuleReader Of( string name, string place = null ) => new( root, (place ?? $"{mode}.{name}") + ".", frontiers is null ? null : field => frontiers.StandIn( $"{name}.{field}" ) );
		Common = new( Of( "common" ) );
		Speed = new( Of( "speed" ) );
		Rotation = new( Of( "rotation" ) );
		Jog = new( Of( "jog" ) );
		Skate = new( Of( "skate" ) );
		SlowWalk = new( Of( "slowwalk" ) );
		Running = new( Of( "running" ) );
		Brake = new( Of( "brake" ) );
		Turn = new( Of( "turn" ) );
		Boost = new( Of( "boost" ) );
		AirBoost = new( Of( "airboost" ) );
		Jump = new( Of( "jump" ) );
		LocalJump = new( Of( "localjump" ) );
		AirRun = new( Of( "jumpSpeed" ) );
		DoubleJump = new( Of( "doubleJump" ) );
		Fall = new( Of( "fall" ) );
		Homing = new( Of( "homingAttack" ) );
		Rebound = new( Of( "homingrebound" ) );
		SpringFall = new( Of( "springfall" ) );
		JumpDash = new( Of( "jumpdash" ) );
		Stomp = new( Of( "stomping" ) );
		Slide = new( Of( "sliding" ) );
		Slip = new( Of( "fallSlope" ) );
		Spin = new( Of( "spin" ) );
		Step = new( Of( "sidestep" ) );
		Shift = new( Of( "shiftrun" ) );
		Grind = new( Of( "grind" ) );
		WallJump = new( Of( "walljump" ) );
		WallRun = new( Of( "wallmove" ) );
		Drift = new( Of( "drift" ) );
		Damage = new( Of( "damage" ) );
		Dead = new( Of( "dead" ) );
		TimeStop = new( Of( "timestop" ) );
		Spear = new( Of( "chaosspear", "common.chaosspear.normal" ) );
		LimitedSpeed = Of( "etc", "common.etc" )["limitMoveMaxSpeed"];
	}

	/// <summary>What only the players of Sonic Frontiers have; null for Shadow.</summary>
	public FrontiersRules Frontiers { get; }
	public CommonRules Common { get; }
	public SpeedRules Speed { get; }
	public RotationRules Rotation { get; }
	public JogRules Jog { get; }
	public SkateRules Skate { get; }
	public SlowWalkRules SlowWalk { get; }
	public RunningRules Running { get; }
	public BrakeRules Brake { get; }
	public TurnRules Turn { get; }
	public BoostRules Boost { get; }
	public AirBoostRules AirBoost { get; }
	public JumpRules Jump { get; }
	/// <summary>The low jump off surfaces marked for it.</summary>
	public LocalJumpRules LocalJump { get; }
	public AirRunRules AirRun { get; }
	public DoubleJumpRules DoubleJump { get; }
	public FallRules Fall { get; }
	public HomingRules Homing { get; }
	public ReboundRules Rebound { get; }
	/// <summary>The fall after a spring that throws hardly sideways.</summary>
	public SpringFallRules SpringFall { get; }
	public JumpDashRules JumpDash { get; }
	public StompRules Stomp { get; }
	public SlideRules Slide { get; }
	public SlipRules Slip { get; }
	public SpinRules Spin { get; }
	public StepRules Step { get; }
	public ShiftRules Shift { get; }
	public GrindRules Grind { get; }
	public WallJumpRules WallJump { get; }
	public WallRunRules WallRun { get; }
	public DriftRules Drift { get; }
	public DamageRules Damage { get; }
	public DeadRules Dead { get; }
	public TimeStopRules TimeStop { get; }
	public SpearRules Spear { get; }
	/// <summary>Top speed on ground that slows down.</summary>
	public float LimitedSpeed { get; }

	public sealed class CommonRules( RuleReader r )
	{
		public readonly float MovableMaxSlope = r["movableMaxSlope"], ActiveLandingSlope = r["activeLandingSlope"],
			ActiveLandingSlopeInBoost = r["activeLandingSlopeInBoost"], LandingMaxSlope = r["landingMaxSlope"],
			SlidingMaxSlope = r["slidingMaxSlope"], WallAngleMaxSlope = r["wallAngleMaxSlope"],
			PriorityInputTime = r["priorityInputTime"], CapacityRings = r["capacityRings"];
	}

	public sealed class SpeedRules( RuleReader r )
	{
		public readonly float NormalMax = r["normal.max"], BoostMax = r["boost.max"], MaxAirSpeed = r["maxAirSpeed"],
			MaxSpeedOver = r["maxSpeedOver"], ThresholdStopSpeed = r["thresholdStopSpeed"], MaxFallSpeed = r["maxFallSpeed"],
			AcceleAuto = r["acceleAuto"], DeceleAuto = r["deceleAuto"], DeceleSquat = r["deceleSquat"],
			StartLoopSpeed = r["startLoopSpeed"], EndLoopSpeed = r["endLoopSpeed"];
	}

	public sealed class RotationRules( RuleReader r )
	{
		public readonly float AutorunRotateForce = r["autorunRotateForce"];
	}

	public sealed class JogRules( RuleReader r )
	{
		public readonly float StartSpeed = r["startSpeed"], MinSpeed = r["minSpeed"], MaxSpeed = r["maxSpeed"], Accel = r["accel"],
			Brake = r["brake"], MaxBrake = r["maxBrake"], BrakeSteeringAngle = r["brakeSteeringAngle"],
			StopSteeringSpeed = r["stopSteeringSpeed"], SteeringSpeed = r["steeringSpeed"],
			SkatingStartInputLength = r["skatingStartInputLength"], SkatingStartInputAngle = r["skatingStartInputAngle"],
			SkatingStartInputTime = r["skatingStartInputTime"], SkatingStartSpeed = r["skatingStartSpeed"],
			SkatingStartAccel = r["skatingStartAccel"], WallBreakawaySpeed = r["wallBreakawaySpeed"],
			StartAnimSpeed = r["startAnimSpeed"], AnimSpeed = r["animSpeed"];
	}

	public sealed class SkateRules( RuleReader r )
	{
		public readonly float MaxSpeed = r["maxSpeed"], OverSpeed = r["overSpeed"], Accel = r["accel"], Brake = r["brake"],
			MaxBrake = r["maxBrake"], SteeringSpeed = r["steeringSpeed"], SteeringSpeed2 = r["steeringSpeed2"],
			SteeringBrake = r["steeringBrake"], MinSteeringBrakeAngle = r["minSteeringBrakeAngle"],
			MaxSteeringBrakeAngle = r["maxSteeringBrakeAngle"], AnimSpeed = r["animSpeed"];
	}

	/// <summary>How he leans into turns. Only for his looks.</summary>
	public sealed class RunningRules( RuleReader r )
	{
		public readonly float LeanSampleTime = r["animLRBlendSampleTime"], LeanAngleMin = r["animLRBlendAngleMin"], LeanAngleMax = r["animLRBlendAngleMax"],
			LeanSpeed = r["animLRBlendSpeed"], LeanBackSpeed = r["animLRBlendSpeedToCenter"];
	}

	public sealed class SlowWalkRules( RuleReader r )
	{
		public readonly float MinSpeed = r["minSpeed"], MaxSpeed = r["maxSpeed"], Accel = r["accel"], Brake = r["brake"],
			SteeringSpeed = r["steeringSpeed"];
	}

	public sealed class BrakeRules( RuleReader r )
	{
		public readonly float InitialSpeedRatio = r["initialSpeedRatio"], MaxSpeed = r["maxSpeed"], ForceLand = r["forceLand"],
			ForceLandBoost = r["forceLandBoost"], ForceAir = r["forceAir"], EndSpeed = r["endSpeed"], StopTime = r["stopTime"];
	}

	public sealed class TurnRules( RuleReader r )
	{
		public readonly float ThresholdSpeed = r["thresholdSpeed"], ThresholdAngle = r["thresholdAngle"], TurnAfterSpeed = r["turnAfterSpeed"];
	}

	public sealed class BoostRules( RuleReader r )
	{
		public readonly float MaxSpeed = r["maxSpeed"], StartSpeed = r["startSpeed"], Accel = r["accel"], LandingAccel = r["landingAccel"],
			InitialConsumption = r["initialConsumptionValue"], InitialConsumptionAir = r["initialConsumptionValueAir"],
			ConsumptionSpeed = r["consumptionSpeed"], RecoveryByRing = r["recoveryByRing"], RecoveryByAttack = r["recoveryByAttack"],
			EndSpeed = r["endSpeed"], EndSpeedTime = r["endSpeedTime"];
	}

	public sealed class AirBoostRules( RuleReader r )
	{
		public readonly float StartHSpeed = r["startHSpeed"], StartVSpeed = r["startVSpeed"], MinHSpeed = r["minHSpeed"],
			BrakeTime = r["brakeTime"], MinKeepTime = r["minKeepTime"], MaxKeepTime = r["maxKeepTime"], GravityRate = r["gravityRate"],
			SteeringSpeed = r["steeringSpeed"], FinishTime = r["finishTime"], MaxTime = r["maxTime"], AttackTime = r["attackTime"];
	}

	public sealed class JumpRules( RuleReader r )
	{
		public readonly float PreActionTime = r["preActionTime"], AddForceTime = r["addForceTime"], Force = r["force"],
			AddForce = r["addForce"], GravitySize = r["gravitySize"], DisableDoubleJumpTime = r["disableDoubleJumpTime"];
	}

	public sealed class LocalJumpRules( RuleReader r )
	{
		public readonly float AddForceTime = r["addForceTime"], Force = r["force"], AddForce = r["addForce"];
	}

	public sealed class AirRunRules( RuleReader r )
	{
		public readonly float LimitMin = r["limitMin"], LimitUpSpeed = r["limitUpSpeed"], SteeringSpeed1 = r["steeringSpeed1"],
			SteeringSpeed2 = r["steeringSpeed2"], StartSteeringSpeed = r["startSteeringSpeed"], EndSteeringSpeed = r["endSteeringSpeed"],
			Speed = r["speed"], MinSpeed = r["minSpeed"], MinStickSpeed = r["minStickSpeed"], Accel = r["accel"], Brake = r["brake"],
			Damper = r["damper"], MinStickBrake = r["minStickBrake"], MaxStickBrake = r["maxStickBrake"],
			MinStickBrakeAngle = r["minStickBrakeAngle"], MaxStickBrakeAngle = r["maxStickBrakeAngle"];
	}

	public sealed class DoubleJumpRules( RuleReader r )
	{
		public readonly float InitialSpeed = r["initialSpeed"], LimitSpeedMin = r["limitSpeedMin"];
	}

	public sealed class FallRules( RuleReader r )
	{
		public readonly float ThresholdVertSpeed = r["thresholdVertSpeed"], TolerateJumpTime = r["tolerateJumpTime"],
			AcceleForce = r["acceleForce"], DeceleForce = r["deceleForce"], OverSpeedDeceleForce = r["overSpeedDeceleForce"],
			RotationForce = r["rotationForce"], RotationForceDecaySpeed = r["rotationForceDecaySpeed"],
			RotationForceDecayRate = r["rotationForceDecayRate"], RotationForceDecayMax = r["rotationForceDecayMax"];
	}

	public sealed class HomingRules( RuleReader r )
	{
		public readonly float Speed = r["sonic.speed"], BounceVertSpeed = r["sonicBounce.bounceVertSpeed"],
			BounceHorzSpeed = r["sonicBounce.bounceHorzSpeed"], AttackDownTime = r["sonicBounce.attackDownTime"],
			AttackDownTimeForStomp = r["sonicBounce.attackDownTimeForStomp"], BounceTime = r["sonicBounce.bounceTime"],
			WeakVertSpeed = r["sonicBounceWeak.bounceVertSpeed"],
			WeakHorzSpeed = r["sonicBounceWeak.bounceHorzSpeed"], WeakAttackDownTime = r["sonicBounceWeak.attackDownTime"],
			WeakAttackDownTimeForStomp = r["sonicBounceWeak.attackDownTimeForStomp"];
	}

	public class ReboundRules( RuleReader r )
	{
		public readonly float MaxParallelSpeed = r["maxParallelSpeed"], ParallelAccel = r["parallelAccel"],
			ParallelBrake = r["parallelBrake"], HorzDamper = r["horzDamper"], TurnSpeed = r["turnSpeed"];
	}

	public sealed class SpringFallRules( RuleReader r ) : ReboundRules( r )
	{
		public readonly float ThresholdHorzSpeed = r["thresholdHorzSpeed"];
	}

	public sealed class JumpDashRules( RuleReader r )
	{
		public readonly float Speed = r["speed"], KeepVelocityTime = r["keepVelocityTime"], BrakeTime = r["brakeTime"], Damper = r["damper"];
	}

	public sealed class StompRules( RuleReader r )
	{
		public readonly float InitialSpeed = r["initialSpeed"], InitialAccele = r["initialAccele"], MaxAccele = r["maxAccele"],
			Jerk = r["jerk"], MaxFallSpeed = r["maxFallSpeed"], LandingCancelTime = r["landingCancelTime"];
	}

	public sealed class SlideRules( RuleReader r )
	{
		public readonly float MinSpeed = r["minSpeed"], EndSpeed = r["endSpeed"], DeceleJerk = r["deceleJerk"],
			DeceleJerkContinue = r["deceleJerkContinue"], DeceleForceMax = r["deceleForceMax"], BaseRotateForce = r["baseRotateForce"],
			BaseRotateForceSpeed = r["baseRotateForceSpeed"], MaxRotateForce = r["maxRotateForce"], FrontRotateRatio = r["frontRotateRatio"],
			MovableMaxSlope = r["movableMaxSlope"], GravitySize = r["gravitySize"], MinContinueTime = r["minContinueTime"];
	}

	public sealed class SlipRules( RuleReader r )
	{
		public readonly float InitialSpeed = r["initialSpeed"], MaxSpeed = r["maxSpeed"], BrakeForce = r["brakeForce"],
			GravitySize = r["gravitySize"], EndSpeedFront = r["endSpeedFront"], MinSlipTime = r["minSlipTime"],
			FallToSlipTime = r["fallToSlipTime"];
	}

	public sealed class SpinRules( RuleReader r )
	{
		public readonly float StartSlopeAngle = r["startSlopeAngle"], EndSlopeAngle = r["endSlopeAngle"], StartSpeed = r["startSpeed"],
			EndSpeed = r["endSpeed"], StickAngle = r["stickAngle"], Brake = r["brake"], ForceBrake = r["forceBrake"], MaxSpeed = r["maxSpeed"];
	}

	public sealed class StepRules( RuleReader r )
	{
		public readonly float Speed = r["speed"], BrakeForce = r["brakeForce"];
	}

	public sealed class ShiftRules( RuleReader r )
	{
		public readonly float StartSpeed = r["startSpeed"], Rate = r["shiftRate"], JumpSpeed = r["jumpSpeed"];
	}

	public sealed class GrindRules( RuleReader r )
	{
		public readonly float Speed = r["speed"], BoostSpeed = r["boostSpeed"], MaxSpeed = r["maxSpeed"], MaxOverSpeed = r["maxOverSpeed"],
			AcceleForce = r["acceleForce"], GravityForce = r["gravityForce"], OverSpeedBrake = r["overSpeedBrake"], Brake = r["brake"];
	}

	public sealed class WallJumpRules( RuleReader r )
	{
		public readonly float GravitySize = r["gravitySize"], MinTime = r["minTime"], MaxTime = r["maxTime"], StopTime = r["stopTime"],
			MaxDownSpeed = r["maxDownSpeed"], FallGroundDistance = r["fallGroundDistance"], FrontForce = r["frontForce"],
			UpForce = r["upForce"], ImpulseTime = r["impulseTime"];
	}

	public sealed class WallRunRules( RuleReader r )
	{
		public readonly float WalkSpeed = r["walkSpeed"], BoostSpeed = r["boostSpeed"], MinAccessSpeed = r["minAccessSpeed"],
			Gravity = r["gravity"], Accel = r["accel"], Brake = r["brake"], FallSpeed = r["fallSpeed"], SteeringSpeed1 = r["steeringSpeed1"],
			SteeringSpeed2 = r["steeringSpeed2"], StartSteeringSpeed = r["startSteeringSpeed"], EndSteeringSpeed = r["endSteeringSpeed"],
			StartTime = r["startTime"], UseEnergySpeedBase = r["useEnergySpeedBase"], UseEnergySpeedVal = r["useEnergySpeedVal"],
			UseEnergyAngle = r["useEnergyAngle"];
	}

	public sealed class DriftRules( RuleReader r )
	{
		public readonly float EndSpeed = r["endSpeed"], MinSpeed = r["minSpeed"], MaxSpeed = r["maxSpeed"],
			MinBoostSpeed = r["minBoostSpeed"], MaxBoostSpeed = r["maxBoostSpeed"], Accel = r["accel"], Brake = r["brake"],
			MaxSteerAngle = r["maxSteerAngle"], SteerAccel = r["steerAccel"], MaxSteerSpeed = r["maxSteerSpeed"],
			NeutralSteerAccel = r["neutralSteerAccel"], MaxNeutralSteerSpeed = r["maxNeutralSteerSpeed"],
			MaxRotateSpeed = r["maxRotateSpeed"], RecoverTime = r["recoverTime"];
	}

	public sealed class DamageRules( RuleReader r )
	{
		public readonly float InvincibleTime = r["common.invincibleTime"], HorzSpeed = r["normal.initialHorzSpeed"],
			VertSpeed = r["normal.initialVertSpeed"], DeceleForce = r["normal.deceleForce"], TransitFallTime = r["normal.transitFallTime"],
			GravityScale = r["normal.gravityScale"];
	}

	public sealed class DeadRules( RuleReader r )
	{
		public readonly float HorzSpeed = r["normal.initialHorzSpeed"], VertSpeed = r["normal.initialVertSpeed"];
	}

	public sealed class TimeStopRules( RuleReader r )
	{
		public readonly float ConsumptionSpeed = r["consumptionSpeed"], StartMargin = r["startMargin"], GaugeMax = r["gaugeMax"];
	}

	public sealed class SpearRules( RuleReader r )
	{
		public readonly float Speed = r["speed"], MaxSpeed = r["maxSpeed"], Accel = r["accel"], HomingSpeed = r["homingSpeed"],
			Life = r["life"], Interval = r["interval"], MaxLockon = r["maxLockon"], LockonInterval = r["lockonInterval"],
			LockonRangeMin = r["lockonRangeMin"], LockonRangeMax = r["lockonRangeMax"];
	}
}
