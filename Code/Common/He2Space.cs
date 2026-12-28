using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// Converts Hedgehog Engine 2 space (Y-up, right-handed, metres; a character faces +Z with +X to its left) to s&amp;box
/// space (Z-up, right-handed, inches; +X forward, +Y left). The axis change is a cyclic permutation, i.e. a rotation, so
/// it keeps triangle winding: HE (x, y, z) becomes s&amp;box (z, x, y).
/// </summary>
public static class He2Space
{
	/// <summary>Inches per metre.</summary>
	public const float Scale = 39.3701f;

	public static Vector3 Position( System.Numerics.Vector3 v ) => new( v.Z * Scale, v.X * Scale, v.Y * Scale );

	/// <summary>A direction or normal (no scale).</summary>
	public static Vector3 Direction( System.Numerics.Vector3 v ) => new( v.Z, v.X, v.Y );

	/// <summary>Per-axis scale factors, permuted like the axes.</summary>
	public static Vector3 ScaleFactors( System.Numerics.Vector3 v ) => new( v.Z, v.X, v.Y );

	public static Rotation Rotation( System.Numerics.Quaternion q ) => new( q.Z, q.X, q.Y, q.W );

	public static Transform Transform( System.Numerics.Vector3 position, System.Numerics.Quaternion rotation ) =>
		new( Position( position ), Rotation( rotation ) );

	public static Transform Transform( System.Numerics.Vector3 position, System.Numerics.Quaternion rotation, System.Numerics.Vector3 scale ) =>
		new( Position( position ), Rotation( rotation ), ScaleFactors( scale ) );

	/// <summary>
	/// A System.Numerics matrix in HE space (row-vector convention: translation in M41..M43) as an s&amp;box transform.
	/// Shear is dropped.
	/// </summary>
	public static Transform Transform( System.Numerics.Matrix4x4 m )
	{
		if ( !System.Numerics.Matrix4x4.Decompose( m, out var scale, out var rotation, out var translation ) )
			return new Transform( Position( new System.Numerics.Vector3( m.M41, m.M42, m.M43 ) ) );
		return Transform( translation, rotation, scale );
	}

	/// <summary>
	/// gedit object placement Euler angles (radians). The game builds R = Ry · Rx · Rz (Z applied first, then X, then
	/// Y; quaternion qY * qX * qZ), verified on 1557 parent/child pairs.
	/// </summary>
	public static Rotation FromGeditEuler( System.Numerics.Vector3 radians ) => Rotation( EulerQuaternion( radians, EulerOrder.ZXY ) );

	/// <summary>
	/// Euler angles (radians) applied in the given order, converted to s&amp;box. There is deliberately no default order:
	/// gedit objects use <see cref="EulerOrder.ZXY"/> (see <see cref="FromGeditEuler"/>), point-cloud instances
	/// (.pcmodel/.pccol/.pcrt) with rotationOrder 1 use <see cref="EulerOrder.XYZ"/> (R = Rz · Ry · Rx, verified).
	/// </summary>
	public static Rotation FromEuler( System.Numerics.Vector3 radians, EulerOrder order ) => Rotation( EulerQuaternion( radians, order ) );

	/// <summary>The same rotation as <see cref="FromEuler"/>, left in HE2 space (for composing transforms before conversion).</summary>
	public static System.Numerics.Quaternion EulerQuaternion( System.Numerics.Vector3 radians, EulerOrder order )
	{
		var qx = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitX, radians.X );
		var qy = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitY, radians.Y );
		var qz = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitZ, radians.Z );
		// System.Numerics quaternion products apply the right operand first: a * b rotates by b, then by a.
		return order switch
		{
			EulerOrder.XYZ => qz * qy * qx,
			EulerOrder.XZY => qy * qz * qx,
			EulerOrder.YXZ => qz * qx * qy,
			EulerOrder.YZX => qx * qz * qy,
			EulerOrder.ZXY => qy * qx * qz,
			_ => qx * qy * qz, // ZYX
		};
	}
}

/// <summary>Order in which Euler rotations are applied (first letter first): XYZ means R = Rz · Ry · Rx.</summary>
public enum EulerOrder { XYZ, XZY, YXZ, YZX, ZXY, ZYX }

/// <summary>Mount path conventions.</summary>
public static class MountPaths
{
	/// <summary><c>&lt;archive key&gt;/&lt;name&gt;&lt;extension&gt;</c>, e.g. <c>character/shadow/chr_shadow.vmdl</c>.</summary>
	public static string Of( PacEntry entry, string extension ) => $"{entry.Archive.Key}/{entry.Name}{extension}";
}
