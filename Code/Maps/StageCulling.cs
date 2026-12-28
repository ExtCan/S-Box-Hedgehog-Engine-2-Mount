using System;

namespace HedgehogEngine2;

/// <summary>
/// For every pixel the engine asks the stage's light fields one after another which of them holds it, and a stage has up
/// to sixty: in an open place a pixel asks them all. A field with no part of it in view can't hold a pixel on screen, so
/// it is switched off while that is so.
/// </summary>
[Title( "Stage Light Field Culling" ), Category( "Hedgehog Engine 2" ), Icon( "filter_alt" )]
public sealed class StageFieldCulling : Component
{
	/// <summary>Keeps every field on, for pictures taken by another camera than the main one.</summary>
	[Property] public bool KeepAll { get; set; }

	/// <summary>How far past the edges of the picture a field stays on, for a view that turns between two frames (radians).</summary>
	const float Margin = 0.3f;

	readonly List<(IndirectLightVolume Volume, Vector3[] Corners)> fields = new();

	protected override void OnStart()
	{
		foreach ( var volume in GameObject.GetComponentsInChildren<IndirectLightVolume>( true ) )
		{
			var place = volume.WorldTransform;
			fields.Add( (volume, volume.Bounds.Corners.Select( c => place.PointToWorld( c ) ).ToArray()) );
		}
	}

	protected override void OnPreRender()
	{
		if ( !Game.IsPlaying || Scene.Camera is not { } camera ) return;
		var eye = camera.WorldPosition;
		var turn = camera.WorldRotation.Inverse;
		float shape = Screen.Width / MathF.Max( Screen.Height, 1 ), angle = MathF.Tan( camera.FieldOfView.DegreeToRadian() / 2 );
		bool vertical = camera.FovAxis == CameraComponent.Axis.Vertical;
		float wide = Widened( vertical ? angle * shape : angle ), tall = Widened( vertical ? angle : angle / shape );
		foreach ( var (volume, corners) in fields )
		{
			if ( !volume.IsValid() ) continue;
			bool seen = KeepAll || InView( corners, eye, turn, wide, tall );
			if ( volume.Enabled != seen ) volume.Enabled = seen;
		}

		static float Widened( float slope ) => MathF.Tan( MathF.Min( MathF.Atan( slope ) + Margin, 1.5f ) );
	}

	/// <summary>Whether a box may reach into the view: not when all of its corners are beyond the same side of it.</summary>
	static bool InView( Vector3[] corners, Vector3 eye, Rotation turn, float wide, float tall )
	{
		int behind = 0, left = 0, right = 0, above = 0, below = 0;
		foreach ( var corner in corners )
		{
			// Ahead, left and up of the eye.
			var at = turn * (corner - eye);
			if ( at.x < 0 ) behind++;
			if ( at.y > at.x * wide ) left++;
			if ( at.y < -at.x * wide ) right++;
			if ( at.z > at.x * tall ) above++;
			if ( at.z < -at.x * tall ) below++;
		}
		return behind < corners.Length && left < corners.Length && right < corners.Length && above < corners.Length && below < corners.Length;
	}

	protected override void OnDisabled()
	{
		foreach ( var (volume, _) in fields )
			if ( volume.IsValid() ) volume.Enabled = true;
	}
}
