namespace HedgehogEngine2.Cameras;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>Anything that can show the player: the camera behind them, a camera a stage places, a shot of a move.</summary>
public abstract class StageCamera
{
	/// <summary>The placed object this camera comes from, or null.</summary>
	public CameraObject Source { get; private set; }

	protected CameraFields Fields => Source.Fields;

	/// <summary>
	/// How many times as far off as the game has it the player wants the camera. Those that stand somewhere, or run on a path,
	/// stay where they are.
	/// </summary>
	public float Zoom { get; set; } = 1;

	/// <summary>Whether it hangs on the player at a distance the player can change.</summary>
	public bool Hangs { get; private set; }

	/// <summary>A distance to the player from the placed object, as far as the player wants it.</summary>
	protected float Far( string field )
	{
		Hangs = true;
		return Fields.Number( field ) * Zoom;
	}

	/// <summary>Whether it looks for walls in its way by itself.</summary>
	public virtual bool AvoidsWalls => Source is not null && Fields.Flag( "enableCollision" );

	/// <summary>Called when the camera takes over, so nothing is left from the last time. <paramref name="from"/> is the view before.</summary>
	public virtual void Start( in CameraPlayer player, CameraPose? from ) { }

	public abstract CameraPose Step( in CameraPlayer player, float dt, CameraScene scene );

	/// <summary>The camera types that are understood.</summary>
	public static readonly IReadOnlyList<string> Types =
	[
		"CameraFollow", "CameraPan", "CameraFix", "CameraRailForwardView", "BossCameraRailForwardView", "CameraRailSideView", "CameraStandard",
		"CameraPathMoveFollow", "CameraPoint", "CameraRailAnimation", "CameraVertical", "CameraTilt", "CameraRailDiving", "CameraFirstPerson",
		"CameraRail", "CameraCyberStandard", "CameraCyberPrototype",
	];

	/// <summary>The camera a placed object stands for; null and the reason when there is none.</summary>
	public static StageCamera Create( CameraObject source, CameraScene scene, CameraSettings settings, out string problem )
	{
		problem = null;
		StageCamera camera = source.Type switch
		{
			"CameraFollow" => new OrbitCamera(),
			"CameraPan" => new PanCamera(),
			"CameraFix" => new FixedCamera(),
			"CameraRailForwardView" or "BossCameraRailForwardView" => new RailCamera(),
			"CameraRailSideView" => new SideCamera(),
			"CameraStandard" => new FollowCamera( mode => settings.Follow( mode, source.Fields ) ),
			"CameraPathMoveFollow" => new PathCamera(),
			"CameraPoint" => new PointCamera(),
			"CameraRailAnimation" => new TravelCamera(),
			"CameraVertical" => new VerticalCamera(),
			"CameraTilt" => new TiltCamera(),
			"CameraRailDiving" => new DivingCamera(),
			"CameraFirstPerson" => new EyesCamera(),
			"CameraRail" => new RunningCamera(),
			"CameraCyberStandard" or "CameraCyberPrototype" => new CyberCamera(),
			_ => null,
		};
		if ( camera is null )
		{
			problem = "type not supported";
			return null;
		}
		camera.Source = source;
		foreach ( var name in camera.Paths )
			if ( scene.Path( name ) is null )
			{
				problem = string.IsNullOrEmpty( name ) ? "names no path" : $"path {name} not found";
				return null;
			}
		return camera;
	}

	/// <summary>Paths it can't do without.</summary>
	protected virtual IEnumerable<string> Paths => [];

	/// <summary>The point of the player it looks at.</summary>
	protected Vector3 Look( in CameraPlayer player ) => player.Point( Fields.Vector( "playerOffset" ), Fields.Number( "gravityOffset" ) );

	/// <summary>What some types can do about ceilings, walls and seas under them.</summary>
	protected void Obstacles( ref CameraPose pose, ref CameraArm arm, in CameraPlayer player, float dt, CameraScene scene )
	{
		if ( Fields.Flag( "enableCheckCelling" ) ) CameraArm.CheckCeiling( ref pose, player.Position, scene.World );
		if ( Fields.Flag( "enableCollision" ) ) arm.Step( ref pose, player, scene.World, dt );
		if ( !Fields.Flag( "enableEyePositionLimit" ) ) return;
		float lowest = Fields.Number( "eyePositionLimitMinY" );
		var eye = pose.Eye;
		if ( eye.Y >= lowest ) return;
		eye.Y = lowest;
		var arms = eye - pose.Target;
		(pose.Distance, pose.Direction) = (MathF.Max( arms.Length(), 0.05f ), CameraMath.Normal( arms, pose.Direction ));
	}

