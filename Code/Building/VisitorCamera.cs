using System;
using HedgehogEngine2.Cameras;

namespace HedgehogEngine2;

/// <summary>
/// Shows an ordinary player through the camera of a built trigger. A character of the games is always seen by the game's
/// cameras; everybody else only while they are in such a space, and gets their own view back after it. Whoever holds the
/// builder keeps their own view, or nobody could work on a trigger they stand in.
/// </summary>
[Title( "Visitor Camera" ), Group( "Hedgehog Engine 2 Building" ), Icon( "videocam" )]
public sealed class VisitorCamera : Component, ICameraCharacter, ICameraModifier
{
	PlayerController player;

	/// <summary>How much of the picture is the trigger's: 0 none, 1 all of it.</summary>
	float part;
	float easeOut;
	bool inside, wasThird;
	Sandbox.CameraView picture;

	string ICameraCharacter.CameraGame => Scene.GetAllComponents<CameraTrigger>().FirstOrDefault()?.Game ?? "shadowgenerations";

	CameraPlayer ICameraCharacter.CameraState => StageCameras.Describe( WorldPosition + Vector3.Up * 0.9f * He2Space.Scale, player.Velocity, Vector3.Up, player.EyeAngles.WithPitch( 0 ).Forward );

	/// <summary>After the player's own camera.</summary>
	int ICameraModifier.CameraOrder => 60;

	protected override void OnEnabled() => player = GetComponent<PlayerController>();

	protected override void OnDisabled()
	{
		if ( part > 0 && player.IsValid() ) player.ThirdPerson = wasThird;
		part = 0;
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref Sandbox.CameraView view )
	{
		if ( IsProxy || camera != Scene.Camera || !player.IsValid() || !player.UseCameraControls ) return;
		var seen = view;
		bool now = !StageBuilder.InHand( Scene ) && StageCameras.Apply( GameObject, camera, ref seen ) && StageCameras.Director( GameObject )?.Winner is { } winner
			&& Scene.GetAllComponents<CameraTrigger>().Any( t => t.SpaceId == winner.Source.Id );
		if ( now )
		{
			var by = StageCameras.Director( GameObject ).Winner;
			if ( !inside )
			{
				// It comes from the game's own follow camera, which nobody sees here: straight to the new one instead.
				StageCameras.Director( GameObject ).Cut();
				if ( part <= 0 ) wasThird = player.ThirdPerson;
			}
			(picture, easeOut) = (seen, by.EaseOut);
			part = by.EaseIn > 0 ? MathF.Min( 1, part + Time.Delta / by.EaseIn ) : 1;
		}
		else if ( part > 0 )
		{
			part = easeOut > 0 ? MathF.Max( 0, part - Time.Delta / easeOut ) : 0;
			if ( part <= 0 ) player.ThirdPerson = wasThird;
		}
		inside = now;
		if ( part <= 0 ) return;

		// The body is only drawn, and the hands only gone, in third person. The way there still begins at the eyes.
		player.ThirdPerson = wasThird || part > 0.15f;
		var own = view;
		if ( !wasThird ) (own.Position, own.Rotation) = (player.EyeTransform.Position, player.EyeAngles.ToRotation());
		float t = part * part * (3 - 2 * part);
		view.Position = Vector3.Lerp( own.Position, picture.Position, t );
		view.Rotation = Rotation.Slerp( own.Rotation, picture.Rotation, t );
		view.FieldOfView = MathX.Lerp( own.FieldOfView, picture.FieldOfView, t );
	}
}
