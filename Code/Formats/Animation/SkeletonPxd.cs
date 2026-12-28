namespace HedgehogEngine2.Formats.Animation;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// A <c>.skl.pxd</c> skeleton (ResSkeletonPxd): BINA v2 payload <c>KSXP</c> ("PXSK" read as a little-endian u32),
/// version 0x200. Offsets below are from the BINA data start; pointers are u64 relative to it.
/// <code>
/// 0x00 char[4] "KSXP"            0x04 u32 version (0x200)
/// 0x08 array parentIndices       {u64 ptr, u64 count, u64 capacity, u64 allocator}; u16 elements, 0xFFFF = root
/// 0x28 array names               16-byte elements {u64 string ptr, u64 0}
/// 0x48 array bindPose            48-byte elements {f32 position[3], pad, f32 rotation[4] (x, y, z, w), f32 scale[3], pad}
/// </code>
/// The bind pose is local (parent-relative) TRS in HE2 space (Y-up, metres); bones lie along their parent's +X. Compose
/// it with <see cref="Pose"/> (Havok-style: parent scale does not move children); the result reproduces the .model's
/// inverse bind matrices. Animation tracks (<see cref="AnimationPxd"/>) map to bones by index. Parents always precede
/// their children (checked); every SxSG skeleton has exactly one root.
/// </summary>
public sealed class SkeletonPxd
{
	public const string Magic = "KSXP";
	public const uint SupportedVersion = 0x200;

	public uint Version { get; }

	/// <summary>Bone names, in bone (= animation track) order.</summary>
	public string[] Names { get; }

	/// <summary>Parent bone index of each bone, -1 for a root. A parent always has a lower index than its children.</summary>
	public int[] Parents { get; }

	/// <summary>Local bind transform of each bone.</summary>
	public BoneTransform[] BindPose { get; }

	public int BoneCount => Names.Length;

	readonly Dictionary<string, int> byName;

	SkeletonPxd( uint version, string[] names, int[] parents, BoneTransform[] bindPose )
	{
		Version = version;
		Names = names;
		Parents = parents;
		BindPose = bindPose;
		byName = new Dictionary<string, int>( names.Length, StringComparer.Ordinal );
		for ( int i = 0; i < names.Length; i++ ) byName.TryAdd( names[i], i );
	}

	/// <summary>Index of the first bone with this exact name, or -1.</summary>
	public int IndexOf( string name ) => name != null && byName.TryGetValue( name, out int i ) ? i : -1;

	/// <summary>The bind pose composed to model space (a new array).</summary>
	public BoneTransform[] ModelBindPose() => Pose.LocalToModel( this, BindPose );

	/// <summary>Number of bones without a parent.</summary>
	public int RootCount
	{
		get
		{
			int n = 0;
			foreach ( int p in Parents ) if ( p < 0 ) n++;
			return n;
		}
	}

	/// <summary>True if the bytes are a BINA file whose payload starts with "KSXP".</summary>
	public static bool IsSkeleton( byte[] data ) =>
		BinaFile.IsBina( data ) && data.Length >= 0x44 && data[0x40] == 'K' && data[0x41] == 'S' && data[0x42] == 'X' && data[0x43] == 'P';

	public static SkeletonPxd Read( byte[] data )
	{
		var bina = BinaFile.Read( data );
		if ( bina.Magic != Magic ) throw new InvalidDataException( $"not a .skl.pxd (payload magic '{bina.Magic}')" );
		var r = bina.Reader();
		int d = bina.DataStart;
		if ( d + 0x68 > data.Length ) throw new InvalidDataException( ".skl.pxd header is truncated" );
		uint version = r.U32( d + 4 );
		if ( version != SupportedVersion ) throw new NotSupportedException( $".skl.pxd version 0x{version:X} is not supported" );

		int parentsAt = PxdArray( r, d + 0x08, 2, out int parentCount );
		int namesAt = PxdArray( r, d + 0x28, 16, out int nameCount );
		int poseAt = PxdArray( r, d + 0x48, 48, out int poseCount );
		if ( parentCount != nameCount || nameCount != poseCount )
			throw new InvalidDataException( $".skl.pxd array counts differ: {parentCount} parents, {nameCount} names, {poseCount} transforms" );
		if ( nameCount == 0 ) throw new InvalidDataException( ".skl.pxd has no bones" );

		var parents = new int[nameCount];
		var names = new string[nameCount];
		var pose = new BoneTransform[nameCount];
		for ( int i = 0; i < nameCount; i++ )
		{
			ushort parent = r.U16( parentsAt + 2 * i );
			parents[i] = parent == 0xFFFF ? -1 : parent;
			if ( parents[i] >= i ) throw new InvalidDataException( $".skl.pxd bone {i} has parent {parent}, which does not precede it" );

			long nameOffset = r.I64( namesAt + 16 * i );
			if ( nameOffset < 0 || d + nameOffset >= data.Length )
				throw new InvalidDataException( $".skl.pxd bone {i} name pointer 0x{nameOffset:X} is outside the file" );
			names[i] = nameOffset == 0 ? "" : r.CString( d + (int)nameOffset ) ?? "";

			int t = poseAt + 48 * i;
			pose[i] = new BoneTransform( r.Vec3( t ), r.Quat( t + 16 ), r.Vec3( t + 32 ) );
		}
		return new SkeletonPxd( version, names, parents, pose );
	}

	/// <summary>
	/// A PXD array field {u64 ptr, u64 count, u64 capacity, u64 allocator}: returns the absolute position of the first
	/// element (bounds-checked for <paramref name="elementSize"/>-byte elements) and the count.
	/// </summary>
	internal static int PxdArray( DataReader r, int field, int elementSize, out int count )
	{
		long pointer = r.I64( field );
		ulong n = r.U64( field + 8 );
		if ( n > int.MaxValue / (ulong)elementSize ) throw new InvalidDataException( $"PXD array at 0x{field:X} has {n} elements" );
		count = (int)n;
		if ( count == 0 ) return 0;
		long at = r.Base + pointer;
		if ( pointer <= 0 || at + (long)count * elementSize > r.Length )
			throw new InvalidDataException( $"PXD array at 0x{field:X} ({count} x {elementSize} bytes at 0x{pointer:X}) is outside the file" );
		return (int)at;
	}
}