	protected CameraPath PathOf( CameraScene scene, string field = "pathName" ) => scene.Path( Fields.Text( field ) );
}

/// <summary><c>CameraFollow</c>: keeps a set direction and distance in the world, whatever the player does.</summary>
sealed class OrbitCamera : StageCamera
{
	CameraArm arm;

	public override void Start( in CameraPlayer player, CameraPose? from ) => arm = default;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var pose = CameraPose.Around( Look( player ) + Fields.Vector( "targetOffset" ), CameraMath.Direction( Fields.Angle( "Yaw" ), Fields.Angle( "Pitch" ) ),
			Far( "Distance" ), Fields.Angle( "Fovy" ) );
		pose.Roll = Fields.Angle( "ZRot" );
		Obstacles( ref pose, ref arm, player, dt, scene );
		return pose;
	}
}

/// <summary><c>CameraPan</c>: stands where it is placed (or on the line to there) and turns to the player.</summary>
sealed class PanCamera : StageCamera
{
	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var look = Look( player ) + Fields.Vector( "worldOffset" );
		var pose = CameraPose.Between( Source.Position, look, Fields.Angle( "fovy" ) );
		if ( Fields.Flag( "enableLimitAngle" ) )
		{
			// Measured from where the object faces.
			var ahead = -pose.Direction;
			var level = CameraMath.Normal( CameraMath.Flat( Source.Ahead, CameraMath.Up ), Vector3.UnitZ );
			float width = Fields.Angle( "azimuthLimitAngle" ), tall = Fields.Angle( "elevationLimitAngle" ), middle = CameraMath.Elevation( Source.Ahead, CameraMath.Up );
			float azimuth = CameraMath.Clamp( CameraMath.AngleAbout( CameraMath.Up, level, ahead ), -width, width );
			float elevation = CameraMath.Clamp( CameraMath.Elevation( ahead, CameraMath.Up ), middle - tall, middle + tall );
			var held = CameraMath.Direction( azimuth, elevation, level, CameraMath.Up );
			pose.Target = Source.Position + held * pose.Distance;
			pose.Direction = -held;
		}
		if ( Fields.Is( "positionMode", "POS_MODE_MAINTAIN_DISTANCE" ) ) pose.Distance = Fields.Number( "distance" );
		pose.Roll = Fields.Angle( "roll" );
		return pose;
	}
}

/// <summary><c>CameraFix</c>: a picture that never moves.</summary>
sealed class FixedCamera : StageCamera
{
	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var look = Fields.Vector( "TargetPosition" );
		if ( Fields.Is( "targetType", "TARGETTYPE_LOCATOR" ) ) look = (scene.Place( Fields.Id( "targetID" ) ) ?? Source.Position + Source.Ahead) + Fields.Vector( "offsetFromObject" );
		float distance = Fields.Number( "targetDistance" );
		if ( distance > 0 ) look = Source.Position + CameraMath.Normal( look - Source.Position, Source.Ahead ) * distance;
		var pose = CameraPose.Between( Source.Position, look, Fields.Angle( "Fovy" ) );
		(pose.Up, pose.Roll) = (Source.Up, Fields.Angle( "ZRot" ));
		return pose;
	}
}

/// <summary>
/// <c>CameraRailForwardView</c> and its boss kind: behind the player, looking along a path. The boss kind also shifts
/// with how far the player is from the path.
/// </summary>
sealed class RailCamera : StageCamera
{
	float at;
	Vector3 look, ahead, up;
	bool started;
	CameraArm arm;

	protected override IEnumerable<string> Paths => [Fields.Text( "pathName" )];

