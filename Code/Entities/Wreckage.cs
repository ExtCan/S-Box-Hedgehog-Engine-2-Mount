using System;
using System.Text.RegularExpressions;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Animation;

namespace HedgehogEngine2;

/// <summary>A piece of something that burst: its model, where it was on the whole thing, and where on which bone of its body.</summary>
readonly record struct WreckPiece( string Model, Transform Place, string Bone, Transform OnBone );

/// <summary>
/// What the games' things fall apart into. A small skeleton <c>name_brk</c> goes with a model. Its bones are called after the
/// pieces, <c>piece__01</c>, and stand where those are on the whole thing. Pieces of an enemy hang on bones of its body.
/// </summary>
static class Wreckage
{
	static readonly Dictionary<string, WreckPiece[]> known = new( StringComparer.OrdinalIgnoreCase );

	public static void Clear()
	{
		lock ( known ) known.Clear();
	}

	/// <summary>The pieces of a model, by its mount path; none if the game has no list for it. Safe on any thread.</summary>
	public static WreckPiece[] Of( He2Mount mount, string model )
	{
		lock ( known )
			if ( known.TryGetValue( model, out var done ) ) return done;
		var pieces = Read( mount, model );
		lock ( known ) return known[model] = pieces;
	}

	static WreckPiece[] Read( He2Mount mount, string model )
	{
		var path = model.Replace( mount.Asset( "" ), "", StringComparison.OrdinalIgnoreCase );
		int cut = path.LastIndexOf( '/' );
		var name = path[(cut + 1)..].Replace( ".vmdl", "", StringComparison.OrdinalIgnoreCase );
		if ( cut < 0 || mount.Library.Get( path[..cut] ) is not { } home || List( mount, home, name ) is not { } entry ) return [];

		var pieces = new List<WreckPiece>();
		try
		{
			var bones = SkeletonPxd.Read( entry.Read() );
			var pose = bones.ModelBindPose();
			for ( int i = 0; i < pose.Length; i++ )
			{
				int end = bones.Names[i].IndexOf( "__", StringComparison.Ordinal );
				if ( end < 0 ) continue;
				var piece = bones.Names[i][..end];
				// The robots of Cyber Space break into pieces as see-through as they are.
				var file = mount.Library.Resolve( entry.Archive, piece, "model" ) ?? mount.Library.Resolve( entry.Archive, piece + "_hologram", "model" );
				if ( file is null ) continue;
				int parent = bones.Parents[i];
				pieces.Add( new( mount.Asset( MountPaths.Of( file, ".vmdl" ) ), Place( pose[i] ), parent > 0 ? bones.Names[parent] : null, Place( bones.BindPose[i] ) ) );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"{entry.Archive.Key}/{entry.Name}: {e.GetType().Name}: {e.Message}" );
		}
		return [.. pieces];
	}

	/// <summary>The list of a model: several that only differ by a number share one, whose name leaves the number out.</summary>
	static PacEntry List( He2Mount mount, PacArchive home, string name )
	{
		foreach ( var known in new[] { name, Regex.Replace( name, @"_?\d+(?=(_[A-Z])?$)", "" ), name + "_1", Regex.Replace( name, "_b$", "_a" ) } )
			if ( mount.Library.Resolve( home, known + "_brk", "skl.pxd" ) is { } entry ) return entry;
		return null;
	}

	static Transform Place( BoneTransform at ) => He2Space.Transform( at.Position, at.Rotation, at.Scale );
}
