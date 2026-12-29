namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using HedgehogEngine2.Formats.Level;
using HedgehogEngine2.Formats.Textures;

/// <summary>A kind of ground: the game's word for it, its number in the map of kinds, and the names of its textures.</summary>
public sealed record GroundKind( string Name, int Number, string[] Textures )
{
	/// <summary>No ground at all: the sea, or a pit in the land.</summary>
	public bool IsHole => Name == "hole";
}

/// <summary>
/// What the ground of an island is covered with (<c>.terrain-material</c>, Sonic Frontiers). BINA v2 LE:
/// <code>
/// +0x00 "MTDN"  +0x04 u32 version (1)  +0x08 Kind* kinds  +0x10 s64 count
/// Kind (0x48): char* name, s32 number, s32 (0 to 2) and s32 (0 or 1) not understood, s32 0,
///              char*[6] textures: for near colour, shape, height; for far colour, an empty name, surface
/// </code>
/// The map of kinds (<c>_splatmap</c>) is an 8-bit picture of those numbers. The heights are 16-bit pictures that lie side by
/// side, row by row, along the game's x and z.
/// </summary>
public static class GroundLook
{
	/// <summary>
	/// Textures of a kind: near its colour, its shape (normal, smoothness, occlusion) and its height, far its colour and its
	/// surface (reflectance, smoothness, metalness, occlusion).
	/// </summary>
	public const int TexturesPerKind = 5;

	/// <summary>In a square: a hole as the engine's terrain marks it. It draws nothing where there are only such squares.</summary>
	public const uint EngineHole = 1u << 18;

	/// <summary>In a square: from this bit on, eight bits with the place of its kind in the list.</summary>
	public const int KindShift = 19;

	/// <summary>In a square: there is no ground here.</summary>
	public const uint Hole = 1u << 27;

	/// <summary>Reads a .terrain-material. For <paramref name="pointerFields"/> see <see cref="LevelRelocations.Matches"/>.</summary>
	public static List<GroundKind> Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "kinds of ground", pointerFields );
		r.ExpectMagic( "MTDN" );
		if ( r.U32( 4 ) != 1 ) throw new NotSupportedException( $"kinds of ground: version {r.U32( 4 )} is not supported (expected 1)" );
		long at = r.Pointer( 8 ), count = r.U32( 0x10 );
		// The shader has eight bits for a kind.
		if ( count is 0 or > 256 ) throw new InvalidDataException( $"kinds of ground: {count} of them" );
		r.Check( at, count * 0x48, "list" );
		var kinds = new List<GroundKind>( (int)count );
		for ( ; count > 0; count--, at += 0x48 )
		{
			var textures = new string[TexturesPerKind];
			for ( int i = 0; i < textures.Length; i++ ) textures[i] = r.StringPointer( at + 0x18 + (i < 4 ? i : 5) * 8 );
			r.SkipPointer( at + 0x38 );
			kinds.Add( new( r.StringPointer( at ), (int)r.U32( at + 8 ), textures ) );
		}
		return kinds;
	}

	/// <summary>Heights along a side of the ground these pictures make. Throws when they don't go together.</summary>
	public static int SizeOf( IReadOnlyList<DdsFile> heights, DdsFile map )
	{
		int across = (int)MathF.Round( MathF.Sqrt( heights.Count ) ), side = heights.Count == 0 ? 0 : heights[0].Width;
		foreach ( var picture in heights )
			if ( picture.Format != DdsFormat.R16_UNORM || picture.Width != side || picture.Height != side ) throw new InvalidDataException( $"heights of the ground: {picture.Describe()} among pictures of {side} x {side}" );
		if ( side == 0 || across * across != heights.Count ) throw new InvalidDataException( $"heights of the ground: {heights.Count} pictures don't make a square" );
		if ( map.Format != DdsFormat.R8_UNORM || map.Width != map.Height || map.Width == 0 || across * side % map.Width != 0 )
			throw new InvalidDataException( $"map of the kinds of ground: {map.Describe()} for {across * side} x {across * side} heights" );
		return across * side;
	}

	/// <summary>
	/// Puts the heights and the map of kinds in the order of the engine's terrain, whose first axis is the game's z and whose
	/// second is its x. Both arrays hold <see cref="SizeOf"/> squared values.
	/// </summary>
	public static void Fill( IReadOnlyList<DdsFile> heights, DdsFile map, IReadOnlyList<GroundKind> kinds, ushort[] height, uint[] square, Action<int, Action<int>> parallelFor )
	{
		int size = SizeOf( heights, map ), side = heights[0].Width, across = size / side;
		int squares = map.Width, step = size / squares;

		var codes = new uint[256];
		for ( int number = 0; number < codes.Length; number++ )
		{
			// A few squares of w1r04 have a kind's number plus 100. The collision has holes there, so their ground was taken away.
			// Any other number the list doesn't have counts as its first kind.
			int kind = IndexOf( number );
			bool removed = kind < 0 && number >= 100;
			kind = Math.Max( removed ? IndexOf( number - 100 ) : kind, 0 );
			codes[number] = (uint)kind << KindShift | (removed || kinds[kind].IsHole ? Hole : 0);
		}
		int IndexOf( int number )
		{
			for ( int i = 0; i < kinds.Count; i++ ) if ( kinds[i].Number == number ) return i;
			return -1;
		}

		parallelFor( size, x =>
		{
			int column = x / step, before = Math.Max( column - 1, 0 );
			for ( int z = 0; z < size; z++ )
			{
				var picture = heights[z / side * across + x / side];
				height[x * size + z] = BitConverter.ToUInt16( picture.Data, picture.DataOffset + (z % side * side + x % side) * 2 );

				int row = map.DataOffset + z / step * squares, above = Math.Max( row - squares, map.DataOffset );
				uint code = codes[map.Data[row + column]];
				// A square lies half a square further than the engine takes it to, so it reaches into the next ones.
				if ( (code & codes[map.Data[row + before]] & codes[map.Data[above + column]] & codes[map.Data[above + before]] & Hole) != 0 ) code |= EngineHole;
				square[x * size + z] = code;
			}
		} );
	}
}
