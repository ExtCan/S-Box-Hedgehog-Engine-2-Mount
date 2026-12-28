namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Baked spline paths (<c>.path</c>, ResSplinePath "HTAP" v0x200): grind rails, object/camera guide paths and side-view
/// paths as dense polylines (about 2 m spacing) with per-node frames. The polyline is the spline: there are no control
/// points. BINA v2 LE, offsets relative to the data start:
/// <code>
/// +0x00 "HTAP"  +0x04 u32 version (0x200)  +0x08 u32 pathCount  +0x10 Path* paths
/// Path (0x80): +0x00 char* name  +0x08 u8 unknown1 (1)  +0x0A u16 nodeCount  +0x0C float length (m)
///              +0x10 u8* nodeFlags (all 1)  +0x18 float* distances (cumulative arc length; last == length)
///              +0x20 float3* positions  +0x28 float3* up (unit)  +0x30 float3* forward (unit tangent)
///              +0x38 u16 extraVertexCount (2·nodeCount)  +0x40 float3* extraVertices (left/right ribbon edge per node)
///              +0x48 float3 aabbMin  +0x54 float3 aabbMax  +0x60 u16 tagCount  +0x68 Tag* tags  +0x70 u16 unknown3
///              +0x78 KdTree* (over the ribbon triangles: skipped; rebuild your own)
/// Tag (0x18): +0x00 char* name  +0x08 u32 valueType (0 UINT, 2 STRING)  +0x10 u32 value or char*
/// </code>
/// The only tag in SxSG is "type" (UINT): 0 object path (also forward-view, slope and other guide paths), 1 grind
/// rail, 2 side-view. Positions are in HE2 world space (metres).
/// </summary>
public sealed class SplinePathFile
{
	/// <summary>"HTAP" read as a little-endian u32.</summary>
	public const uint Magic = 0x50415448;

	public const int PathSize = 0x80, TagSize = 0x18;

	public uint Version { get; }
	public IReadOnlyList<SplinePath> Paths { get; }

	SplinePathFile( uint version, SplinePath[] paths )
	{
		Version = version;
		Paths = paths;
	}

	/// <summary>
	/// Parses a .path file; the kd-trees are not read. <paramref name="pointerFields"/>, if given, receives the payload
	/// offset of every non-null pointer field, including the three of each skipped kd-tree.
	/// </summary>
	public static SplinePathFile Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "path", pointerFields );
		r.ExpectMagic( "HTAP" );
		uint version = r.U32( 4 );
		if ( version != 0x200 ) throw new NotSupportedException( $"path version 0x{version:X} is not supported (expected 0x200)" );
		uint count = r.U32( 8 );
		long array = r.Pointer( 0x10 );
		if ( count > 0 ) r.Check( array, (long)count * PathSize, "paths" );

		var paths = new SplinePath[count];
		for ( int i = 0; i < paths.Length; i++ )
			paths[i] = ReadPath( r, array + (long)i * PathSize, i );
		return new SplinePathFile( version, paths );
	}

	static SplinePath ReadPath( LevelBinaReader r, long o, int index )
	{
		string name = r.StringPointer( o );
		string where = $"path {index} ({name})";
		int nodes = r.U16( o + 0xA );
		long flagArray = r.Pointer( o + 0x10 );
		long distanceArray = r.Pointer( o + 0x18 );
		long positionArray = r.Pointer( o + 0x20 );
		long upArray = r.Pointer( o + 0x28 );
		long forwardArray = r.Pointer( o + 0x30 );
		int extraCount = r.U16( o + 0x38 );
		long extraArray = r.Pointer( o + 0x40 );
		int tagCount = r.U16( o + 0x60 );
		long tagArray = r.Pointer( o + 0x68 );

		// The kd-tree is skipped, but its three pointer fields are recorded for the relocation check.
		long kdTree = r.Pointer( o + 0x78 );
		if ( kdTree != 0 )
		{
			r.SkipPointer( kdTree + 8 );
			r.SkipPointer( kdTree + 0x18 );
			r.SkipPointer( kdTree + 0x28 );
		}

		var tags = new SplinePathTag[tagCount];
		if ( tagCount > 0 ) r.Check( tagArray, (long)tagCount * TagSize, where + " tags" );
		for ( int k = 0; k < tags.Length; k++ )
		{
			long t = tagArray + (long)k * TagSize;
			var tagName = r.StringPointer( t );
			uint valueType = r.U32( t + 8 );
			tags[k] = valueType == (uint)SplinePathTagType.String
				? new SplinePathTag( tagName, (SplinePathTagType)valueType, 0, r.StringPointer( t + 0x10 ) )
				: new SplinePathTag( tagName, (SplinePathTagType)valueType, r.U32( t + 0x10 ), null );
		}

		return new SplinePath
		{
			Name = name,
			Unknown1 = r.U8( o + 8 ),
			Length = r.F32( o + 0xC ),
			NodeFlags = flagArray != 0 ? r.U8Array( flagArray, nodes, where + " node flags" ) : null,
			Distances = r.F32Array( RequireArray( distanceArray, nodes, where, "distances" ), nodes, where + " distances" ),
			Positions = r.Vec3Array( RequireArray( positionArray, nodes, where, "positions" ), nodes, where + " positions" ),
			Up = upArray != 0 ? r.Vec3Array( upArray, nodes, where + " up vectors" ) : null,
			Forward = forwardArray != 0 ? r.Vec3Array( forwardArray, nodes, where + " forward vectors" ) : null,
			RibbonEdges = extraArray != 0 ? r.Vec3Array( extraArray, extraCount, where + " ribbon edges" ) : Array.Empty<Vector3>(),
			AabbMin = r.Vec3( o + 0x48 ),
			AabbMax = r.Vec3( o + 0x54 ),
			Tags = tags,
			Unknown3 = r.U16( o + 0x70 ),
			HasKdTree = kdTree != 0,
		};
	}

	static long RequireArray( long pointer, int count, string where, string what )
	{
		if ( count > 0 && pointer == 0 ) throw new InvalidDataException( $"path: {where} has {count} nodes but no {what} array" );
		return pointer;
	}
}

