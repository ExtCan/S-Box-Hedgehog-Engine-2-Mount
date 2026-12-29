using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>Something in a scene that knows which game it is from. Things of two games can be in one scene.</summary>
interface IFromGame
{
	/// <summary>The ident of the game's mount, or nothing when it doesn't know.</summary>
	string Game { get; }
}

/// <summary>A stage's own numbers, on the root object of its map.</summary>
[Title( "Stage" ), Category( "Hedgehog Engine 2" ), Icon( "flag" )]
public sealed class StageInfo : Component, IFromGame
{
	/// <summary>The game the stage is from: its mount's ident.</summary>
	[Property] public string Game { get; set; }

	/// <summary>The game's code of the stage, such as w01a11.</summary>
	[Property] public string Code { get; set; }

	[Property] public string Title { get; set; }

	/// <summary>Below this height (world Z) a character has fallen out of the stage.</summary>
	[Property] public float DeathHeight { get; set; } = float.MinValue;

	/// <summary>Areas where being below <see cref="DeathHeight"/> is no fall: the caves and pits of Sonic Frontiers' islands.</summary>
	[Property] public List<StageLookArea> Depths { get; set; } = new();

	/// <summary>Whether a character at a point has fallen out of the stage.</summary>
	public bool IsLost( Vector3 at ) => at.z < DeathHeight && !Depths.Any( d => d.Contains( at ) );

	/// <summary>Seconds the game lets a character fall before it counts as dead.</summary>
	[Property] public float DeathFallTime { get; set; }

	/// <summary>How far the game's camera sees.</summary>
	[Property] public float ViewDistance { get; set; }

	/// <summary>The game camera's vertical field of view, in degrees.</summary>
	[Property] public float FieldOfView { get; set; }

	/// <summary>How a run starts: STAND, RUNNING or FALL.</summary>
	[Property] public string StartType { get; set; }

	/// <summary>Speed (units per second) a run starts with, for RUNNING.</summary>
	[Property] public float StartSpeed { get; set; }

	/// <summary>Seconds a character runs by himself at the start, for RUNNING.</summary>
	[Property] public float StartTime { get; set; }

	/// <summary>Seconds at the start in which a character can't be steered unless he lands before, for FALL.</summary>
	[Property] public float StartLock { get; set; }

	/// <summary>
	/// Where the game starts a run, for a character of the game: often in the air or at speed. The stage's spawn point is
	/// where an ordinary player appears, which is on solid ground.
	/// </summary>
	[Property] public Transform Start { get; set; }

	/// <summary>False when the stage names no start; <see cref="Start"/> is then meaningless.</summary>
	[Property] public bool HasStart { get; set; }

	/// <summary>The stage whose light, sky and settings this one uses: its own, or the one it is played on.</summary>
	[Property] public string Dressing { get; set; }

	/// <summary>The stage of a scene, or null.</summary>
	public static StageInfo Of( Scene scene ) => scene?.GetAllComponents<StageInfo>().FirstOrDefault();

	/// <summary>The game whose stage a scene is, or null in any other map and while that game is switched off.</summary>
	public static He2Mount GameOf( Scene scene ) => Of( scene ) is { } stage ? GameOf( stage.GameObject ) : null;

	/// <summary>
	/// The game something in a scene is from: the one it or whatever it is part of names, or else the stage's. Null while that
	/// game is switched off.
	/// </summary>
	internal static He2Mount GameOf( GameObject at )
	{
		if ( !at.IsValid() ) return null;
		var name = at.GetComponentInParent<IFromGame>( true )?.Game;
		if ( string.IsNullOrEmpty( name ) ) name = Of( at.Scene )?.Game;
		// Objects saved when there was only one game name none.
		return He2Mount.Find( string.IsNullOrEmpty( name ) ? "shadowgenerations" : name );
	}
}

/// <summary>
/// An area of a stage that does something to a character: water, a fall to death, damage. It sits on a trigger collider with
/// the kind as tag. Many are thin shells rather than filled bodies, so sweep a path through them with <see cref="Hit"/>
/// instead of only asking what a point is in.
/// </summary>
[Title( "Stage Volume" ), Category( "Hedgehog Engine 2" ), Icon( "select_all" )]
public sealed class StageVolume : Component
{
	[Property] public StageVolumeKind Kind { get; set; }

	public static string TagOf( StageVolumeKind kind ) => kind switch
	{
		StageVolumeKind.Clip => "playerclip",
		StageVolumeKind.Water => "water",
		StageVolumeKind.Death => "death",
		StageVolumeKind.Damage => "damage",
		StageVolumeKind.Camera => "he2camera",
		_ => "world",
	};

	/// <summary>
	/// The first area of a kind that a ball moving from one point to another touches, or null. Falling below the stage's death
	/// height counts as <see cref="StageVolumeKind.Death"/> too: <paramref name="fell"/> tells.
	/// </summary>
	public static StageVolume Hit( Scene scene, Vector3 from, Vector3 to, float radius, StageVolumeKind kind, out bool fell )
	{
		fell = kind == StageVolumeKind.Death && StageInfo.Of( scene ) is { } stage && stage.IsLost( to );
		var trace = scene.Trace.Sphere( radius, from, to ).HitTriggersOnly().WithTag( TagOf( kind ) ).Run();
		return trace.Hit ? trace.GameObject?.Components.Get<StageVolume>() : null;
	}

