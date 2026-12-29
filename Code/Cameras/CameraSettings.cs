namespace HedgehogEngine2.Cameras;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>The camera numbers of the game's parameter files, read once from the player's own copy.</summary>
public sealed class CameraSettings
{
	/// <summary>Files the numbers come from: archive, then file name without <c>.rfl</c>.</summary>
	public static readonly (string Archive, string Name)[] Files =
	[
		("misc/resident", "standard_camera"), ("misc/resident", "standard_camera_ws"), ("misc/resident", "camera_shake"),
		("character/playercommon", "player_camera"), ("character/playercommon", "player_common"),
	];

	readonly CameraFields standard, whiteSpace, player;
	readonly Dictionary<string, ShakeSettings> shakes = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ActionShots> actions = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyDictionary<string, ShakeSettings> Shakes => shakes;
	public IReadOnlyDictionary<string, ActionShots> Actions => actions;

	/// <param name="read">Gives the settings of one of <see cref="Files"/>, empty when it is missing.</param>
	public CameraSettings( Func<string, string, CameraFields> read )
	{
		CameraFields File( int i ) => read( Files[i].Archive, Files[i].Name );
		(standard, whiteSpace, player) = (File( 0 ), File( 1 ), File( 4 ));

		var table = File( 2 );
		for ( int i = 0; table.Text( $"records[{i}].name" ) is { Length: > 0 } name; i++ ) shakes[name] = new ShakeSettings( table, $"records[{i}]." );

		var sets = File( 3 );
		for ( int i = 0; sets.Text( $"data[{i}].name" ) is { Length: > 0 } name; i++ ) actions[name] = new ActionShots( sets, $"data[{i}]." );
	}

	public FollowSettings Follow( CameraMode mode, CameraFields placed = null ) =>
		new( mode == CameraMode.WhiteSpace ? whiteSpace : standard, placed, mode is CameraMode.CyberSpace or CameraMode.SideView && standard.Number( CyberView ) > 0 ? CyberView : "common.fovy" );

	/// <summary>The angle of view in the stages of Sonic Frontiers, where it differs from the one on its islands.</summary>
	public const string CyberView = "cyberspace.fovy";

	public ZoomSettings Zoom( CameraMode mode, CameraState state )
	{
		var package = mode switch { CameraMode.SideView => "sideView", CameraMode.Boss => "boss", CameraMode.WhiteSpace => "whiteSpace", _ => "forwardView" };
		return new ZoomSettings( player, $"{package}.{(state == CameraState.Surf ? "dsurf" : "boost")}.camera." );
	}
}

/// <summary>The camera behind the player: every number of it, in radians.</summary>
public sealed class FollowSettings
{
	/// <summary>What a placed <c>CameraStandard</c> decides for itself; the rest stays as in the parameter file.</summary>
	static readonly HashSet<string> placedNames =
	[
		"common.distance", "common.azimuthSensitivity", "common.isAzimuthLimited", "common.azimuthMax", "common.azimuthFront", "common.minElevation",
		"common.maxElevation", "common.elevationUpSensitivity", "common.elevationDownSensitivity", "common.elevationOffset", "common.targetUpOffset",
		"common.disableRotationControl", "common.fovy", "dash.minDistance", "dash.maxDistance", "dash.elevationOffset", "dash.azimuthSensitivity",
		"lockon.distance", "lockon.elevationOffset", "lockon.targetUpOffset",
	];

	/// <summary>Those of them that a placed one has no word on in Sonic Frontiers. It has no angle of view either, which tells it apart.</summary>
	static readonly HashSet<string> newerNames =
	[
		"common.isAzimuthLimited", "common.azimuthMax", "common.azimuthFront", "common.minElevation", "common.maxElevation", "common.targetUpOffset",
		"common.disableRotationControl", "common.fovy",
	];

	readonly CameraFields file, placed;
	readonly string view;
	readonly bool older;

	public FollowSettings( CameraFields file, CameraFields placed = null, string view = "common.fovy" ) =>
		(this.file, this.placed, this.view, older) = (file, placed, view, placed is not null && placed.Number( "common.fovy" ) == 0);

	CameraFields Source( string name ) => placed is not null && placedNames.Contains( name ) && !(older && newerNames.Contains( name )) ? placed : file;

	/// <summary>The angle of view.</summary>
	public float View => placed is not null && !older ? placed.Angle( "common.fovy" ) : file.Angle( view );

	public float this[string name] => Source( name ).Number( name );
	public float Angle( string name ) => Source( name ).Angle( name );
	public bool Flag( string name ) => Source( name ).Flag( name );
}

/// <summary>What boosting does to the angle of view.</summary>
public readonly struct ZoomSettings
{
	/// <summary>How long it lasts, when it is strongest, and how long it takes to go away after the boost.</summary>
	public float EffectTime { get; }
	public float PeakTime { get; }
	public float EndTime { get; }

	/// <summary>The angle of view when looking the way the player moves, and when looking back at them.</summary>
	public float Along { get; }
	public float Against { get; }

	public ZoomSettings( CameraFields f, string at ) => (EffectTime, PeakTime, EndTime, Along, Against) =
		(f.Number( at + "effectTime" ), f.Number( at + "peakTime" ), f.Number( at + "endTime" ), f.Angle( at + "maxFovy" ), f.Angle( at + "minFovy" ));
}