	public override void Start( in CameraPlayer player, CameraPose? from ) => (started, arm) = (false, default);

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var path = PathOf( scene );
		// Near the last place only, so a path that crosses itself isn't jumped along.
		at = started ? path.Nearest( player.Position, at, 5 + player.Velocity.Length() * dt * 4 ) : path.Nearest( player.Position );
		path.At( at + Fields.Number( "pathOffset" ), out var tangent, out var normal );
		if ( Fields.Flag( "reversePathFront" ) ) tangent = -tangent;
		var sky = -player.Down;
		if ( !Fields.Flag( "usePathVerticalComponent" ) ) tangent = CameraMath.Normal( CameraMath.Flat( tangent, sky ), started ? ahead : CameraMath.Beside( sky ) );
		var upright = Fields.Flag( "usePathNormal" ) ? normal : sky;

		var offset = Fields.Vector( "playerOffset" );
		bool inWorld = Fields.Is( "playerOffsetType", "PLAYER_OFFSET_ABSOLUTE" );
		var wanted = player.Point( inWorld ? Vector3.Zero : offset, Fields.Number( "gravityOffset" ) ) + (inWorld ? offset : Vector3.Zero) + Beside( player, path );

		string boost = player.IsBoosting ? "Boost" : "";
		float turn = started ? CameraMath.FrameWeight( Fields.Number( "angleSensitivity" + boost ), dt ) : 1;
		float move = started && Fields.Flag( "usePosLerp" ) ? CameraMath.FrameWeight( Fields.Number( "posSensitivity" + boost ), dt ) : 1;
		look = started ? Vector3.Lerp( look, wanted, move ) : wanted;
		if ( started )
		{
			var next = CameraMath.Normal( Vector3.Lerp( up, upright, turn ), upright );
			float? way = null;
			ahead = CameraMath.Between( CameraMath.Carry( ahead, up, next ), tangent, turn, next, ref way );
			up = next;
		}
		else (ahead, up, started) = (tangent, upright, true);

		// The path's own slope counts, then the offsets on top.
		float slope = CameraMath.Elevation( -ahead, up );
		var pose = CameraPose.Around( look, CameraMath.Direction( Fields.Angle( "azimuthOffsetDeg" ), slope + Fields.Angle( "elevationOffsetDeg" ), -ahead, up ),
			Far( "distance" ), Fields.Angle( "fovy" ) );
		(pose.Up, pose.Roll) = (up, Fields.Angle( "zRot" ));
		Obstacles( ref pose, ref arm, player, dt, scene );
		return pose;
	}

	/// <summary>The boss kind's shift, in the path's directions, growing with the distance to its side and above it.</summary>
	Vector3 Beside( in CameraPlayer player, CameraPath path )
	{
		if ( Source.Type != "BossCameraRailForwardView" ) return Vector3.Zero;
		var on = path.At( at, out var tangent, out var normal );
		var left = CameraMath.Normal( Vector3.Cross( normal, tangent ), CameraMath.Beside( tangent ) );
		var off = player.Position - on;
		return Part( "side", MathF.Abs( Vector3.Dot( off, left ) ) ) + Part( "width", MathF.Abs( Vector3.Dot( off, normal ) ) );

		Vector3 Part( string name, float distance )
		{
			float min = Fields.Number( name + "MoveDistanceMin" ), max = Fields.Number( name + "MoveDistanceMax" );
			if ( max <= min ) return Vector3.Zero;
			var shift = Fields.Vector( name + "MoveLocalOffset" ) * CameraMath.Fraction( distance, min, max );
			return left * shift.X + normal * shift.Y + tangent * shift.Z;
		}
	}
}

/// <summary><c>CameraRail</c>: runs on a path beside the player, or a set way ahead of them or behind, and turns to them.</summary>
sealed class RunningCamera : StageCamera
{
	protected override IEnumerable<string> Paths => [Fields.Text( "pathName" )];

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var path = PathOf( scene );
		return CameraPose.Between( path.At( path.Nearest( player.Position ) + Fields.Number( "pathOffset" ), out _, out _ ), Look( player ), Fields.Angle( "fovy" ) );
	}
}

/// <summary>
/// <c>CameraCyberStandard</c>: the camera behind the player, only that it looks along a path instead of the way they run. Its
/// numbers have the names of that camera's and are used the same way; the game's own code for it can't be read.
/// </summary>
sealed class CyberCamera : StageCamera
{
	float at, rise;
	Vector3 back;
	bool started;
	CameraArm arm;

	protected override IEnumerable<string> Paths => [Fields.Text( "pathName" )];

