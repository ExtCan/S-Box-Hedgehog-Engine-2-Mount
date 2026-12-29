namespace HedgehogEngine2.Cameras;

using System;
using System.Numerics;

/// <summary>
/// The camera behind the player where no stage camera has a say. Its numbers are the game's; how they work together is
/// worked out from their names and units, because the game's own code for it can't be read.
/// </summary>
public sealed class FollowCamera : StageCamera
{
	readonly Func<CameraMode, FollowSettings> settingsOf;
	FollowSettings settings;
	CameraMode mode;

	// From the player to the eye, and upright for the camera.
	Vector3 direction, up;
	CameraSpring distance, height, front, panning;
	CameraSpring3 delay;
	Vector3 rod;
	Vector2 turning;
	float brake, handsOff, battleHands;
	CameraArm arm;
	bool started;

	/// <summary>
	/// The game's option "Camera Distance", 0 to 1. The distance in its file is for the middle of it: at the far end it is the
	/// one nearly every camera of this kind that a stage places has, and the one a boost starts from.
	/// </summary>
	public float DistanceOption { get; set; } = 1;

	/// <summary>How fast the stick turns it, 0 to 1, and whether it comes round behind the player by itself.</summary>
	public float TurnSpeed { get; set; } = 0.5f;
	public bool Corrects { get; set; } = true;

	public override bool AvoidsWalls => true;

	/// <summary>Brings the camera back behind the player.</summary>
	public void Reset() => (resetting, returning) = (true, default);

	bool resetting;
	CameraSpring returning;

	public FollowCamera( Func<CameraMode, FollowSettings> settings ) => settingsOf = settings;

	/// <summary>Puts the camera straight behind the player, or where it is told.</summary>
	public override void Start( in CameraPlayer player, CameraPose? from )
	{
		(mode, settings) = (player.Mode, settingsOf( player.Mode ));
		up = BaseUp( player, settings["common.downDirectionDotThreshold"] );
		var back = CameraMath.Normal( CameraMath.Flat( from?.Direction ?? -player.Facing, up ), CameraMath.Normal( CameraMath.Flat( -player.Facing, up ), CameraMath.Beside( up ) ) );
		direction = CameraMath.Rotate( back, Vector3.Cross( back, up ), settings.Angle( "common.elevationOffset" ) );
		distance = new CameraSpring( settings["common.distance"] * Scale * Zoom );
		height = new CameraSpring( settings["common.targetUpOffset"] * HeightScale );
		resetting = false;
		(front, panning, delay, turning, handsOff, battleHands, arm) = (default, default, new CameraSpring3( player.Position ), Vector2.Zero, 0, 0, default);
		rod = back;
		started = true;
	}

	/// <summary>What the option makes of the distance and of the height of the point looked at. One a stage places keeps to its own numbers.</summary>
	float Scale => Option( "option.minDistanceScale", "option.maxDistanceScale" );
	float HeightScale => Option( "option.minTargetUpOffsetScale", "option.maxTargetUpOffsetScale" );
	float Option( string least, string most ) => Source is null && settings.Flag( "option.bIsActiveOption" ) ? CameraMath.Lerp( settings[least], settings[most], DistanceOption ) : 1;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		if ( !started ) Start( player, null );
		if ( mode != player.Mode ) (mode, settings) = (player.Mode, settingsOf( player.Mode ));
		var s = settings;
		var state = player.IsBoosting && player.State == CameraState.Normal ? CameraState.Dash : player.State;
		string part = state switch { CameraState.Dash => "dash.", CameraState.LockOn => "lockon.", CameraState.Wall => "wall.", CameraState.Loop => "loop.", CameraState.Battle => "battle.", CameraState.Surf => "surf.", _ => "common." };
		if ( player.Opponent is null && state is CameraState.LockOn or CameraState.Battle ) (state, part) = (CameraState.Normal, "common.");
		// Parts of the file only hold what differs from walking about.
		string Of( string name ) => part + name;

		// Upright first: the direction goes along with it, so loops never pass a pole.
		float lean = CameraMath.FrameWeight( state == CameraState.Loop ? s["loop.baseUpLeanRate"] : s["common.baseUpLeanRate"], dt );
		var upright = CameraMath.Normal( Vector3.Lerp( up, state == CameraState.Loop ? player.Up : BaseUp( player, s["common.downDirectionDotThreshold"] ), lean ), up );
		(direction, up) = (CameraMath.Carry( direction, up, upright ), upright);

		// The point looked at trails a moving player a little, up to a limit.
		var trail = state is CameraState.Dash or CameraState.LockOn or CameraState.Battle ? part : "common.";
		delay.Step( player.Position, s[trail + "delaySuspensionK"], dt );
		float limit = s[trail + "delayLimitDistance"], free = s[trail + "delayAllowDistance"];
		var behind = delay.Value - player.Position;
		float lag = behind.Length();
		if ( lag > limit && lag > 0 ) delay.Value = player.Position + behind * (limit / lag);
		var target = delay.Value;
		if ( lag <= free ) target = player.Position;

