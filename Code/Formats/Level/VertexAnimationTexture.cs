namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Vertex-animation-texture parameters (<c>.vat</c> v1, beside the <c>Vat_*</c> models placed by <c>sNN_place_vat</c>
/// point clouds): the animation is baked into <c>&lt;positionTexture&gt;.dds</c> and <c>&lt;rotationTexture&gt;.dds</c>.
/// BINA v2 LE without a magic, offsets relative to the data start:
/// <code>
/// +0x00 u32 version (1)  +0x08 char* positionTexture ("&lt;name&gt;_pos")  +0x10 char* rotationTexture ("&lt;name&gt;_rot")
/// +0x18 u32 type (1)  +0x1C float[6] three (min, max) ranges  +0x34 u32 fps (24)  +0x38 u32 frameCount (239)
/// </code>
/// ucsl (Shadow Generations layout) names the ranges position, rotation and scale; in SxSG the first is always (0, 1)
/// and the other two hold the decode ranges of the textures, e.g. (0, 1, -20.965, 26.629, -20.5, 12.7). Their exact use
/// is unverified. A static map shows frame 0, i.e. the plain model.
/// </summary>
public sealed class VertexAnimationTexture
{
	public uint Version { get; init; }

	/// <summary>Position texture name without extension.</summary>
	public string PositionTexture { get; init; }

	/// <summary>Rotation (ucsl: normal) texture name without extension.</summary>
	public string RotationTexture { get; init; }

	public uint Type { get; init; }

	/// <summary>The three stored (min, max) pairs, in file order.</summary>
	public Vector2 Range0 { get; init; }
	public Vector2 Range1 { get; init; }
	public Vector2 Range2 { get; init; }

	public uint Fps { get; init; }
	public uint FrameCount { get; init; }

	public static VertexAnimationTexture Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "vat", pointerFields );
		uint version = r.U32( 0 );
		if ( version != 1 ) throw new NotSupportedException( $"vat version {version} is not supported (expected 1)" );
		return new VertexAnimationTexture
		{
			Version = version,
			PositionTexture = r.StringPointer( 8 ),
			RotationTexture = r.StringPointer( 0x10 ),
			Type = r.U32( 0x18 ),
			Range0 = new Vector2( r.F32( 0x1C ), r.F32( 0x20 ) ),
			Range1 = new Vector2( r.F32( 0x24 ), r.F32( 0x28 ) ),
			Range2 = new Vector2( r.F32( 0x2C ), r.F32( 0x30 ) ),
			Fps = r.U32( 0x34 ),
			FrameCount = r.U32( 0x38 ),
		};
	}
}
