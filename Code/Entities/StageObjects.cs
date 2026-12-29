using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	/// <summary>Stages whose object layers are read but not placed yet.</summary>
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StageBuild, StageObjectPlacer> placers = new();

	// Reads the layers the stage's designers worked in and names the models the objects in them need.
	partial void ListObjectModels( StageBuild stage, ICollection<string> models )
	{
		foreach ( var model in placers.GetValue( stage, s => new StageObjectPlacer( s ) ).Models ) models.Add( model );
	}

	// Puts every object in its place: one parent object per layer, one child per placement.
	partial void PlaceObjects( StageBuild stage )
	{
		placers.GetValue( stage, s => new StageObjectPlacer( s ) ).Place();
		placers.Remove( stage );
	}

	partial void RegisterEntities( MountContext context )
	{
		foreach ( var archive in Library.Archives )
			foreach ( var entry in archive.OfExtension( "btmesh" ) )
				if ( ObjectCollisionLoader.IsObject( entry ) )
					context.Add( ResourceType.Model, ObjectCollisionLoader.PathOf( entry ).Replace( ".vmdl", "" ), new ObjectCollisionLoader( entry ) { Flags = ResourceFlags.DeveloperOnly } );
		RegisterObjectSpawns( context );
	}

	partial void ShutdownEntities()
	{
		ShapedModel.Clear();
		Wreckage.Clear();
		StageRules.Clear( this );
		GoalGimmick.Clear();
		HintGimmick.Clear();
	}
}

/// <summary>Turns the placements of a stage into game objects.</summary>
sealed class StageObjectPlacer
{
	/// <summary>One object of the design files, with everything that can be worked out before the scene exists.</summary>
	sealed record Placement( WorldObject Source, string Parameters, List<LookPart> Parts );

	readonly StageBuild stage;
	readonly ObjectFiles files;
	readonly List<(string Name, List<Placement> Objects)> layers = new();

	/// <summary>Reads and decodes the layers. Safe on any thread.</summary>
	public StageObjectPlacer( StageBuild stage )
	{
		this.stage = stage;
		// The world a stage belongs to: w01 for w01a11, in Sonic Frontiers w6 for w6d01.
		var home = new string( stage.Row.ResourceCode.TakeWhile( ( c, i ) => i == 0 || char.IsAsciiDigit( c ) ).ToArray() );
		// Floors and a few other objects are in an archive that common ones name as their parent; the stage's list leaves it out.
		var more = new[] { $"stage/{home}_floor", $"stage/{home}_common", "stage/ObjectStage", "stage/w01_floor", "ObjectDistortion" }.Select( stage.Host.Library.Get ).Where( a => a is not null ).ToList();
		PacEntry Find( string name, string extension ) => stage.Find( name, extension ) ?? more.Select( a => a.Find( name ?? "", extension ) ).FirstOrDefault( e => e is not null );
		string Path( string name ) => stage.ModelPath( name ) ?? (Find( name, "model" ) is { } entry ? stage.Host.Asset( MountPaths.Of( entry, ".vmdl" ) ) : null);
		files = new ObjectFiles( stage.Host, Path, Find, home, StageObjects.FloorSizes( stage.Host ) );

		var entries = stage.Archives.GeditArchives.Select( stage.Host.Library.Get ).Where( a => a is not null ).SelectMany( a => a.OfExtension( "gedit" ) ).ToList();
		var set = ObjectWorldSet.Read( entries, stage.Host.Templates, ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) );
		foreach ( var error in set.Errors.Take( 20 ) ) Log.Warning( $"{stage.Row.Name}: {error}" );
		foreach ( var world in set.Worlds )
		{
			var objects = new List<Placement>();
			foreach ( var source in world.Objects )
			{
				var parameters = source.Parameters is null ? "" : StageParameters.Write( source.Parameters );
				objects.Add( new Placement( source, parameters, ObjectLooks.Of( source.Type, new StageParameters( parameters ), files ) ) );
			}
			layers.Add( (world.FileName, objects) );
		}

		var all = layers.SelectMany( l => l.Objects ).ToList();
		var builder = new StagePathBuilder( all.Select( o => (o.Source, o.Parameters) ), around: stage.Host.Game == He2Game.Frontiers );
		// Paths joined into a longer one don't count on their own.
		var joined = all.Where( o => o.Source.Type == "PathConnector" ).SelectMany( o => new StageParameters( o.Parameters ).Ids( "pathList" ).Select( id => (id, o.Source.Id) ) ).ToList();
		foreach ( var placement in all )
			if ( placement.Source.Type.StartsWith( "Path" ) && !joined.Any( j => j.id == placement.Source.Id ) && builder.Build( placement.Source.Id ) is { } line )
				paths[placement.Source] = line;
		foreach ( var (part, whole) in joined )
			if ( all.FirstOrDefault( o => o.Source.Id == part )?.Parameters is { } first ) railSettings.TryAdd( whole, new StageParameters( first ) );