	public override void Start( in CameraPlayer player, CameraPose? from ) => (started, arm) = (false, default);

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var path = PathOf( scene );
		at = started ? path.Nearest( player.Position, at, 5 + player.Velocity.Length() * dt * 4 ) : path.Nearest( player.Position );
		path.At( at + Fields.Number( "pathOffset" ), out var ahead, out _ );
		if ( Fields.Flag( "reversePathFront" ) ) ahead = -ahead;
		var sky = -player.Down;
		var level = CameraMath.Normal( CameraMath.Flat( -ahead, sky ), started ? back : CameraMath.Normal( CameraMath.Flat( -player.Facing, sky ), CameraMath.Beside( sky ) ) );
		var wanted = CameraMath.Rotate( level, sky, Fields.Angle( "azimuthOffset" ) );
		float slope = CameraMath.Elevation( -ahead, sky ) + Fields.Angle( "elevationOffset" );
		if ( started )
		{
			back = CameraMath.Rotate( back, sky, CameraMath.AngleAbout( sky, back, wanted ) * CameraMath.RateWeight( Fields.Number( "azimuthSensitivity" ), dt ) );
			rise += (slope - rise) * CameraMath.RateWeight( Fields.Number( slope > rise ? "elevationUpSensitivity" : "elevationDownSensitivity" ), dt );
		}
		else (back, rise, started) = (wanted, slope, true);

		var pose = CameraPose.Around( player.Position + sky * Fields.Number( "targetUpOffset" ), Vector3.Normalize( back * MathF.Cos( rise ) + sky * MathF.Sin( rise ) ), Far( "distance" ), Fields.Angle( "fovy" ) );
		(pose.Up, pose.Roll) = (sky, Fields.Angle( "zRot" ));
		arm.Step( ref pose, player, scene.World, dt );
		return pose;
	}
}

/// <summary>
/// <c>CameraRailSideView</c>: beside a path, looking across it. It runs ahead of the player and follows their height only
/// when they leave the middle of the picture.
/// </summary>
sealed class SideCamera : StageCamera
{
	/// <summary>Width of the picture over its height.</summary>
	const float Aspect = 16f / 9;

	float at, sideways, lead;
	Vector3 ahead;
	CameraSpring height, shown;
	bool started;

	// Many name none: they go by the section of side view the player is in.
	protected override IEnumerable<string> Paths => string.IsNullOrEmpty( Fields.Text( "pathName" ) ) ? [] : [Fields.Text( "pathName" )];

	public override void Start( in CameraPlayer player, CameraPose? from ) => started = false;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var path = PathOf( scene ) ?? scene.Path( player.SidePath );
		if ( path is not null ) at = path.Nearest( player.Position, started ? at : 0, started ? 30 : float.PositiveInfinity );
		// Most stages that ask for a limit leave it at 4000 to 0, which is none.
		float first = Fields.Number( "limitPathDistanceMin" ), end = Fields.Number( "limitPathDistanceMax" );
		bool limited = Fields.Flag( "isLimitPathDistance" ) && end > first;
		if ( limited ) at = CameraMath.Clamp( at, first, end );
		// Without any path, straight on the way the player came in.
		Vector3 on = player.Position, tangent = started ? ahead : player.Facing, normal = -player.Down;
		if ( path is not null ) on = path.At( at, out tangent, out normal );
		var up = Fields.Is( "orientationMode", "PATH_NORMAL" ) ? normal : -player.Down;
		tangent = CameraMath.Normal( CameraMath.Flat( tangent, up ), started ? ahead : CameraMath.Beside( up ) );
		float? way = null;
		ahead = started && Fields.Flag( "isSmoothPath" ) ? CameraMath.Between( ahead, tangent, CameraMath.RateWeight( 8, dt ), up, ref way ) : tangent;

		// Azimuth 0 is the right side of the path, from where running along it goes to the right of the picture.
		var direction = CameraMath.Direction( Fields.Angle( "azimuth" ) - MathF.PI / 2, Fields.Angle( "elevation" ), ahead, up );
		var right = CameraMath.Normal( Vector3.Cross( up, direction ), ahead );
		float distance = Far( "distance" ), view = Fields.Angle( "fovy" ), tall = MathF.Tan( view / 2 ) * distance, wide = tall * Aspect;

		var middle = player.Position;
		var off = middle - on;
		// Past the end of its stretch the camera stays there.
		if ( limited ) middle -= tangent * Vector3.Dot( off, tangent );
		if ( Fields.Flag( "isDepthPathDependent" ) )
		{
			var across = Vector3.Cross( up, tangent );
			middle -= across * Vector3.Dot( off, across );
		}

