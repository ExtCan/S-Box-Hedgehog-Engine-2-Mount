using System;
using HedgehogEngine2.Cameras;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// How he is seen: the game's own camera, and which kind of play a place is made for.
public sealed partial class PlayableCharacter : ICameraCharacter, ICameraModifier
{
	string mode = ShadowRules.Forward;
	string side;
	IMotionPath sideLine;
	float gaining, lastSpeed;

	/// <summary>Which way the picture looked last; the stick is meant that way.</summary>
	Rotation seen = Rotation.Identity;

	string ICameraCharacter.CameraGame => Game;

	/// <summary>After the game has set the player's own field of view.</summary>
	int ICameraModifier.CameraOrder => 60;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref Sandbox.CameraView view )
	{
		// In noclip or a seat the player's own camera is the right one.
		if ( IsProxy || motion is null || aside || camera != Scene.Camera || !Controller.UseCameraControls ) return;
		NoticeTurn();
		SetCamera();
		if ( !StageCameras.Apply( GameObject, camera, ref view ) ) return;
		(seen, afresh) = (view.Rotation, false);
		// What the player aims at is in the middle of the picture.
		Controller.EyeAngles = seen.Angles().WithRoll( 0 );
	}

	/// <summary>What the player has chosen for the camera, on his page of the settings or with the wheel.</summary>
	void SetCamera()
	{
		if ( StageCameras.Director( GameObject ) is not { } eyes ) return;
		var wish = Kit.Camera;
		(eyes.Zoom, eyes.Follow.TurnSpeed, eyes.Follow.Corrects) = (wish.Distance, wish.Speed, wish.Corrects);
		if ( behind ) eyes.Follow.Reset();
		behind = false;
	}

	/// <summary>The player has asked for the camera behind him.</summary>
	bool behind;

	/// <summary>
	/// A wall behind the eye can push it into him, and the picture would show him from the inside. Closer than this he isn't
	/// drawn in it, units: the engine does the same with its own player.
	/// </summary>
	const float Inside = 20;

	void ICameraModifier.PostCameraSetup( CameraComponent camera, in Sandbox.CameraView view )
	{
		if ( IsProxy || camera != Scene.Camera ) return;
		bool inside = MathF.Min( view.Position.Distance( Middle ), view.Position.Distance( Middle + Up * 0.35f * He2Space.Scale ) ) < Inside;
		Hide( animator );
		Hide( rolling );

		// Only in this picture: the player's camera leaves out what carries this tag, others show it.
		void Hide( HedgehogAnimator part )
		{
			if ( part.IsValid() && part.Renderer.IsValid() && part.Renderer.SceneObject is { } drawn && drawn.IsValid() ) drawn.Tags.Set( "viewer", inside );
		}
	}

	/// <summary>Where somebody else has turned the player's view since his last step.</summary>
	Angles? turned;

	/// <summary>Whoever sends him elsewhere may turn his view too, as a teleporter does. Otherwise it is as the picture left it.</summary>
	void NoticeTurn()
	{
		if ( MathF.Abs( MathX.DeltaDegrees( Controller.EyeAngles.yaw, seen.Yaw() ) ) > 1 ) turned = Controller.EyeAngles;
	}

	/// <summary>The picture is yet to start afresh, the way <see cref="seen"/> says.</summary>
	bool afresh;

	/// <summary>
	/// Starts the picture afresh, looking that way. Kept from another place, or from before noclip, it would look just anywhere.
	/// His next step can come before the next picture: the stick goes by the new one at once, or he would set off by the old.
	/// </summary>
	void LookAhead( float yaw )
	{
		StageCameras.Director( GameObject )?.Cut();
		(seen, afresh) = (Rotation.FromYaw( yaw ), true);
		Controller.EyeAngles = new Angles( 0, yaw, 0 );
	}

	CameraPlayer ICameraCharacter.CameraState => (climbing ? StageCameras.Describe( Middle, default, Vector3.Up, -Up ) : StageCameras.Describe( Middle, Speed, shownUp, afresh ? seen.Forward : Facing )) with
	{
		Mode = mode == Kit.SideView ? CameraMode.SideView : mode switch { ShadowRules.Boss => CameraMode.Boss, ShadowRules.WhiteSpace => CameraMode.WhiteSpace, FrontiersRules.CyberSpace => CameraMode.CyberSpace, _ => CameraMode.ForwardView },
		State = State is MoveState.WallRun or MoveState.WallCling ? CameraState.Wall : motion is { Grounded: true } && (motion.Ground & GroundFlags.Loop) != 0 && Up.z < 0.7f ? CameraState.Loop : CameraState.Normal,
		IsBoosting = Boosting,
		Acceleration = gaining,
		Stick = looking * Turned,
		// The mouse has the speed the player set for all games; the setting makes it slower or faster than that.
		Mouse = Input.UsingController ? default : new System.Numerics.Vector2( -Input.AnalogLook.yaw.DegreeToRadian(), -Input.AnalogLook.pitch.DegreeToRadian() ) * Turned * Kit.Camera.Speed * 2,
		StageAction = State == MoveState.Grind ? "GRIND" : null,
		SidePath = side,
	};

	/// <summary>Where the right stick or the arrow keys turn the camera.</summary>
	System.Numerics.Vector2 looking;

	/// <summary>Minus one for a direction the player wants the other way round.</summary>
	System.Numerics.Vector2 Turned => new( Kit.Camera.ReverseX ? -1 : 1, Kit.Camera.ReverseY ? -1 : 1 );

	/// <summary>The stick as a direction on the ground he stands on, seen from the camera; also on walls and ceilings.</summary>
	System.Numerics.Vector3 Aim()
	{
		bool steering = stick.LengthSquared >= 0.0025f;
		if ( !steering && !runway.IsValid() ) return default;
		var ground = MotionSpace.Direction( motion.Grounded ? motion.GroundNormal : motion.WorldUp );
		float into = Vector3.Dot( seen.Forward, ground );
		var ahead = seen.Forward - ground * into;
		// Looking down on him, or at a wall he stands on: up in the picture is ahead.
		if ( into < -0.7f || ahead.Length < 0.1f ) ahead = seen.Up - ground * Vector3.Dot( seen.Up, ground );
		ahead = ahead.Normal;
		var way = steering ? (ahead * stick.x + Vector3.Cross( ground, ahead ) * stick.y).Normal : default;
		(way, float push) = Steered( way, steering ? MathF.Min( stick.Length, 1 ) : 0 );
		way -= ground * Vector3.Dot( way, ground );
		// The movement wants it as if he stood upright, and turns it onto his ground itself.
		var level = MotionMath.Carry( MotionSpace.Axes( way.Normal ), MotionSpace.Axes( ground ), motion.WorldUp );
		return MotionMath.Unit( MotionMath.Flat( level, motion.WorldUp ), default ) * push;
	}

	// ---------------------------------------------------------------- forward, side view, boss, White Space

	List<(StageObject Object, CameraShape Shape)> switches, sideLines;
	string home;

	/// <summary>
	/// The lines of a stage that is a side view throughout, as eleven of Cyber Space are; null in all others. Nothing switches
	/// the view there: he is on the line he is near.
	/// </summary>
	List<StagePath> guides;
	StagePath guide;

	void FindGuides()
	{
		if ( StageInfo.Of( Scene ) is not { } stage || StageInfo.GameOf( Scene ) is not { } game ) return;
		if ( Formats.Level.StageTable.Load( game.Library ).Rows.FirstOrDefault( r => r.Name == stage.Code )?.HasAttr( "sideview" ) != true ) return;
		guides = Scene.GetAllComponents<StagePath>().Where( p => p.PathName?.EndsWith( "_SV", StringComparison.OrdinalIgnoreCase ) == true ).ToList();
	}

	/// <summary>
	/// The line he is on. He keeps the one he has, straight on across the gap behind its end too, until he comes to the next
	/// or something has carried him off it. Null far from all: one of these stages is rails for the most part.
	/// </summary>
	StagePath Guide( Vector3 at )
	{
		const float Reach = 60 * He2Space.Scale, Beside = 3 * He2Space.Scale;
		var had = guide.IsValid() ? Near( guide ) : (Off: float.MaxValue, Aside: float.MaxValue, Beyond: true);
		if ( had.Off > Reach || had.Aside > Beside ) had.Off = float.MaxValue;
		else if ( !had.Beyond ) return guide;

		StagePath best = null, closest = null;
		float least = Reach, less = Reach;
		foreach ( var path in guides )
		{
			if ( !path.IsValid() ) continue;
			var place = Near( path );
			if ( place.Off < less ) (closest, less) = (path, place.Off);
			// Without the line he had, one farther aside will do as well.
			if ( !place.Beyond && place.Off < least && (place.Aside < Beside || had.Off == float.MaxValue) ) (best, least) = (path, place.Off);
		}
		return best ?? (had.Off < float.MaxValue ? guide : closest);

		(float Off, float Aside, bool Beyond) Near( StagePath path )
		{
			if ( !path.Nearest( at, Reach * 2, out float along ) ) return (float.MaxValue, float.MaxValue, true);
			var place = path.At( along );
			var way = at - place.Position;
			float past = Vector3.Dot( way, place.Rotation.Forward );
			return (way.Length, MathF.Abs( Vector3.Dot( way, place.Rotation.Right ) ), !path.Closed && (along <= 0 && past < -1 || along >= path.Length && past > 1));
		}
	}

	/// <summary>
	/// Which rules hold here. A stage is played forward unless its table says it is a side view, a boss or White Space; its
	/// volumes switch to a side view and back, the most important one a character is in wins.
	/// </summary>
	void ChooseMode( Vector3 from, Vector3 to )
	{
		if ( switches is null )
		{
			(switches, sideLines) = (StageCameras.Spaces( Scene, "DimensionVolume" ), StageCameras.Spaces( Scene, "SideViewPathVolume" ));
			home = HomeMode();
			FindGuides();
		}
		var (a, b) = (MotionSpace.Metres( from ), MotionSpace.Metres( to ));
		string line = null, next = home;
		StageObject box = null;
		if ( guides is not null )
		{
			string named = null;
			foreach ( var (place, shape) in sideLines )
				if ( place.IsValid() && shape.Touches( a, b ) ) named = place.Values.Text( "pathName" );
			guide = named is null ? Guide( to ) : guides.Find( p => p.IsValid() && string.Equals( p.PathName, named, StringComparison.OrdinalIgnoreCase ) ) ?? Guide( to );
			if ( guide.IsValid() ) (next, line) = (Kit.SideView, guide.PathName);
		}
		else if ( home is ShadowRules.Forward or FrontiersRules.CyberSpace )
		{
			int best = int.MinValue;
			foreach ( var (place, shape) in switches )
			{
				if ( !place.IsValid() || place.Values.Is( "state", "OFF" ) || !shape.Touches( a, b ) ) continue;
				int weight = place.Values.Whole( "priority" );
				if ( weight <= best ) continue;
				(best, box, next) = (weight, place, place.Values.Flag( "isSideview" ) ? Kit.SideView : home);
				line = place.Values.Text( "pathName" );
			}
			if ( next == Kit.SideView )
				foreach ( var (place, shape) in sideLines )
					if ( place.IsValid() && shape.Touches( a, b ) ) line = place.Values.Text( "pathName" );
		}
		if ( next != Kit.SideView ) line = null;
		if ( next == mode && line == side )
		{
			KeepLine();
			return;
		}
		// A box that names no path is laid along the way through it, so its own middle is the line.
		IMotionPath along = next != Kit.SideView ? null : line == "" ? new BoxLine( box ) : world.Line( StagePath.Find( Scene, line ) );
		// A side view without its line would let him wander off.
		if ( next == Kit.SideView && along is null ) (next, line) = (home, null);
		if ( next != mode && Read( Host, next ) is { } rules ) motion.Rules = rules;
		(mode, side, sideLine) = (next, line, along);
		KeepLine();
	}

	/// <summary>The line he is kept on in a side view; one the stage runs him along goes before the view's own.</summary>
	void KeepLine()
	{
		motion.Led = runway.IsValid();
		motion.SidePath = mode == Kit.SideView && runway.IsValid() ? world.Line( runway ) : sideLine;
	}

	string HomeMode()
	{
		if ( StageInfo.Of( Scene )?.Code is not { } code || Host is not { } host ) return ShadowRules.Forward;
		var row = Formats.Level.StageTable.Load( host.Library ).Rows.FirstOrDefault( r => r.Name == code );
		// Sonic has numbers of their own for the stages of Cyber Space, the others don't.
		if ( row?.HasAttr( "cyber" ) == true && Read( host, FrontiersRules.CyberSpace ) is not null ) return FrontiersRules.CyberSpace;
		return row is null ? ShadowRules.Forward : row.HasAttr( "whitespace" ) ? ShadowRules.WhiteSpace : row.HasAttr( "boss" ) ? ShadowRules.Boss : ShadowRules.Forward;
	}
}