public enum ShakeKind { Directional, WorldY, Random }

/// <summary>One named shake of the picture.</summary>
public readonly struct ShakeSettings
{
	public ShakeKind Kind { get; init; }
	public float Angle { get; init; }
	public float Duration { get; init; }

	/// <summary>Swings per second, and their size in metres.</summary>
	public float Frequency { get; init; }
	public float Amplitude { get; init; }

	/// <summary>The part of the size that is gone at the end.</summary>
	public float Fading { get; init; }

	/// <summary>Where nothing is felt any more; zero means it is felt everywhere.</summary>
	public float Reach { get; init; }

	public ShakeSettings( CameraFields f, string at )
	{
		Kind = Enum.TryParse<ShakeKind>( f.Text( at + "type" ), true, out var kind ) ? kind : ShakeKind.Directional;
		(Angle, Duration, Frequency, Amplitude) = (f.Angle( at + "zRot" ), f.Number( at + "duration" ), f.Number( at + "frequency" ), f.Number( at + "amplitude" ));
		(Fading, Reach) = (f.Number( at + "timeAttenuationRate" ), f.Flag( at + "enableDistanceAttenuation" ) ? f.Number( at + "attenuationDistance" ) : 0);
	}
}

/// <summary>A <c>CameraShakeTrigger</c>: shakes the picture of whoever enters it.</summary>
public sealed class ShakeTrigger
{
	readonly CameraObject source;
	readonly CameraShape shape;
	readonly ShakeSettings shake;
	readonly bool goesOn, onceOnly;
	bool inside, used;
	float time;

	public ShakeTrigger( CameraObject source )
	{
		(this.source, shape) = (source, CameraShape.OfTrigger( source ));
		var f = source.Fields;
		shake = new ShakeSettings
		{
			Kind = f.Is( "shakeType", "Random" ) ? ShakeKind.Random : ShakeKind.Directional, Angle = f.Angle( "zRot" ), Duration = f.Number( "shakeTime" ),
			Frequency = f.Number( "freq" ), Amplitude = f.Number( "magnitude" ), Fading = f.Number( "attnRatio" ), Reach = f.Flag( "distanceDecayEnabled" ) ? f.Number( "shakeRange" ) : 0,
		};
		(goesOn, onceOnly) = (f.Is( "type", "TYPE_CONTINUANCE" ), f.Flag( "oneTimeOnly" ));
	}

	public void Step( Vector3 last, Vector3 now, float dt, CameraShakes shakes )
	{
		bool was = inside;
		inside = shape is not null && shape.Touches( last, now );
		time += dt;
		if ( !inside || used || (was && !(goesOn && time >= shake.Duration)) ) return;
		(time, used) = (0, onceOnly);
		shakes.Start( shake, source.Position );
	}
}

/// <summary>The shots of one move, in order.</summary>
public sealed class ActionShots
{
	public enum Kind { None, Pan, Follow, Fixed, StaticPan }

	public readonly struct Shot
	{
		public Kind Kind { get; init; }
		public float Time { get; init; }
		public float EaseIn { get; init; }
		public Vector3 Eye { get; init; }
		public Vector3 LookAt { get; init; }

		/// <summary>The same in the world's directions, added to them.</summary>
		public Vector3 WorldEye { get; init; }
		public Vector3 WorldLookAt { get; init; }
		public float Roll { get; init; }
	}

	public float EaseOut { get; }
	public IReadOnlyList<Shot> Shots { get; }

	public ActionShots( CameraFields f, string at )
	{
		EaseOut = f.Number( at + "easeoutTime" );
		var shots = new List<Shot>();
		for ( int i = 0; Enum.TryParse<Kind>( f.Text( $"{at}param[{i}].type" ), out var kind ) && kind != Kind.None; i++ )
		{
			string p = $"{at}param[{i}].";
			Vector3 Offset( string name, string coordinates )
			{
				var v = f.Vector( p + name );
				return f.Is( p + coordinates, "Spherical" ) ? CameraMath.Direction( v.X * CameraMath.Degrees, v.Y * CameraMath.Degrees ) * v.Z : v;
			}
			shots.Add( new Shot
			{
				Kind = kind, Time = f.Number( p + "time" ), EaseIn = f.Number( p + "easeinTime" ), Roll = f.Angle( p + "roll" ),
				Eye = Offset( "localEyeOffset", "eyeCoord" ), LookAt = Offset( "localLookAtOffset", "lookAtCoord" ),
				WorldEye = f.Vector( p + "worldEyeOffset" ), WorldLookAt = f.Vector( p + "worldLookAtOffset" ),
			} );
		}
		Shots = shots;
	}
}
