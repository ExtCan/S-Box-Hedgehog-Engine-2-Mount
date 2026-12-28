namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Spherical-harmonics light field (<c>.lf</c>, SHLightField v1, in <c>_trr_cmn</c>): oriented boxes of irradiance
/// probes whose SH data lives in 3D textures named after each node (<c>&lt;name&gt;.dds</c> in the same archive).
/// BINA v2 LE without a magic, offsets relative to the data start:
/// <code>
/// +0x00 i32 version (1)  +0x04 float[36] default probe lighting  +0x94 u32 nodeCount  +0x98 Node* nodes
/// Node (0x38): +0x00 char* name  +0x08 i32 probeCount[3] (x, y, z)  +0x14 float3 position  +0x20 float3 rotation
///              +0x2C float3 scale (box size, e.g. 1000 x 4000 x 4000 m for 5 x 10 x 10 probes)
/// </code>
/// </summary>
public sealed class LightField
{
	public const int NodeSize = 0x38;

	public int Version { get; }

	/// <summary>The 36 default probe floats (zero in the SxSG files read so far).</summary>
	public float[] DefaultProbe { get; }

	public IReadOnlyList<LightFieldNode> Nodes { get; }

	LightField( int version, float[] defaultProbe, LightFieldNode[] nodes )
	{
		Version = version;
		DefaultProbe = defaultProbe;
		Nodes = nodes;
	}

	public static LightField Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "lf", pointerFields );
		int version = r.I32( 0 );
		if ( version != 1 ) throw new NotSupportedException( $"light field version {version} is not supported (expected 1)" );
		var defaults = r.F32Array( 4, 36, "default probe" );
		uint count = r.U32( 0x94 );
		long array = r.Pointer( 0x98 );
		if ( count > 0 ) r.Check( array, (long)count * NodeSize, "nodes" );

		var nodes = new LightFieldNode[count];
		for ( int i = 0; i < nodes.Length; i++ )
		{
			long o = array + (long)i * NodeSize;
			nodes[i] = new LightFieldNode
			{
				Name = r.StringPointer( o ),
				ProbeCounts = new[] { r.I32( o + 8 ), r.I32( o + 0xC ), r.I32( o + 0x10 ) },
				Position = r.Vec3( o + 0x14 ),
				Rotation = r.Vec3( o + 0x20 ),
				Scale = r.Vec3( o + 0x2C ),
			};
		}
		return new LightField( version, defaults, nodes );
	}
}

/// <summary>One probe grid of a <see cref="LightField"/>, in HE2 world space.</summary>
public sealed class LightFieldNode
{
	/// <summary>Name of the SH volume texture (<see cref="TextureFileName"/>).</summary>
	public string Name { get; init; }

	/// <summary>Probe counts along X, Y and Z.</summary>
	public int[] ProbeCounts { get; init; }

	public Vector3 Position { get; init; }

	/// <summary>Euler angles in radians (zero or ±0 in the files seen).</summary>
	public Vector3 Rotation { get; init; }

	/// <summary>Box size in metres.</summary>
	public Vector3 Scale { get; init; }

	public string TextureFileName => Name + ".dds";

	public override string ToString() => $"{Name} {ProbeCounts[0]}x{ProbeCounts[1]}x{ProbeCounts[2]} @ {Position}";
}
