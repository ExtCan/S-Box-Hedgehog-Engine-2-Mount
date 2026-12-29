using System;
using HedgehogEngine2.Cameras;
using HedgehogEngine2.Formats;
using CameraView = HedgehogEngine2.Cameras.CameraView;

namespace HedgehogEngine2;

/// <summary>
/// A playable character of this mount, as far as cameras go: put it on the component that moves the player. Players
/// without one keep the camera they have.
/// </summary>
public interface ICameraCharacter
{
	/// <summary>The character now, in the game's axes and metres; <see cref="StageCameras.Describe"/> fills in most of it.</summary>
	CameraPlayer CameraState { get; }

	/// <summary>The mounted game whose camera numbers count for the character.</summary>
	string CameraGame { get; }

	/// <summary>Seconds since the last frame as the character feels them: more than the scene's while time stands still around them.</summary>
	float CameraDelta => Time.Delta;
}

/// <summary>
/// The cameras a stage's designers placed. A map carries one; it finds the volumes, cameras and paths among the placed
/// objects of the scene, so moving or deleting those in the editor changes the cameras too.
/// </summary>
[Title( "Stage Cameras" ), Group( "Hedgehog Engine 2" ), Icon( "videocam" )]
public sealed class StageCameras : Component
{
	List<CameraObject> objects;
	CameraScene surroundings;

	/// <summary>Adds the cameras to a map that is being built. Needs no order: nothing is read before someone plays.</summary>
	internal static void Place( StageBuild stage ) => new GameObject( stage.Root, true, "Cameras" ).AddComponent<StageCameras>();

	/// <summary>Reads the objects of the scene again, after they were changed by hand.</summary>
	[Button( "Read Again" )]
	public void Refresh()
	{
		(objects, surroundings) = (null, null);
		foreach ( var (character, eye) in eyes )
			if ( character is Component { IsValid: true } c && c.Scene == Scene ) eye.Director = null;
	}

	CameraScene Surroundings
	{
		get
		{
			if ( surroundings is not null ) return surroundings;
			objects = Scene.GetAllComponents<StageObject>().Where( o => o.Class is not null && o.Class.Contains( "Camera" ) ).Select( o => new CameraObject
			{
				Type = o.Class, Id = o.ObjectId, Position = Metres( o.WorldPosition ), Rotation = Turn( o.WorldRotation ), Fields = new CameraFields( o.Values.Values ),
			} ).ToList();
			var lines = new Dictionary<string, StagePath>( StringComparer.OrdinalIgnoreCase );
			foreach ( var path in Scene.GetAllComponents<StagePath>() )
				if ( !string.IsNullOrEmpty( path.PathName ) && path.Points.Count > 1 ) lines.TryAdd( path.PathName, path );
			// Only a few of a stage's paths are for cameras.
			var read = new Dictionary<string, CameraPath>( StringComparer.OrdinalIgnoreCase );
			return surroundings = new CameraScene
			{
				World = new Obstacles( Scene ),
				Place = id => Scene.GetAllComponents<StageObject>().FirstOrDefault( o => o.ObjectId == id ) is { } o ? Metres( o.WorldPosition ) : null,
				Path = name =>
				{
					if ( string.IsNullOrEmpty( name ) || !lines.TryGetValue( name, out var line ) || !line.IsValid() ) return null;
					if ( read.TryGetValue( name, out var known ) ) return known;
					var at = line.WorldTransform;
					return read[name] = new CameraPath( line.Points.Select( p => Metres( at.PointToWorld( p ) ) ).ToList(), line.Ups.Select( u => Axes( at.NormalToWorld( u ) ) ).ToList(), line.Closed );
				},
			};
		}
	}

	/// <summary>What stops a camera in the scene: whatever is solid for a player, but nobody and nothing loose.</summary>
	sealed class Obstacles( Scene scene ) : ICameraWorld
	{
		public float Sweep( System.Numerics.Vector3 from, System.Numerics.Vector3 to, float radius )
		{
			var hit = Trace( radius );
			// A ball that starts in a wall has no way out; a smaller one may fit between.
			if ( hit.StartedSolid ) hit = Trace( radius / 4 );
			return hit.StartedSolid ? 1 : hit.Fraction;

			SceneTraceResult Trace( float size )
			{
				var way = scene.Trace.Sphere( size * He2Space.Scale, He2Space.Position( from ), He2Space.Position( to ) );
				var solid = Walls( scene, way );
				// Stages have walls that stop only the camera. They are thin, so a camera that touches one already may pass.
				var wall = way.HitTriggersOnly().WithTag( StageVolume.TagOf( StageVolumeKind.Camera ) ).Run();
				return wall.Hit && !wall.StartedSolid && wall.Fraction < solid.Fraction ? wall : solid;
			}
		}
	}

	/// <summary>
	/// The first of the place's own walls and ground on a way, not somebody or something that is only there. Maps mark theirs
	/// with the tag "world"; a terrain alone has no tag that tells it from a crate.
	/// </summary>
	internal static SceneTraceResult Walls( Scene scene, SceneTrace way )
	{
		way = way.WithoutTags( "player", "trigger" );
		var first = way.WithTag( "world" ).Run();
		if ( !scene.GetAllComponents<Terrain>().Any() ) return first;
		// One after the other, and only a few: asking for everything on a long way over a terrain (RunAll) hangs the game.
		way = way.WithoutTags( "world" ).IgnoreDynamic().IgnoreKeyframed();
		for ( int i = 0; i < 4; i++ )
		{
			var hit = way.Run();
			if ( hit.Fraction >= first.Fraction ) break;
			if ( hit.Collider is Terrain ) return hit;
			way = way.IgnoreGameObject( hit.GameObject );
		}
		return first;
	}

