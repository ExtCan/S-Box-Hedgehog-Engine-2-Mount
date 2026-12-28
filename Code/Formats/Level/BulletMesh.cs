namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Bullet collision mesh (<c>.btmesh</c>, ResBulletMesh v3): triangle meshes, convex hulls and box/sphere/cylinder
/// primitives, each with a collision layer and a surface word per face. Vertices are in the local space of the .pccol
/// instance that places the file. BINA v2 LE, offsets relative to the data start:
/// <code>
/// +0x00 u32 0  +0x04 u32 version (3)  +0x08 Shape* shapes  +0x10 u32 shapeCount  +0x14 u32 primitiveCount  +0x18 Primitive* primitives
/// Shape (0x40): +0x00 u8 flags (bit 0 = u16 indices, bit 1 = convex hull)  +0x04 u32 layer  +0x08 u32 vertexCount
///               +0x0C u32 faceCount (0 for convex)  +0x10 u32 bvhSize  +0x14 u32 surfaceCount (faceCount, 1 for convex)
///               +0x18 u32 0  +0x1C u32 0  +0x20 float3* vertices  +0x28 u16[3]* faces (u32[3] without bit 0)
///               +0x30 bvh* (serialized btQuantizedBvh: skipped)  +0x38 u32* surfaces (material &lt;&lt; 24 | flags)
/// Primitive (0x30): +0x00 u8 type  +0x01 u8 layer  +0x02 u16 0  +0x04 u32 surface  +0x08 float3 position
///                   +0x14 quaternion (x, y, z, w)  +0x24 float3 dimensions
/// </code>
/// Triangles in file order are counter-clockwise seen from outside (5,901 of 5,902 closed shapes have positive volume):
/// keep (a, b, c). Convex shapes store only their hull points; build the hull at load time.
/// </summary>
public sealed class BulletMesh
{
	public const int ShapeSize = 0x40, PrimitiveSize = 0x30;

	/// <summary>The u32 before the version (0 in every file; ucsl calls it an empty signature).</summary>
	public uint Signature { get; }
	public uint Version { get; }
	public IReadOnlyList<BulletMeshShape> Shapes { get; }
	public IReadOnlyList<BulletMeshPrimitive> Primitives { get; }

	BulletMesh( uint signature, uint version, BulletMeshShape[] shapes, BulletMeshPrimitive[] primitives )
	{
		Signature = signature;
		Version = version;
		Shapes = shapes;
		Primitives = primitives;
	}

	/// <summary>
	/// Parses a .btmesh file. The Bullet BVH is never read or checked. <paramref name="pointerFields"/>, if given, receives
	/// the payload offset of every non-null pointer field (see <see cref="LevelRelocations.Matches"/>).
	/// </summary>
	public static BulletMesh Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "btmesh", pointerFields );
		uint signature = r.U32( 0 );
		uint version = r.U32( 4 );
		if ( version != 3 ) throw new NotSupportedException( $"btmesh version {version} is not supported (expected 3)" );
		long shapeArray = r.Pointer( 8 );
		uint shapeCount = r.U32( 0x10 );
		uint primitiveCount = r.U32( 0x14 );
		long primitiveArray = r.Pointer( 0x18 );
		if ( shapeCount > 0 ) r.Check( shapeArray, (long)shapeCount * ShapeSize, "shapes" );
		if ( primitiveCount > 0 ) r.Check( primitiveArray, (long)primitiveCount * PrimitiveSize, "primitives" );

		var shapes = new BulletMeshShape[shapeCount];
		for ( int i = 0; i < shapes.Length; i++ )
			shapes[i] = ReadShape( r, shapeArray + (long)i * ShapeSize, i );

		var primitives = new BulletMeshPrimitive[primitiveCount];
		for ( int i = 0; i < primitives.Length; i++ )
		{
			long o = primitiveArray + (long)i * PrimitiveSize;
			primitives[i] = new BulletMeshPrimitive
			{
				Type = (BulletPrimitiveType)r.U8( o ),
				Layer = (CollisionLayer)r.U8( o + 1 ),
				Reserved = r.U16( o + 2 ),
				Surface = new CollisionSurface( r.U32( o + 4 ) ),
				Position = r.Vec3( o + 8 ),
				Rotation = r.Quat( o + 0x14 ),
				Dimensions = r.Vec3( o + 0x24 ),
			};
		}
		return new BulletMesh( signature, version, shapes, primitives );
	}

	static BulletMeshShape ReadShape( LevelBinaReader r, long o, int index )
	{
		var flags = (BulletMeshShapeFlags)r.U8( o );
		var layer = (CollisionLayer)r.U32( o + 4 );
		uint vertexCount = r.U32( o + 8 );
		uint faceCount = r.U32( o + 0xC );
		uint bvhSize = r.U32( o + 0x10 );
		uint surfaceCount = r.U32( o + 0x14 );
		uint unknown0 = r.U32( o + 0x18 );
		uint unknown1 = r.U32( o + 0x1C );
		long vertexArray = r.Pointer( o + 0x20 );
		long faceArray = r.Pointer( o + 0x28 );
		r.SkipPointer( o + 0x30 ); // Bullet BVH: never followed
		long surfaceArray = r.Pointer( o + 0x38 );

		string where = $"shape {index}";
		if ( vertexCount > r.Limit / 12 || faceCount > r.Limit / 6 || surfaceCount > r.Limit / 4 )
			throw new InvalidDataException( $"btmesh: {where} counts ({vertexCount} vertices, {faceCount} faces, {surfaceCount} surfaces) do not fit the file" );
		if ( vertexCount > 0 && vertexArray == 0 ) throw new InvalidDataException( $"btmesh: {where} has no vertex array" );
		var vertices = r.Vec3Array( vertexArray, (int)vertexCount, where + " vertices" );

		int[] indices = Array.Empty<int>();
		if ( (flags & BulletMeshShapeFlags.Convex) == 0 && faceCount > 0 )
		{
			if ( faceArray == 0 ) throw new InvalidDataException( $"btmesh: {where} has {faceCount} faces but no face array" );
			bool u16 = (flags & BulletMeshShapeFlags.U16Indices) != 0;
			int stride = u16 ? 2 : 4;
			r.Check( faceArray, faceCount * 3L * stride, where + " faces" );
			indices = new int[faceCount * 3];
			int at = r.Start + (int)faceArray;
			for ( int k = 0; k < indices.Length; k++, at += stride )
			{
				int v = u16 ? BitConverter.ToUInt16( r.Data, at ) : BitConverter.ToInt32( r.Data, at );
				if ( (uint)v >= vertexCount )
					throw new InvalidDataException( $"btmesh: {where} face {k / 3} uses vertex {v} of {vertexCount}" );
				indices[k] = v;
			}
		}

		var surfaces = Array.Empty<CollisionSurface>();
		if ( surfaceCount > 0 )
		{
			if ( surfaceArray == 0 ) throw new InvalidDataException( $"btmesh: {where} has {surfaceCount} surfaces but no surface array" );
			r.Check( surfaceArray, surfaceCount * 4L, where + " surfaces" );
			surfaces = new CollisionSurface[surfaceCount];
			int at = r.Start + (int)surfaceArray;
			for ( int k = 0; k < surfaces.Length; k++, at += 4 )
				surfaces[k] = new CollisionSurface( BitConverter.ToUInt32( r.Data, at ) );
		}

		return new BulletMeshShape
		{
			Flags = flags,
			Layer = layer,
			Vertices = vertices,
			Indices = indices,
			Surfaces = surfaces,
			StoredFaceCount = faceCount,
			BvhSize = bvhSize,
			Unknown0 = unknown0,
			Unknown1 = unknown1,
		};
	}
}

