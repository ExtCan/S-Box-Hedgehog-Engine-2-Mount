namespace HedgehogEngine2.Cameras;

using System;
using System.Numerics;

/// <summary>The space a camera volume covers.</summary>
public sealed class CameraShape
{
	readonly Vector3 middle, size;
	readonly Quaternion back;
	readonly string shape;
	readonly CameraPath path;
	readonly float from, to;

	/// <summary>False for a tube round a path that isn't there.</summary>
	public bool IsValid => shape != "SHAPE_PATH" || path is not null;

	/// <summary>How much space it takes up, cubic metres.</summary>
	public float Room => shape switch
	{
		"SHAPE_PATH" => size.X * size.Y * (to - from),
		"SHAPE_SPHERE" => 4.19f * size.X * size.X * size.X,
		"SHAPE_CYLINDER" or "SHAPE_CAPSULE" => MathF.PI * size.X * size.X * size.Y,
		_ => size.X * size.Y * size.Z,
	};

	public CameraShape( CameraObject source, CameraScene scene, string at = "volume." )
	{
		var f = source.Fields;
		shape = f.Text( at + "ShapeType" );
		size = new Vector3( f.Number( at + "CollisionWidth" ), f.Number( at + "CollisionHeight" ), f.Number( at + "CollisionDepth" ) );
		var offset = f.Vector( at + "CollisionOffset" ) + f.Text( at + "basePoint" ) switch
		{
			"BASE_Z_PLANE" => Vector3.UnitZ * size.Z / 2,
			"BASE_X_PLANE" => Vector3.UnitX * size.X / 2,
			"BASE_Y_PLANE" => Vector3.UnitY * size.Y / 2,
			_ => Vector3.Zero,
		};
		middle = source.Position + Vector3.Transform( offset, source.Rotation );
		back = Quaternion.Conjugate( source.Rotation );
		if ( shape != "SHAPE_PATH" ) return;

		path = scene.Path( f.Text( at + "pathName" ) );
		if ( path is null ) return;
		// From the place on the path nearest to the object, one way or both.
		float start = path.Nearest( source.Position ), length = f.Number( at + "pathSetLength" );
		var way = f.Text( at + "pathSetDirection" );
		(from, to) = (way == "PATH_TO_GOAL" ? start : start - length, way == "PATH_TO_START" ? start : start + length);
	}

	/// <summary>The space of a <c>CameraShakeTrigger</c>, whose sizes are diameters. Null when only an event sets it off.</summary>
	public static CameraShape OfTrigger( CameraObject source )
	{
		var f = source.Fields;
		return f.Is( "shape", "SHAPE_EVENT" ) ? null : new CameraShape( source, f.Text( "shape" ), new Vector3( f.Number( "width" ), f.Number( "height" ), f.Number( "depth" ) ) );
	}

	CameraShape( CameraObject source, string shape, Vector3 size )
	{
		(this.shape, middle, back) = (shape, source.Position, Quaternion.Conjugate( source.Rotation ));
		this.size = shape is "SHAPE_SPHERE" or "SHAPE_CYLINDER" ? size with { X = size.X / 2 } : size;
	}

	public bool Contains( Vector3 point )
	{
		if ( shape == "SHAPE_PATH" )
		{
			float at = path.Nearest( point, (from + to) / 2, (to - from) / 2 + 1 );
			var on = path.At( at, out var tangent, out var up );
			var left = CameraMath.Normal( Vector3.Cross( up, tangent ), CameraMath.Beside( tangent ) );
			var off = point - on;
			return at >= from - 0.01f && at <= to + 0.01f && MathF.Abs( Vector3.Dot( off, tangent ) ) < 0.5f && MathF.Abs( Vector3.Dot( off, left ) ) <= size.X / 2 && MathF.Abs( Vector3.Dot( off, up ) ) <= size.Y / 2;
		}
		var p = Vector3.Transform( point - middle, back );
		return shape switch
		{
			"SHAPE_SPHERE" => p.Length() <= size.X,
			"SHAPE_CYLINDER" or "SHAPE_CAPSULE" => p.X * p.X + p.Z * p.Z <= size.X * size.X && MathF.Abs( p.Y ) <= size.Y / 2,
			_ => MathF.Abs( p.X ) <= size.X / 2 && MathF.Abs( p.Y ) <= size.Y / 2 && MathF.Abs( p.Z ) <= size.Z / 2,
		};
	}