/// <summary>Value type of a <see cref="SplinePathTag"/>.</summary>
public enum SplinePathTagType : uint
{
	UInt = 0,
	Unknown1 = 1,
	String = 2,
}

/// <summary>A named value attached to a path (SxSG: only "type").</summary>
public sealed class SplinePathTag
{
	public string Name { get; }
	public SplinePathTagType ValueType { get; }
	public uint UIntValue { get; }
	public string StringValue { get; }

	public SplinePathTag( string name, SplinePathTagType valueType, uint uintValue, string stringValue )
	{
		Name = name;
		ValueType = valueType;
		UIntValue = uintValue;
		StringValue = stringValue;
	}

	public override string ToString() => ValueType == SplinePathTagType.String ? $"{Name}={StringValue}" : $"{Name}={UIntValue}";
}

/// <summary>
/// Path kind from the "type" tag (the exe's path type enum: OBJ_PATH 0, GR_PATH 1, SV_PATH 2, FV_PATH 3, PH_PATH 4,
/// SL_PATH 5; files store only 0, 1 and 2, forward-view and slope paths being 0 with an _FV/_SL name suffix).
/// </summary>
public enum SplinePathType : uint
{
	Object = 0,
	Grind = 1,
	SideView = 2,
	ForwardView = 3,
	Physics = 4,
	Slope = 5,
}

/// <summary>One baked path: a polyline with distances and frames per node, plus the left/right ribbon edges.</summary>
public sealed class SplinePath
{
	/// <summary>e.g. <c>grpath_003_GR</c>, <c>objpath_001</c>, <c>svpath_000_SV</c>, <c>fvpath_065_FV</c>.</summary>
	public string Name { get; init; }

	/// <summary>The u8 at +0x08 (1 everywhere).</summary>
	public byte Unknown1 { get; init; }

	/// <summary>Total length in metres (= the last distance).</summary>
	public float Length { get; init; }

	/// <summary>One flag byte per node (all 1), or null.</summary>
	public byte[] NodeFlags { get; init; }

	/// <summary>Cumulative arc length at each node, metres.</summary>
	public float[] Distances { get; init; }

	public Vector3[] Positions { get; init; }

	/// <summary>Unit up vector per node (the surface normal on roads), or null.</summary>
	public Vector3[] Up { get; init; }

	/// <summary>Unit tangent per node, or null.</summary>
	public Vector3[] Forward { get; init; }

	/// <summary>Two points per node, the ribbon's edges (node ∓ right · half width; 0.75 m half width on grind rails).</summary>
	public Vector3[] RibbonEdges { get; init; }

	public Vector3 AabbMin { get; init; }
	public Vector3 AabbMax { get; init; }
	public IReadOnlyList<SplinePathTag> Tags { get; init; }

	/// <summary>The u16 at +0x70 (0 everywhere).</summary>
	public ushort Unknown3 { get; init; }

	/// <summary>True if the file has a kd-tree over the ribbon triangles (not read).</summary>
	public bool HasKdTree { get; init; }

	public int NodeCount => Positions.Length;

	/// <summary>The "type" tag as a <see cref="SplinePathType"/>, or null if the path has no such UINT tag.</summary>
	public SplinePathType? Type
	{
		get
		{
			foreach ( var tag in Tags )
				if ( tag.Name == "type" && tag.ValueType == SplinePathTagType.UInt ) return (SplinePathType)tag.UIntValue;
			return null;
		}
	}

	public override string ToString() => $"{Name} ({NodeCount} nodes, {Length:F1} m, type {Type})";
}