		foreach ( var entry in stage.OfExtension( "path" ) )
			try { drawn.AddRange( HedgehogEngine2.Formats.Level.SplinePathFile.Read( entry.Read() ).Paths ); }
			catch ( Exception e ) { Log.Warning( $"{entry.Name}.path: {e.Message}" ); }
	}

	/// <summary>The paths drawn with objects, and those the game stores ready-made.</summary>
	readonly Dictionary<WorldObject, PathLine> paths = new();
	readonly List<HedgehogEngine2.Formats.Level.SplinePath> drawn = new();
	readonly Dictionary<Guid, StageParameters> railSettings = new();

	/// <summary>Mount paths of the models the objects show and stand on.</summary>
	public IEnumerable<string> Models => layers.SelectMany( l => l.Objects ).SelectMany( o => o.Parts ).SelectMany( p => new[] { p.Shape is null ? p.Model : null, p.Collision } )
		.Concat( layers.SelectMany( l => l.Objects ).Where( o => o.Source.Type == "Gismo" ).Select( o => files.Collision( files.Gismo( new StageParameters( o.Parameters ).Text( "name" ) ).Text( "collision.meshName" ) ) ) )
		.Concat( RailColours.SelectMany( c => new[] { RailPiece( c, 2 ) } ) )
		.Where( p => p is not null ).Distinct();

	static readonly string[] RailColours = ["Blue", "Red", "Yellow"];

	/// <summary>The rail of this world: the piece that is repeated (1) or the cap at its ends (2).</summary>
	string RailPiece( string colour, int part )
	{
		// Rail Canyon has a colour for every switchable rail.
		var own = files.World == "w02" ? $"w02_obj_grindrail_a_{(colour is "Red" ? 'r' : colour is "Yellow" ? 'y' : 'b')}0{part}" : $"{files.World}_obj_grindrail0{part}";
		return files.Model( own ) ?? files.Model( $"cmn_obj_grindrail0{part}" ) ?? files.Model( $"cmnisl_obj_grindrail0{part}" );
	}

	public void Place()
	{
		var root = new GameObject( stage.Root, true, "Objects" );
		var called = Called();
		var near = stage.Archives.GeditArchives.FirstOrDefault( a => stage.Host.Library.Get( a ) is not null );
		foreach ( var (name, objects) in layers )
		{
			// Some layers wait until the game asks for them.
			var layer = new GameObject( root, HedgehogEngine2.Formats.Level.StageLayers.StartsOn( stage.Row, name ), name );
			var made = new Dictionary<WorldObject, GameObject>();
			foreach ( var (source, parameters, parts) in objects )
			{
				var go = made[source] = new GameObject( layer, true, string.IsNullOrEmpty( source.Name ) ? source.Type : source.Name );
				go.WorldTransform = He2Space.Transform( source.Transform.Position, source.Transform.Quaternion );
				var info = go.AddComponent<StageObject>();
				(info.Game, info.Class, info.ObjectId, info.Parameters) = (stage.Host.Ident, source.Type, source.Id, parameters);
				info.Called = called.Contains( source.Id );
				StageObjects.Dress( info, parts, files, stage.LoadedModel );
				// Only what can be seen or touched falls asleep; settings, paths and cameras are asked for from anywhere.
				bool everywhere = paths.ContainsKey( source ) || source.Type.Contains( "Camera" ) || source.Type.StartsWith( "Path" ) || source.Type is "DimensionVolume" or "SideViewPathVolume" or "StartPosition" or "EventCondition" or "Pulley" or "OgreTrain";
				if ( !everywhere && (parts.Count > 0 || go.GetComponent<StageGimmick>( true ).IsValid()) )
					(info.Range, info.Spare) = (source.SpawnRange ?? 0, source.SpawnDistance ?? 0);
				if ( paths.TryGetValue( source, out var line ) ) AddPath( go, info, line );
				StageEffect.Add( info, stage.Host.Ident, near, source.SpawnRange ?? 0 );
				// The places of enemies look after their own distances.
				if ( EnemySpawner.Attach( info, source.SpawnRange, source.SpawnDistance ).IsValid() ) (info.Range, info.Spare) = (0, 0);
			}
			// Sonic Frontiers fixes some to others, such as the springs on walls that go up and down.
			foreach ( var (source, go) in made )
				// Layers that wait for the game are switched off, so what is switched off has to be found too.
				if ( source.Parent is { } holder && go.GetComponent<StageObject>( true ).Values is { } its && (its.Flag( "isConstrain" ) || its.Flag( "movable" )) ) go.SetParent( made[holder] );
		}

		var ready = new GameObject( root, true, "Paths" );
		foreach ( var spline in drawn )
		{
			var path = new GameObject( ready, true, spline.Name ).AddComponent<StagePath>();
			path.PathName = spline.Name;
			path.Kind = spline.Type == Formats.Level.SplinePathType.Grind || spline.Name.Contains( "@GR", StringComparison.OrdinalIgnoreCase ) ? StagePathKind.Grind
				: spline.Name.Contains( "objpath", StringComparison.OrdinalIgnoreCase ) ? StagePathKind.Object : StagePathKind.Guide;
			path.Points = spline.Positions.Select( He2Space.Position ).ToList();
			path.Ups = spline.Up.Select( He2Space.Direction ).ToList();
		}
	}

	/// <summary>The objects that others switch on: with an action, or, like the wind switches their rails, by naming them.</summary>
	HashSet<Guid> Called()
	{
		var ids = new HashSet<Guid>();
		foreach ( var (_, parameters, _) in layers.SelectMany( l => l.Objects ).Where( o => o.Source.Type == "WindRoadSwitch" ) )
			ids.UnionWith( new StageParameters( parameters ).Ids( "windRoadList" ) );
		foreach ( var (_, parameters, _) in layers.SelectMany( l => l.Objects ).Where( o => o.Parameters.Contains( "].action=On" ) ) )
		{
			var p = new StageParameters( parameters );
			foreach ( var list in p.Values.Keys.Where( k => k.EndsWith( "].action" ) ).ToArray() )
				if ( p.Is( list, "On" ) ) ids.UnionWith( p.Ids( list[..^"action".Length] + "objectIds" ) );
		}
		return ids;
	}

	/// <summary>Makes an object the path it describes, with a rail along it when it is one to grind on.</summary>
	void AddPath( GameObject go, StageObject info, PathLine line )
	{
		var p = info.Values;
		string set = info.Class == "PathConnector" ? "" : "setParameter.";
		var path = go.AddComponent<StagePath>();
		path.PathName = $"SetPath_{p.Whole( set + "pathUID" ):0000}";
		path.Kind = p.Text( set + "pathType" ) switch { "GR_PATH" => StagePathKind.Grind, "OBJ_PATH" => StagePathKind.Object, _ => StagePathKind.Guide };
		path.Closed = line.Closed;
		path.Points = line.Points.Select( v => go.WorldTransform.PointToLocal( He2Space.Position( v ) ) ).ToList();
		path.Ups = line.Ups.Select( v => go.WorldTransform.NormalToLocal( He2Space.Direction( v ) ) ).ToList();

		// Joined rails look like their first part.
		var look = info.Class == "PathConnector" ? railSettings.GetValueOrDefault( info.ObjectId ) ?? p : p;
		if ( path.Kind != StagePathKind.Grind || look.Flag( "setParameter.isNoneModel" ) ) return;
		var colour = look.Text( "setParameter.modelColor" );
		var rail = go.AddComponent<RailModel>();
		(rail.Source, rail.PieceLength) = (RailPiece( colour, 1 ), look.Number( "setParameter.grindUnitLength" ));

		var caps = look.Text( "setParameter.capVisible", "Both" );
		if ( line.Closed || stage.LoadedModel( RailPiece( colour, 2 ) ) is not { } cap ) return;
		if ( caps is "Both" or "Head" ) Cap( path.At( 0 ) );
		if ( caps is "Both" or "Tail" ) Cap( path.At( path.Length ) );

		void Cap( Transform at )
		{
			var end = new GameObject( go, true, "Cap" );
			end.WorldTransform = at.WithScale( 1 );
			end.AddComponent<ModelRenderer>().Model = cap;
		}
	}
}

