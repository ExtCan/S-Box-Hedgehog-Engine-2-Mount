namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Point-cloud instancing file ("CPIC"): <c>.pcmodel</c> places terrain/props (resource = a .terrain-model or
/// .model), <c>.pccol</c> places collision (resource = a .btmesh) and <c>.pcrt</c> places local lights (resource = a
/// .light). BINA v2 LE, offsets relative to the data start:
/// <code>
/// +0x00 "CPIC"  +0x04 u32 version (2, or 1 in some files of Sonic Frontiers: same layout)  +0x08 Instance* instances (0x18)  +0x10 u64 count
/// Instance (0x40): +0x00 char* name          "&lt;pcfile&gt;@&lt;resource&gt;__NNNN" or a designer name
///                  +0x08 char* resourceName  (strings are pooled: the name may share it)
///                  +0x10 float3 position     metres, world
///                  +0x1C float3 rotation     Euler angles, radians (x, y, z)
///                  +0x28 u32 rotationOrder   1 = XYZ except on 74 instances of both games (3, 4)
///                  +0x2C float3 scale        often non-uniform; mirrored (z = -1) on 16 instances of Sonic Frontiers
///                  +0x38 u32 unknown (0)     +0x3C pad
/// </code>
/// The last instance's 4 pad bytes are not stored: the data block ends 4 bytes into it (dataSize = 0x18 + 0x40·count
/// − 4) and the string table starts there, so the reader bounds the array by the file, not the data size.
/// World transform (HE2 space, column vectors): M = T(position) · R · S(scale), R from <see cref="PointCloudInstance.Orientation"/>.
/// </summary>
public sealed class PointCloud
{
	/// <summary>"CPIC" read as a little-endian u32.</summary>
	public const uint Magic = 0x43495043;

	public const int InstanceSize = 0x40;

	public uint Version { get; }
	public IReadOnlyList<PointCloudInstance> Instances { get; }

	PointCloud( uint version, PointCloudInstance[] instances )
	{
		Version = version;
		Instances = instances;
	}

	/// <summary>True if the file is BINA with a "CPIC" payload.</summary>
	public static bool IsPointCloud( byte[] file ) => LevelBinaReader.PayloadMagic( file ) == Magic;

	/// <summary>
	/// Parses a .pcmodel/.pccol/.pcrt file. <paramref name="pointerFields"/>, if given, receives the payload offset of
	/// every non-null pointer field read (see <see cref="LevelRelocations.Matches"/>).
	/// </summary>
	public static PointCloud Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "point cloud", pointerFields );
		r.ExpectMagic( "CPIC" );
		uint version = r.U32( 4 );
		if ( version is not (1 or 2) ) throw new NotSupportedException( $"point cloud version {version} is not supported (expected 1 or 2)" );
		long array = r.Pointer( 8 );
		ulong count = r.U64( 0x10 );
		if ( count > (ulong)(r.Limit / InstanceSize) + 1 ) throw new InvalidDataException( $"point cloud: {count} instances do not fit the file" );
		if ( count > 0 && array == 0 ) throw new InvalidDataException( "point cloud: instances pointer is null" );
		// Only 0x3C bytes of the last instance are stored (see the class remarks).
		if ( count > 0 ) r.Check( array, (long)count * InstanceSize - 4, "instances" );

		var instances = new PointCloudInstance[count];
		for ( int i = 0; i < instances.Length; i++ )
		{
			long o = array + (long)i * InstanceSize;
			instances[i] = new PointCloudInstance
			{
				Name = r.StringPointer( o ),
				ResourceName = r.StringPointer( o + 8 ),
				Position = r.Vec3( o + 0x10 ),
				Rotation = r.Vec3( o + 0x1C ),
				RotationOrder = (PointCloudRotationOrder)r.U32( o + 0x28 ),
				Scale = r.Vec3( o + 0x2C ),
				Unknown = r.U32( o + 0x38 ),
			};
		}
		return new PointCloud( version, instances );
	}
}

