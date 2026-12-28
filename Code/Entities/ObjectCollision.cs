using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>The solid shape the game made for one of its objects (a <c>.btmesh</c>), as a model without anything to see.</summary>
sealed class ObjectCollisionLoader( PacEntry entry ) : ResourceLoader<He2Mount>
{
	/// <summary>Where the shape of a file is mounted. Its own folder, because models of the same name exist.</summary>
	public static string PathOf( PacEntry entry ) => $"objects/collision/{entry.Archive.Key}/{entry.Name}.vmdl";

	/// <summary>True for shapes of objects and their pieces, false for the ground of a stage.</summary>
	public static bool IsObject( PacEntry entry ) => entry.Name.Contains( "_obj_" ) || entry.Name.Contains( "_brk" ) || entry.Name.Contains( "_gismo_" );

	protected override async Task<object> LoadAsync()
	{
		var builder = await GameTask.RunInThreadAsync( () =>
		{
			var file = BulletMesh.Read( entry.Read() );
			var made = Model.Builder.WithName( Path );
			foreach ( var shape in file.Shapes )
			{
				var points = shape.Vertices.Select( He2Space.Position ).ToList();
				if ( shape.IsConvex ) made.AddCollisionHull( points );
				else made.AddCollisionMesh( points, shape.Indices.ToList() );
			}
			foreach ( var p in file.Primitives )
			{
				var place = He2Space.Transform( p.Position, p.Rotation );
				var size = p.Dimensions * He2Space.Scale;
				if ( p.Type == BulletPrimitiveType.Sphere ) made.AddCollisionSphere( size.X, place.Position );
				else if ( p.Type == BulletPrimitiveType.Box ) made.AddCollisionBox( new Vector3( size.Z, size.X, size.Y ), place.Position, place.Rotation );
				else made.AddCollisionCapsule( place.PointToWorld( Vector3.Up * -size.Y ), place.PointToWorld( Vector3.Up * size.Y ), size.X );
			}
			return made;
		} );
		await GameTask.MainThread();
		return builder.Create();
	}
}
