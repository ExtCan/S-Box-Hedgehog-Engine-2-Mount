using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>A stage's own numbers, on the root object of its map.</summary>
[Title( "Stage" ), Category( "Hedgehog Engine 2" ), Icon( "flag" )]
public sealed class StageInfo : Component
{
	/// <summary>The game's code of the stage, such as w01a11.</summary>
	[Property] public string Code { get; set; }

	[Property] public string Title { get; set; }

	/// <summary>Below this height (world Z) a character has fallen out of the stage.</summary>
	[Property] public float DeathHeight { get; set; } = float.MinValue;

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
		fell = kind == StageVolumeKind.Death && StageInfo.Of( scene ) is { } stage && to.z < stage.DeathHeight;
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
	readonly RflObject config;

	public StageStart( StageBuild stage, string title, RflObject settings )
	{
		this.stage = stage;
		this.title = title;
		config = settings?.GetObject( "stageConfig" );

		// Only the layers that name one are read: a stage has thousands of objects.
		var word = System.Text.Encoding.ASCII.GetBytes( "StartPosition" );
		var layers = stage.Archives.GeditArchives.Select( stage.Host.Library.Get ).Where( a => a is not null )
			.SelectMany( a => a.OfExtension( "gedit" ) ).Where( e => stage.Read( e, d => d ) is { } data && data.AsSpan().IndexOf( word ) >= 0 ).ToList();
		start = ObjectWorldSet.Read( layers, SxsgTemplates.Get() ).Objects().FirstOrDefault( o => o.Type == "StartPosition" );
	}

	public void Place( string dressing )
	{
		var info = stage.Root.AddComponent<StageInfo>();
		info.Code = stage.Row.Name;
		info.Title = title;
		info.Dressing = dressing;
		if ( config is not null )
		{
			info.DeathHeight = (float)(stage.Row.DeadHeight ?? config.GetFloat( "common.deadline" )) * He2Space.Scale;
			info.DeathFallTime = config.GetFloat( "common.deadFallTime" );
			info.ViewDistance = config.GetFloat( "camera.zFar" ) * He2Space.Scale;
			info.FieldOfView = config.GetFloat( "camera.fovy" );
		}
		if ( start is null ) return;
		info.StartType = start.Parameters?.Get( "m_startType" )?.ToString();
		info.StartSpeed = (start.Parameters?.GetFloat( "m_speed" ) ?? 0) * He2Space.Scale;
		info.Start = new Transform( He2Space.Position( start.Transform.Position ), He2Space.FromGeditEuler( start.Transform.Rotation ) );
		info.HasStart = true;
	}
}
