using System;
using HedgehogEngine2.Cameras;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// How he is seen: the game's own camera, and which kind of play a place is made for.
public sealed partial class PlayableCharacter : ICameraCharacter, ICameraModifier
{
	string mode = ShadowRules.Forward;
	string side;
	float gaining, lastSpeed;

	/// <summary>Which way the picture looked last; the stick is meant that way.</summary>
	Rotation seen = Rotation.Identity;

	/// <summary>After the game has set the player's own field of view.</summary>
	int ICameraModifier.CameraOrder => 60;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref Sandbox.CameraView view )
	{
		if ( IsProxy || motion is null || camera != Scene.Camera || !Controller.UseCameraControls ) return;
		if ( !StageCameras.Apply( GameObject, camera, ref view ) ) return;
		seen = view.Rotation;
		// What the player aims at is in the middle of the picture.
		Controller.EyeAngles = seen.Angles().WithRoll( 0 );
	}

	CameraPlayer ICameraCharacter.CameraState => StageCameras.Describe( Middle, Speed, shownUp, Facing ) with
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
		if ( stick.LengthSquared < 0.0025f ) return default;
		var ground = MotionSpace.Direction( motion.Grounded ? motion.GroundNormal : System.Numerics.Vector3.UnitY );
		var ahead = seen.Forward - ground * Vector3.Dot( seen.Forward, ground );
		// Looking straight down on him: up in the picture is ahead.
		if ( ahead.Length < 0.1f ) ahead = seen.Up - ground * Vector3.Dot( seen.Up, ground );
		ahead = ahead.Normal;
		var way = ahead * stick.x + Vector3.Cross( ground, ahead ) * stick.y;
		float push = MathF.Min( stick.Length, 1 );
		// The movement wants it as if he stood upright, and turns it onto his ground itself.
		var level = MotionMath.Carry( MotionSpace.Axes( way.Normal ), MotionSpace.Axes( ground ), System.Numerics.Vector3.UnitY );
		return MotionMath.Unit( MotionMath.Flat( level, System.Numerics.Vector3.UnitY ), default ) * push;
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
		if ( home == ShadowRules.Forward )
		{
			int best = int.MinValue;
			foreach ( var (place, shape) in switches )
			{
				if ( !place.IsValid() || place.Values.Is( "state", "OFF" ) || !shape.Touches( a, b ) ) continue;
				int weight = place.Values.Whole( "priority" );
				if ( weight <= best ) continue;
				(best, next) = (weight, place.Values.Flag( "isSideview" ) ? ShadowRules.Side : ShadowRules.Forward);
				line = place.Values.Text( "pathName" );
			}
			if ( next == ShadowRules.Side )
				foreach ( var (place, shape) in sideLines )
					if ( place.IsValid() && shape.Touches( a, b ) ) line = place.Values.Text( "pathName" );
		}
		if ( next != ShadowRules.Side ) line = null;
		if ( next == mode && line == side ) return;
		var path = string.IsNullOrEmpty( line ) ? null : StagePath.Find( Scene, line );
		// A side view without its line would let him wander off.
		if ( next == ShadowRules.Side && !path.IsValid() ) (next, line) = (ShadowRules.Forward, null);
		if ( next != mode && Read( Host, next ) is { } rules ) motion.Rules = rules;
		(mode, side) = (next, line);
		motion.SidePath = world.Line( path );
	}

	string HomeMode()
	{
		if ( StageInfo.Of( Scene )?.Code is not { } code || Host is not { } host ) return ShadowRules.Forward;
		var row = Formats.Level.StageTable.Load( host.Library ).Rows.FirstOrDefault( r => r.Name == code );
		return row is null ? ShadowRules.Forward : row.HasAttr( "whitespace" ) ? ShadowRules.WhiteSpace : row.HasAttr( "boss" ) ? ShadowRules.Boss : ShadowRules.Forward;
	}
}
