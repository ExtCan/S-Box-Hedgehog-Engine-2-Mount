using System;

namespace HedgehogEngine2;

/// <summary>
/// Finds where an ordinary player appears in a stage. The game's own start often lies high in the air or is meant for a
/// character already running, so a player of the sandbox is put on the nearest solid ground of the run instead.
/// </summary>
static class StageSpawn
{
	const float M = He2Space.Scale;

	/// <summary>Objects that stand on the run or close over it.</summary>
	static readonly string[] Landmarks = ["PointMarker", "DashPanel", "Spring", "Ring", "SuperRing", "GoalRing"];

	/// <summary>Adds the spawn point under a stage's root, after everything else is placed.</summary>
	public static void Place( GameObject root )
	{
		var info = root.Components.Get<StageInfo>( FindMode.EverythingInSelf );
		if ( info is null ) return;
		var objects = root.GetComponentsInChildren<StageObject>( true ).ToList();
		var start = info.HasStart ? info.Start : new Transform( objects.FirstOrDefault()?.WorldPosition ?? Vector3.Zero );
		var (at, yaw, how) = Choose( new SpawnGround( root, info ), objects, start, info.StartType ) ?? Ledge( root, start );
		var go = new GameObject( root, true, "Spawn" ) { WorldPosition = at + Vector3.Up * 4, WorldRotation = Rotation.FromYaw( yaw ) };
		go.AddComponent<SpawnPoint>();
		StageSteps.Begin( info.Code, $"the spawn point is {how}, {at.Distance( start.Position ) / M:0} m from the game's start" );
	}

	/// <summary>
	/// A run of nothing but rails, which begins with a fall onto the first of them: an unseen ledge a few steps behind the
	/// start, as the game itself has under others, holds whoever isn't one of its characters yet.
	/// </summary>
	static (Vector3 At, float Yaw, string How) Ledge( GameObject root, Transform start )
	{
		var ledge = new GameObject( root, true, "Ledge" ) { WorldPosition = start.Position - start.Rotation.Forward.WithZ( 0 ).Normal * 6 * M + Vector3.Down * 2 * M };
		ledge.WorldRotation = Rotation.FromYaw( start.Rotation.Yaw() );
		ledge.Tags.Add( "world" );
		var box = ledge.AddComponent<BoxCollider>();
		(box.Scale, box.Center, box.Static) = (new Vector3( 8, 6, 0.5f ) * M, Vector3.Down * 0.25f * M, true);
		return (ledge.WorldPosition, start.Rotation.Yaw(), "on a ledge of ours, because there is no ground at all");
	}

	static (Vector3 At, float Yaw, string How)? Choose( SpawnGround ground, List<StageObject> objects, Transform start, string startType )
	{
		// Level ground first; a slope one can still stand on if there is none.
		foreach ( float level in new[] { 0.85f, 0.7f } )
			if ( Search( ground, objects, start, startType, level ) is { } found ) return found;
		return null;
	}

	static (Vector3 At, float Yaw, string How)? Search( SpawnGround ground, List<StageObject> objects, Transform start, string startType, float level )
	{
		float facing = start.Rotation.Yaw();
		// Some runs of Cyber Space begin in a gate: he has already come out of it, or its splinters would be all around him.
		if ( objects.Any( o => o.Class == "PortalGate" && o.WorldPosition.Distance( start.Position ) < 3 * M ) )
			foreach ( float ahead in new[] { 8f, 6, 4 } )
				if ( ground.Under( start.Position + start.Rotation.Forward * ahead * M, 1 * M, 6 * M, level ) is { } outside ) return (outside, facing, "before the gate of the start");
		// A run that starts with a fall lands far below.
		if ( ground.Under( start.Position, 1 * M, (startType == "FALL" ? 120 : 6) * M, level ) is { } under ) return (under, facing, "under the start");

		foreach ( var near in objects.Where( o => Landmarks.Contains( o.Class ) ).OrderBy( o => o.WorldPosition.DistanceSquared( start.Position ) ).Take( 800 ) )
		{
			// Whoever arrived right on one of these would be shot away: a few steps before it, where one comes from.
			var place = near.WorldPosition;
			if ( near.Class == "DashPanel" ) place -= near.WorldRotation.Forward.WithZ( 0 ).Normal * 5 * M;
			else if ( near.Class == "Spring" ) place += (start.Position - place).WithZ( 0 ).Normal * 4 * M;
			if ( ground.Under( place, 1 * M, 5 * M, level ) is not { } spot ) continue;
			// Checkpoints and dash panels point along the run; otherwise the run leads away from the start.
			var way = (spot - start.Position).WithZ( 0 );
			// Checkpoints that are met head on look back at whoever comes.
			float back = near.Class == "PointMarker" && !near.Values.Text( "StageType" ).StartsWith( "SIDEVIEW" ) ? 180 : 0;
			float yaw = near.Class is "PointMarker" or "DashPanel" ? near.WorldRotation.Yaw() + back : way.Length > 3 * M ? Rotation.LookAt( way.Normal ).Yaw() : facing;
			return (spot, yaw, $"at a {near.Class}");
		}

		foreach ( float radius in new[] { 3f, 8, 16, 32, 64 } )
			for ( int i = 0; i < 12; i++ )
				if ( ground.Under( start.Position + Rotation.FromYaw( facing + i * 30 ).Forward * radius * M, 2 * M, 150 * M, level ) is { } spot )
					return (spot, facing, "beside the start");

		return null;
	}
}

