namespace HedgehogEngine2.Characters;

using System;
using HedgehogEngine2.Formats;
using static MotionMath;

/// <summary>
/// What a player of Sonic Frontiers sets in its options and earns on the way. The options go from 0 to 1 and begin where a
/// new game has them.
/// </summary>
public sealed record FrontiersOptions
{
	public float StartingSpeed { get; init; } = 0.5f;
	public float InitialBoostSpeed { get; init; } = 1;
	public float Acceleration { get; init; } = 1;
	public float TopSpeed { get; init; } = 1;
	public float TurningSpeed { get; init; } = 0.5f;
	public float BoostTurningSpeed { get; init; } = 0.5f;
	public float SteeringSensitivity { get; init; } = 0.5f;
	/// <summary>How soon he stands when the stick is let go.</summary>
	public float DecelerationRate { get; init; }
	public float JumpDeceleration { get; init; }

	/// <summary>1 to 99: how much faster a Power Boost is.</summary>
	public int SpeedLevel { get; init; } = 1;
	/// <summary>1 to 99: how many Rings he can hold.</summary>
	public int RingLevel { get; init; } = 1;
}

/// <summary>Whom one plays in Sonic Frontiers, in the order of its program.</summary>
public enum FrontiersPlayer { Sonic, Amy, Knuckles, Tails }

/// <summary>
/// The numbers of Sonic Frontiers' players that <see cref="ShadowRules"/> has no field for: they run, jump and fall by other
/// formulas than Shadow. Everything else in their files has the same names in both games and is read the same way.
/// Metres, seconds, degrees.
/// </summary>
public sealed class FrontiersRules
{
	/// <summary>The islands, and Cyber Space seen from behind and from the side. Only Sonic has the second one.</summary>
	public const string OpenZone = "forwardView", CyberSpace = "cyberspace", CyberSpaceSide = "cyberspaceSV";

	/// <summary>One of the sets of speeds: what the first step gives, the least and the most, and what is left in a sharp turn.</summary>
	public readonly record struct SpeedSet( float Initial, float Min, float Max, float MinTurn )
	{
		public SpeedSet Towards( SpeedSet other, float t ) => new( Mix( Initial, other.Initial, t ), Mix( Min, other.Min, t ), Mix( Max, other.Max, t ), Mix( MinTurn, other.MinTurn, t ) );
	}

	/// <summary>A push or a brake. It doesn't jump to its full strength but changes by the jerk, and weakens as the speed gets near its goal.</summary>
	public readonly record struct Force( float Most, float Range, float JerkMin, float JerkMax )
	{
		public Force Towards( Force other, float t ) => new( Mix( Most, other.Most, t ), Mix( Range, other.Range, t ), Mix( JerkMin, other.JerkMin, t ), Mix( JerkMax, other.JerkMax, t ) );
	}

	/// <summary>How a run or a roll gets faster, slower and round corners.</summary>
	public readonly record struct Pace( SpeedSet Speed, Force Accele, Force Decele, float Turn, float TurnFrom, float TurnTo );

	readonly RflObject root;
	readonly string mode;
	readonly float level;

	/// <summary>The numbers for one kind of play, as the shared motion code takes them.</summary>
	/// <param name="root">The contents of the character's parameter file: <c>player_common</c> is Sonic's, <c>amy_common</c> Amy's and so on.</param>
	/// <param name="mode">One of <see cref="OpenZone"/>, <see cref="CyberSpace"/>, <see cref="CyberSpaceSide"/>.</param>
	/// <param name="options">Null for those of a new game.</param>
	public static ShadowRules Read( RflObject root, string mode, FrontiersOptions options = null ) => new( root, mode, new FrontiersRules( root, mode, options ?? new() ) );

