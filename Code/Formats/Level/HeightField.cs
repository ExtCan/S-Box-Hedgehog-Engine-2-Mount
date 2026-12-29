namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// The walkable ground of an open island (<c>.heightfield</c> version 2, Sonic Frontiers): a height per metre and what
/// each square metre is made of. Not a BINA file:
/// <code>
/// +0x00 "HTFD"      +0x04 u32 file size   +0x08 u32 1   +0x0C u32 version (2)   +0x10 u32 0
/// +0x14 u32 width   +0x18 u32 depth       samples along x and z
/// +0x1C f32, f32    metres between samples (1, 1)
/// +0x24 f32         metres per height step (1000 / 32767)
/// +0x28 f32         highest height (1000)
/// +0x2C u16[width · depth] heights, x running first; 0x8000 = hole
///       u32 count, count x { u32 surface word, u32 collision layer }
///       u8[(width - 1) · (depth - 1)] which of these a cell is made of, then zeros up to a multiple of 4
/// </code>
/// The field lies centred on the world's origin: sample i is at (i - (width - 1) / 2) metres. Checked on w1r03, whose
/// 31,900 trees and bushes that grow on it stand 4 mm (median) off the heights read this way.
/// </summary>
public sealed class HeightField
{
	/// <summary>The height of a sample where the ground has a hole (a cave mouth, or the sea around the island).</summary>
	public const ushort Hole = 0x8000;

	const int HeaderSize = 0x2C;

	/// <summary>Samples along x and z.</summary>
	public int Width { get; private init; }
	public int Depth { get; private init; }

	/// <summary>Metres between two samples along x and z.</summary>
	public Vector2 Spacing { get; private init; }

	/// <summary>Metres per step of a height.</summary>
	public float HeightStep { get; private init; }

	/// <summary>Heights in steps, x running first.</summary>
	public ushort[] Heights { get; private init; }

	/// <summary>What the cells can be made of.</summary>
	public IReadOnlyList<HeightFieldGround> Grounds { get; private init; }

	/// <summary>Index into <see cref="Grounds"/> of every cell, (width - 1) · (depth - 1), x running first.</summary>
	public byte[] Cells { get; private init; }

	/// <summary>World position of the first sample, metres.</summary>
	public Vector2 Origin => new( -(Width - 1) * 0.5f * Spacing.X, -(Depth - 1) * 0.5f * Spacing.Y );

	/// <summary>True if a cell has ground: neither a corner in a hole nor a layer things fall through.</summary>
	public bool IsGround( int x, int z )
	{
		if ( x < 0 || z < 0 || x >= Width - 1 || z >= Depth - 1 ) return false;
		if ( !Grounds[Cells[z * (Width - 1) + x]].IsGround ) return false;
		int at = z * Width + x;
		return Heights[at] != Hole && Heights[at + 1] != Hole && Heights[at + Width] != Hole && Heights[at + Width + 1] != Hole;
	}

	/// <summary>The cell below or above a world position (metres), or false outside the field.</summary>
	public bool CellAt( float worldX, float worldZ, out int x, out int z )
	{
		x = (int)MathF.Floor( (worldX - Origin.X) / Spacing.X );
		z = (int)MathF.Floor( (worldZ - Origin.Y) / Spacing.Y );
		return x >= 0 && z >= 0 && x < Width - 1 && z < Depth - 1;
	}

	/// <summary>The ground's height at a world position in metres, or null where it has none.</summary>
	public float? HeightAt( float worldX, float worldZ )
	{
		if ( !CellAt( worldX, worldZ, out int x, out int z ) || !IsGround( x, z ) ) return null;
		float u = (worldX - Origin.X) / Spacing.X - x, v = (worldZ - Origin.Y) / Spacing.Y - z;
		int at = z * Width + x;
		float near = Heights[at] + (Heights[at + 1] - Heights[at]) * u;
		float far = Heights[at + Width] + (Heights[at + Width + 1] - Heights[at + Width]) * u;
		return (near + (far - near) * v) * HeightStep;
	}

	/// <summary>What the ground is made of at a world position in metres, or null where it has none.</summary>
	public HeightFieldGround? GroundAt( float worldX, float worldZ ) =>
		CellAt( worldX, worldZ, out int x, out int z ) && IsGround( x, z ) ? Grounds[Cells[z * (Width - 1) + x]] : null;

	public static bool IsHeightField( byte[] file ) =>
		file is { Length: > HeaderSize } && file[0] == 'H' && file[1] == 'T' && file[2] == 'F' && file[3] == 'D';

	public static HeightField Read( byte[] file )
	{
		if ( !IsHeightField( file ) ) throw new InvalidDataException( "height field: the file does not start with 'HTFD'" );
		uint version = BitConverter.ToUInt32( file, 0x0C );
		if ( version != 2 ) throw new NotSupportedException( $"height field version {version} is not supported (expected 2)" );
		int width = BitConverter.ToInt32( file, 0x14 ), depth = BitConverter.ToInt32( file, 0x18 );
		if ( width < 2 || depth < 2 || width > 0x4000 || depth > 0x4000 ) throw new InvalidDataException( $"height field: size {width} x {depth}" );

		long samples = (long)width * depth, cells = (long)(width - 1) * (depth - 1);
		long at = HeaderSize + samples * 2;
		if ( at + 4 > file.Length ) throw new InvalidDataException( $"height field: {width} x {depth} heights do not fit the file" );
		uint count = BitConverter.ToUInt32( file, (int)at );
		at += 4;
		if ( count is 0 or > 256 || at + count * 8L + cells > file.Length ) throw new InvalidDataException( $"height field: {count} grounds and {cells} cells do not fit the file" );

		var heights = new ushort[samples];
		Buffer.BlockCopy( file, HeaderSize, heights, 0, (int)samples * 2 );
		var grounds = new HeightFieldGround[count];
		for ( int i = 0; i < grounds.Length; i++, at += 8 )
			grounds[i] = new HeightFieldGround( new CollisionSurface( BitConverter.ToUInt32( file, (int)at ) ), (CollisionLayer)BitConverter.ToUInt32( file, (int)at + 4 ) );
		var made = file.AsSpan( (int)at, (int)cells ).ToArray();
		foreach ( var cell in made )
			if ( cell >= count ) throw new InvalidDataException( $"height field: a cell uses ground {cell} of {count}" );

		return new HeightField
		{
			Width = width,
			Depth = depth,
			Spacing = new Vector2( BitConverter.ToSingle( file, 0x1C ), BitConverter.ToSingle( file, 0x20 ) ),
			HeightStep = BitConverter.ToSingle( file, 0x24 ),
			Heights = heights,
			Grounds = grounds,
			Cells = made,
		};
	}
}

/// <summary>What some cells of a <see cref="HeightField"/> are made of, in the words of the collision meshes.</summary>
public readonly record struct HeightFieldGround( CollisionSurface Surface, CollisionLayer Layer )
{
	/// <summary>False for the cells of holes, which lie on the layer everything passes through.</summary>
	public bool IsGround => Layer != CollisionLayer.Through && Layer != CollisionLayer.None;
}