		float y = Vector3.Dot( middle, up );
		float speed = Vector3.Dot( player.Velocity, right );
		if ( !started )
		{
			(sideways, lead, height, shown) = (speed, 0, new CameraSpring( y ), default);
			started = true;
		}
		sideways += (speed - sideways) * CameraMath.RateWeight( 4, dt );
		float least = Fields.Number( "limitLeftRatio" ) * wide, most = Fields.Number( "limitRightRatio" ) * wide;
		lead = CameraMath.Clamp( lead + sideways * dt, MathF.Min( least, most ), MathF.Max( least, most ) );
		shown.Step( lead, 256, dt );

		float above = Fields.Number( "upScrollRatio" ) * tall, below = Fields.Number( "downScrollRatio" ) * tall, goal = height.Value;
		if ( y - goal > above ) goal = y - above;
		else if ( goal - y > below ) goal = y + below;
		// The game never reads limitUpScrollDistance and limitDownScrollDistance: many of its cameras go by a path far below.
		height.Step( goal, 30, dt );
		// A long fall is faster than the spring; the player must not leave the picture.
		float edge = tall * 0.8f;
		if ( MathF.Abs( y - height.Value ) > edge ) height.Value = y - MathF.Sign( y - height.Value ) * edge;

		var pose = CameraPose.Around( middle + right * shown.Value + up * (height.Value - y), direction, distance, view );
		pose.Up = up;
		return pose;
	}
}

/// <summary>
/// <c>CameraPathMoveFollow</c>: like <c>CameraFollow</c>, but round a point drawn from the player towards a path, and if
/// asked from behind as the path runs, so it glides through a tube with them.
/// </summary>
sealed class PathCamera : StageCamera
{
	bool started;
	float azimuth, elevation;
	CameraArm arm;

	protected override IEnumerable<string> Paths => [Fields.Text( "pathName" )];

	public override void Start( in CameraPlayer player, CameraPose? from ) => (started, arm) = (false, default);

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var path = PathOf( scene );
		float at = path.Nearest( player.Position );
		var line = path.At( at, out _, out _ );
		if ( !Fields.Flag( "isFollowTangent" ) ) (azimuth, elevation) = (Fields.Angle( "Yaw" ), Fields.Angle( "Pitch" ));
		else
		{
			path.At( at + Fields.Number( "followTangentOffset" ), out var tangent, out _ );
			// The slope replaces the pitch. Half the way is left after each of the game's frames.
			float round = Fields.Angle( "Yaw" ) + MathF.PI + CameraMath.Azimuth( tangent ), height = -CameraMath.Elevation( tangent, CameraMath.Up );
			float weight = started ? 1 - MathF.Pow( 0.5f, dt * 60 ) : 1;
			azimuth += CameraMath.Wrap( round - azimuth ) * weight;
			elevation += (height - elevation) * weight;
		}
		started = true;

		var look = Look( player );
		var way = line - look;
		float apart = way.Length(), reach = Fields.Number( "toPlayerOffset" );
		look = apart <= reach ? line : look + way * (reach / apart);
		var pose = CameraPose.Around( look + Fields.Vector( "targetOffset" ), CameraMath.Direction( azimuth, elevation ), Far( "Distance" ), Fields.Angle( "Fovy" ) );
		pose.Roll = Fields.Angle( "ZRot" );
		Obstacles( ref pose, ref arm, player, dt, scene );
		return pose;
	}
}

/// <summary><c>CameraPoint</c>: keeps the player between itself and the point it is placed at, for fights round a middle.</summary>
sealed class PointCamera : StageCamera
{
	CameraPose last;
	bool started;

	public override void Start( in CameraPlayer player, CameraPose? from ) => started = false;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var look = Look( player ) + Fields.Vector( "worldOffset" );
		var away = look - Source.Position;
		// Right at the middle every direction is as good; stay.
		if ( started && away.Length() < 0.01f ) return last;
		started = true;
		return last = CameraPose.Around( look, CameraMath.Normal( away, -player.Facing ), Far( "distance" ), Fields.Angle( "fovy" ) );
	}
}