/// <summary>Shape flags of a .btmesh shape.</summary>
[Flags]
public enum BulletMeshShapeFlags : byte
{
	None = 0,
	/// <summary>Face indices are u16 (set on every SxSG mesh shape); otherwise u32.</summary>
	U16Indices = 1,
	/// <summary>A convex hull: only <see cref="BulletMeshShape.Vertices"/> are stored, no faces.</summary>
	Convex = 2,
}

/// <summary>A triangle mesh or convex hull of a <see cref="BulletMesh"/>, in the placing instance's local space.</summary>
public sealed class BulletMeshShape
{
	public BulletMeshShapeFlags Flags { get; init; }
	public CollisionLayer Layer { get; init; }

	/// <summary>Vertex positions (metres). For a convex shape: the hull points.</summary>
	public Vector3[] Vertices { get; init; }

	/// <summary>Three vertex indices per face in file order, counter-clockwise seen from outside; empty for convex shapes.</summary>
	public int[] Indices { get; init; }

	/// <summary>One surface word per face (one in total for a convex shape). Use <see cref="SurfaceOf"/>.</summary>
	public CollisionSurface[] Surfaces { get; init; }

	/// <summary>The stored faceCount (0 for convex shapes).</summary>
	public uint StoredFaceCount { get; init; }

	/// <summary>Size of the skipped serialized Bullet BVH, bytes.</summary>
	public uint BvhSize { get; init; }

	/// <summary>The u32 fields at +0x18 and +0x1C (0 in every file).</summary>
	public uint Unknown0 { get; init; }
	public uint Unknown1 { get; init; }

	public bool IsConvex => (Flags & BulletMeshShapeFlags.Convex) != 0;
	public int FaceCount => Indices.Length / 3;

	/// <summary>The surface of face <paramref name="face"/> (convex shapes: their single surface).</summary>
	public CollisionSurface SurfaceOf( int face ) =>
		Surfaces.Length == 0 ? default : Surfaces.Length == 1 || face >= Surfaces.Length ? Surfaces[0] : Surfaces[face];
}

/// <summary>Primitive shape type of a .btmesh primitive.</summary>
public enum BulletPrimitiveType : byte
{
	/// <summary>Radius = <see cref="BulletMeshPrimitive.Dimensions"/>.X.</summary>
	Sphere = 0,
	/// <summary>Half extents = <see cref="BulletMeshPrimitive.Dimensions"/> (verified visually).</summary>
	Box = 1,
	/// <summary>Not used by SxSG.</summary>
	Capsule = 2,
	/// <summary>Radius = Dimensions.X, half height along local Y = Dimensions.Y (2 in SxSG; axis unverified).</summary>
	Cylinder = 3,
}

/// <summary>An analytic collision shape of a <see cref="BulletMesh"/>, in the placing instance's local space.</summary>
public sealed class BulletMeshPrimitive
{
	public BulletPrimitiveType Type { get; init; }
	public CollisionLayer Layer { get; init; }

	/// <summary>The u16 at +0x02 (0 in every file).</summary>
	public ushort Reserved { get; init; }

	public CollisionSurface Surface { get; init; }
	public Vector3 Position { get; init; }
	public Quaternion Rotation { get; init; }

	/// <summary>Box: half extents; sphere: X = radius; cylinder/capsule: X = radius, Y = half height.</summary>
	public Vector3 Dimensions { get; init; }
}
