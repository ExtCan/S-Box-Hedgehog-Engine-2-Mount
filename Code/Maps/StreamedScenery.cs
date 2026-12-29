using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;
using HedgehogEngine2.Formats.Materials;
using HedgehogEngine2.Formats.Models;

namespace HedgehogEngine2;

/// <summary>
/// Draws what a stage has too much of for objects of their own: its plants, and on an island of Sonic Frontiers all of the
/// scenery. An island's models take three gigabytes at full detail, and the engine never lets go of a model a mount has
/// loaded. So this makes its models itself: everything is there from the start the way it looks from afar, what comes near
/// the eye gets its fine levels of detail while one plays, and all of it is freed when the map is closed.
/// </summary>
[Title( "Streamed Scenery" ), Category( "Hedgehog Engine 2" ), Icon( "forest" )]
public sealed class StreamedScenery : Component, Component.ExecuteInEditor
{
	/// <summary>The mount's ident, and the stage's code.</summary>
	[Property] public string Game { get; set; }
	[Property] public string Stage { get; set; }

	/// <summary>Leaves the scenery alone: the map has it as objects.</summary>
	[Property] public bool OnlyPlants { get; set; }

	/// <summary>
	/// Everything nearer to the eye than this many metres has all its detail. A choice, not the game's, which has an island in
	/// memory whole: at 250 m the largest one takes 1.7 GB instead of 3.
	/// </summary>
	[Property, Range( 100, 1000 )] public float Near { get; set; } = 250;

	/// <summary>Megabytes of fine detail to keep when they are no longer near, so that turning back costs nothing.</summary>
	[Property] public float Kept { get; set; } = 600;

	/// <summary>How far away grass is drawn compared to the game, because it is what an island costs the graphics card most.</summary>
	[ConVar( "he2_grass_distance", ConVarFlags.Saved, Min = 0, Max = 1, Help = "How far the islands of Sonic Frontiers have grass and small flowers: 0 none, 1 as far as in the game. Counts from the next stage on." )]
	public static float GrassDistance { get; set; } = 0.5f;

	/// <summary>A model with all its places, or one kind of plant.</summary>
	sealed class Piece
	{
		public string Name;
		public PacEntry File;
		/// <summary>The models a plant is from near to far; null for scenery, whose file has all its levels.</summary>
		public IReadOnlyList<DensityDetail> Details;
		public Transform[] Places;
		/// <summary>The tiles of a meadow that grass is shown on.</summary>
		public List<(int, int)> Tiles = [];
		public bool OnlyShadow, NoShadow;

		/// <summary>What is always there, and what replaces it while one is near.</summary>
		public Model Far, Fine;
		public bool FarBlends, FineBlends, IsComplete, IsBroken;
		public long FineBytes;

		public BBox Bounds;
		public float Distance;
		public readonly List<SceneObject> Drawn = new();

		/// <summary>Sets how near the nearest one is to a point, in metres.</summary>
		public void Measure( Vector3 eye )
		{
			var (center, radius) = (Bounds.Center, Bounds.Size.Length / 2);
			float nearest = float.MaxValue;
			foreach ( var place in Places )
				nearest = MathF.Min( nearest, eye.Distance( place.PointToWorld( center ) ) - radius * MathF.Max( place.Scale.x, MathF.Max( place.Scale.y, place.Scale.z ) ) );
			Distance = nearest / He2Space.Scale;
		}
	}

	StageBuild stage;
	float[] ranges = [];
	/// <summary>Exchanged as a whole, never added to: the engine switches this on and off while a worker still reads.</summary>
	List<Piece> pieces = new();
	bool ready, busy, sowing;
	RealTimeUntil next;

	/// <summary>
	/// The grass of an island, how each kind of it looks, what grows on the tiles around the eye, and the kinds to look through
	/// because that has changed. All of one kind is drawn as one object: with one for each tile a frame took half as long again.
	/// </summary>
	Meadow meadow;
	float grassReach;
	readonly Dictionary<int, Piece> grasses = new();
	readonly Dictionary<(int Column, int Row), Dictionary<int, List<Transform>>> tiles = new();
	readonly Queue<int> changed = new();
	Vector3 sownAround;
	Vector3 editorEye;

	/// <summary>Whether a stage is one of the islands, which are too large to be loaded whole.</summary>
	public static bool IsIsland( StageRow row ) => row.HasAttr( "heightfield" ) && !row.HasAttr( "minigame" );

