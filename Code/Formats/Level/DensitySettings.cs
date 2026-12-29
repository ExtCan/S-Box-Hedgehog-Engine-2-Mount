namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// What a stage's plants and small rocks look like and are made of (<c>.densitysetting</c> version 11, Sonic Frontiers).
/// Placed ones stand in the <see cref="DensityPointCloud"/>; grass is sown by the program from pictures that say which
/// biome grows where. BINA v2 LE:
/// <code>
/// +0x000 "GSDC"  +0x004 u32 version (11)  +0x008 float2 size of the world, metres  +0x010 u32 128  +0x014 u32 placed kinds
/// +0x018 u32[32], +0x098 f32[32]   how many plants a cell has and how far each step reaches
/// +0x118 char*[4]                  pictures: which biome grows where, layer, colour, scale (empty names when a stage has none)
/// +0x138 15 x { T* items, u32 count, u32 0 }:
///   0 models      { char* name, u32 flags, u32 0 }
///   1 groups      0x40 { f32 foot, u32 flags, u32 first detail, u32 details, i32 collision[2], u32 first shadow, u32 shadows,
///                        f32 angle, float3 offset, float3 size, u32 id }
///   2 details     { u32 model, f32 reach (metres), u32 flags, u32 0 }
///   3 biomes      { u32 flags, u32 first plant, u32 plants, u32 first of the far plants }
///   4 biome plants 0x30 { u32 group, u32 flags, u32, u32, f32 smallest scale, f32 biggest scale, u8[8] colour range, 16 bytes }
///   5 ids         { char* name, u32 group, u32, f32, u32 }
///   6 collisions  0x44 { float3 offset, quaternion, f32, u32, u32, float4 size, u8 shape (1 box, 5 mesh: size.x is then the
///                        number of its resource), u8 kind, u8 own index, u8, u32, i32 sound }
///   7 collision resources  char*
///   8-14 a grid (all 0), four unused, sounds and their names
/// </code>
/// </summary>
public sealed class DensitySettings
{
	/// <summary>"GSDC" read as a little-endian u32.</summary>
	public const uint Magic = 0x43445347;

	/// <summary>Side lengths of the world the pictures cover, metres.</summary>
	public Vector2 WorldSize { get; private init; }

	/// <summary>Pictures (texture names) of the biomes, their layers, colours and scales; null for ones a stage does without.</summary>
	public string AreaMap { get; private init; }
	public string LayerMap { get; private init; }
	public string ColourMap { get; private init; }
	public string ScaleMap { get; private init; }

	public IReadOnlyList<DensityGroup> Groups { get; private init; }
	public IReadOnlyList<DensityBiome> Biomes { get; private init; }
	public IReadOnlyList<DensityCollision> Collisions { get; private init; }