/// <summary><c>CameraRailAnimation</c>: the eye rides one path and looks at a point on another, by time or by where the player is.</summary>
sealed class TravelCamera : StageCamera
{
	float time;

	protected override IEnumerable<string> Paths => [Fields.Text( "eyePathName" ), Fields.Text( "atPathName" )];

	public override void Start( in CameraPlayer player, CameraPose? from ) => time = 0;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		CameraPath eyes = PathOf( scene, "eyePathName" ), looks = PathOf( scene, "atPathName" );
		time += dt;
		float eyeAt, lookAt;
		switch ( Fields.Text( "type" ) )
		{
			case "PLAYER_POSITION_DRIVEN": (eyeAt, lookAt) = (eyes.Nearest( player.Position ), looks.Nearest( player.Position )); break;
			case "AT_PATH_NEAREST_BASE": lookAt = looks.Nearest( player.Position ); eyeAt = lookAt / looks.Length * eyes.Length; break;
			case "EYE_PATH_NEAREST_BASE": eyeAt = eyes.Nearest( player.Position ); lookAt = eyeAt / eyes.Length * looks.Length; break;
			default:
				float done = CameraMath.Clamp( time / MathF.Max( Fields.Number( "motionLength" ), 1e-3f ), 0, 1 );
				if ( Fields.Flag( "reversePathAdvance" ) ) done = 1 - done;
				(eyeAt, lookAt) = (done * eyes.Length, done * looks.Length);
				break;
		}
		var eye = eyes.At( eyeAt + Fields.Number( "eyePathOffset" ), out _, out _ );
		var look = looks.At( lookAt + Fields.Number( "atPathOffset" ), out _, out _ );
		if ( Fields.Flag( "correctTargetPoint" ) )
		{
			// The point looked at slides along the line of sight to beside the player. The picture stays, blends start from there.
			var ahead = CameraMath.Normal( look - eye, Vector3.UnitZ );
			float beside = Vector3.Dot( player.Position - eye, ahead );
			if ( beside > 0.01f ) look = eye + ahead * beside;
		}
		var pose = CameraPose.Between( eye, look, Fields.Angle( "fovy" ) );
		(pose.Up, pose.Roll) = (Fields.Is( "upDirType", "UPDIR_OBJ_TRANSFORM" ) ? Source.Up : CameraMath.Up, Fields.Angle( "zRot" ));
		return pose;
	}
}

/// <summary><c>CameraVertical</c>: looks from outside towards an upright line through the object, for climbing or falling round something.</summary>
sealed class VerticalCamera : StageCamera
{
	Vector3 direction;

	public override void Start( in CameraPlayer player, CameraPose? from ) => direction = CameraMath.Normal( CameraMath.Flat( from?.Direction ?? -player.Facing, Source.Up ), -Source.Ahead );

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var axis = Source.Up;
		var middle = Source.Position + axis * Vector3.Dot( player.Position - Source.Position, axis );
		var away = player.Position - middle;
		if ( away.Length() > 0.01f ) direction = Vector3.Normalize( away );
		// The offset raises the eye, and the point looked at to where the player is nearest to the line of sight.
		var raised = CameraMath.Rotate( direction, CameraMath.Normal( Vector3.Cross( direction, axis ), Vector3.UnitX ), Fields.Angle( "elevationOffsetDeg" ) );
		var look = middle + raised * Vector3.Dot( player.Position - middle, raised );
		var pose = CameraPose.Around( look, raised, Far( "distance" ), Fields.Angle( "fovy" ) );
		// Here the offset is in the picture's directions, not in the player's.
		var offset = Fields.Vector( "playerOffset" );
		var right = CameraMath.Normal( Vector3.Cross( CameraMath.Up, raised ), Vector3.UnitX );
		pose.Target += right * offset.X + Vector3.Cross( raised, right ) * offset.Y + raised * offset.Z - player.Down * Fields.Number( "gravityOffset" );
		return pose;
	}
}

