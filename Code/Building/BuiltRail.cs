using System;
using System.Globalization;

namespace HedgehogEngine2;

/// <summary>What a built rail looks like: the rails of the game's stages.</summary>
public enum RailLook
{
	[Title( "Grind Rail" )] Common,
	[Title( "Space Colony ARK" )] SpaceColonyArk,
	[Title( "Rail Canyon, Blue" )] RailCanyonBlue,
	[Title( "Rail Canyon, Red" )] RailCanyonRed,
	[Title( "Rail Canyon, Yellow" )] RailCanyonYellow,
	[Title( "Kingdom Valley" )] KingdomValley,
	[Title( "Sunset Heights" )] SunsetHeights,
	[Title( "Chaos Island" )] ChaosIsland,
	[Title( "Radical Highway" )] RadicalHighway,
	[Title( "Wind Rail" )] Wind,
}

/// <summary>A rail through points a player set, to grind on like on the game's own.</summary>
[Title( "Built Rail" ), Group( "Hedgehog Engine 2 Building" ), Icon( "timeline" )]
public sealed class BuiltRail : BuiltThing, IHomingTarget
{
	/// <summary>The points in the space of this object: <c>x y z;x y z</c>. As text, so it can be saved, copied and sent as one.</summary>
	[Property, Hide, Sync] public string Corners { get; set; } = "";

	[Property, ClientEditable, Title( "Rail" )] public RailLook Look { get => (RailLook)look; set => look = (int)value; }

	/// <summary>Sent as a number: the engine can't send an enum that a mount declares.</summary>
	[Sync] int look { get; set; }

	/// <summary>Joins the last point to the first.</summary>
	[Property, ClientEditable, Sync, Title( "Closed Loop" )] public bool ClosedLoop { get; set; }

	/// <summary>0: straight from point to point.</summary>
	[Property, ClientEditable, Sync, Range( 0, 1 ), Title( "Roundness" )] public float Roundness { get; set; } = 1;

	protected override int Settings => HashCode.Combine( Corners, Look, ClosedLoop, Roundness );

	string readFrom;
	List<Vector3> read = new();

	/// <summary>The points in the space of this object.</summary>
	public IReadOnlyList<Vector3> Points
	{
		get
		{
			if ( readFrom == Corners ) return read;
			readFrom = Corners;
			return read = (Corners ?? "").Split( ';', StringSplitOptions.RemoveEmptyEntries ).Select( Vector3.Parse ).ToList();
		}
	}

	public override IReadOnlyList<Vector3> Handles => Points.Select( p => WorldTransform.PointToWorld( p ) ).ToList();

	internal void SetPoints( IEnumerable<Vector3> world ) =>
		Corners = string.Join( ';', world.Select( p => WorldTransform.PointToLocal( p ) ).Select( p => string.Create( CultureInfo.InvariantCulture, $"{p.x:0.##} {p.y:0.##} {p.z:0.##}" ) ) );

	bool Loops => ClosedLoop && Points.Count > 2;

	/// <summary>The path one grinds on; null as long as there is only one point.</summary>
	public StagePath Path { get; private set; }

	/// <summary>The game's names of the piece that is repeated and of what stands at its ends.</summary>
	static (string[] Piece, string[] Start, string[] End) Models( RailLook look ) => look switch
	{
		RailLook.SpaceColonyArk => Of( "w01_obj_grindrail" ),
		RailLook.RailCanyonBlue => Of( "w02_obj_grindrail_a_b" ),
		RailLook.RailCanyonRed => Of( "w02_obj_grindrail_a_r" ),
		RailLook.RailCanyonYellow => Of( "w02_obj_grindrail_a_y" ),
		RailLook.KingdomValley => Of( "w03_obj_grindrail" ),
		RailLook.SunsetHeights => Of( "w04_obj_grindrail" ),
		RailLook.ChaosIsland => Of( "w05_obj_grindrail" ),
		RailLook.RadicalHighway => Of( "w06_obj_grindrail" ),
		RailLook.Wind => (["w03_obj_windroad"], ["w03_obj_windroad_start"], ["w03_obj_windroad_end"]),
		_ => Of( "cmn_obj_grindrail" ),
	};

	static (string[], string[], string[]) Of( string name )
	{
		// A game that lacks one of them shows its plain rail: Sonic Frontiers has one for its islands and one for Cyber Space.
		string[] All( string part ) => [name + part, "cmn_obj_grindrail" + part, "cmnisl_obj_grindrail" + part, "cmncyb_obj_grindrail" + part];
		return (All( "01" ), All( "02" ), All( "02" ));
	}

	// ---- A wind rail is boarded with a homing attack at its beginning, as in Kingdom Valley ----

	IStageActor boards;

	Vector3 IHomingTarget.HomingPoint => Path.IsValid() ? Path.At( 0 ).Position : WorldPosition;
	bool IHomingTarget.CanBeTargeted => Active && Look == RailLook.Wind && Path.IsValid();
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	// The attacker is in the middle of a step of theirs; the next one begins on the rail.
	void IHomingTarget.OnHomingHit( GameObject attacker ) => boards = StageActor.Of( attacker );

	protected override void OnFixedUpdate()
	{
		if ( boards is not { } who ) return;
		boards = null;
		if ( who.GameObject.IsValid() && Path.IsValid() ) who.Ride( Path, 0, StageRules.Of( Mount ).GrindSpeed );
	}

	protected override void Build()
	{
		Path = null;
		if ( Points.Count < 2 ) return;
		var (points, ups) = RailCurve.Through( Points, Loops, Roundness );
		if ( points.Count < 2 ) return;

		// Off until it has its points: it becomes a rail the moment it is switched on.
		var line = new GameObject( Parts, false, "Rail" );
		Path = line.AddComponent<StagePath>();
		(Path.PathName, Path.Kind, Path.Closed, Path.Points, Path.Ups) = ($"Built_{Id:N}", StagePathKind.Grind, Loops, points, ups);
		var (piece, start, end) = Models( Look );
		var mount = Mount;
		line.AddComponent<RailModel>().Source = ModelPath( mount, piece );
		line.Enabled = true;
		if ( Look == RailLook.Wind && !Loops )
		{
			foreach ( var at in new[] { 0, Path.Length } )
			{
				var edge = new GameObject( line, true, "Edge" );
				edge.WorldTransform = Path.At( at ).WithScale( 1 );
				He2Effects.PlayOn( edge, mount, null, "ef_ob_windroad_edge01" );
			}
		}
		if ( !Loops ) _ = ShowEnds( mount, Path, ModelPath( mount, start ), ModelPath( mount, end ) );
	}

	async Task ShowEnds( He2Mount mount, StagePath path, string start, string end )
	{
		var (first, last) = (await Read( mount, start ), await Read( mount, end ));
		if ( !path.IsValid() ) return;
		Put( first, 0 );
		Put( last, path.Length );

		void Put( Model model, float at )
		{
			if ( model is null ) return;
			var cap = new GameObject( path.GameObject, true, "Cap" );
			cap.WorldTransform = path.At( at ).WithScale( 1 );
			cap.AddComponent<ModelRenderer>().Model = model;
		}
	}
}
