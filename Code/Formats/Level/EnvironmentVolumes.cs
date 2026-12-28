namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>Volume shape of an <see cref="EnvironmentVolume"/>.</summary>
public enum EnvironmentVolumeShape : byte
{
	/// <summary>Extents: radius, border.</summary>
	Sphere = 0,
	/// <summary>Extents: radius, half height, border.</summary>
	Cylinder = 1,
	/// <summary>Extents: depth (Z), width (X), height (Y), side border, +depth border, -depth border.</summary>
	AnisotropicObb = 2,
	/// <summary>Extents: depth (Z), width (X), height (Y), border.</summary>
	IsotropicObb = 3,
}

/// <summary>What an <see cref="EnvironmentVolume"/> switches.</summary>
public enum EnvironmentVolumeType : byte
{
	/// <summary>Selects a NeedleFxSceneData slot of the stage's .rfl (fog, exposure, bloom...).</summary>
	SceneParameterIndex = 0,
	/// <summary>Selects a sun: index N = <c>sunlight0N_&lt;stage&gt;.light</c> (strong correlation, not proven).</summary>
	LightParameterIndex = 1,
	Camera = 2,
	HeatHaze = 3,
}

/// <summary>
/// Environment volumes (<c>.fxcol</c>, "OCXF" v1, in <c>_misc</c>): spheres, cylinders and boxes that switch the scene
/// parameter slot or the sun while the player is inside. Only scene-parameter and light-parameter volumes occur in
/// SxSG. BINA v2 LE, offsets relative to the data start:
/// <code>
/// +0x00 "OCXF"  +0x04 u32 version (1)  +0x08 u32 shapeCount  +0x10 Shape* shapes  +0x18 u32 kdTreeLeafCount
/// +0x20 Leaf* kdTreeLeaves  +0x28 u32 kdTreeNodeCount  +0x30 Node* kdTreeNodes
/// Shape (0x70): +0x00 char* name  +0x08 u8 shape  +0x09 u8 type  +0x0A u8 unknown1  +0x0B u8 priority
///               +0x0C float[6] extents (by shape)  +0x24 parameters, 32 bytes (by type)  +0x48 char* unknown2 ("none")
///               +0x50 float3 position  +0x5C quaternion (x, y, z, w)
/// Leaf (0x20):  +0x00 u32 shapeCount  +0x04 i32 shapeOffset  +0x08 float3 aabbMin  +0x14 float3 aabbMax
/// Node (8):     +0x00 i32 split coordinate | type (low 2 bits; 3 = leaf)  +0x04 float dead-zone end
/// </code>
/// Parameters by type: scene {u32 index, float interpolationTime}; light {u32 index}; heat haze {float maxHeight,
/// float interpolationTime}; camera {u32, u32, float bloomScale, float middleGray, u32, float luminance,
/// float adaptedRatio, float interpolationTime}. The kd-tree nodes are not read; the leaves are (ucsl notes the engine
/// uses them).
/// </summary>
public sealed class EnvironmentVolumeFile
{
	/// <summary>"OCXF" read as a little-endian u32.</summary>
	public const uint Magic = 0x4658434F;

	public const int ShapeSize = 0x70, LeafSize = 0x20;

	public uint Version { get; }
	public IReadOnlyList<EnvironmentVolume> Shapes { get; }
	public IReadOnlyList<EnvironmentKdLeaf> KdTreeLeaves { get; }
	public uint KdTreeNodeCount { get; }

	EnvironmentVolumeFile( uint version, EnvironmentVolume[] shapes, EnvironmentKdLeaf[] leaves, uint nodeCount )
	{
		Version = version;
		Shapes = shapes;
		KdTreeLeaves = leaves;
		KdTreeNodeCount = nodeCount;
	}