	/// <summary>Adds what a stage needs of it to a map that is being built.</summary>
	internal static void Place( StageBuild stage )
	{
		bool island = IsIsland( stage.Row );
		if ( !island && stage.OfExtension( "densitypointcloud" ).Count == 0 ) return;
		var go = new GameObject( stage.Root, true, island ? "Scenery" : "Plants" );
		var scenery = go.AddComponent<StreamedScenery>();
		(scenery.Game, scenery.Stage, scenery.OnlyPlants) = (stage.Host.Ident, stage.Row.Name, !island);
	}

	protected override async Task OnLoad( LoadingContext context )
	{
		context.Title = "Loading the scenery";
		if ( He2Mount.Find( Game ) is not { } host ) return;
		var (code, plantsOnly) = (Stage, OnlyPlants);
		StageSteps.Begin( code, "reading what stands where" );
		var rocks = await GameTask.RunInThreadAsync( () => Read( host, code, plantsOnly ) );
		await GameTask.MainThread();
		if ( !this.IsValid() || stage is null ) return;
		if ( !plantsOnly && !Application.IsHeadless )
		{
			StageSteps.Begin( code, "reading what grows where" );
			await GameTask.RunInThreadAsync( ReadMeadow );
			await GameTask.MainThread();
			if ( !this.IsValid() ) return;
		}
		// A server without a screen only needs what one bumps into.
		if ( Application.IsHeadless ) pieces.Clear();

		// The far look of everything first, then what lies around the start in full.
		var start = StageInfo.Of( Scene ) is { HasStart: true } info ? info.Start.Position : WorldPosition;
		int done = 0;
		StageSteps.Begin( code, $"loading {pieces.Count} kinds of scenery as they look from afar" );
		await Each( pieces, 12, async piece =>
		{
			await Load( piece, fine: false );
			context.Title = $"Loading the scenery ({++done * 100 / pieces.Count}%)";
		} );
		foreach ( var piece in pieces ) piece.Measure( start );
		var around = pieces.Where( p => !p.IsComplete && p.Distance < Near ).OrderBy( p => p.Distance ).ToList();
		StageSteps.Begin( code, $"loading the {around.Count} of them around the start in full" );
		await Each( around, 8, piece => Load( piece, fine: true ) );
		if ( meadow is not null )
		{
			StageSteps.Begin( code, $"sowing {grasses.Count} kinds of grass around the start" );
			await Sow( start );
			while ( changed.TryDequeue( out int kind ) ) ShowGrass( kind, start );
		}
		StageSteps.Begin( code, $"making {rocks.Count} kinds of rocks and trunks solid" );
		await Each( rocks, 4, PlaceRocks );
		ready = true;
		StageSteps.Begin( code, "the scenery is there" );
	}

	protected override void OnEnabled() => Show( true );
	protected override void OnDisabled() => Show( false );

	void Show( bool on )
	{
		foreach ( var drawn in pieces.SelectMany( p => p.Drawn ) ) drawn.RenderingEnabled = on;
	}

	protected override void OnDestroy()
	{
		foreach ( var drawn in pieces.SelectMany( p => p.Drawn ) ) drawn.Delete();
		pieces.Clear();
	}

	protected override void DrawGizmos() => editorEye = Gizmo.CameraTransform.Position;

	protected override void OnUpdate()
	{
		if ( !ready ) return;
		var eye = Sandbox.Game.IsPlaying && Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : editorEye;
		if ( meadow is not null ) TendMeadow( eye );
		if ( busy || !next ) return;
		next = 0.25f;
		foreach ( var piece in pieces )
			if ( !piece.IsComplete ) piece.Measure( eye );

		var wanted = pieces.Where( p => !p.IsComplete && p.Fine is null && !p.IsBroken && p.Distance < Near ).OrderBy( p => p.Distance ).Take( 4 ).ToList();
		if ( wanted.Count > 0 )
		{
			_ = Refine( wanted );
			return;
		}
		// Nothing left to fetch: let go of what is too much, the farthest first.
		var spare = pieces.Where( p => p.Fine is not null && p.Distance > Near * 1.5f ).OrderByDescending( p => p.Distance ).ToList();
		long bytes = spare.Sum( p => p.FineBytes );
		foreach ( var piece in spare.TakeWhile( _ => bytes > Kept * 1024 * 1024 ) )
		{
			bytes -= piece.FineBytes;
			piece.Fine = null;
			Draw( piece );
		}
	}