		// Distance.
		float wanted = s["common.distance"] * Scale, stiffness = s["common.distanceSuspensionK"];
		switch ( state )
		{
			case CameraState.Dash:
				wanted = CameraMath.Lerp( s["dash.minDistance"], s["dash.maxDistance"], CameraMath.Fraction( player.Acceleration, s["dash.minDistanceAccel"], s["dash.maxDistanceAccel"] ) );
				stiffness = s["dash.distanceSuspensionK"];
				break;
			case CameraState.LockOn or CameraState.Wall or CameraState.Battle:
				wanted = s[Of( "distance" )];
				if ( state == CameraState.Battle ) stiffness = s["battle.distanceSuspensionK"];
				break;
		}
		distance.Step( wanted * Zoom, stiffness, dt );

		// Height of the point looked at, lower the closer the camera is.
		float raised = state == CameraState.Battle ? s["battle.targetMaxUpOffset"] : s[Of( "targetUpOffset" )];
		float most = CameraMath.Lerp( s["common.targetMinUpOffsetLimit"], s["common.targetMaxUpOffsetLimit"],
			CameraMath.Fraction( distance.Value, s["common.targetMinUpOffsetLimitDistance"], s["common.targetMaxUpOffsetLimitDistance"] ) );
		if ( state == CameraState.Normal ) raised *= HeightScale;
		height.Step( MathF.Min( raised, most ), state is CameraState.Dash or CameraState.Battle ? s[Of( "targetOffsetSuspensionK" )] : s["common.targetOffsetSuspensionK"], dt );

		Turn( player, state, dt );

		target += up * height.Value;
		front.Step( state == CameraState.Battle ? s["battle.targetFrontOffset"] : 0, s["battle.targetOffsetSuspensionK"], dt );
		if ( player.Opponent is { } opponent ) target += CameraMath.Normal( CameraMath.Flat( opponent - player.Position, up ), Vector3.Zero ) * front.Value;