	/// <summary>The height (world Z) of the water surface over or under a point, or null when there is no water within reach.</summary>
	public static float? WaterHeight( Scene scene, Vector3 at, float reach = 4000 )
	{
		var trace = scene.Trace.Ray( at + Vector3.Up * reach, at - Vector3.Up * reach ).HitTriggersOnly().WithTag( TagOf( StageVolumeKind.Water ) ).Run();
		return trace.Hit ? trace.HitPosition.z : null;
	}
}

/// <summary>Solid ground of a stage. Tells what the game knows about each triangle beyond the engine's surface.</summary>
[Title( "Stage Ground" ), Category( "Hedgehog Engine 2" ), Icon( "terrain" )]
public sealed class StageGround : Component
{
	/// <summary>The collision model's mount path.</summary>
	[Property] public string Source { get; set; }

	/// <summary>
	/// What a trace hit, in the game's words: material (stone, iron...) and flags such as Loop (run on it at any angle),
	/// NotStand, Slider or Amoeba. False when the trace hit something else.
	/// </summary>
	public static bool Read( SceneTraceResult trace, out CollisionSurface surface ) => StageSurfaces.Read( trace, out surface );
}

/// <summary>Reads what a stage says about itself, and where a run starts.</summary>
sealed class StageStart
{
	readonly StageBuild stage;
	readonly string title;
	readonly WorldObject start;
	readonly List<WorldObject> depths;
	readonly RflObject config;

	public StageStart( StageBuild stage, string title, RflObject settings )
	{
		this.stage = stage;
		this.title = title;
		config = settings?.GetObject( "stageConfig" );

		// Only the layers that name one are read: a stage has thousands of objects. Layers that are off at first come last.
		var layers = stage.Archives.GeditArchives.Select( stage.Host.Library.Get ).Where( a => a is not null )
			.SelectMany( a => a.OfExtension( "gedit" ) ).OrderBy( e => StageLayers.StartsOn( stage.Row, e.Name ) ? 0 : 1 )
			.Select( e => (File: e, Data: stage.Read( e, d => d )) ).Where( l => l.Data is not null ).ToList();
		start = Types.Select( t => OfType( layers, t ).FirstOrDefault() ).FirstOrDefault( o => o is not null );
		depths = OfType( layers, "IgnoreDeadline" );
	}

	List<WorldObject> OfType( List<(PacEntry File, byte[] Data)> layers, string type )
	{
		var word = System.Text.Encoding.ASCII.GetBytes( type );
		var naming = layers.Where( l => l.Data.AsSpan().IndexOf( word ) >= 0 ).Select( l => l.File ).ToList();
		return ObjectWorldSet.Read( naming, stage.Host.Templates ).Objects().Where( o => o.Type == type ).ToList();
	}

	/// <summary>A box or an upright cylinder of the game, whose width is then its radius.</summary>
	static StageLookArea Area( WorldObject o )
	{
		float Number( string name ) => o.Parameters?.GetFloat( "volume.Collision" + name ) ?? 0;
		bool round = o.Parameters?.Get( "volume.ShapeType" )?.ToString() == "SHAPE_CYLINDER";
		var (wide, high, deep) = (Number( "Width" ), Number( "Height" ), Number( "Depth" ));
		return new()
		{
			Place = new Transform( He2Space.Position( o.Transform.Position ), He2Space.FromGeditEuler( o.Transform.Rotation ) ),
			Shape = round ? 1 : 2,
			Size = (round ? new Vector3( wide, wide, high / 2 ) : new Vector3( deep, wide, high ) / 2) * He2Space.Scale,
		};
	}

	/// <summary>
	/// Objects a run starts at. The shooting stages of Sonic Frontiers have none for Sonic, who isn't in them: there it is the
	/// ship one flies.
	/// </summary>
	static readonly string[] Types = ["StartPosition", "HackingPlayerMachine", "TheEndPlayerMachine"];

	public void Place( string dressing )
	{
		var info = stage.Root.AddComponent<StageInfo>();
		info.Game = stage.Host.Ident;
		info.Code = stage.Row.Name;
		info.Title = title;
		info.Dressing = dressing;
		if ( config is not null )
		{
			info.DeathHeight = (float)(stage.Row.DeadHeight ?? config.GetFloat( "common.deadline" )) * He2Space.Scale;
			info.DeathFallTime = config.GetFloat( "common.deadFallTime" );
			info.Depths = depths.Select( Area ).ToList();
			info.ViewDistance = config.GetFloat( "camera.zFar" ) * He2Space.Scale;
			info.FieldOfView = config.GetFloat( "camera.fovy" );
		}
		if ( start is null ) return;
		info.StartType = start.Parameters?.Get( "m_startType" )?.ToString();
		info.StartSpeed = (start.Parameters?.GetFloat( "m_speed" ) ?? 0) * He2Space.Scale;
		info.StartTime = start.Parameters?.GetFloat( "m_time" ) ?? 0;
		info.StartLock = start.Parameters?.GetFloat( "m_outOfControlTime" ) ?? 0;
		info.Start = new Transform( He2Space.Position( start.Transform.Position ), He2Space.FromGeditEuler( start.Transform.Rotation ) );
		info.HasStart = true;
	}
}