/// <summary>Gives placed objects their models and behaviour, in stages as well as in the spawn menu.</summary>
static class StageObjects
{
	/// <summary>Adds what an object consists of and does. <paramref name="load"/> gives the model for a mount path.</summary>
	public static void Dress( StageObject info, List<LookPart> parts, ObjectFiles files, Func<string, Model> load )
	{
		var go = info.GameObject;
		var scale = ObjectLooks.ScaleOf( info.Class, info.Values );
		if ( scale != System.Numerics.Vector3.One ) go.WorldScale = He2Space.ScaleFactors( scale );

		var holders = new List<(LookPart, GameObject)>();
		foreach ( var part in parts )
		{
			var holder = go;
			if ( parts.Count > 1 || !part.IsPlain || part.Name is not null )
			{
				holder = new GameObject( go, part.Name is not ("On" or "Red" or "Shot"), part.Name ?? System.IO.Path.GetFileNameWithoutExtension( part.Model ) );
				holder.LocalTransform = part.Place;
			}
			holders.Add( (part, holder) );
			if ( part.Shape is null ) holder.AddComponent<ModelRenderer>().Model = load( part.Model );
			else
			{
				var shaped = holder.AddComponent<ShapedModel>();
				(shaped.Source, shaped.Shape) = (part.Model, part.Shape);
			}
		}
		new StageBehaviours( info, holders, files, load ).Add();
	}

	/// <summary>The sizes the letters of a floor stand for (X, Y, Z in metres).</summary>
	public static System.Numerics.Vector3[] FloorSizes( He2Mount host )
	{
		var table = (host.Library.Get( "ObjectCommon" ) ?? host.Library.Get( "stage/CyberObject" ))?.Find( "obj_floor", "rfl" ) is { } entry ? RflFile.Read( entry, host.Templates ).Root : null;
		var sizes = table?.GetArray( "sizeInfo" ).OfType<RflObject>().Select( s => new System.Numerics.Vector3( s.GetFloat( "length" ), s.GetFloat( "height" ), s.GetFloat( "width" ) ) ).ToArray();
		return sizes is { Length: > 0 } ? sizes : [new( 5, 2, 5 )];
	}
}