	FrontiersRules( RflObject root, string mode, FrontiersOptions options )
	{
		(this.root, this.mode) = (root ?? throw new ArgumentNullException( nameof( root ) ), mode);
		// The files don't say whose they are, but each of the three others has a block for what only they can do.
		bool Can( string move ) => root.GetObject( $"{mode}.{move}" ) is not null;
		Player = Can( "tailsFly" ) ? FrontiersPlayer.Tails : Can( "gliding" ) ? FrontiersPlayer.Knuckles : Can( "propellerJump" ) ? FrontiersPlayer.Amy : FrontiersPlayer.Sonic;
		level = Between( options.SpeedLevel, 1, root.GetFloat( "common.level.speedLevel", 99 ) );
		var speed = new RuleReader( root, $"{mode}.speed." );
		// The second set of every pair is what the options lead to. The top speed is always that of the second one, but no more
		// than the option allows.
		float limit = Mix( speed["opitonMaxSpeedLimitMin"], speed["opitonMaxSpeedLimitMax"], options.TopSpeed );
		SpeedSet Set( string name, float initial, float turn ) => new(
			MathF.Min( Mix( speed[name + ".initial"], speed[name + "2.initial"], initial ), limit ),
			MathF.Min( speed[name + ".min"], limit ), MathF.Min( speed[name + "2.max"], limit ),
			MathF.Min( Mix( speed[name + ".minTurn"], speed[name + "2.minTurn"], turn ), limit ) );
		var boost = Set( "boost", options.InitialBoostSpeed, options.BoostTurningSpeed );
		var most = Set( "boostLvMax", options.InitialBoostSpeed, options.BoostTurningSpeed );
		TopBoostSpeed = most.Max;

		var rotation = new RuleReader( root, $"{mode}.rotation." );
		Walk = new( Set( "normal", options.StartingSpeed, options.TurningSpeed ), Push( $"{mode}.speed.accele", options.Acceleration ), Push( $"{mode}.speed.decele", options.Acceleration ),
			Mix( rotation["baseRotateForce"], rotation["baseRotateForce2"], options.SteeringSensitivity ), speed["turnDeceleAngleMin"], speed["turnDeceleAngleMax"] );
		(Boost, PowerBoost) = (Walk with { Speed = boost }, Walk with { Speed = boost.Towards( most, level ) });
		Stop = Rest( $"{mode}.speed.deceleNeutral", options.DecelerationRate );
		(StickCurve, SlopeAccele, SlopeDecele) = (1 - speed["acceleSensitive"], speed["maxGravityAccele"], speed["maxGravityDecele"]);
		(TurnBaseSpeed, TurnMin, TurnMax, FrontTurn) = (rotation["baseRotateForceSpeed"], rotation["minRotateForce"], rotation["maxRotateForce"], rotation["frontRotateRatio"]);
		(TurnFadeSpeed, TurnFadeRate, TurnFadeMax) = (rotation["rotationForceDecaySpeed"], rotation["rotationForceDecayRate"], rotation["rotationForceDecayMax"]);
		TurnBySide = root.GetBool( $"{mode}.rotation.angleRotateForceDecayEnabled" );

		// The clips are fitted to the first set of every pair, whatever the options are.
		var run = new RuleReader( root, $"{mode}.running." );
		(float walk, float full, float fast) = (run["walkSpeed"], speed["normal.max"], speed["boost.initial"]);
		FullRun = full;
		RunBlend = Player == FrontiersPlayer.Tails ? [(walk, 0), (full, 1)] : [(walk, 0), (full, 1), (Mix( full, fast, 0.8f ), 1.5f), (fast, 2)];
		RunRate = [(walk, run["animSpeedWalk"]), (full, run["animSpeedRun"]), (speed["boost.min"], run["animSpeedBoost"])];

		var gauge = new RuleReader( root, $"{mode}.boost." );
		(GaugeRecovery, GaugeReignite) = (gauge["recoveryRate"], gauge["reigniteRatio"]);
		PowerAirBoost = new( new( root, $"{mode}.airboost.", field => field switch
		{
			"startHSpeed" or "minHSpeed" => Mix( root.GetFloat( $"{mode}.airboost.{field}", float.NaN ), root.GetFloat( $"{mode}.airboost.{field}Max", float.NaN ), level ),
			_ => StandIn( "airboost." + field ),
		} ) );
		var rings = new RuleReader( root, $"{mode}.common." );
		RingCapacity = (int)Mix( rings["capacityRings"], rings["capacityRingsLvMax"], Between( options.RingLevel, 1, root.GetFloat( "common.level.ringsLevel", 99 ) ) );

		var air = new RuleReader( root, $"{mode}.jumpSpeed." );
		(AirAccele, AirDecele, AirNeutral, AirBack) = (air["acceleForce"], air["deceleForce"], air["deceleNeutralForce"], air["deceleBackForce"]);
		(AirTurn, AirTurnFadeSpeed, AirTurnFadeRate, AirTurnFadeMax) = (air["rotationForce"], air["rotationForceDecaySpeed"], air["rotationForceDecayRate"], air["rotationForceDecayMax"]);
		AirDrag = Mix( air["baseAirDragScaleMin"], air["baseAirDragScaleMax"], options.JumpDeceleration );
		LongPressTime = new RuleReader( root, $"{mode}.jump." )["longPressTime"];
		BounceSpeed = new RuleReader( root, $"{mode}.doubleJump." )["bounceSpeed"];
		var homing = new RuleReader( root, $"{mode}.homingAttack." );
		(BounceAccele, BounceDecele) = (homing["sonicBounce.bounceAcceleForce"], homing["sonicBounce.bounceDeceleForce"]);
		(WeakBounceAccele, WeakBounceDecele) = (homing["sonicBounceWeak.bounceAcceleForce"], homing["sonicBounceWeak.bounceDeceleForce"]);
		var flip = new RuleReader( root, $"{mode}.fallFlip." );
		(FlipFrom, FlipMost, FlipAngle) = (flip["thresholdSpeed"], flip["maxSpeed"], flip["flipAngle"]);
		var step = new RuleReader( root, $"{mode}.sidestep." );
		(StepSpeed, StepLeast, StepMost, StepFrom, StepTo) = (step["stepSpeed"], step["minStepDistance"], step["maxStepDistance"], step["minStepSpeed"], step["maxStepSpeed"]);
		StepNeedsSpeed = new RuleReader( root, $"{mode}.quickstep." )["needSpeed"];
		SpinDash = new( this );
	}

