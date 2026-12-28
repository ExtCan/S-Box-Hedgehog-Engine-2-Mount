namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Sector visibility volumes (<c>.svcol</c>, "OCVS" v1, in <c>_trr_cmn</c>): oriented boxes that show or hide terrain
/// sectors (the <c>sNN</c> of the point-cloud file names) while the player is inside them. A static map can load every
/// sector and ignore these. BINA v2 LE, offsets relative to the data start:
/// <code>
/// +0x00 "OCVS"  +0x04 u32 version (1)  +0x08 u32 shapeCount  +0x10 Shape* shapes   (then an unreferenced kd-tree)
/// Shape (0x60): +0x00 char* name  +0x08 u8 priority  +0x09 u8 shape (2 = OBB; always 2)
///               +0x0C float depth (Z)  +0x10 float width (X)  +0x14 float height (Y)   full extents
///               +0x18 float3 position  +0x24 quaternion (x, y, z, w)  +0x34 float3 aabbMin  +0x40 float3 aabbMax
///               +0x4C u8 skySectorId  +0x50 u32 groundSectorFilterCount  +0x58 Filter* filters {u8 sectorId, u8 enabled}
/// </code>
/// </summary>
public sealed class SectorVisibilityFile
{
	/// <summary>"OCVS" read as a little-endian u32.</summary>
	public const uint Magic = 0x5356434F;

	public const int ShapeSize = 0x60;

	public uint Version { get; }
	public IReadOnlyList<SectorVisibilityShape> Shapes { get; }

	SectorVisibilityFile( uint version, SectorVisibilityShape[] shapes )
	{
		Version = version;
		Shapes = shapes;
	}

	public static SectorVisibilityFile Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "svcol", pointerFields );
		r.ExpectMagic( "OCVS" );
		uint version = r.U32( 4 );
		if ( version != 1 ) throw new NotSupportedException( $"svcol version {version} is not supported (expected 1)" );
		uint count = r.U32( 8 );
		long array = r.Pointer( 0x10 );
		if ( count > 0 ) r.Check( array, (long)count * ShapeSize, "shapes" );

		var shapes = new SectorVisibilityShape[count];
		for ( int i = 0; i < shapes.Length; i++ )
		{
			long o = array + (long)i * ShapeSize;
			uint filterCount = r.U32( o + 0x50 );
			long filterArray = r.Pointer( o + 0x58 );
			if ( filterCount > 0 ) r.Check( filterArray, filterCount * 2L, $"shape {i} filters" );
			var filters = new SectorFilter[filterCount];
			for ( int k = 0; k < filters.Length; k++ )
				filters[k] = new SectorFilter( r.U8( filterArray + 2 * k ), r.U8( filterArray + 2 * k + 1 ) != 0 );

			shapes[i] = new SectorVisibilityShape
			{
				Name = r.StringPointer( o ),
				Priority = r.U8( o + 8 ),
				Shape = r.U8( o + 9 ),
				Depth = r.F32( o + 0xC ),
				Width = r.F32( o + 0x10 ),
				Height = r.F32( o + 0x14 ),
				Position = r.Vec3( o + 0x18 ),
				Rotation = r.Quat( o + 0x24 ),
				AabbMin = r.Vec3( o + 0x34 ),
				AabbMax = r.Vec3( o + 0x40 ),
				SkySectorId = r.U8( o + 0x4C ),
				GroundSectorFilters = filters,
			};
		}
		return new SectorVisibilityFile( version, shapes );
	}
}

/// <summary>A sector id with the visibility it gets while the player is inside the volume.</summary>
public readonly struct SectorFilter
{
	/// <summary>Sector number (0..127): the <c>sNN</c> of point-cloud file names.</summary>
	public readonly byte SectorId;
	public readonly bool Enabled;

	public SectorFilter( byte sectorId, bool enabled )
	{
		SectorId = sectorId;
		Enabled = enabled;
	}

	public override string ToString() => $"s{SectorId:D2}={(Enabled ? "on" : "off")}";
}

/// <summary>One sector visibility box. Extents are full sizes along the box's local axes.</summary>
public sealed class SectorVisibilityShape
{
	public string Name { get; init; }
	public byte Priority { get; init; }

	/// <summary>Shape kind (2 = oriented box in every file; ucsl guesses 0 sphere, 1 cylinder).</summary>
	public byte Shape { get; init; }

	/// <summary>Full extent along local Z.</summary>
	public float Depth { get; init; }

	/// <summary>Full extent along local X.</summary>
	public float Width { get; init; }

	/// <summary>Full extent along local Y.</summary>
	public float Height { get; init; }

	public Vector3 Position { get; init; }
	public Quaternion Rotation { get; init; }
	public Vector3 AabbMin { get; init; }
	public Vector3 AabbMax { get; init; }

	/// <summary>Sky sector id (0 in every file).</summary>
	public byte SkySectorId { get; init; }

	public IReadOnlyList<SectorFilter> GroundSectorFilters { get; init; }

	/// <summary>Half extents along local X, Y, Z.</summary>
	public Vector3 HalfExtents => new( Width * 0.5f, Height * 0.5f, Depth * 0.5f );
}
