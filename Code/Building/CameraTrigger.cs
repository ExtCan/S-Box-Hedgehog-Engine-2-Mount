using System;
using HedgehogEngine2.Cameras;

namespace HedgehogEngine2;

/// <summary>What the camera of a trigger does. Each is one of the game's own kinds of camera.</summary>
public enum TriggerCamera
{
	/// <summary>Stands still and turns to the player.</summary>
	[Title( "Fixed Point, Looks at Player" )] Point,
	/// <summary>A picture that never moves.</summary>
	[Title( "Fixed View" )] Fixed,
	/// <summary>Goes along with the player at a set distance and angle.</summary>
	[Title( "Follow" )] Follow,
	/// <summary>From the side, along a path.</summary>
	[Title( "Side View" )] Side,
}

/// <summary>
/// A space that hands the picture to a camera for as long as the player is in it. It places the same two objects the
/// game's designers place, a volume and a camera, so it is read and blended like theirs.
/// </summary>
[Title( "Camera Trigger" ), Group( "Hedgehog Engine 2 Building" ), Icon( "videocam" )]
public sealed class CameraTrigger : BuiltThing
{
	const float M = He2Space.Scale;

	[Property, ClientEditable, Title( "Camera" )] public TriggerCamera View { get => (TriggerCamera)view; set => view = (int)value; }

	/// <summary>Sent as a number: the engine can't send an enum that a mount declares.</summary>
	[Sync] int view { get; set; }

	/// <summary>The space, in metres. This object is the middle of its floor.</summary>
	[Property, ClientEditable, Sync, Range( 1, 200 ), Title( "Width" )] public float Width { get; set; } = 10;
	[Property, ClientEditable, Sync, Range( 1, 200 ), Title( "Length" )] public float Length { get; set; } = 10;
	[Property, ClientEditable, Sync, Range( 1, 200 ), Title( "Height" )] public float Height { get; set; } = 4;

	/// <summary>Follow and Side View: metres between player and camera.</summary>
	[Property, ClientEditable, Sync, Range( 1, 60 ), Title( "Distance" )] public float Distance { get; set; } = 10;

	/// <summary>
	/// Follow and Side View: degrees round the player, who comes along the length of the space. 0 is from behind, 90 from the
	/// right, -90 from the left, 180 from the front.
	/// </summary>
	[Property, ClientEditable, Sync, Range( -180, 180 ), Title( "Angle Around" )] public float Around { get; set; }

	/// <summary>Follow and Side View: degrees above the player.</summary>
	[Property, ClientEditable, Sync, Range( -80, 80 ), Title( "Angle Above" )] public float Above { get; set; } = 15;

	[Property, ClientEditable, Sync, Range( 15, 110 ), Title( "Field of View" )] public float FieldOfView { get; set; } = 60;

	/// <summary>Seconds. Most of the stages' own take half a second.</summary>
	[Property, ClientEditable, Sync, Range( 0, 5 ), Title( "Blend In" )] public float BlendIn { get; set; } = 0.5f;
	[Property, ClientEditable, Sync, Range( 0, 5 ), Title( "Blend Out" )] public float BlendOut { get; set; } = 0.5f;

	/// <summary>Where two spaces meet, the higher one counts. The stages' own go up to about 190.</summary>
	[Property, ClientEditable, Sync, Range( 0, 1000 ), Title( "Priority" )] public int Priority { get; set; } = 200;

	/// <summary>Where the camera stands, in the space of this object. Set by standing there.</summary>
	[Property, Hide, Sync] public Transform Eye { get; set; } = new( new Vector3( -10, 0, 4 ) * M );

	protected override int Settings => HashCode.Combine( HashCode.Combine( View, Width, Length, Height, Distance, Around, Above ), FieldOfView, BlendIn, BlendOut, Priority, Eye, Along );

	string along;
	TimeUntil looksAgain;

	/// <summary>
	/// The built rail that runs through the space, for a side view to go along. Null when there is none. Rails come and go, so
	/// it looks again now and then.
	/// </summary>
	string Along
	{
		get
		{
			if ( View != TriggerCamera.Side ) return null;
			if ( !looksAgain ) return along;
			looksAgain = 0.5f;
			return along = Scene.GetAllComponents<BuiltRail>().FirstOrDefault( r => r.Path.IsValid() && r.Path.Points.Any( p => Space.Contains( WorldTransform.PointToLocal( r.Path.WorldTransform.PointToWorld( p ) ) ) ) )?.Path.PathName;
		}
	}

	/// <summary>The space in this object's own axes.</summary>
	internal BBox Space => new( new Vector3( -Length / 2, -Width / 2, 0 ) * M, new Vector3( Length / 2, Width / 2, Height ) * M );

	internal Transform Camera => WorldTransform.ToWorld( Eye );

	/// <summary>The middle of the floor, and the camera when it has a place of its own.</summary>
	public override IReadOnlyList<Vector3> Handles => View is TriggerCamera.Point or TriggerCamera.Fixed
		? [WorldTransform.PointToWorld( Vector3.Up * 0.5f * M ), Camera.Position] : [WorldTransform.PointToWorld( Vector3.Up * 0.5f * M )];

	/// <summary>Puts the camera where somebody stands and looks from.</summary>
	internal void SetEye( Transform eye )
	{
		Eye = WorldTransform.ToLocal( eye.WithScale( 1 ) );
		// For one that goes along: how it stands to the middle of the space, as if the player were there.
		var from = eye.Position - WorldTransform.PointToWorld( Vector3.Up * 0.9f * M );
		Distance = MathF.Round( (from.Length / M).Clamp( 1, 60 ), 1 );
		var angles = Rotation.LookAt( from ).Angles();
		Above = MathF.Round( (-angles.pitch).Clamp( -80, 80 ) );
		Around = MathF.Round( (angles.yaw - WorldRotation.Yaw()).UnsignedMod( 360 ) - 180 );
	}

