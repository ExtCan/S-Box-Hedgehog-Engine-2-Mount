namespace HedgehogEngine2.Formats.Animation;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>
/// Pose math in HE2 space (Y-up, right-handed, metres) for skeleton bind poses and animation frames.
/// <para>
/// HE2 composes bones like Havok's <c>hkQsTransform::setMul</c> (and like the HE1 games): a child's model-space
/// position is the parent's position plus the parent's rotation applied to the child's local translation, <b>without the
/// parent's scale</b>; rotations multiply; scales multiply per component down the chain ("aligned" inheritance, no
/// shear). Animated translations therefore already contain the ancestors' squash and stretch, and leaf bones carry
/// inverse-compensating scales. Skinning uses <c>T(position) * R(rotation) * S(scale) * inverseBind</c>
/// (column-vector notation), i.e. <see cref="ToMatrix"/> times the inverse bind matrix in System.Numerics order.
/// </para>
/// Some event clips hide parts with absurd scales (1e12..1e14); this class leaves them as they are.
/// </summary>
public static class Pose
{
	/// <summary>
	/// Local (parent-relative) transforms to model space with the HE2 rule. <paramref name="parents"/> holds each bone's
	/// parent index (-1 for roots) and parents must precede their children, as in every .skl.pxd.
	/// <paramref name="model"/> may not overlap <paramref name="local"/>.
	/// </summary>
	public static void LocalToModel( ReadOnlySpan<int> parents, ReadOnlySpan<BoneTransform> local, Span<BoneTransform> model )
	{
		if ( local.Length < parents.Length || model.Length < parents.Length )
			throw new ArgumentException( "pose spans are shorter than the parent list" );

		for ( int i = 0; i < parents.Length; i++ )
		{
			int p = parents[i];
			var bone = local[i];
			if ( p < 0 )
			{
				model[i] = bone;
				continue;
			}
			if ( p >= i ) throw new ArgumentException( $"bone {i} has parent {p}, which does not precede it" );

			var parent = model[p];
			model[i] = new BoneTransform(
				parent.Position + Vector3.Transform( bone.Position, parent.Rotation ),
				parent.Rotation * bone.Rotation,
				parent.Scale * bone.Scale );
		}
	}

	/// <summary>A new array of model-space transforms for a skeleton's bones.</summary>
	public static BoneTransform[] LocalToModel( SkeletonPxd skeleton, ReadOnlySpan<BoneTransform> local )
	{
		var model = new BoneTransform[skeleton.BoneCount];
		LocalToModel( skeleton.Parents, local, model );
		return model;
	}

	/// <summary>
	/// The matrix of a transform in System.Numerics' row-vector convention (<c>v' = v * M</c>): scale, then rotate,
	/// then translate.
	/// </summary>
	public static Matrix4x4 ToMatrix( BoneTransform transform ) =>
		Matrix4x4.CreateScale( transform.Scale ) * Matrix4x4.CreateFromQuaternion( transform.Rotation ) *
		Matrix4x4.CreateTranslation( transform.Position );

	/// <summary>
	/// ACL-style quaternion interpolation: the end is negated when the 4D dot product is negative (shortest arc), the
	/// components are blended linearly, and the result is normalised.
	/// </summary>
	public static Quaternion Nlerp( Quaternion start, Quaternion end, float alpha )
	{
		float dot = start.X * end.X + start.Y * end.Y + start.Z * end.Z + start.W * end.W;
		if ( dot < 0 ) end = new Quaternion( -end.X, -end.Y, -end.Z, -end.W );
		// ((1 - alpha) * start) + (alpha * end), evaluated as ACL does: (start - alpha * start) + alpha * end.
		var q = new Quaternion(
			end.X * alpha + (start.X - start.X * alpha),
			end.Y * alpha + (start.Y - start.Y * alpha),
			end.Z * alpha + (start.Z - start.Z * alpha),
			end.W * alpha + (start.W - start.W * alpha) );
		return Normalize( q );
	}

	/// <summary>Linear blend of two vectors, evaluated as ACL does: (start - alpha * start) + alpha * end.</summary>
	public static Vector3 Lerp( Vector3 start, Vector3 end, float alpha ) =>
		new( end.X * alpha + (start.X - start.X * alpha), end.Y * alpha + (start.Y - start.Y * alpha),
			end.Z * alpha + (start.Z - start.Z * alpha) );

	/// <summary>Blends two local transforms like ACL interpolates key frames (vectors linear, rotations <see cref="Nlerp"/>).</summary>
	public static BoneTransform Lerp( BoneTransform start, BoneTransform end, float alpha ) =>
		new( Lerp( start.Position, end.Position, alpha ), Nlerp( start.Rotation, end.Rotation, alpha ),
			Lerp( start.Scale, end.Scale, alpha ) );