/// <summary>
/// The floors of a stage that is still being built. Physics only knows them once the scene runs, so this asks the collision
/// models' own triangles.
/// </summary>
sealed class SpawnGround
{
	const float M = He2Space.Scale;
	const float Cell = 8 * M;

	/// <summary>One placed collision model; its triangles are moved into the world and sorted into cells when first asked.</summary>
	sealed class Patch( Model model, Transform place, BBox box, Vector3[] ready = null )
	{
		public BBox Box => box;
		Vector3[] corners;
		Dictionary<(int, int), List<int>> cells;
		/// <summary>Triangles too wide to sort: a sea's floor can be one triangle that reaches over millions of cells.</summary>
		List<int> wide;

		/// <summary>The triangles over one point of the map, three corners each.</summary>
		public IEnumerable<(Vector3, Vector3, Vector3)> At( float x, float y )
		{
			if ( cells is null ) Sort();
			foreach ( int i in wide ) yield return (corners[i], corners[i + 1], corners[i + 2]);
			if ( !cells.TryGetValue( (Index( x ), Index( y )), out var list ) ) yield break;
			foreach ( int i in list ) yield return (corners[i], corners[i + 1], corners[i + 2]);
		}

		static int Index( float v ) => (int)MathF.Floor( v / Cell );

		void Sort()
		{
			var all = new List<Vector3>( ready ?? [] );
			foreach ( var part in model?.Physics.Parts ?? [] )
			{
				foreach ( var mesh in part.Meshes )
				{
					var vertices = mesh.GetVertices();
					foreach ( int i in mesh.GetIndices() ) all.Add( place.PointToWorld( part.Transform.PointToWorld( vertices[i] ) ) );
				}
				// A floor made of convex pieces: their tops.
				foreach ( var hull in part.Hulls ) all.AddRange( Top( hull.Bounds ).Select( v => place.PointToWorld( part.Transform.PointToWorld( v ) ) ) );
			}
			corners = all.ToArray();
			cells = new();
			wide = new();
			for ( int i = 0; i < corners.Length; i += 3 )
			{
				var (a, b, c) = (corners[i], corners[i + 1], corners[i + 2]);
				int left = Index( MathF.Min( a.x, MathF.Min( b.x, c.x ) ) ), right = Index( MathF.Max( a.x, MathF.Max( b.x, c.x ) ) );
				int low = Index( MathF.Min( a.y, MathF.Min( b.y, c.y ) ) ), high = Index( MathF.Max( a.y, MathF.Max( b.y, c.y ) ) );
				if ( (long)(right - left + 1) * (high - low + 1) > 256 ) { wide.Add( i ); continue; }
				for ( int x = left; x <= right; x++ )
					for ( int y = low; y <= high; y++ )
					{
						if ( !cells.TryGetValue( (x, y), out var list ) ) cells[(x, y)] = list = new();
						list.Add( i );
					}
			}
		}
	}

	/// <summary>The two triangles of a box's upper side.</summary>
	static Vector3[] Top( BBox box )
	{
		var (a, b) = (box.Mins, box.Maxs);
		Vector3 near = new( a.x, a.y, b.z ), right = new( b.x, a.y, b.z ), left = new( a.x, b.y, b.z );
		return [near, right, b, near, b, left];
	}

	readonly List<Patch> floors = new(), deadly = new();
	readonly IslandGround island;
	readonly StageInfo stage;