/// <summary>
/// Euler application order of a point-cloud instance, as stored (values from ucsl's pointcloud v2 enum; letters = the
/// order the axis rotations are applied, first letter first). <see cref="XYZ"/> (R = Rz · Ry · Rx) and <see cref="ZXY"/>
/// are verified on the games' data (a corner piece of a floor in Sonic Frontiers meets its neighbours only with ZXY);
/// <see cref="XZY"/> occurs only on 12 buildings tilted by up to 3° and is unverified.
/// </summary>
public enum PointCloudRotationOrder : uint
{
	/// <summary>Not used by SxSG; treated as <see cref="XYZ"/>.</summary>
	None = 0,
	XYZ = 1,
	YZX = 2,
	ZXY = 3,
	XZY = 4,
	YXZ = 5,
	ZYX = 6,
}

/// <summary>One placed resource of a <see cref="PointCloud"/>, in HE2 space (Y-up, right-handed, metres).</summary>
public sealed class PointCloudInstance
{
	/// <summary>Instance name, e.g. <c>w01a11_s15_place_near@w01_roadend_a_10m_ins__0003</c>.</summary>
	public string Name { get; init; }

	/// <summary>Resource to place: a model (<see cref="LevelResources.ResolveModel{T}"/>), a collision mesh
	/// (<see cref="LevelResources.ResolveCollision{T}"/>) or a light (<see cref="LevelResources.ResolveLight{T}"/>).</summary>
	public string ResourceName { get; init; }

	/// <summary>World position, metres.</summary>
	public Vector3 Position { get; init; }

	/// <summary>Euler angles in radians about X, Y and Z, applied in <see cref="RotationOrder"/>.</summary>
	public Vector3 Rotation { get; init; }

	public PointCloudRotationOrder RotationOrder { get; init; }

	/// <summary>Per-axis scale in the resource's local space (applied before the rotation).</summary>
	public Vector3 Scale { get; init; }

	/// <summary>The u32 at +0x38 (0 in every SxSG file).</summary>
	public uint Unknown { get; init; }

	/// <summary>The rotation as a quaternion in HE2 space (for rotation order XYZ: qz · qy · qx).</summary>
	public Quaternion Orientation => EulerQuaternion( Rotation, RotationOrder );

	/// <summary>
	/// World matrix in System.Numerics' row-vector convention (v' = v · M): scale, then rotate, then translate; the same
	/// transform as the column-vector T · R · S.
	/// </summary>
	public Matrix4x4 Transform =>
		Matrix4x4.CreateScale( Scale ) * Matrix4x4.CreateFromQuaternion( Orientation ) * Matrix4x4.CreateTranslation( Position );

	/// <summary>
	/// Quaternion for Euler angles applied in <paramref name="order"/> (first letter first). System.Numerics products
	/// apply the right operand first, so XYZ (R = Rz · Ry · Rx) is qz * qy * qx.
	/// </summary>
	public static Quaternion EulerQuaternion( Vector3 radians, PointCloudRotationOrder order )
	{
		var qx = Quaternion.CreateFromAxisAngle( Vector3.UnitX, radians.X );
		var qy = Quaternion.CreateFromAxisAngle( Vector3.UnitY, radians.Y );
		var qz = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, radians.Z );
		return order switch
		{
			PointCloudRotationOrder.YZX => qx * qz * qy,
			PointCloudRotationOrder.ZXY => qy * qx * qz,
			PointCloudRotationOrder.XZY => qy * qz * qx,
			PointCloudRotationOrder.YXZ => qz * qx * qy,
			PointCloudRotationOrder.ZYX => qx * qy * qz,
			_ => qz * qy * qx, // XYZ and None
		};
	}

	public override string ToString() => $"{Name} -> {ResourceName} @ {Position}";
}