		var pose = CameraPose.Around( target, direction, distance.Value, s.View );
		pose.Up = up;
		arm.Step( ref pose, player, scene.World, dt );
		return pose;
	}

	/// <summary>Upright is the sky's until the ground gets steeper than the limit, then more and more the player's.</summary>
	static Vector3 BaseUp( in CameraPlayer player, float limit )
	{
		var sky = -player.Down;
		return CameraMath.Normal( Vector3.Lerp( player.Up, sky, CameraMath.Fraction( Vector3.Dot( player.Up, sky ), limit - 0.25f, limit ) ), sky );
	}

	void Turn( in CameraPlayer player, CameraState state, float dt )
	{
		var s = settings;
		var side = CameraMath.Normal( Vector3.Cross( direction, up ), CameraMath.Beside( up ) );
		float azimuth = 0, elevation = CameraMath.Elevation( direction, up );
		float lowest = s.Angle( "common.minElevation" ), highest = s.Angle( "common.maxElevation" );

		// The stick turns at a set speed; let go, it coasts to a stop within a set angle.
		float most = CameraMath.Lerp( s["option.minManualRotationSpeed"], s["option.maxManualRotationSpeed"], TurnSpeed ) * CameraMath.Degrees;
		bool free = !s.Flag( "common.disableRotationControl" );
		bool byHand = free && (player.Stick.LengthSquared() > 0.01f || player.Mouse != Vector2.Zero);
		if ( byHand ) resetting = false;
		if ( byHand ) (turning, brake, handsOff, battleHands) = (player.Stick * most, 0, s["common.autocontrolDisabledTime"], s["battle.manualControlTime"]);
		else
		{
			float speed = turning.Length();
			// Set once when the stick is let go, or the last bit would take for ever.
			if ( brake <= 0 ) brake = MathF.Max( s.Angle( "common.inertiaMinDecel" ), speed * speed / MathF.Max( 2 * s.Angle( "common.inertiaOvershootAngle" ), 1e-3f ) );
			turning *= speed > brake * dt ? 1 - brake * dt / speed : 0;
			(handsOff, battleHands) = (handsOff - dt, battleHands - dt);
		}
		if ( free )
		{
			// Looking right moves the eye to the left, which is the way azimuth grows; looking up lowers it.
			azimuth -= turning.X * dt + player.Mouse.X;
			elevation -= turning.Y * dt + player.Mouse.Y;
		}


		string part = state switch { CameraState.Dash => "dash.", CameraState.Loop => "loop.", CameraState.Surf => "surf.", CameraState.Battle => "battle.", _ => "common." };
		var going = CameraMath.Normal( player.Velocity, player.Facing );
		bool fast = state is CameraState.Dash or CameraState.Loop or CameraState.Surf, moving = player.Velocity.LengthSquared() > 1;

		// A rod holds the eye off the player: it comes round behind one who runs past it or off, and only backs away from one who
		// runs at it. If it came round then as well, "towards me" would turn with the picture and they would go in circles.
		var step = CameraMath.Flat( player.Velocity, up ) * dt;
		float pace = step.Length();
		if ( pace > 1e-6f ) step *= 1 - MathF.Max( Vector3.Dot( step, rod ) / pace, 0 );
		rod = byHand || handsOff > 0 || fast ? direction : CameraMath.Normal( CameraMath.Flat( rod, up ) * MathF.Max( MathF.Max( distance.Value, 0.5f ), 2 * step.Length() ) - step, direction );
		if ( player.Opponent is { } opponent && state is CameraState.LockOn or CameraState.Battle )
		{
			if ( state == CameraState.LockOn || battleHands <= 0 )
			{
				// Behind the player as seen from the opponent, a little to one side in a fight so both can be seen.
				var away = CameraMath.Flat( player.Position - player.Opponent.Value, up );
				float apart = away.Length();
				float beside = CameraMath.AngleAbout( up, direction, CameraMath.Normal( away, direction ) );
				if ( state == CameraState.Battle )
				{
					float offset = CameraMath.Lerp( s.Angle( "battle.azimuthMinOffset" ), s.Angle( "battle.azimuthMaxOffset" ),
						CameraMath.Fraction( apart, s["battle.azimuthMinOffsetDistance"], s["battle.azimuthMaxOffsetDistance"] ) );
					beside += beside > 0 ? -MathF.Min( offset, beside ) : MathF.Min( offset, -beside );
					azimuth += beside * CameraMath.RateWeight( s["battle.azimuthSensitivity"], dt );
					elevation += (s.Angle( "battle.elevationOffset" ) - elevation) * CameraMath.RateWeight( s["common.elevationDownSensitivity"], dt );
				}
				else
				{
					bool close = apart < s["lockon.interiorPanningDistance"];
					panning.Value = 0;
					azimuth += panning.Step( beside, close ? s["lockon.interiorPanningSuspensionK"] : s["lockon.panningSuspensionK"], dt );
					elevation = CameraMath.Lerp( elevation, CameraMath.Clamp( s.Angle( "lockon.elevationOffset" ), s.Angle( "lockon.minElevation" ), s.Angle( "lockon.maxElevation" ) ),
						CameraMath.RateWeight( s["common.elevationDownSensitivity"], dt ) );
				}
			}
		}
		else if ( resetting )
		{
			float behind = CameraMath.AngleAbout( up, direction, -player.Facing ), rest = s.Angle( "common.elevationOffset" ) - elevation;
			returning.Value = 0;
			float done = returning.Step( behind, s["common.resetSuspensionK"], dt );
			azimuth += done;
			if ( MathF.Abs( behind ) > 1e-3f ) elevation += rest * CameraMath.Clamp( done / behind, 0, 1 );
			else elevation += rest * CameraMath.RateWeight( s["common.elevationDownSensitivity"], dt );
			if ( MathF.Abs( behind - done ) < 0.01f ) (resetting, handsOff) = (false, 0);
		}
		else if ( handsOff <= 0 && moving && Corrects )
		{
			var wanted = fast ? -going : rod;
			if ( CameraMath.Flat( wanted, up ).LengthSquared() > 0.01f )
				azimuth += CameraMath.AngleAbout( up, direction, wanted ) * CameraMath.RateWeight( s[part + "azimuthSensitivity"], dt );
			// Up and down hill the camera looks along the slope.
			float slope = CameraMath.Elevation( -going, up ) * (fast ? 1 : CameraMath.Clamp( CameraMath.Flat( player.Velocity, up ).Length() / 10, 0, 1 ));
			float level = CameraMath.Clamp( slope + (state == CameraState.Dash ? s.Angle( "dash.elevationOffset" ) : s.Angle( "common.elevationOffset" )), lowest, highest );
			var rates = state is CameraState.Loop or CameraState.Surf ? part : "common.";
			elevation += (level - elevation) * CameraMath.RateWeight( s[rates + (level > elevation ? "elevationUpSensitivity" : "elevationDownSensitivity")], dt );
		}

		direction = CameraMath.Rotate( Vector3.Normalize( Vector3.Cross( up, side ) ), up, azimuth );
		elevation = CameraMath.Clamp( elevation, lowest, highest );
		if ( s.Flag( "common.isAzimuthLimited" ) )
		{
			var middle = CameraMath.Direction( s.Angle( "common.azimuthFront" ), 0 );
			float off = CameraMath.AngleAbout( up, middle, direction ), width = s.Angle( "common.azimuthMax" );
			if ( MathF.Abs( off ) > width ) direction = CameraMath.Rotate( CameraMath.Normal( CameraMath.Flat( middle, up ), direction ), up, CameraMath.Clamp( off, -width, width ) );
		}
		direction = Vector3.Normalize( direction * MathF.Cos( elevation ) + up * MathF.Sin( elevation ) );
	}
}
