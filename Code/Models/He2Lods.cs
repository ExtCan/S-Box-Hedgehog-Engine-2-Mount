using System;
using HedgehogEngine2.Formats.Models;

namespace HedgehogEngine2;

/// <summary>
/// When a model changes to a coarser level of detail. Each level names the last of a row of distances it is used at (1, 2, 3...,
/// 31 for "always"); how far those are is only in the game's executable. The meshes give them away: over the 1,247 models with
/// levels, the median side of the triangles that take over after distance n is 0.19 m * n^1.45, and triangles that size stop
/// being told apart at a few pixels. So distance n is where such a side is <see cref="Pixels"/> long on screen.
/// </summary>
static class He2Lods
{
	const float FirstSide = 0.19f, Growth = 1.45f;

	/// <summary>This is a choice, not the game's: about 27 m for distance 1 on a full HD screen with an 80 degree view.</summary>
	const float Pixels = 8;

	/// <summary>
	/// Switch value of each level, 0 for the first. The engine changes when 50 / (pixels a unit covers) passes it (measured), so
	/// a sharper screen or a narrower view keeps the finer level for longer.
	/// </summary>
	public static float[] Of( ModelFile file, int count )
	{
		var result = new float[count];
		for ( int level = 1; level < count; level++ )
		{
			float side = FirstSide * He2Space.Scale * MathF.Pow( MathF.Max( file.CascadeLevel( level - 1 ), 0.5f ), Growth );
			result[level] = MathF.Max( 50 * side / Pixels, result[level - 1] + 1 );
		}
		return result;
	}
}
