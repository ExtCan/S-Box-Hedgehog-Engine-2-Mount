namespace HedgehogEngine2.Cameras;

using System;
using System.Numerics;

/// <summary>What the player sees through: metres, radians and the game's axes (Y up; the view looks along +Z of the rotation).</summary>
public readonly struct CameraView
{
	public Vector3 Eye { get; init; }
	public Vector3 LookAt { get; init; }

	/// <summary>Turns +Z into the viewing direction, +Y into up in the picture and +X into its left.</summary>
	public Quaternion Rotation { get; init; }

	/// <summary>The angle from the bottom to the top of the picture.</summary>
	public float FieldOfView { get; init; }

	/// <summary>True for the first view after a cut: nothing should be smoothed or blurred across it.</summary>
	public bool IsCut { get; init; }

	public Vector3 Forward => Vector3.Transform( Vector3.UnitZ, Rotation );
	public Vector3 Up => Vector3.Transform( Vector3.UnitY, Rotation );
	public Vector3 Right => Vector3.Transform( -Vector3.UnitX, Rotation );
}

/// <summary>
/// What a camera computes: a point to turn about, the direction and distance of the eye from it, and how far the point
/// looked at is from it. Kept in this form because the game blends cameras in it.
/// </summary>
public struct CameraPose
{
	public Vector3 Target;

	/// <summary>From the target to the eye.</summary>
	public Vector3 Direction;
	public float Distance;

	/// <summary>From the target to the point looked at.</summary>
	public Vector3 Shift;
	public Vector3 Up;
	public float Roll, FieldOfView;

	public readonly Vector3 Eye => Target + Direction * Distance;
	public readonly Vector3 LookAt => Target + Shift;

	public static CameraPose Around( Vector3 target, Vector3 direction, float distance, float fieldOfView ) =>
		new() { Target = target, Direction = direction, Distance = distance, FieldOfView = fieldOfView, Up = CameraMath.Up };

	/// <summary>A camera that stands at one point and looks at another.</summary>
	public static CameraPose Between( Vector3 eye, Vector3 lookAt, float fieldOfView )
	{
		float distance = MathF.Max( Vector3.Distance( eye, lookAt ), 0.01f );
		return Around( lookAt, CameraMath.Normal( eye - lookAt, -Vector3.UnitZ ), distance, fieldOfView );
	}

	public readonly CameraView View( bool cut )
	{
		var eye = Eye;
		var ahead = CameraMath.Normal( LookAt - eye, -Direction );
		var up = CameraMath.Rotate( CameraMath.Normal( Up, CameraMath.Up ), ahead, -Roll );
		// Looking straight up or down leaves no upright; take the side the camera came from.
		var left = CameraMath.Normal( Vector3.Cross( up, ahead ), CameraMath.Beside( ahead ) );
		up = Vector3.Cross( ahead, left );
		return new CameraView
		{
			Eye = eye,
			LookAt = LookAt,
			FieldOfView = FieldOfView,
			IsCut = cut,
			Rotation = Quaternion.CreateFromRotationMatrix( new Matrix4x4(
				left.X, left.Y, left.Z, 0, up.X, up.Y, up.Z, 0, ahead.X, ahead.Y, ahead.Z, 0, 0, 0, 0, 1 ) ),
		};
	}
}

/// <summary>What stage objects ask for when one camera takes over from another.</summary>
public enum CameraBlend
{
	/// <summary>Turns round the player: angles, distance and target each go their own way.</summary>
	Relative,
	/// <summary>The eye and the point looked at go straight from one place to the other.</summary>
	Absolute,
	/// <summary>The target and the offset of the eye from it go straight.</summary>
	AbsoluteCoordinates,
	/// <summary>Like <see cref="Absolute"/>, from where the old camera was when the change began.</summary>
	AbsoluteStable,
}

/// <summary>One camera taking over from another. The weight grows evenly with time, as in the game.</summary>
public struct CameraMix
{
	float? turn;
	CameraPose? start;

	public CameraPose Step( CameraPose from, in CameraPose to, float t, CameraBlend kind )
	{
		if ( kind == CameraBlend.AbsoluteStable ) from = start ??= from;
		var axis = CameraMath.Normal( Vector3.Lerp( from.Up, to.Up, t ), to.Up );
		var mixed = new CameraPose
		{
			Target = Vector3.Lerp( from.Target, to.Target, t ),
			Shift = Vector3.Lerp( from.Shift, to.Shift, t ),
			Up = axis,
			Roll = from.Roll + CameraMath.Wrap( to.Roll - from.Roll ) * t,
			FieldOfView = CameraMath.Lerp( from.FieldOfView, to.FieldOfView, t ),
		};
		if ( kind == CameraBlend.Relative )
		{
			mixed.Direction = CameraMath.Between( from.Direction, to.Direction, t, axis, ref turn );
			mixed.Distance = CameraMath.Lerp( from.Distance, to.Distance, t );
			return mixed;
		}
		if ( kind != CameraBlend.AbsoluteCoordinates ) (mixed.Target, mixed.Shift) = (Vector3.Lerp( from.LookAt, to.LookAt, t ), Vector3.Zero);
		var arm = Vector3.Lerp( from.Eye, to.Eye, t ) - mixed.Target;
		mixed.Distance = MathF.Max( arm.Length(), 0.01f );
		mixed.Direction = CameraMath.Normal( arm, to.Direction );
		return mixed;
	}
}