	public FrontiersPlayer Player { get; }
	public Pace Walk { get; }
	public Pace Boost { get; }
	/// <summary>A boost with all the Rings he can hold. The higher his speed level, the faster.</summary>
	public Pace PowerBoost { get; }
	/// <summary>The fastest Power Boost there is. A jump out of a Spin Dash keeps up to this much.</summary>
	public float TopBoostSpeed { get; }
	/// <summary>What stops him when the stick is let go.</summary>
	public Force Stop { get; }
	/// <summary>The push grows with this power of how far the stick is out.</summary>
	public float StickCurve { get; }
	/// <summary>The most a slope adds down, and takes up (0 or below).</summary>
	public float SlopeAccele { get; }
	public float SlopeDecele { get; }

	public float TurnBaseSpeed { get; }
	public float TurnMin { get; }
	public float TurnMax { get; }
	public float FrontTurn { get; }
	public float TurnFadeSpeed { get; }
	public float TurnFadeRate { get; }
	public float TurnFadeMax { get; }
	/// <summary>He turns less the less the stick is to the side. Where this is false, only when he is slow.</summary>
	public bool TurnBySide { get; }

	/// <summary>The speed the full run is drawn for.</summary>
	public float FullRun { get; }
	/// <summary>Which of the run clips is seen at which speed: 0 walks, 1 runs, 2 boosts. Straight lines between the points, flat outside.</summary>
	public (float Speed, float Value)[] RunBlend { get; }
	/// <summary>How fast they play, the same way.</summary>
	public (float Speed, float Value)[] RunRate { get; }

	/// <summary>What the boost gauge gets back every second he doesn't boost.</summary>
	public float GaugeRecovery { get; }
	/// <summary>The part of it that has to be back before he can boost again once it ran dry.</summary>
	public float GaugeReignite { get; }
	public ShadowRules.AirBoostRules PowerAirBoost { get; }
	public int RingCapacity { get; }