	/// <summary>True if any part of a step was inside: at full speed a thin volume lies between two frames.</summary>
	public bool Touches( Vector3 from, Vector3 to )
	{
		int steps = Math.Clamp( (int)MathF.Ceiling( Vector3.Distance( from, to ) / 0.5f ), 1, 32 );
		for ( int i = steps; i > 0; i-- )
			if ( Contains( Vector3.Lerp( from, to, (float)i / steps ) ) ) return true;
		return false;
	}
}

/// <summary>A place, or an event, that hands the picture to a camera.</summary>
public sealed class CameraSwitch
{
	public CameraObject Source { get; }
	public StageCamera Camera { get; }

	/// <summary>The space it covers; null when only an event can switch it.</summary>
	public CameraShape Shape { get; }

	/// <summary>More space of the same switch (<c>CameraVolumeSub</c>).</summary>
	public System.Collections.Generic.List<CameraShape> MoreShapes { get; } = new();

	public int Priority { get; }
	public float EaseIn { get; }
	public float EaseOut { get; }
	public CameraBlend BlendIn { get; }
	public CameraBlend BlendOut { get; }

	/// <summary>The move the player has to be in the middle of, or empty.</summary>
	public string Action { get; }
	public bool KeepsWhenFree { get; }

	/// <summary>False until an event switches it on, or after it was used up.</summary>
	public bool IsEnabled { get; set; }

	readonly bool once;
	readonly float lifeTime, delay;
	float time;
	bool counted;

	/// <summary>Whether its camera wants to be shown.</summary>
	public bool IsOn { get; private set; }

	public CameraSwitch( CameraObject source, StageCamera camera, CameraScene scene )
	{
		(Source, Camera) = (source, camera);
		var f = source.Fields;
		// The game puts these above the cameras of moves; the gap itself can't be read, only the order matters.
		Priority = (int)f.Number( "priority" ) + (f.Flag( "useHighPriority" ) ? CameraDirector.HighPriority : 0);
		bool isEvent = source.Type == "CameraActivator";
		string on = isEvent ? "interpolate.easeTimeOn" : "easeTimeEnter", off = isEvent ? "interpolate.easeTimeOff" : "easeTimeLeave";
		(EaseIn, EaseOut) = (f.Number( on ), f.Number( off ));
		(BlendIn, BlendOut) = (Blend( isEvent ? "interpolate.interpolateTypeOn" : "interpolateTypeEnter" ), Blend( isEvent ? "interpolate.interpolateTypeOff" : "interpolateTypeLeave" ));
		// A fade to black hides the change, so the picture simply cuts.
		if ( isEvent && f.Is( "type", "FADE" ) ) (EaseIn, EaseOut) = (0, 0);
		Action = f.Text( "playerActionType" );
		KeepsWhenFree = f.Flag( "disableFreeMode" ) || isEvent;
		if ( isEvent )
		{
			(delay, lifeTime) = (f.Number( "delayTime" ), f.Flag( "enableLifeTime" ) ? f.Number( "lifeTime" ) : float.PositiveInfinity);
			return;
		}
		Shape = new CameraShape( source, scene );
		once = source.Type == "CameraVolumeOnce" || f.Is( "action", "ACTION_ONCE" );
		IsEnabled = !f.Is( "state", "DEFAULTSTATE_OFF" );

		CameraBlend Blend( string name ) => f.Text( name ) switch
		{
			"INTERPOLATE_ABSOLUTE" => CameraBlend.Absolute,
			"INTERPOLATE_ABSOLUTE_COORD" => CameraBlend.AbsoluteCoordinates,
			"INTERPOLATE_ABSOLUTE_STABLE" => CameraBlend.AbsoluteStable,
			_ => CameraBlend.Relative,
		};
	}

	public void Set( bool enabled ) => (IsEnabled, time) = (enabled, 0);

	public void Step( in CameraPlayer player, Vector3 last, float dt )
	{
		bool wanted = IsEnabled;
		if ( Shape is null )
		{
			time += dt;
			IsOn = wanted && time >= delay && time < delay + lifeTime;
			return;
		}
		if ( wanted )
		{
			wanted = Shape.IsValid && Shape.Touches( last, player.Position );
			foreach ( var more in MoreShapes ) wanted |= more.IsValid && more.Touches( last, player.Position );
			// A volume for a move only counts while the move lasts.
			if ( Action.Length > 0 ) wanted &= string.Equals( Action, player.StageAction, StringComparison.OrdinalIgnoreCase );
		}
		if ( IsOn && !wanted && once && counted ) IsEnabled = false;
		(IsOn, counted) = (wanted, wanted);
	}
}