/// <summary>
/// <c>CameraTilt</c>: stands on the object's upright line at the player's height, so the picture never tilts. With a limit
/// it stops turning and the player leaves the middle; it can also keep its distance to the player on that side.
/// </summary>
sealed class TiltCamera : StageCamera
{
	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var up = Source.Up;
		var look = Look( player );
		float height = Vector3.Dot( look - Source.Position, up );
		if ( Fields.Flag( "enableLimitAngle" ) )
		{
			float width = Fields.Angle( "azimuthLimitAngle" );
			var flat = look - Source.Position - up * height;
			float turned = CameraMath.AngleAbout( up, Source.Ahead, CameraMath.Normal( flat, Source.Ahead ) );
			look = Source.Position + up * height + CameraMath.Rotate( Source.Ahead, up, CameraMath.Clamp( turned, -width, width ) ) * flat.Length();
		}
		var eye = Source.Position + up * (height + Fields.Number( "lineOffset" ));
		return Fields.Is( "positionMode", "POS_MODE_MAINTAIN_DISTANCE" )
			? CameraPose.Around( look, CameraMath.Normal( eye - look, -Source.Ahead ), Far( "distance" ), Fields.Angle( "fovy" ) )
			: CameraPose.Between( eye, look, Fields.Angle( "fovy" ) );
	}
}

/// <summary><c>CameraRailDiving</c>: behind a player who falls along a path, further away while they boost.</summary>
sealed class DivingCamera : StageCamera
{
	CameraSpring distance;
	bool started;

	protected override IEnumerable<string> Paths => [Fields.Text( "pathName" )];

	public override void Start( in CameraPlayer player, CameraPose? from ) => started = false;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var path = PathOf( scene );
		var on = path.At( path.Nearest( player.Position ), out var tangent, out var normal );
		float wanted = Far( player.IsBoosting ? "distanceBoost" : "distance" );
		if ( !started ) (distance, started) = (new CameraSpring( wanted ), true);
		distance.Step( wanted, 8, dt );
		var pose = CameraPose.Around( on + (player.Position - on) * Fields.Number( "horzFollowRate" ), -tangent, distance.Value, Fields.Angle( "fovy" ) );
		pose.Up = normal;
		return pose;
	}
}

/// <summary><c>CameraFirstPerson</c>: from the player's head, turning with them.</summary>
sealed class EyesCamera : StageCamera
{
	Vector3 eye, direction;
	bool started;

	public override void Start( in CameraPlayer player, CameraPose? from ) => started = false;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var from = player.Point( Fields.Vector( "targetOffset" ) ) - player.Position;
		var back = CameraMath.Direction( Fields.Angle( "Yaw" ), Fields.Angle( "Pitch" ), -player.Facing, player.Up );
		float move = started ? CameraMath.FrameWeight( Fields.Number( "posLerpRatio" ), dt ) : 1, turn = started ? CameraMath.FrameWeight( Fields.Number( "rotLerpRatio" ), dt ) : 1;
		// Only the offset is smoothed: at running speed the head would fall behind otherwise.
		(eye, started) = (Vector3.Lerp( eye, from, move ), true);
		direction = CameraMath.Normal( Vector3.Lerp( direction, back, turn ), back );
		float distance = MathF.Max( Fields.Number( "Distance" ), 0.1f );
		var pose = CameraPose.Around( player.Position + eye - direction * distance, direction, distance, Fields.Angle( "Fovy" ) );
		(pose.Up, pose.Roll) = (player.Up, Fields.Angle( "ZRot" ));
		return pose;
	}
}

/// <summary>One shot of a move, placed round the player as they stood when it began.</summary>
sealed class ActionCamera( ActionShots.Shot shot ) : StageCamera
{
	Vector3 facing, up, eye, look;

	public override void Start( in CameraPlayer player, CameraPose? from )
	{
		(facing, up) = (player.Facing, player.Up);
		(eye, look) = (player.Position + Turned( shot.Eye ) + shot.WorldEye, player.Position + Turned( shot.LookAt ) + shot.WorldLookAt);
	}

	Vector3 Turned( Vector3 v ) => Vector3.Cross( up, facing ) * v.X + up * v.Y + facing * v.Z;

	public override CameraPose Step( in CameraPlayer player, float dt, CameraScene scene )
	{
		var nowEye = player.Position + Turned( shot.Eye ) + shot.WorldEye;
		var nowLook = player.Position + Turned( shot.LookAt ) + shot.WorldLookAt;
		var pose = CameraPose.Between( shot.Kind == ActionShots.Kind.Follow ? nowEye : eye,
			shot.Kind is ActionShots.Kind.Follow or ActionShots.Kind.Pan ? nowLook : look, 0 );
		pose.Roll = shot.Roll;
		return pose;
	}
}