	public float AirAccele { get; }
	public float AirDecele { get; }
	/// <summary>The brake in a jump without the stick, and against the way he flies.</summary>
	public float AirNeutral { get; }
	public float AirBack { get; }
	public float AirTurn { get; }
	public float AirTurnFadeSpeed { get; }
	public float AirTurnFadeRate { get; }
	public float AirTurnFadeMax { get; }
	public float AirDrag { get; }
	/// <summary>Jump held this long, the rest of the push up comes by itself.</summary>
	public float LongPressTime { get; }
	/// <summary>How fast he goes up when Stomp is still held after the landing.</summary>
	public float BounceSpeed { get; }
	public float BounceAccele { get; }
	public float BounceDecele { get; }
	public float WeakBounceAccele { get; }
	public float WeakBounceDecele { get; }
	/// <summary>From this speed on he flips off slopes without footing, how fast he can be then, and how far back from straight up it goes.</summary>
	public float FlipFrom { get; }
	public float FlipMost { get; }
	public float FlipAngle { get; }
	/// <summary>From this speed on he makes his steps to the side without stopping: how fast they go, how far at least and at most, and at which speeds.</summary>
	public float StepNeedsSpeed { get; }
	public float StepSpeed { get; }
	public float StepLeast { get; }
	public float StepMost { get; }
	public float StepFrom { get; }
	public float StepTo { get; }
	public SpinDashRules SpinDash { get; }

	/// <summary>The Spin Dash: wound up on the spot, then a roll of its own.</summary>
	public sealed class SpinDashRules
	{
		internal SpinDashRules( FrontiersRules of )
		{
			var r = new RuleReader( of.root, $"{of.mode}.spinBoost." );
			Pace Of( string name ) => new( new( r[name + ".initialSpeed"], 0, r[name + ".maxSpeed"], r[name + ".minTurnSpeed"] ),
				of.Push( $"{of.mode}.spinBoost.{name}.accele", 1 ), of.Push( $"{of.mode}.spinBoost.{name}.decele", 1 ), r[name + ".baseRotateForce"], r[name + ".turnDeceleAngleMin"], r[name + ".turnDeceleAngleMax"] );
			(Fast, Roll, Stop) = (Of( "speedBoost" ), Of( "speedBall" ), of.Rest( $"{of.mode}.spinBoost.deceleNeutral", 0 ));
			(ForceRunTime, InitialRunTime, EndSpeed) = (r["forceRunTime"], r["initialRunTime"], r["spinBoostEndSpeed"]);
			(Gravity, SlopeAccele, SlopeDecele) = (r["gravitySize"], r["maxGravityAccele"], r["maxGravityDecele"]);
			(AirGravityTime, AirGravityFullTime, AirGravityMin, AirGravityMax) = (r["gravityBeginTime"], r["gravityMaxTime"], r["gravitySizeMinInAir"], r["gravitySizeMaxInAir"]);
			(JumpOutAngle, JumpOutSpeed) = (r["jumpOutAngle"], r["jumpOutSpeed"]);
			(ChargeTurn, ChargeTurnFrom, ChargeTurnTo) = (r["chargeRotateForce"], r["chargeRotateForceMinAngle"], r["chargeRotateForceMaxAngle"]);
		}

		/// <summary>The dash itself, and what is left of it once he is slow.</summary>
		public Pace Fast { get; }
		public Pace Roll { get; }
		public Force Stop { get; }
		/// <summary>He goes on for this long even if the button is let go at once; for the second time nothing slows him.</summary>
		public float ForceRunTime { get; }
		public float InitialRunTime { get; }
		public float EndSpeed { get; }
		public float Gravity { get; }
		public float SlopeAccele { get; }
		public float SlopeDecele { get; }
		/// <summary>In the air nothing pulls him at first.</summary>
		public float AirGravityTime { get; }
		public float AirGravityFullTime { get; }
		public float AirGravityMin { get; }
		public float AirGravityMax { get; }
		/// <summary>Up a slope this steep and this fast he flies off its end instead of following the ground.</summary>
		public float JumpOutAngle { get; }
		public float JumpOutSpeed { get; }
		public float ChargeTurn { get; }
		public float ChargeTurnFrom { get; }
		public float ChargeTurnTo { get; }
	}

	Force Push( string name, float option )
	{
		var r = new RuleReader( root, name + "." );
		return new( Mix( r["force"], r["force2"], option ), r["damperRange"], r["jerkMin"], r["jerkMax"] );
	}