	/// <summary>A quaternion divided by its length (ACL order: 1 / sqrt(x² + y² + z² + w²), then multiply).</summary>
	public static Quaternion Normalize( Quaternion q )
	{
		float lengthSquared = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
		if ( !(lengthSquared > 0) ) return Quaternion.Identity;
		float inverse = 1.0f / MathF.Sqrt( lengthSquared );
		return new Quaternion( q.X * inverse, q.Y * inverse, q.Z * inverse, q.W * inverse );
	}

	/// <summary>
	/// Re-expresses HE2 local transforms for an engine that applies the parent's accumulated scale to child translations
	/// (<c>world = parent.Position + parent.Rotation * (parent.Scale ⊙ local.Position)</c>, scales multiplied per
	/// component): each translation is divided by its parent's model-space scale, so positions, rotations and scales
	/// come out identical. Components whose parent scale is (nearly) zero keep the original translation. Rotations and
	/// scales are copied unchanged. <paramref name="output"/> may be the same span as <paramref name="local"/>.
	/// </summary>
	public static void CompensateParentScale( ReadOnlySpan<int> parents, ReadOnlySpan<BoneTransform> local, Span<BoneTransform> output )
	{
		if ( local.Length < parents.Length || output.Length < parents.Length )
			throw new ArgumentException( "pose spans are shorter than the parent list" );

		var accumulated = new Vector3[parents.Length];
		for ( int i = 0; i < parents.Length; i++ )
		{
			int p = parents[i];
			var bone = local[i];
			if ( p >= i ) throw new ArgumentException( $"bone {i} has parent {p}, which does not precede it" );
			if ( p >= 0 )
			{
				var s = accumulated[p];
				bone.Position = new Vector3( Divide( bone.Position.X, s.X ), Divide( bone.Position.Y, s.Y ), Divide( bone.Position.Z, s.Z ) );
				accumulated[i] = s * bone.Scale;
			}
			else accumulated[i] = bone.Scale;
			output[i] = bone;
		}
	}

	static float Divide( float value, float scale ) => MathF.Abs( scale ) > 1e-20f ? value / scale : value;

	/// <summary>
	/// Compares a skeleton's composed bind pose with inverse bind matrices (System.Numerics convention, as
	/// <see cref="BigEndianReader.Matrix(int)"/> returns a .model's node matrices). Nodes are matched to bones by name;
	/// unmatched names are skipped. Returns the largest absolute element difference between
	/// <c>inverse(ToMatrix(modelBind))</c> and the given matrix; <paramref name="matched"/> counts compared bones and
	/// <paramref name="worstBone"/> names the bone with the largest difference.
	/// </summary>
	public static float MaxInverseBindError( SkeletonPxd skeleton, IReadOnlyList<string> nodeNames,
		IReadOnlyList<Matrix4x4> inverseBind, out int matched, out string worstBone )
	{
		var model = LocalToModel( skeleton, skeleton.BindPose );
		float worst = 0;
		matched = 0;
		worstBone = null;
		for ( int n = 0; n < nodeNames.Count && n < inverseBind.Count; n++ )
		{
			int bone = skeleton.IndexOf( nodeNames[n] );
			if ( bone < 0 ) continue;
			matched++;
			if ( !Matrix4x4.Invert( ToMatrix( model[bone] ), out var expected ) )
			{
				worst = float.PositiveInfinity;
				worstBone = skeleton.Names[bone];
				continue;
			}
			float error = MaxDifference( expected, inverseBind[n] );
			if ( worstBone == null || error > worst )
			{
				worst = error;
				worstBone = skeleton.Names[bone];
			}
		}
		return worst;
	}

	/// <summary>Largest absolute element difference of two matrices.</summary>
	public static float MaxDifference( Matrix4x4 a, Matrix4x4 b )
	{
		float m = 0;
		m = MathF.Max( m, MathF.Abs( a.M11 - b.M11 ) ); m = MathF.Max( m, MathF.Abs( a.M12 - b.M12 ) );
		m = MathF.Max( m, MathF.Abs( a.M13 - b.M13 ) ); m = MathF.Max( m, MathF.Abs( a.M14 - b.M14 ) );
		m = MathF.Max( m, MathF.Abs( a.M21 - b.M21 ) ); m = MathF.Max( m, MathF.Abs( a.M22 - b.M22 ) );
		m = MathF.Max( m, MathF.Abs( a.M23 - b.M23 ) ); m = MathF.Max( m, MathF.Abs( a.M24 - b.M24 ) );
		m = MathF.Max( m, MathF.Abs( a.M31 - b.M31 ) ); m = MathF.Max( m, MathF.Abs( a.M32 - b.M32 ) );
		m = MathF.Max( m, MathF.Abs( a.M33 - b.M33 ) ); m = MathF.Max( m, MathF.Abs( a.M34 - b.M34 ) );
		m = MathF.Max( m, MathF.Abs( a.M41 - b.M41 ) ); m = MathF.Max( m, MathF.Abs( a.M42 - b.M42 ) );
		m = MathF.Max( m, MathF.Abs( a.M43 - b.M43 ) ); m = MathF.Max( m, MathF.Abs( a.M44 - b.M44 ) );
		return m;
	}
}