	/// <summary>The id its space has among the stage's objects.</summary>
	internal Guid SpaceId { get; private set; }

	static float Turned( float degrees ) => (degrees + 180).UnsignedMod( 360 ) - 180;

	/// <summary>The path a side view goes along, and which way that runs at the space.</summary>
	(string Name, float Yaw) Way()
	{
		if ( Along is { } name && StagePath.Find( Scene, name ) is { } rail && rail.Nearest( WorldPosition, 500 * M, out float near ) )
			return (name, rail.At( near ).Rotation.Yaw());

		// Without a rail there: straight through the space, so it is the same view from whichever end one comes in.
		var go = new GameObject( Parts, false, "Way" );
		var line = go.AddComponent<StagePath>();
		int steps = Math.Max( 1, (int)MathF.Round( Length ) );
		(line.PathName, line.Kind) = ($"Built_{Id:N}", StagePathKind.Guide);
		line.Points = Enumerable.Range( 0, steps + 1 ).Select( i => new Vector3( ((float)i / steps - 0.5f) * Length * M, 0, 0 ) ).ToList();
		line.Ups = line.Points.Select( _ => Vector3.Up ).ToList();
		go.Enabled = true;
		return (line.PathName, WorldRotation.Yaw());
	}

	protected override void Build()
	{
		var way = View == TriggerCamera.Side ? Way() : default;
		var camera = Add( "Camera", View switch
		{
			TriggerCamera.Point => "CameraPan",
			TriggerCamera.Fixed => "CameraFix",
			TriggerCamera.Follow => "CameraFollow",
			_ => "CameraRailSideView",
		}, Camera, View switch
		{
			TriggerCamera.Point => Plain( $"fovy={FieldOfView}\ngravityOffset=0.5" ),
			// Without a target it looks straight ahead.
			TriggerCamera.Fixed => Plain( $"Fovy={FieldOfView}\ntargetType=TARGETTYPE_LOCATOR" ),
			TriggerCamera.Follow => Plain( $"Fovy={FieldOfView}\ngravityOffset=0.5\nDistance={Distance}\nYaw={Turned( Around + 180 + WorldRotation.Yaw() )}\nPitch={Above}\nenableCollision=true" ),
			// The room the player has before the picture follows is what most side views of the stages leave.
			_ => Plain( $"fovy={FieldOfView}\ndistance={Distance}\nazimuth={Turned( Around + 270 + WorldRotation.Yaw() - way.Yaw )}\nelevation={Above}\nupScrollRatio=0.3\ndownScrollRatio=0.3\nisSmoothPath=true" ) + $"\npathName={way.Name}",
		} );
		SpaceId = Add( "Space", "CameraVolume", new Transform( WorldTransform.PointToWorld( Vector3.Up * Height / 2 * M ), WorldRotation ),
			Plain( $"target={camera.ObjectId}\npriority={Priority}\nuseHighPriority=true\neaseTimeEnter={BlendIn}\neaseTimeLeave={BlendOut}\n" )
			+ "interpolateTypeEnter=INTERPOLATE_RELATIVE\ninterpolateTypeLeave=INTERPOLATE_RELATIVE\nstate=DEFAULTSTATE_ON\naction=ACTION_NONE\ndisableFreeMode=true\nvolume.ShapeType=SHAPE_BOX\n"
			+ Plain( $"volume.CollisionWidth={Width}\nvolume.CollisionHeight={Height}\nvolume.CollisionDepth={Length}" ) ).ObjectId;
		BuiltSystem.CamerasChanged( Scene );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		BuiltSystem.CamerasChanged( Scene );
	}

	/// <summary>Numbers with a point, whatever the computer's language.</summary>
	static string Plain( FormattableString text ) => FormattableString.Invariant( text );

	StageObject Add( string name, string type, Transform at, string settings )
	{
		var go = new GameObject( Parts, true, name );
		go.WorldTransform = at.WithScale( 1 );
		var info = go.AddComponent<StageObject>();
		(info.Game, info.Class, info.ObjectId, info.Parameters) = (Game, type, Guid.NewGuid(), settings);
		return info;
	}

	/// <summary>Draws the space and where the camera is, for whoever builds.</summary>
	internal void Draw( DebugOverlaySystem draw, Color color )
	{
		draw.Box( Space, color, transform: WorldTransform );
		if ( View is TriggerCamera.Follow or TriggerCamera.Side ) return;
		DrawCamera( draw, Camera, FieldOfView, color );
		draw.Line( Camera.Position, WorldTransform.PointToWorld( Vector3.Up * 0.5f * M ), color.WithAlpha( 0.4f ) );
	}

	internal static void DrawCamera( DebugOverlaySystem draw, Transform at, float view, Color color )
	{
		float high = MathF.Tan( view.DegreeToRadian() / 2 ) * 40, wide = high * 16 / 9;
		var corners = new[] { new Vector3( 40, wide, high ), new Vector3( 40, -wide, high ), new Vector3( 40, -wide, -high ), new Vector3( 40, wide, -high ) }.Select( p => at.PointToWorld( p ) ).ToArray();
		for ( int i = 0; i < 4; i++ )
		{
			draw.Line( at.Position, corners[i], color );
			draw.Line( corners[i], corners[(i + 1) % 4], color );
		}
	}
}