	async Task Refine( List<Piece> wanted )
	{
		busy = true;
		await Each( wanted, 4, piece => Load( piece, fine: true ) );
		busy = false;
	}

	/// <summary>Has the grass keep up with the eye without holding up a frame.</summary>
	void TendMeadow( Vector3 eye )
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		while ( clock.Elapsed.TotalMilliseconds < 1.5 && changed.TryDequeue( out int kind ) ) ShowGrass( kind, eye );
		if ( changed.Count == 0 && !sowing ) _ = Sow( eye );
	}

	/// <summary>Sows the tiles that came near and forgets those left behind.</summary>
	async Task Sow( Vector3 eye )
	{
		// A step ahead of what can be seen, because it takes some frames until it is.
		float reach = GrassDistance > 0 ? grassReach + Meadow.Tile / 2 : -1;
		int around = (int)MathF.Ceiling( reach / Meadow.Tile ), column = (int)MathF.Floor( eye.y / He2Space.Scale / Meadow.Tile ), row = (int)MathF.Floor( eye.x / He2Space.Scale / Meadow.Tile );
		var wanted = new List<(int Column, int Row)>();
		for ( int dz = -around; dz <= around; dz++ )
			for ( int dx = -around; dx <= around; dx++ )
				if ( (column + dx, row + dz) is var tile && !tiles.ContainsKey( tile ) && Away( tile, eye ) < reach ) wanted.Add( tile );
		var left = tiles.Keys.Where( t => Away( t, eye ) > reach + Meadow.Tile ).ToList();
		if ( wanted.Count == 0 && left.Count == 0 && eye.Distance( sownAround ) < Meadow.Tile / 4 * He2Space.Scale ) return;

		sowing = true;
		try
		{
			var grown = await GameTask.RunInThreadAsync( () => wanted.ToDictionary( t => t, t => meadow.Sow( t.Column, t.Row ) ) );
			await GameTask.MainThread();
			if ( !this.IsValid() ) return;
			foreach ( var tile in left ) tiles.Remove( tile );
			foreach ( var (tile, kinds) in grown ) tiles[tile] = kinds;
			sownAround = eye;
			foreach ( int kind in grasses.Keys ) changed.Enqueue( kind );
		}
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			Log.Warning( $"{Stage}: sowing the grass failed: {e.GetType().Name}: {e.Message}" );
			meadow = null;
		}
		finally { sowing = false; }
	}

	/// <summary>The levels of detail that are left when something is only drawn for a share of its distance. They change where they do in the game.</summary>
	static List<DensityDetail> Within( IReadOnlyList<DensityDetail> details, float share )
	{
		float end = details.Count > 0 ? details[^1].Reach * share : 0;
		return details.Where( ( d, i ) => i == 0 || details[i - 1].Reach < end ).Select( d => d with { Reach = MathF.Min( d.Reach, end ) } ).ToList();
	}

	/// <summary>Shows a kind of grass on all tiles from which it can be seen.</summary>
	void ShowGrass( int kind, Vector3 eye )
	{
		var grass = grasses[kind];
		if ( grass.Far is null || grass.FarBlends ) return;
		float reach = GrassDistance > 0 ? grass.Details[^1].Reach + Meadow.Tile / 2 : -1;
		var near = tiles.Where( t => t.Value.ContainsKey( kind ) && Away( t.Key, eye ) < reach ).Select( t => t.Key ).ToList();
		if ( near.SequenceEqual( grass.Tiles ) ) return;
		grass.Tiles = near;
		if ( grass.Drawn.Count == 0 )
		{
			var many = new SceneModelInstances( Scene.SceneWorld, grass.Far ) { RenderingEnabled = Active };
			// The game's grass throws no shadow either.
			many.Flags.CastShadows = false;
			grass.Drawn.Add( many );
		}
		((SceneModelInstances)grass.Drawn[0]).SetInstances( near.SelectMany( t => tiles[t][kind] ).ToArray() );
	}

	/// <summary>How far the nearest edge of a tile is, metres.</summary>
	static float Away( (int Column, int Row) tile, Vector3 eye )
	{
		float x = eye.y / He2Space.Scale, z = eye.x / He2Space.Scale;
		float across = MathF.Max( MathF.Max( tile.Column * Meadow.Tile - x, x - (tile.Column + 1) * Meadow.Tile ), 0 );
		float along = MathF.Max( MathF.Max( tile.Row * Meadow.Tile - z, z - (tile.Row + 1) * Meadow.Tile ), 0 );
		return MathF.Sqrt( across * across + along * along );
	}

	/// <summary>Does something for every piece, several at a time, in order.</summary>
	static async Task Each<T>( IEnumerable<T> all, int together, Func<T, Task> act )
	{
		var queue = new Queue<T>( all );
		async Task Work()
		{
			while ( queue.TryDequeue( out var one ) ) await act( one );
		}
		await GameTask.WhenAll( Enumerable.Range( 0, together ).Select( _ => Work() ) );
	}

	/// <summary>Finds out what stands where; on a worker. Returns the plants one bumps into.</summary>
	List<Rocks> Read( He2Mount host, string code, bool plantsOnly )
	{
		var (rocks, found) = (new List<Rocks>(), new List<Piece>());
		var row = StageTable.Load( host.Library )?.Find( code );
		var levels = MasterLevel.Load( host.Library );
		if ( row is null || levels is null ) return rocks;
		var build = StageBuild.Open( host, row, levels );

		var settings = build.Find( row.Name, "rfl" ) ?? build.Find( row.ResourceCode, "rfl" );
		if ( settings is not null && build.Read( settings, _ => RflFile.Read( settings, host.Templates ) ) is { } file )
			ranges = file.Root.GetArray( "config.lod.layerRange" ).Select( r => RflValue.ToDouble( r, out double metres ) ? (float)metres : 0 ).ToArray();

		if ( !plantsOnly )
		{
			var placed = build.OfExtension( "pcmodel" ).SelectMany( c => build.Read( c, d => PointCloud.Read( d ) )?.Instances ?? [] );
			foreach ( var same in placed.GroupBy( i => i.ResourceName, StringComparer.OrdinalIgnoreCase ) )
			{
				var use = LevelResources.ModelUse( same.Key );
				if ( use == PointCloudModelUse.Occluder || (build.Find( same.Key, "terrain-model" ) ?? build.Find( same.Key, "model" )) is not { } model ) continue;
				found.Add( new()
				{
					Name = same.Key,
					File = model,
					Places = Sorted( same.Select( i => He2Space.Transform( i.Position, i.Orientation, i.Scale ) ) ),
					OnlyShadow = use == PointCloudModelUse.ShadowOnly,
					// Detailed models that have a simple shadow caster beside them cast none themselves.
					NoShadow = same.Key.Contains( "_noshadow" ),
				} );
			}
		}

		foreach ( var cloud in build.OfExtension( "densitypointcloud" ) )
		{
			// The places are in "w6d01_pointcloud", what grows there in "w6d01" beside it.
			if ( cloud.Archive.OfExtension( "densitysetting" ).FirstOrDefault() is not { } kinds || build.Read( kinds, d => DensitySettings.Read( d ) ) is not { } plants ) continue;
			var solid = new Dictionary<int, List<Transform>>();
			foreach ( var same in (build.Read( cloud, d => DensityPointCloud.Read( d ) )?.Instances ?? []).GroupBy( i => i.Group ) )
			{
				if ( same.Key >= plants.Groups.Count ) continue;
				var group = plants.Groups[same.Key];
				var places = Sorted( same.Select( i => He2Space.Transform( i.Position, i.Rotation, i.Scale ) ) );
				Add( group.Details, false );
				// A simpler model casts the shadow. Plants that have none, such as grass, cast no shadow.
				Add( group.Shadows, true );
				if ( group.Collision < 0 || group.Collision >= plants.Collisions.Count ) continue;
				// Leaves only rustle, and pebbles would be kicked away.
				if ( plants.Collisions[group.Collision].Kind is not (DensityCollisionKind.Solid or DensityCollisionKind.Trunk) ) continue;
				if ( !solid.TryGetValue( group.Collision, out var list ) ) solid[group.Collision] = list = new();
				list.AddRange( places );

				void Add( IReadOnlyList<DensityDetail> details, bool shadow )
				{
					if ( details.Select( d => build.Find( d.Model, "model" ) ).FirstOrDefault( e => e is not null ) is { } first )
						found.Add( new() { Name = details[0].Model, File = first, Details = details, Places = places, OnlyShadow = shadow, NoShadow = !shadow } );
				}
			}
			foreach ( var (index, places) in solid )
				if ( build.Find( plants.Collisions[index].Mesh, LevelResources.CollisionExtension ) is { } mesh )
					rocks.Add( new( mesh, plants.Collisions[index], places ) );
		}
		(stage, pieces) = (build, found);
		return rocks;
	}

	/// <summary>Finds out what grows on an island's meadows; on a worker.</summary>
	void ReadMeadow()
	{
		float share = Math.Clamp( GrassDistance, 0, 1 );
		if ( share <= 0 ) return;
		foreach ( var file in stage.OfExtension( "densitysetting" ) )
		{
			try
			{
				if ( stage.Read( file, d => DensitySettings.Read( d ) ) is not { } plants || Meadow.Read( stage, file, plants ) is not { } found ) continue;
				foreach ( int kind in found.Kinds )
				{
					var details = Within( plants.Groups[kind].Details, share );
					if ( details.Select( d => stage.Find( d.Model, "model" ) ).FirstOrDefault( e => e is not null ) is not { } first ) continue;
					grasses[kind] = new() { Name = details[0].Model, File = first, Details = details, Places = [], NoShadow = true };
				}
				if ( grasses.Count == 0 ) return;
				pieces = [.. pieces, .. grasses.Values];
				grassReach = grasses.Values.Max( g => g.Details[^1].Reach );
				meadow = found;
				return;
			}
			catch ( Exception e ) when ( e is not OperationCanceledException )
			{
				Log.Warning( $"{Stage}: {file.Name}: the meadows can't be read: {e.GetType().Name}: {e.Message}" );
			}
		}
	}

	/// <summary>Neighbours next to each other: the engine skips what is out of sight a batch at a time.</summary>
	static Transform[] Sorted( IEnumerable<Transform> places )
	{
		const float Tile = 64 * He2Space.Scale;
		return places.OrderBy( p => MathF.Floor( p.Position.x / Tile ) ).ThenBy( p => MathF.Floor( p.Position.y / Tile ) ).ToArray();
	}

	/// <summary>Makes a model, from the start or only as it looks from <see cref="Near"/> on, and shows it.</summary>
	async Task Load( Piece piece, bool fine )
	{
		if ( !this.IsValid() ) return;
		try
		{
			float from = fine || piece.Details is not null ? 0 : Near;
			var (geometry, complete) = await GameTask.RunInThreadAsync( () => Geometry( piece, from ) );
			await GameTask.MainThread();
			Model made = null;
			bool blends = false;
			if ( geometry.Parts.Count > 0 && stage is not null )
			{
				var materials = await GameTask.WhenAll( geometry.Parts.Select( p => stage.Host.LoadMaterial( piece.File.Archive, p.MaterialName, p.Slot ) ) );
				blends = materials.Any( Blends );
				var builder = await GameTask.RunInThreadAsync( () => He2Models.Build( piece.Name, geometry, materials ) );
				await GameTask.MainThread();
				made = StageSteps.Timed( Stage, $"the model {piece.Name}", builder.Create );
			}
			if ( !this.IsValid() ) return;
			if ( fine ) (piece.Fine, piece.FineBlends, piece.FineBytes, piece.IsBroken) = (made, blends, geometry.Parts.Sum( Bytes ), made is null);
			else (piece.Far, piece.FarBlends, piece.IsComplete) = (made, blends, complete);
			StageSteps.Timed( Stage, $"showing {piece.Places.Length} x {piece.Name}", () => Draw( piece ) );
		}
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			piece.IsBroken = true;
			Log.Warning( $"{Stage}: {piece.Name}: {e.GetType().Name}: {e.Message}" );
		}
	}

	/// <summary>The engine draws many places of a model as one object, but not when a part of it is see-through.</summary>
	static bool Blends( Material material ) => material.Flags.IsTranslucent
		|| material.GetFeature( "F_TRANSLUCENT" ) != 0 || material.GetFeature( "F_ADDITIVE_BLEND" ) != 0 || material.GetFeature( "F_MULTIPLY_BLEND" ) != 0;

	/// <summary>The engine keeps a mesh three times: twice in memory and once on the graphics card.</summary>
	static long Bytes( He2Part part ) => 3L * (part.Vertices.Count * (part.IsTrimmed ? 68 : 84) + part.Indices.Count * 4);

	bool Draw( Piece piece )
	{
		// Grass is shown on its own.
		if ( piece.Places.Length == 0 ) return false;
		var (model, blends) = piece.Fine is null ? (piece.Far, piece.FarBlends) : (piece.Fine, piece.FineBlends);
		bool together = piece.Drawn is [SceneModelInstances];
		if ( model is null || piece.Drawn.Count > 0 && together == blends )
		{
			foreach ( var drawn in piece.Drawn ) drawn.Delete();
			piece.Drawn.Clear();
			if ( model is null ) return false;
		}
		if ( piece.Drawn.Count > 0 )
		{
			foreach ( var drawn in piece.Drawn ) drawn.Model = model;
			return true;
		}
		if ( !blends )
		{
			var many = new SceneModelInstances( Scene.SceneWorld, model );
			many.SetInstances( piece.Places );
			piece.Drawn.Add( many );
		}
		else
			foreach ( var place in piece.Places ) piece.Drawn.Add( new SceneObject( Scene.SceneWorld, model, place ) );
		foreach ( var drawn in piece.Drawn )
		{
			drawn.Flags.CastShadows = !piece.NoShadow;
			drawn.Flags.ExcludeGameLayer = piece.OnlyShadow;
			drawn.RenderingEnabled = Active;
		}
		return true;
	}

	/// <summary>
	/// A model's levels of detail that are still in use at a distance in metres, and whether that is all of them. Every level
	/// is used up to its own distance: a plant's settings give it in metres, scenery as a number for the stage's list of them.
	/// </summary>
	(He2Geometry Geometry, bool Complete) Geometry( Piece piece, float from )
	{
		List<(ModelLod Level, float Reach)> all;
		if ( piece.Details is { } details )
			all = details.Select( d => (File: stage.Find( d.Model, "model" ), d.Reach) ).Where( d => d.File is not null )
				.Select( d => (ModelFile.Read( d.File.Read(), "model" ).Lods[0], d.Reach) ).ToList();
		else
		{
			var file = ModelFile.Read( piece.File.Read(), piece.File.Ext );
			all = file.Lods.Select( ( level, i ) => (level, Reach( file.CascadeLevel( i ) )) ).ToList();
		}
		var used = all.Where( l => l.Reach > from ).ToList();
		bool complete = used.Count == all.Count;
		// The engine has room for eight. The second finest goes, and the finest lasts for its distance too.
		int room = used.Count > 0 && used[^1].Reach < float.MaxValue ? 7 : 8;
		while ( used.Count > room )
		{
			used[0] = (used[0].Level, used[1].Reach);
			used.RemoveAt( 1 );
		}

		var result = new He2Geometry { IsTerrain = true };
		// What is gone before that distance still has to say how large it is.
		var drawn = used.Count > 0 ? used : all.TakeLast( 1 ).ToList();
		for ( int i = 0; i < drawn.Count; i++ ) Add( result, drawn[i].Level, i );
		piece.Bounds = BBox.FromBoxes( result.Parts.Select( p => p.Bounds ) );
		if ( used.Count == 0 ) result.Parts.Clear();
		else if ( used[^1].Reach < float.MaxValue && result.Parts.Count > 0 )
			result.Parts.Add( Nothing( result.Parts[0].MaterialName, used.Count, piece.Bounds ) );

		result.LodDistances = new float[used.Count + (used.Count > 0 && used[^1].Reach < float.MaxValue ? 1 : 0)];
		for ( int i = 1; i < result.LodDistances.Length; i++ ) result.LodDistances[i] = MathF.Max( SwitchAt( used[i - 1].Reach ), result.LodDistances[i - 1] + 0.01f );
		result.Trim( stage.Host.Library, piece.File.Archive );
		return (result, complete);
	}

	static void Add( He2Geometry result, ModelLod level, int number )
	{
		var parts = new Dictionary<(string, MeshRenderSlot), He2Part>();
		foreach ( var mesh in level.Meshes )
		{
			if ( mesh.VertexCount == 0 ) continue;
			var slot = mesh.Slot switch
			{
				MeshSlot.Transparent => MeshRenderSlot.Transparent,
				MeshSlot.PunchThrough => MeshRenderSlot.PunchThrough,
				MeshSlot.Special => MeshRenderSlot.Special,
				_ => MeshRenderSlot.Opaque,
			};
			if ( !parts.TryGetValue( (mesh.MaterialName, slot), out var part ) )
			{
				parts[(mesh.MaterialName, slot)] = part = new He2Part { MaterialName = mesh.MaterialName, Slot = slot, Lod = number };
				result.Parts.Add( part );
			}
			part.Add( mesh, mesh.DecodeVertices(), null );
		}
		foreach ( var part in parts.Values ) part.Bounds = BBox.FromPoints( part.Vertices.Select( v => v.Position ) );
	}

	/// <summary>What follows the last level of something that isn't drawn beyond it: a triangle without a size.</summary>
	static He2Part Nothing( string material, int level, BBox bounds )
	{
		var part = new He2Part { MaterialName = material, Lod = level, Bounds = bounds };
		var corner = new He2Vertex { Position = bounds.Center, Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ), Weights = new Color32( 255, 0, 0, 0 ) };
		part.Vertices.AddRange( [corner, corner, corner] );
		part.Indices.AddRange( [0, 1, 2] );
		return part;
	}

	/// <summary>Up to how many metres a level of detail is used, by its number in the game's file; 31 means always.</summary>
	float Reach( int level ) =>
		level is < 0 or >= 31 ? float.MaxValue : level < ranges.Length ? ranges[level] : 10 * level * level;

	/// <summary>
	/// The engine doesn't change levels at a distance but when 50 / (pixels a unit covers) passes a number. This is that number
	/// at a distance in metres, on a screen 1080 lines high and with the 60 degrees the game's camera sees from top to bottom.
	/// </summary>
	static float SwitchAt( float metres )
	{
		const float HalfView = 0.57735f, Lines = 1080;
		return 100 * HalfView / Lines * metres * He2Space.Scale;
	}

	/// <summary>A collision mesh of plants and where they stand.</summary>
	readonly record struct Rocks( PacEntry Mesh, DensityCollision Kind, List<Transform> Places );

	async Task PlaceRocks( Rocks rocks )
	{
		try
		{
			var (builder, surface) = await GameTask.RunInThreadAsync( () =>
			{
				var file = BulletMesh.Read( rocks.Mesh.Read() );
				var made = CollisionModel.Triangles( file, StageVolumeKind.Solid ).Faces.FirstOrDefault();
				if ( file.Shapes.Count > 0 && file.Shapes[0].IsConvex ) made = file.Shapes[0].SurfaceOf( 0 );
				return (CollisionModel.Build( rocks.Mesh.Name, file, StageVolumeKind.Solid ), made);
			} );
			await GameTask.MainThread();
			if ( !this.IsValid() ) return;
			var shape = He2Space.Transform( rocks.Kind.Offset, rocks.Kind.Rotation );
			var go = new GameObject( GameObject, true, rocks.Mesh.Name ) { Flags = GameObjectFlags.Hidden | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
			go.Tags.Add( "world" );
			go.AddComponent<PlantCollider>().Show( builder.Create(), rocks.Places.Select( p => p.ToWorld( shape ) ).ToArray(), surface );
		}
		catch ( Exception e ) when ( e is not OperationCanceledException )
		{
			Log.Warning( $"{Stage}: collision {rocks.Mesh.Name}: {e.GetType().Name}: {e.Message}" );
		}
	}
}

