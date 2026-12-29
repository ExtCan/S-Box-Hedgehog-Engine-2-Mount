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

	/// <summary>After the game has set the player's own field of view.</summary>
	int ICameraModifier.CameraOrder => 60;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref Sandbox.CameraView view )
	{
		// In noclip or a seat the player's own camera is the right one.
		if ( IsProxy || motion is null || aside || camera != Scene.Camera || !Controller.UseCameraControls ) return;
		NoticeTurn();
		if ( !StageCameras.Apply( GameObject, camera, ref view ) ) return;
		(seen, afresh) = (view.Rotation, false);
		// What the player aims at is in the middle of the picture.
		Controller.EyeAngles = seen.Angles().WithRoll( 0 );
	}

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
		Mode = mode switch { ShadowRules.Side => CameraMode.SideView, ShadowRules.Boss => CameraMode.Boss, ShadowRules.WhiteSpace => CameraMode.WhiteSpace, _ => CameraMode.ForwardView },
		State = State is MoveState.WallRun or MoveState.WallCling ? CameraState.Wall : motion is { Grounded: true } && (motion.Ground & GroundFlags.Loop) != 0 && Up.z < 0.7f ? CameraState.Loop : CameraState.Normal,
		IsBoosting = Boosting,
		Acceleration = gaining,
		Stick = Input.UsingController ? new( Input.GetAnalog( InputAnalog.RightStickX ), -Input.GetAnalog( InputAnalog.RightStickY ) ) : default,
		Mouse = Input.UsingController ? default : new( -Input.AnalogLook.yaw.DegreeToRadian(), -Input.AnalogLook.pitch.DegreeToRadian() ),
		StageAction = State == MoveState.Grind ? "GRIND" : null,
		SidePath = side,
	};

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
	/// Which rules hold here. A stage is played forward unless its table says it is a boss or White Space; its volumes switch
	/// to a side view and back, the most important one a character is in wins.
	/// </summary>
	void ChooseMode( Vector3 from, Vector3 to )
	{
		if ( switches is null )
		{
			(switches, sideLines) = (StageCameras.Spaces( Scene, "DimensionVolume" ), StageCameras.Spaces( Scene, "SideViewPathVolume" ));
			home = HomeMode();
		}
		var (a, b) = (MotionSpace.Metres( from ), MotionSpace.Metres( to ));
		string line = null, next = home;
		StageObject box = null;
		if ( home == ShadowRules.Forward )
		{
			int best = int.MinValue;
			foreach ( var (place, shape) in switches )
			{
				if ( !place.IsValid() || place.Values.Is( "state", "OFF" ) || !shape.Touches( a, b ) ) continue;
				int weight = place.Values.Whole( "priority" );
				if ( weight <= best ) continue;
				(best, box, next) = (weight, place, place.Values.Flag( "isSideview" ) ? ShadowRules.Side : ShadowRules.Forward);
				line = place.Values.Text( "pathName" );
			}
			if ( next == ShadowRules.Side )
				foreach ( var (place, shape) in sideLines )
					if ( place.IsValid() && shape.Touches( a, b ) ) line = place.Values.Text( "pathName" );
		}
		if ( next != ShadowRules.Side ) line = null;
		if ( next == mode && line == side )
		{
			KeepLine();
			return;
		}
		// A box that names no path is laid along the way through it, so its own middle is the line.
		IMotionPath along = next != ShadowRules.Side ? null : line == "" ? new BoxLine( box ) : world.Line( StagePath.Find( Scene, line ) );
		// A side view without its line would let him wander off.
		if ( next == ShadowRules.Side && along is null ) (next, line) = (ShadowRules.Forward, null);
		if ( next != mode && Read( Host, next ) is { } rules ) motion.Rules = rules;
		(mode, side, sideLine) = (next, line, along);
		KeepLine();
	}

	/// <summary>The line he is kept on in a side view; one the stage runs him along goes before the view's own.</summary>
	void KeepLine()
	{
		motion.Led = runway.IsValid();
		motion.SidePath = mode == ShadowRules.Side && runway.IsValid() ? world.Line( runway ) : sideLine;
	}

	string HomeMode()
	{
		if ( StageInfo.Of( Scene )?.Code is not { } code || Host is not { } host ) return ShadowRules.Forward;
		var row = Formats.Level.StageTable.Load( host.Library ).Rows.FirstOrDefault( r => r.Name == code );
		return row is null ? ShadowRules.Forward : row.HasAttr( "whitespace" ) ? ShadowRules.WhiteSpace : row.HasAttr( "boss" ) ? ShadowRules.Boss : ShadowRules.Forward;
	}
}