	/// <summary>Reads a .densitysetting. For <paramref name="pointerFields"/> see <see cref="LevelRelocations.Matches"/>.</summary>
	public static DensitySettings Read( byte[] file, ICollection<long> pointerFields = null )
	{
		var r = LevelBinaReader.Open( file, "density settings", pointerFields );
		r.ExpectMagic( "GSDC" );
		if ( r.U32( 4 ) != 11 ) throw new NotSupportedException( $"density settings version {r.U32( 4 )} is not supported (expected 11)" );

		// The unused end of a list's last element may be missing: "used" is what is read of one.
		(long At, int Count) List( int index, int size, int used )
		{
			long field = 0x138 + index * 0x10, at = r.Pointer( field );
			uint count = r.U32( field + 8 );
			if ( count > r.Limit / size + 1 || count > 0 && at == 0 ) throw new InvalidDataException( $"density settings: list {index} with {count} items does not fit the file" );
			if ( count > 0 ) r.Check( at, (count - 1) * (long)size + used, "list" );
			return (at, (int)count);
		}

		var (at, count) = List( 0, 0x10, 0xC );
		var models = new string[count];
		for ( int i = 0; i < count; i++ ) models[i] = r.StringPointer( at + i * 0x10 );

		(at, count) = List( 2, 0x10, 0xC );
		var details = new DensityDetail[count];
		for ( int i = 0; i < count; i++, at += 0x10 ) details[i] = new( Item( models, r.U32( at ) ), r.F32( at + 4 ), r.U32( at + 8 ) );

		(at, count) = List( 1, 0x40, 0x40 );
		var groups = new DensityGroup[count];
		for ( int i = 0; i < count; i++, at += 0x40 )
			groups[i] = new()
			{
				Flags = r.U32( at + 4 ),
				Details = Part( details, r.U32( at + 8 ), r.U32( at + 0xC ) ),
				Shadows = Part( details, r.U32( at + 0x18 ), r.U32( at + 0x1C ) ),
				Collision = r.I32( at + 0x10 ),
				SecondCollision = r.I32( at + 0x14 ),
				Offset = r.Vec3( at + 0x24 ),
				Size = r.Vec3( at + 0x30 ),
			};

		(at, count) = List( 4, 0x30, 0x20 );
		var plants = new DensityBiomePlant[count];
		for ( int i = 0; i < count; i++, at += 0x30 )
			plants[i] = new( (int)r.U32( at ), r.U32( at + 4 ), r.U32( at + 8 ), r.U32( at + 0xC ), r.F32( at + 0x10 ), r.F32( at + 0x14 ) );
		(at, count) = List( 3, 0x10, 0x10 );
		var biomes = new DensityBiome[count];
		for ( int i = 0; i < count; i++, at += 0x10 ) biomes[i] = new() { Plants = Part( plants, r.U32( at + 4 ), r.U32( at + 8 ) ) };

		(at, count) = List( 7, 8, 8 );
		var meshes = new string[count];
		for ( int i = 0; i < count; i++ ) meshes[i] = r.StringPointer( at + i * 8 );
		(at, count) = List( 6, 0x44, 0x44 );
		var collisions = new DensityCollision[count];
		for ( int i = 0; i < count; i++, at += 0x44 )
		{
			bool mesh = r.U8( at + 0x38 ) == 5;
			collisions[i] = new( (DensityCollisionKind)r.U8( at + 0x39 ), mesh ? Item( meshes, (uint)r.F32( at + 0x28 ) ) : null, r.Vec3( at ), r.Quat( at + 0xC ), mesh ? default : r.Vec3( at + 0x28 ) );
		}

		// The rest is counted for the check that every pointer was understood.
		(at, count) = List( 5, 0x18, 0x14 );
		for ( int i = 0; i < count; i++ ) r.SkipPointer( at + i * 0x18 );
		foreach ( int unused in new[] { 8, 9, 10, 11, 12, 13 } ) r.SkipPointer( 0x138 + unused * 0x10 );
		(at, count) = List( 14, 8, 8 );
		for ( int i = 0; i < count; i++ ) r.SkipPointer( at + i * 8 );

		string Map( int index ) => r.StringPointer( 0x118 + index * 8 ) is { Length: > 0 } name ? name : null;
		return new()
		{
			WorldSize = new( r.F32( 8 ), r.F32( 0xC ) ),
			AreaMap = Map( 0 ),
			LayerMap = Map( 1 ),
			ColourMap = Map( 2 ),
			ScaleMap = Map( 3 ),
			Groups = groups,
			Biomes = biomes,
			Collisions = collisions,
		};
	}

	static T Item<T>( T[] all, uint index ) where T : class => index < all.Length ? all[index] : null;

	static T[] Part<T>( T[] all, uint first, uint count )
	{
		if ( first > all.Length || count > all.Length - first ) throw new InvalidDataException( $"density settings: items {first} to {first + count} of {all.Length}" );
		return all[(int)first..(int)(first + count)];
	}
}

/// <summary>One kind of plant or rock.</summary>
public sealed class DensityGroup
{
	/// <summary>0x200: has a collision; 0x400: has models for its shadow. The others' meaning isn't known.</summary>
	public uint Flags { get; init; }

	/// <summary>What it looks like from near to far: each detail up to its reach, nothing beyond the last.</summary>
	public IReadOnlyList<DensityDetail> Details { get; init; }

	/// <summary>What throws its shadow; empty when the look itself does or nothing does.</summary>
	public IReadOnlyList<DensityDetail> Shadows { get; init; }

	/// <summary>Index into <see cref="DensitySettings.Collisions"/>, below 0 for none.</summary>
	public int Collision { get; init; }
	public int SecondCollision { get; init; }

	/// <summary>Middle and side lengths of the box it fills, metres.</summary>
	public Vector3 Offset { get; init; }
	public Vector3 Size { get; init; }
}

/// <summary>A model (a .model by name) that is drawn up to a distance in metres.</summary>
public readonly record struct DensityDetail( string Model, float Reach, uint Flags );

/// <summary>What grows in one biome.</summary>
public sealed class DensityBiome
{
	public IReadOnlyList<DensityBiomePlant> Plants { get; init; }
}

/// <summary>A plant of a biome. The two numbers in the middle are how densely it is sown; which means what isn't known.</summary>
public readonly record struct DensityBiomePlant( int Group, uint Flags, uint Density, uint Share, float SmallestScale, float BiggestScale );

/// <summary>What a plant is to somebody who runs into it.</summary>
public enum DensityCollisionKind : byte
{
	None = 0,
	/// <summary>A rock one stands on.</summary>
	Solid = 1,
	Trunk = 7,
	/// <summary>A stone small enough to be kicked away.</summary>
	Pebble = 8,
	/// <summary>Only rustles.</summary>
	Leaves = 9,
}

/// <summary>The shape of a plant for collisions, relative to it: a mesh (a .btmesh by name), or a box of a size in metres.</summary>
public readonly record struct DensityCollision( DensityCollisionKind Kind, string Mesh, Vector3 Offset, Quaternion Rotation, Vector3 Size );
