namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>Influence shape of a <see cref="ReflectionProbe"/>.</summary>
public enum ReflectionProbeShape : uint
{
	Box = 0,
	Sphere = 1,
}

/// <summary>
/// Reflection probes (<c>.probe</c>, ResProbe "DPIC" v2, in <c>_trr_cmn</c>): baked cubemaps (<c>&lt;textureName&gt;.dds</c>
/// in the same archive) with box or sphere influence and optional parallax correction. BINA v2 LE, offsets relative to
/// the data start:
/// <code>
/// +0x00 "DPIC"  +0x04 u32 version (2)  +0x08 Probe* probes  +0x10 u64 count
/// Probe (0x78): +0x00 float[12] 3x4 matrix, rows (rotation · scale | 0)  +0x30 float3 boxPosition  +0x3C float (1.0)
///               +0x40 float3 spherePosition  +0x4C float transitionFade  +0x50 char* textureName
///               +0x58 u32 shape (0 box, 1 sphere)  +0x60 u64 runtime texture (0)  +0x68 u32 type2  +0x6C u32 type3 (1 = without light)
///               +0x70 u32 parallax (1 = parallax-corrected)  +0x74 u32 unknown
/// </code>
/// The matrix rows are those of a column-vector matrix (v' = M · v): e.g. a probe rotated 20° about X stores rows
/// (s, 0, 0, 0), (0, s·cos, -s·sin, 0), (0, s·sin, s·cos, 0). Whether the scale is a full or half extent is unverified.
/// </summary>
public sealed class ReflectionProbeFile
{
	/// <summary>"DPIC" read as a little-endian u32.</summary>
	public const uint Magic = 0x43495044;

	public const int ProbeSize = 0x78;

	public uint Version { get; }
	public IReadOnlyList<ReflectionProbe> Probes { get; }

	ReflectionProbeFile( uint version, ReflectionProbe[] probes )
	{
		Version = version;
		Probes = probes;
	}

	public static ReflectionProbeFile Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "probe", pointerFields );
		r.ExpectMagic( "DPIC" );
		uint version = r.U32( 4 );
		if ( version != 2 ) throw new NotSupportedException( $"probe version {version} is not supported (expected 2)" );
		long array = r.Pointer( 8 );
		ulong count = r.U64( 0x10 );
		if ( count > (ulong)(r.Limit / ProbeSize) ) throw new InvalidDataException( $"probe: {count} probes do not fit the file" );
		if ( count > 0 ) r.Check( array, (long)count * ProbeSize, "probes" );

		var probes = new ReflectionProbe[count];
		for ( int i = 0; i < probes.Length; i++ )
		{
			long o = array + (long)i * ProbeSize;
			var rows = new float[12];
			for ( int k = 0; k < 12; k++ ) rows[k] = r.F32( o + 4 * k );
			probes[i] = new ReflectionProbe
			{
				MatrixRows = rows,
				BoxPosition = r.Vec3( o + 0x30 ),
				Unknown0 = r.F32( o + 0x3C ),
				SpherePosition = r.Vec3( o + 0x40 ),
				TransitionFade = r.F32( o + 0x4C ),
				TextureName = r.StringPointer( o + 0x50 ),
				Shape = (ReflectionProbeShape)r.U32( o + 0x58 ),
				RuntimeTexture = r.U64( o + 0x60 ),
				Type2 = r.U32( o + 0x68 ),
				Type3 = r.U32( o + 0x6C ),
				Parallax = r.U32( o + 0x70 ),
				Unknown4 = r.U32( o + 0x74 ),
			};
		}
		return new ReflectionProbeFile( version, probes );
	}
}

/// <summary>One reflection probe, in HE2 world space.</summary>
public sealed class ReflectionProbe
{
	/// <summary>The stored 3x4 matrix, row-major (three rows of four floats).</summary>
	public float[] MatrixRows { get; init; }

	public Vector3 BoxPosition { get; init; }

	/// <summary>The float at +0x3C (1.0 in every file).</summary>
	public float Unknown0 { get; init; }

	public Vector3 SpherePosition { get; init; }

	/// <summary>Edge softness of the influence volume.</summary>
	public float TransitionFade { get; init; }

	/// <summary>Cubemap texture name without extension (<c>&lt;name&gt;.dds</c> in the stage's <c>_trr_cmn</c>).</summary>
	public string TextureName { get; init; }

	public ReflectionProbeShape Shape { get; init; }

	/// <summary>The runtime texture pointer slot (0 in files).</summary>
	public ulong RuntimeTexture { get; init; }

	public uint Type2 { get; init; }

	/// <summary>1 where the light changes with the time of the day: see <see cref="IsUnlit"/>.</summary>
	public uint Type3 { get; init; }

	/// <summary>
	/// The texture holds what the probe sees without any light, for the game to light it itself: several cubes in one, with
	/// colours, the way surfaces face, how far they are, and in some what glows. Only in Sonic Frontiers.
	/// </summary>
	public bool IsUnlit => Type3 == 1;

	/// <summary>1 if the reflection is parallax corrected.</summary>
	public uint Parallax { get; init; }

	public uint Unknown4 { get; init; }

	/// <summary>
	/// The rotation · scale part (and the stored 4th column as translation) in System.Numerics' row-vector convention,
	/// i.e. the transpose of the stored rows.
	/// </summary>
	public Matrix4x4 RotationScale => new(
		MatrixRows[0], MatrixRows[4], MatrixRows[8], 0,
		MatrixRows[1], MatrixRows[5], MatrixRows[9], 0,
		MatrixRows[2], MatrixRows[6], MatrixRows[10], 0,
		MatrixRows[3], MatrixRows[7], MatrixRows[11], 1 );

	public override string ToString() => $"{TextureName} {Shape} @ {BoxPosition}";
}