	// ---- One view per character ----

	sealed class Eye
	{
		public CameraDirector Director;
		public CameraView View;
		public Scene Scene;
		public float Time = -1;
	}

	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICameraCharacter, Eye> eyes = new();
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<He2Mount, CameraSettings> settings = new();

	/// <summary>The camera numbers of a mounted game, or null when it isn't there. Reads them the first time.</summary>
	static CameraSettings SettingsOf( string game ) => He2Mount.Find( game ) is { } host ? settings.GetValue( host, h => new CameraSettings( ( archive, name ) =>
	{
		if ( h.Library.Get( archive )?.Find( name, "rfl" ) is not { } entry ) return new CameraFields( null );
		var text = StageParameters.Write( RflFile.Read( entry, h.Templates ).Root );
		// Sonic Frontiers' file has no angle of view. These are the ones nearly all cameras are placed with, on its islands and in Cyber Space.
		if ( name == "standard_camera" && !text.Contains( "common.fovy=" ) ) text += $"\ncommon.fovy=60\n{CameraSettings.CyberView}=45";
		return new CameraFields( new StageParameters( text ).Values );
	} ) ) : null;

	/// <summary>
	/// The camera of a player this frame, or false when they don't play a character of this mount. Ask as often as you
	/// like: it moves once a frame. Works in any map; only stages of the game have placed cameras.
	/// </summary>
	public static bool View( GameObject player, out CameraView view )
	{
		view = default;
		if ( !player.IsValid() || player.GetComponent<ICameraCharacter>() is not { } character || Of( character, player.Scene ) is not { } eye ) return false;
		if ( eye.Time != Time.Now )
		{
			eye.View = eye.Director.Update( character.CameraState, character.CameraDelta.Clamp( 0.0001f, 0.1f ) );
			eye.Time = Time.Now;
		}
		view = eye.View;
		return true;
	}

	/// <summary>
	/// Puts the picture where the player's view is. Call it from an <see cref="ICameraModifier"/> of the character, after
	/// the game has set its own field of view; does nothing for others.
	/// </summary>
	public static bool Apply( GameObject player, CameraComponent camera, ref Sandbox.CameraView picture )
	{
		if ( !View( player, out var view ) ) return false;
		picture.Position = He2Space.Position( view.Eye );
		picture.Rotation = He2Space.Rotation( view.Rotation );
		// The game measures from bottom to top, this engine from side to side unless the camera says otherwise.
		float tall = view.FieldOfView;
		picture.FieldOfView = camera.FovAxis == CameraComponent.Axis.Vertical ? tall.RadianToDegree()
			: (2 * MathF.Atan( MathF.Tan( tall / 2 ) * Screen.Width / MathF.Max( Screen.Height, 1 ) )).RadianToDegree();
		return true;
	}

	/// <summary>The one who decides about a player's camera: for shakes, cuts, options and switching volumes. Null for others.</summary>
	public static CameraDirector Director( GameObject player ) =>
		player.IsValid() && player.GetComponent<ICameraCharacter>() is { } character ? Of( character, player.Scene )?.Director : null;

	/// <summary>Shakes every character's picture by a name of the game's table, for example an attack's <c>hitCameraShakeName</c>.</summary>
	public static void Shake( Scene scene, string name, Vector3? from = null )
	{
		foreach ( var (_, eye) in eyes )
			if ( eye.Scene == scene ) eye.Director?.Shake( name, from is { } at ? Metres( at ) : null );
	}

	/// <summary>The spaces of objects of one class (<c>volume.*</c>), for whoever wants to know when a character is in one.</summary>
	internal static List<(StageObject Object, CameraShape Shape)> Spaces( Scene scene, string type )
	{
		var found = new List<(StageObject, CameraShape)>();
		if ( scene.GetAllComponents<StageCameras>().FirstOrDefault() is not { } stage ) return found;
		foreach ( var o in scene.GetAllComponents<StageObject>().Where( o => o.Class == type ) )
		{
			var shape = new CameraShape( new CameraObject { Type = type, Id = o.ObjectId, Position = Metres( o.WorldPosition ), Rotation = Turn( o.WorldRotation ), Fields = new CameraFields( o.Values.Values ) }, stage.Surroundings );
			if ( shape.IsValid ) found.Add( (o, shape) );
		}
		return found;
	}

	static Eye Of( ICameraCharacter character, Scene scene )
	{
		var eye = eyes.GetOrCreateValue( character );
		if ( eye.Director is not null && eye.Scene == scene ) return eye;
		if ( SettingsOf( character.CameraGame ) is not { } numbers ) return null;
		var stage = scene.GetAllComponents<StageCameras>().FirstOrDefault();
		var around = stage?.Surroundings ?? new CameraScene { World = new Obstacles( scene ) };
		(eye.Scene, eye.Time, eye.Director) = (scene, -1, new CameraDirector( numbers, around, stage?.objects ));
		return eye;
	}

	/// <summary>A player from this engine's units and axes; the rest (mode, state, stick...) is up to the one who moves them.</summary>
	/// <param name="position">The middle of the body.</param>
	public static CameraPlayer Describe( Vector3 position, Vector3 velocity, Vector3 up, Vector3 facing ) =>
		new() { Position = Metres( position ), Velocity = Metres( velocity ), Up = Axes( up ), Facing = Axes( facing ) };

	/// <summary>The other way round from <see cref="He2Space"/>.</summary>
	static System.Numerics.Vector3 Axes( Vector3 v ) => new( v.y, v.z, v.x );
	static System.Numerics.Vector3 Metres( Vector3 v ) => Axes( v ) / He2Space.Scale;
	static System.Numerics.Quaternion Turn( Rotation r ) => new( r.y, r.z, r.x, r.w );
}
