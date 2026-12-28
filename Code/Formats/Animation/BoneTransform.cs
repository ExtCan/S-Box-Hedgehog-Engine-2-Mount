namespace HedgehogEngine2.Formats.Animation;

// Usings after the namespace line: see DataReader.cs.
using System.Numerics;

/// <summary>
/// One bone's translation, rotation and scale in HE2 space (Y-up, right-handed, metres). In a skeleton's bind pose and
/// in animation frames it is local: relative to the parent bone, composed with HE2's Havok-style rule (see
/// <see cref="Pose"/>). After composition it is model space. Rotations are unit quaternions (x, y, z, w); ACL-compressed
/// clips store them with w &gt;= 0.
/// </summary>
public struct BoneTransform
{
	public Vector3 Position;
	public Quaternion Rotation;
	public Vector3 Scale;

	public BoneTransform( Vector3 position, Quaternion rotation, Vector3 scale )
	{
		Position = position;
		Rotation = rotation;
		Scale = scale;
	}

	/// <summary>Zero translation, identity rotation, unit scale.</summary>
	public static BoneTransform Identity => new( Vector3.Zero, Quaternion.Identity, Vector3.One );

	public override string ToString() =>
		$"T=({Position.X:F5}, {Position.Y:F5}, {Position.Z:F5}) R=({Rotation.X:F5}, {Rotation.Y:F5}, {Rotation.Z:F5}, {Rotation.W:F5}) S=({Scale.X:F4}, {Scale.Y:F4}, {Scale.Z:F4})";
}
