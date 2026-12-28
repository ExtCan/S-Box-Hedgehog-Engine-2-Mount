namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.IO;
using System.Numerics;

/// <summary>Type of a <see cref="MirageLight"/>.</summary>
public enum MirageLightType : uint
{
	/// <summary>Directional light: the stage suns <c>sunlightNN_&lt;stage&gt;.light</c> in <c>_trr_cmn</c>.</summary>
	Sun = 0,
	Point = 1,
	Spot = 2,
}

/// <summary>
/// A light resource (<c>.light</c>): Mirage legacy layout, <b>big-endian</b> (unlike the BINA level files). Header (BE
/// u32 ×6): fileSize, version (2), dataSize, dataOffset (0x18), offsetTableOffset, 0; the offset table is empty.
/// Data (all BE):
/// <code>
/// +0x00 u32 type (0 sun, 1 point, 2 spot)
/// sun   (0x30): +0x04 float3 direction (unit, the way the light travels: y &lt; 0)  +0x10 float3 colour  20 zero bytes
/// point (0x44): +0x04 float3 position (0)  +0x10 float3 colour  +0x1C float4 range (0, 0, a, b)  +0x2C float radius (0.1)
///               +0x30 u32 shadow (0)  16 zero bytes
/// spot  (0x48): +0x04 float3 position (0)  +0x10 float3 direction (0, 0, -1)  +0x1C float3 colour  +0x28 float innerCone
///               +0x2C float outerCone (radians)  +0x30 float radius (0.13)  +0x34 u32 shadow  16 zero bytes
/// </code>
/// Colours are linear HDR values (sun ~100, point lights 1e4..2e5) that need an exposure mapping. Local lights (point,
/// spot) sit at the origin of their own space and are placed by .pcrt instances, whose scale (19..3000) presumably
/// scales the range: attenuation start/end = a·scale, b·scale metres (unverified). ucsl names the point light's range
/// field "unused" and calls radius "attenuationRadius". Spot cone angles above π/2 suggest full apex angles (unverified).
/// </summary>
public sealed class MirageLight
{
	/// <summary>The header's data version (2).</summary>
	public uint Version { get; init; }
	public MirageLightType Type { get; init; }

	/// <summary>Point/spot: position in the light's own space (always 0 in SxSG). Sun: zero.</summary>
	public Vector3 Position { get; init; }

	/// <summary>Sun: unit direction the light travels. Spot: the cone axis in its own space ((0, 0, -1) in SxSG). Point: zero.</summary>
	public Vector3 Direction { get; init; }

	/// <summary>Linear HDR colour.</summary>
	public Vector3 Color { get; init; }

	/// <summary>Point: (0, 0, a, b), e.g. (0, 0, 0.3, 0.6). Others: zero.</summary>
	public Vector4 Range { get; init; }

	/// <summary>Point/spot: the stored radius (0.1 / 0.13; one spot 13.0). Sun: 0.</summary>
	public float Radius { get; init; }

	/// <summary>Spot: inner and outer cone angles in radians. Others: 0.</summary>
	public float InnerCone { get; init; }
	public float OuterCone { get; init; }

	/// <summary>Point/spot: the stored shadow flag (0 or 1).</summary>
	public uint Shadow { get; init; }

	/// <summary>Size of the data block (0x30 sun, 0x44 point, 0x48 spot).</summary>
	public int DataSize { get; init; }

	/// <summary>True if every reserved trailing byte is zero (true for every SxSG light).</summary>
	public bool ReservedBytesZero { get; init; }

	public static MirageLight Read( byte[] file )
	{
		var resource = MirageResource.Read( file );
		if ( resource.Kind != MirageKind.Legacy ) throw new InvalidDataException( "light: not a legacy Mirage resource" );
		var r = resource.Reader();
		int start = resource.DataStart;
		int dataSize = (int)r.U32( resource.Start + 8 );
		if ( dataSize < 4 || start + (long)dataSize > file.Length ) throw new InvalidDataException( $"light: data size {dataSize} does not fit the file" );
		var type = (MirageLightType)r.U32( start );

		int needed = type switch { MirageLightType.Sun => 0x30, MirageLightType.Point => 0x44, MirageLightType.Spot => 0x48, _ => -1 };
		if ( needed < 0 ) throw new NotSupportedException( $"light type {(uint)type} is not supported" );
		if ( dataSize < needed ) throw new InvalidDataException( $"light: {type} data is {dataSize} bytes, expected {needed}" );

		int reservedFrom = type switch { MirageLightType.Sun => 0x1C, MirageLightType.Point => 0x34, _ => 0x38 };
		bool zero = true;
		for ( int i = reservedFrom; i < needed; i++ ) zero &= file[start + i] == 0;

		return type switch
		{
			MirageLightType.Sun => new MirageLight
			{
				Version = resource.Version, Type = type, DataSize = dataSize, ReservedBytesZero = zero,
				Direction = r.Vec3( start + 4 ),
				Color = r.Vec3( start + 0x10 ),
			},
			MirageLightType.Point => new MirageLight
			{
				Version = resource.Version, Type = type, DataSize = dataSize, ReservedBytesZero = zero,
				Position = r.Vec3( start + 4 ),
				Color = r.Vec3( start + 0x10 ),
				Range = r.Vec4( start + 0x1C ),
				Radius = r.F32( start + 0x2C ),
				Shadow = r.U32( start + 0x30 ),
			},
			_ => new MirageLight
			{
				Version = resource.Version, Type = type, DataSize = dataSize, ReservedBytesZero = zero,
				Position = r.Vec3( start + 4 ),
				Direction = r.Vec3( start + 0x10 ),
				Color = r.Vec3( start + 0x1C ),
				InnerCone = r.F32( start + 0x28 ),
				OuterCone = r.F32( start + 0x2C ),
				Radius = r.F32( start + 0x30 ),
				Shadow = r.U32( start + 0x34 ),
			},
		};
	}

	public override string ToString() => $"{Type} color {Color}";
}