	Force Rest( string name, float option )
	{
		Force Of( string end )
		{
			var r = new RuleReader( root, name + end + "." );
			return new( r["force"], r["damperRange"], r["jerkMin"], r["jerkMax"] );
		}
		return Of( "Min" ).Towards( Of( "Max" ), option );
	}

	/// <summary>
	/// What the shared motion code asks for under the names of Shadow's file, where Frontiers has it elsewhere or not at all.
	/// Not a number for everything that is in the file under the same name.
	/// </summary>
	/// <param name="field">Block and field, such as <c>jog.startSpeed</c>.</param>
	internal float StandIn( string field ) => field switch
	{
		"jog.startSpeed" => Walk.Speed.Initial,
		"skate.maxSpeed" or "speed.maxAirSpeed" => Walk.Speed.Max,
		"boost.startSpeed" => Boost.Speed.Initial,
		"boost.maxSpeed" => Boost.Speed.Max,
		"boost.consumptionSpeed" => Mine( "boost.consumptionRate" ),
		"brake.forceLandBoost" => Mine( "brake.forceLand" ),
		// Here the longest time counts from when he has come down to the lowest speed.
		"airboost.finishTime" => Mine( "airboost.maxTime" ),
		"localjump.force" or "localjump.addForce" or "localjump.addForceTime" => Mine( field[5..] ),
		"grind.speed" => Mine( "grind.limitSpeedMin" ),
		"grind.boostSpeed" => Mine( "grind.maxBoostSpeed" ),
		"grind.maxOverSpeed" => Mine( "speed.maxSpeedOver" ),
		"grind.overSpeedBrake" => Mine( "grind.deceleForce" ),
		"wallmove.boostSpeed" => Mine( "wallmove.runSpeed" ),
		"timestop.gaugeMax" => 1,
		// Only Sonic and Knuckles go up walls, though the files of the two others have the numbers for it.
		"wallmove.minAccessSpeed" when Player is FrontiersPlayer.Amy or FrontiersPlayer.Tails => float.MaxValue,
		// Nothing in this game sets a limit here.
		"airboost.maxTime" or "jog.maxSpeed" or "speed.startLoopSpeed" or "speed.endLoopSpeed" or "etc.limitMoveMaxSpeed" or "shiftrun.startSpeed" => float.MaxValue,
		// The first is no wait before a double jump. The rest is only asked for by moves these players don't have or by code
		// that isn't used for them.
		"jump.disableDoubleJumpTime" or "airboost.attackTime" or "boost.accel" or "boost.landingAccel" or "boost.endSpeedTime"
			or "boost.initialConsumptionValue" or "boost.initialConsumptionValueAir" or "grind.gravityForce" or "grind.brake" => 0,
		_ when field.StartsWith( "jumpSpeed.", StringComparison.Ordinal ) => field is "jumpSpeed.limitMin" or "jumpSpeed.limitUpSpeed" ? float.NaN : 0,
		_ when field.Split( '.' )[0] is "jog" or "skate" or "slowwalk" or "shiftrun" or "homingrebound" or "springfall" or "jumpdash" or "timestop" or "chaosspear" => 0,
		// Only Sonic drifts, and not in a side view: what his file has for that would be 80 m/s and more.
		_ when field.StartsWith( "drift.", StringComparison.Ordinal ) && (mode == CyberSpaceSide || root.GetObject( mode + ".drift" ) is null) => field == "drift.endSpeed" ? float.MaxValue : 0,
		_ when field.StartsWith( "stomping.", StringComparison.Ordinal ) => Stomping( field[9..] ),
		_ => float.NaN,
	};

	float Mine( string field ) => root.GetFloat( $"{mode}.{field}", float.NaN );

	/// <summary>Amy and Tails have two blocks of this name. The first is the one they share with the others.</summary>
	float Stomping( string field )
	{
		foreach ( var block in root.GetObject( mode ).Fields )
			if ( block.Member.Name == "stomping" && block.Value is RflObject stomping ) return stomping.GetFloat( field, float.NaN );
		return float.NaN;
	}
}
