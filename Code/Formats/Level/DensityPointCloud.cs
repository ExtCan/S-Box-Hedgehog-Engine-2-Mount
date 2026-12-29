namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// The plants and small rocks of a stage (<c>.densitypointcloud</c> version 4, Sonic Frontiers): tens of thousands of
/// placements of the groups its <see cref="DensitySettings"/> describe. BINA v2 LE:
/// <code>
/// +0x00 "EIYD"  +0x04 u32 version (4)  +0x08 u64 2  +0x10 Instance* (0x20)  +0x18 u32 count  +0x1C u32 0
/// Instance (0x54): +0x00 float3 position   metres, world     +0x0C u32 0
///                  +0x10 float3 scale                        +0x1C u32 0
///                  +0x20 quaternion rotation (x, y, z, w)    +0x30 u32[4] 0
///                  +0x40 u32 colour        hue, saturation, brightness in 11, 11 and 10 bits, each 0.5 = as is
///                  +0x44 u32 group         index into the settings' groups
///                  +0x48 u32 flags         0, 0x01000000 or 0x03000000; meaning unknown
///                  +0x4C u32[2] 0
/// </code>
/// </summary>
public sealed class DensityPointCloud
{
	/// <summary>"EIYD" read as a little-endian u32.</summary>
	public const uint Magic = 0x44594945;

	const int InstanceSize = 0x54;

	public IReadOnlyList<DensityInstance> Instances { get; private init; }

	/// <summary>Reads a .densitypointcloud. For <paramref name="pointerFields"/> see <see cref="LevelRelocations.Matches"/>.</summary>
	public static DensityPointCloud Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "density point cloud", pointerFields );
		r.ExpectMagic( "EIYD" );
		if ( r.U32( 4 ) != 4 ) throw new NotSupportedException( $"density point cloud version {r.U32( 4 )} is not supported (expected 4)" );
		long at = r.Pointer( 0x10 );
		uint count = r.U32( 0x18 );
		if ( count > r.Limit / InstanceSize + 1 ) throw new InvalidDataException( $"density point cloud: {count} instances do not fit the file" );
		// As in other files of the engine, the unused end of the last element isn't stored.
		if ( count > 0 ) r.Check( at, count * (long)InstanceSize - 8, "instances" );
		var instances = new DensityInstance[count];
		for ( int i = 0; i < instances.Length; i++, at += InstanceSize )
			instances[i] = new( r.Vec3( at ), r.Quat( at + 0x20 ), r.Vec3( at + 0x10 ), r.U32( at + 0x40 ), (int)r.U32( at + 0x44 ), r.U32( at + 0x48 ) );
		return new() { Instances = instances };
	}
}

/// <summary>One plant: metres, HE2 axes.</summary>
public readonly record struct DensityInstance( Vector3 Position, Quaternion Rotation, Vector3 Scale, uint Colour, int Group, uint Flags )
{
	/// <summary>
	/// How the plant's colour differs from its material's: hue, saturation and brightness, 0 = not at all. The files hold up to
	/// 0.026 either way, so that no two bushes look quite the same.
	/// </summary>
	public Vector3 Variation => new( (Colour & 0x7FF) / 2047f - 0.5f, (Colour >> 11 & 0x7FF) / 2047f - 0.5f, (Colour >> 22) / 1023f - 0.5f );
}