	public SpawnGround( GameObject root, StageInfo stage )
	{
		this.stage = stage;
		island = root.GetComponentsInChildren<IslandGround>( true ).FirstOrDefault();
		foreach ( var collider in root.GetComponentsInChildren<ModelCollider>( true ) )
		{
			var go = collider.GameObject;
			if ( collider.Model?.Physics is null ) continue;
			List<Patch> into;
			if ( go.Tags.Has( "death" ) || go.Tags.Has( "damage" ) ) into = deadly;
			else if ( collider.IsTrigger || go.Tags.Has( "playerclip" ) || go.Tags.Has( "he2camera" ) ) continue;
			// The stage's own ground, and the floors its objects lay.
			else if ( go.Tags.Has( "world" ) || go.Components.Get<StageObject>( FindMode.EverythingInSelfAndAncestors )?.Class?.Contains( "Floor" ) == true ) into = floors;
			else continue;
			var place = go.WorldTransform;
			var box = BBox.FromPoints( collider.Model.PhysicsBounds.Corners.Select( c => place.PointToWorld( c ) ) );
			into.Add( new Patch( collider.Model, place, box ) );
		}
		// Floors that are plain boxes. Eleven runs of Cyber Space begin on one that can't be seen.
		bool blocks = He2Mount.Find( stage.Game )?.Game == He2Game.Frontiers;
		foreach ( var collider in root.GetComponentsInChildren<BoxCollider>( true ) )
		{
			var go = collider.GameObject;
			if ( collider.IsTrigger || go.Components.Get<StageObject>( FindMode.EverythingInSelfAndAncestors ) is not { Class: not null } thing ) continue;
			if ( !thing.Class.Contains( "Floor" ) && !(blocks && thing.Class == "BlockObject" && thing.Values.Flag( "initial" )) ) continue;
			var place = go.WorldTransform;
			var top = Top( BBox.FromPositionAndSize( collider.Center, collider.Scale ) ).Select( v => place.PointToWorld( v ) ).ToArray();
			floors.Add( new Patch( null, place, BBox.FromPoints( top ), top ) );
		}
	}

	/// <summary>The highest surface under a point of the map, between two heights: its height and how level it is.</summary>
	static (float Z, float Level)? Highest( List<Patch> patches, float x, float y, float top, float bottom )
	{
		(float Z, float Level)? best = null;
		foreach ( var patch in patches )
		{
			var box = patch.Box;
			if ( x < box.Mins.x || x > box.Maxs.x || y < box.Mins.y || y > box.Maxs.y || box.Mins.z > top || box.Maxs.z < (best?.Z ?? bottom) ) continue;
			foreach ( var (a, b, c) in patch.At( x, y ) )
			{
				float area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
				if ( MathF.Abs( area ) < 0.01f ) continue;
				float u = ((x - a.x) * (c.y - a.y) - (c.x - a.x) * (y - a.y)) / area, v = ((b.x - a.x) * (y - a.y) - (x - a.x) * (b.y - a.y)) / area;
				if ( u < 0 || v < 0 || u + v > 1 ) continue;
				float z = a.z + u * (b.z - a.z) + v * (c.z - a.z);
				if ( z > top || z < bottom || best is { } found && z <= found.Z ) continue;
				best = (z, MathF.Abs( Vector3.Cross( b - a, c - a ).Normal.z ));
			}
		}
		return best;
	}

	/// <summary>The highest floor under a point, an island's ground included.</summary>
	(float Z, float Level)? Floor( float x, float y, float top, float bottom )
	{
		var best = Highest( floors, x, y, top, bottom );
		return island?.At( x, y ) is { } ground && ground.Z <= top && ground.Z >= (best?.Z ?? bottom) ? ground : best;
	}

	/// <summary>
	/// A place to stand under a point, or null: ground at least as level as asked that is more than a beam, with room for a
	/// body, above the stage's death height and not inside something deadly. On a slope the place is raised to where the
	/// highest corner of a player's box rests.
	/// </summary>
	public Vector3? Under( Vector3 point, float above, float below, float level )
	{
		const float Half = 18, Body = 80;
		if ( Floor( point.x, point.y, point.z + above, point.z - below ) is not { } hit || hit.Level < level ) return null;
		float rests = hit.Z;
		foreach ( var (x, y) in new[] { (Half, Half), (-Half, Half), (Half, -Half), (-Half, -Half) } )
		{
			if ( Floor( point.x + x, point.y + y, hit.Z + 40, hit.Z - 40 ) is not { } corner || corner.Level < level ) return null;
			rests = MathF.Max( rests, corner.Z );
		}
		var spot = point.WithZ( rests );
		if ( stage.IsLost( spot + Vector3.Down * M ) ) return null;
		if ( Floor( spot.x, spot.y, spot.z + Body, spot.z + 2 ) is not null ) return null;
		if ( Highest( deadly, spot.x, spot.y, MathF.Max( point.z + above, spot.z + 3 * M ), spot.z - 16 ) is not null ) return null;
		return spot;
	}
}
