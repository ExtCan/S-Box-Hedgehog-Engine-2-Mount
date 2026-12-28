using System;

namespace HedgehogEngine2;

/// <summary>
/// The player as they were before they became a character: everything that is changed for him, so that it can be put back.
/// </summary>
public sealed class OldBody
{
	/// <summary>
	/// From the player's origin up to the middle of the character. The engine's own colliders are made small enough to stay
	/// inside the character's ball at any angle, so that they never touch the ground he runs on: the movement does that.
	/// </summary>
	public const float Low = 0.4f * He2Space.Scale;
	const float Tall = 2 * Low, Wide = 16;

	public float BodyRadius { get; set; }
	public float BodyHeight { get; set; }
	public float DuckedHeight { get; set; }
	public float JumpSpeed { get; set; }
	public string DuckButton { get; set; }
	public string ToggleCameraModeButton { get; set; }
	public bool ThirdPerson { get; set; }
	public bool RotateWithGround { get; set; }
	public bool EnableFootstepSounds { get; set; }
	public bool UseCameraControls { get; set; }

	public bool UseLookControls { get; set; }

	public static OldBody Of( PlayerController p ) => new()
	{
		BodyRadius = p.BodyRadius,
		BodyHeight = p.BodyHeight,
		DuckedHeight = p.DuckedHeight,
		JumpSpeed = p.JumpSpeed,
		DuckButton = p.DuckButton,
		ToggleCameraModeButton = p.ToggleCameraModeButton,
		ThirdPerson = p.ThirdPerson,
		RotateWithGround = p.RotateWithGround,
		EnableFootstepSounds = p.EnableFootstepSounds,
		UseCameraControls = p.UseCameraControls,
		UseLookControls = p.UseLookControls,
	};

	/// <summary>Takes the walking about out of the controller. Run on every machine.</summary>
	public void Hide( PlayerController p )
	{
		p.BodyRadius = Wide;
		p.BodyHeight = p.DuckedHeight = Tall;
		// The controller's own jump, duck and view switch would work beside the character's.
		p.JumpSpeed = 0;
		p.DuckButton = p.ToggleCameraModeButton = "";
		p.ThirdPerson = true;
		p.RotateWithGround = p.EnableFootstepSounds = false;
		// The camera turns with the character, and the eyes with the camera.
		p.UseLookControls = false;
		// Objects of a stage deal with the first who answers: that has to be the character.
		if ( p.GetComponent<StageActor>() is { } plain ) plain.Enabled = false;
	}

	public void Restore( PlayerController p )
	{
		p.BodyRadius = BodyRadius;
		p.BodyHeight = BodyHeight;
		p.DuckedHeight = DuckedHeight;
		p.JumpSpeed = JumpSpeed;
		p.DuckButton = DuckButton;
		p.ToggleCameraModeButton = ToggleCameraModeButton;
		p.ThirdPerson = ThirdPerson;
		p.RotateWithGround = RotateWithGround;
		p.EnableFootstepSounds = EnableFootstepSounds;
		p.UseCameraControls = UseCameraControls;
		p.UseLookControls = UseLookControls;
		if ( p.GetComponent<StageActor>( true ) is { } plain ) plain.Enabled = true;
	}
}
