using System;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>
/// The game's surface under a trace's hit. The physics engine sorts the triangles of a mesh its own way, so the number in
/// a trace is not the number of the game's face: the shape's own list is matched to the game's by its corners, once.
/// </summary>
static class StageSurfaces
{
	// Held weakly: a stage that is gone takes its lists with it.
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PhysicsShape, CollisionSurface[]> shapes = new();
	static readonly Dictionary<string, Dictionary<(int, int, int), CollisionSurface>> models = new();

	public static bool Read( SceneTraceResult trace, out CollisionSurface surface )
	{
		// An island's ground and its plants aren't models: they know themselves what they are made of.
		if ( IslandGround.Read( trace, out surface ) || PlantCollider.Read( trace, out surface ) ) return true;
		if ( !trace.Hit || !trace.Shape.IsValid() || trace.GameObject?.Components.Get<StageGround>() is not { } ground ) return false;
		if ( !shapes.TryGetValue( trace.Shape, out var list ) ) shapes.Add( trace.Shape, list = Match( trace.Shape, ground ) );
		if ( trace.Triangle < 0 || trace.Triangle >= list.Length ) return false;
		surface = list[trace.Triangle];
		return true;
	}

	/// <summary>The surfaces in the order the engine counts the shape's triangles.</summary>
	static CollisionSurface[] Match( PhysicsShape shape, StageGround ground )
	{
		var faces = Faces( ground.Source );
		if ( faces.Count == 0 ) return [];
		shape.Triangulate( out var points, out var indices );
		var list = new CollisionSurface[indices.Length / 3];
		var scale = ground.WorldScale;
		for ( int i = 0; i < list.Length; i++ )
			faces.TryGetValue( Key( points[indices[i * 3]] / scale, points[indices[i * 3 + 1]] / scale, points[indices[i * 3 + 2]] / scale ), out list[i] );
		return list;
	}

	/// <summary>A collision model's faces, found again by their three corners in any order.</summary>
	static Dictionary<(int, int, int), CollisionSurface> Faces( string source )
	{
		if ( models.TryGetValue( source, out var known ) ) return known;
		var result = models[source] = new();
		// mount://<game>/<archive>/<name>_collision.vmdl
		var parts = source.Split( '/' );
		if ( parts.Length <= 3 || He2Mount.Find( parts[2] ) is not { } host ) return result;
		var name = parts[^1];
		if ( host.Library.Get( string.Join( '/', parts[3..^1] ) )?.Find( name[..^"_collision.vmdl".Length], LevelResources.CollisionExtension ) is not { } entry ) return result;
		var mesh = CollisionModel.Triangles( BulletMesh.Read( entry.Read() ), StageVolumeKind.Solid );
		for ( int i = 0; i < mesh.Faces.Count; i++ )
			result[Key( mesh.Vertices[mesh.Indices[i * 3]], mesh.Vertices[mesh.Indices[i * 3 + 1]], mesh.Vertices[mesh.Indices[i * 3 + 2]] )] = mesh.Faces[i];
		return result;
	}

	static (int, int, int) Key( Vector3 a, Vector3 b, Vector3 c )
	{
		static (int X, int Y, int Z) Round( Vector3 v ) => ((int)MathF.Round( v.x * 4 ), (int)MathF.Round( v.y * 4 ), (int)MathF.Round( v.z * 4 ));
		var (p, q, r) = (Round( a ), Round( b ), Round( c ));
		return (p.X + q.X + r.X, p.Y + q.Y + r.Y, p.Z + q.Z + r.Z);
	}

	public static void Forget()
	{
		models.Clear();
		shapes.Clear();
	}
}