	public static EnvironmentVolumeFile Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "fxcol", pointerFields );
		r.ExpectMagic( "OCXF" );
		uint version = r.U32( 4 );
		if ( version != 1 ) throw new NotSupportedException( $"fxcol version {version} is not supported (expected 1)" );
		uint count = r.U32( 8 );
		long array = r.Pointer( 0x10 );
		uint leafCount = r.U32( 0x18 );
		long leafArray = r.Pointer( 0x20 );
		uint nodeCount = r.U32( 0x28 );
		r.Pointer( 0x30 ); // kd-tree nodes: not read
		if ( count > 0 ) r.Check( array, (long)count * ShapeSize, "shapes" );
		if ( leafCount > 0 ) r.Check( leafArray, (long)leafCount * LeafSize, "kd-tree leaves" );

		var shapes = new EnvironmentVolume[count];
		for ( int i = 0; i < shapes.Length; i++ )
		{
			long o = array + (long)i * ShapeSize;
			var extents = new float[6];
			for ( int k = 0; k < 6; k++ ) extents[k] = r.F32( o + 0xC + 4 * k );
			var parameters = new uint[8];
			for ( int k = 0; k < 8; k++ ) parameters[k] = r.U32( o + 0x24 + 4 * k );
			shapes[i] = new EnvironmentVolume
			{
				Name = r.StringPointer( o ),
				Shape = (EnvironmentVolumeShape)r.U8( o + 8 ),
				Type = (EnvironmentVolumeType)r.U8( o + 9 ),
				Unknown1 = r.U8( o + 0xA ),
				Priority = r.U8( o + 0xB ),
				Extents = extents,
				Parameters = parameters,
				Unknown2 = r.StringPointer( o + 0x48 ),
				Position = r.Vec3( o + 0x50 ),
				Rotation = r.Quat( o + 0x5C ),
			};
		}

		var leaves = new EnvironmentKdLeaf[leafCount];
		for ( int i = 0; i < leaves.Length; i++ )
		{
			long o = leafArray + (long)i * LeafSize;
			leaves[i] = new EnvironmentKdLeaf( r.U32( o ), r.I32( o + 4 ), r.Vec3( o + 8 ), r.Vec3( o + 0x14 ) );
		}
		return new EnvironmentVolumeFile( version, shapes, leaves, nodeCount );
	}
}

/// <summary>A leaf of the .fxcol kd-tree: a run of shape indices and its bounds.</summary>
public readonly struct EnvironmentKdLeaf
{
	public readonly uint ShapeCount;
	public readonly int ShapeOffset;
	public readonly Vector3 AabbMin, AabbMax;

	public EnvironmentKdLeaf( uint shapeCount, int shapeOffset, Vector3 aabbMin, Vector3 aabbMax )
	{
		ShapeCount = shapeCount;
		ShapeOffset = shapeOffset;
		AabbMin = aabbMin;
		AabbMax = aabbMax;
	}
}

/// <summary>One environment volume of an <see cref="EnvironmentVolumeFile"/>, in HE2 world space.</summary>
public sealed class EnvironmentVolume
{
	public string Name { get; init; }
	public EnvironmentVolumeShape Shape { get; init; }
	public EnvironmentVolumeType Type { get; init; }

	/// <summary>The u8 at +0x0A.</summary>
	public byte Unknown1 { get; init; }

	public byte Priority { get; init; }

	/// <summary>The six extent floats as stored; see <see cref="EnvironmentVolumeShape"/> for their meaning per shape.</summary>
	public float[] Extents { get; init; }

	/// <summary>The 32-byte parameter union as eight u32; use the typed accessors.</summary>
	public uint[] Parameters { get; init; }

	/// <summary>The string at +0x48 ("none" in every file).</summary>
	public string Unknown2 { get; init; }

	public Vector3 Position { get; init; }
	public Quaternion Rotation { get; init; }

	/// <summary>Scene-parameter or light-parameter index (the first parameter word).</summary>
	public uint ParameterIndex => Parameters[0];

	/// <summary>Interpolation time in seconds (scene parameter and heat haze: 2nd word; camera: 8th word; else 0).</summary>
	public float InterpolationTime => Type switch
	{
		EnvironmentVolumeType.SceneParameterIndex or EnvironmentVolumeType.HeatHaze => ParameterFloat( 1 ),
		EnvironmentVolumeType.Camera => ParameterFloat( 7 ),
		_ => 0,
	};

	/// <summary>Heat haze: the maximum height.</summary>
	public float HeatHazeMaxHeight => ParameterFloat( 0 );

	/// <summary>Camera volumes: bloom scale, auto-exposure middle grey, luminance and adapted ratio.</summary>
	public float CameraBloomScale => ParameterFloat( 2 );
	public float CameraMiddleGray => ParameterFloat( 3 );
	public float CameraLuminance => ParameterFloat( 5 );
	public float CameraAdaptedRatio => ParameterFloat( 6 );

	/// <summary>A parameter word read as a float.</summary>
	public float ParameterFloat( int index ) => BitConverter.UInt32BitsToSingle( Parameters[index] );

	/// <summary>Sphere/cylinder radius (extent 0).</summary>
	public float Radius => Extents[0];

	/// <summary>Cylinder half height (extent 1).</summary>
	public float HalfHeight => Extents[1];

	/// <summary>Box full extents along local X (width), Y (height), Z (depth).</summary>
	public Vector3 BoxSize => new( Extents[1], Extents[2], Extents[0] );

	/// <summary>Border thickness: sphere extent 1, cylinder extent 2, boxes extent 3 (anisotropic: the side border).</summary>
	public float Border => Shape switch
	{
		EnvironmentVolumeShape.Sphere => Extents[1],
		EnvironmentVolumeShape.Cylinder => Extents[2],
		_ => Extents[3],
	};

	public override string ToString() => $"{Name} {Shape} {Type} {ParameterIndex}";
}