/// <summary>One collision shape at many places: the rocks or tree trunks of a kind.</summary>
[Hide]
public sealed class PlantCollider : Collider
{
	Model model;
	Transform[] places = [];
	CollisionSurface made;

	public override bool IsConcave => true;

	internal void Show( Model shape, Transform[] at, CollisionSurface surface )
	{
		(model, places, made) = (shape, at, surface);
		Surface = Surface.FindByName( CollisionModel.SurfaceName( surface.Material ) );
		RebuildImmediately();
	}

	/// <summary>What the rock or trunk a trace hit is made of, in the game's words. False when the trace hit something else.</summary>
	internal static bool Read( SceneTraceResult trace, out CollisionSurface surface )
	{
		surface = default;
		if ( !trace.Hit || trace.GameObject?.Components.Get<PlantCollider>() is not { } plants ) return false;
		surface = plants.made;
		return true;
	}

	protected override IEnumerable<PhysicsShape> CreatePhysicsShapes( PhysicsBody targetBody, Transform local )
	{
		if ( model?.Physics is null ) yield break;
		foreach ( var part in model.Physics.Parts )
			foreach ( var place in places )
			{
				var at = local.ToWorld( place ).ToWorld( part.Transform );
				foreach ( var hull in part.Hulls ) yield return targetBody.AddShape( hull, at, false );
				foreach ( var mesh in part.Meshes ) yield return targetBody.AddShape( mesh, at, false, false );
			}
	}
}
