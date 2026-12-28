using System;

namespace HedgehogEngine2;

/// <summary>
/// What is left of a character when its player really dies: his own body, gone limp. Whoever played him looks at it until
/// they are somebody again, the way the sandbox does it with its own dead.
/// </summary>
[Title( "Fallen Character" ), Group( "Hedgehog Engine 2" ), Icon( "airline_seat_flat" )]
public sealed class FallenCharacter : Component
{
	/// <summary>Seconds he lies there: as long as the sandbox leaves a player's body.</summary>
	const float Lifetime = 60;
	/// <summary>How far away the camera stays, units.</summary>
	const float Far = 100;

	SkinnedModelRenderer drawn;
	PlayerController died;
	Connection owner;
	bool mine, over;
	Angles look;

	/// <summary>Takes a body off its player and lets it fall with the speed it had.</summary>
	internal static void Drop( GameObject body, Vector3 speed, PlayerController player )
	{
		// A single part is a solid thing, not a body with limbs.
		if ( body.GetComponent<SkinnedModelRenderer>() is not { Model.Physics.Parts.Count: > 1 } drawn )
		{
			body.Destroy();
			return;
		}
		body.SetParent( null );
		body.Tags.Add( "ragdoll" );
		// He may have been a ball just now, with the body left out of the picture.
		if ( drawn.SceneObject is { } self ) self.RenderingEnabled = true;
		var limp = body.AddComponent<ModelPhysics>();
		(limp.Model, limp.Renderer) = (drawn.Model, drawn);
		limp.CopyBonesFrom( drawn, true );
		foreach ( var part in limp.Bodies ) if ( part.Component.IsValid() ) part.Component.Velocity = speed;
		var fallen = body.AddComponent<FallenCharacter>();
		(fallen.drawn, fallen.died, fallen.owner, fallen.mine) = (drawn, player, player.Network.Owner, !player.IsProxy);
		if ( body.Scene.Camera is { } eye ) fallen.look = eye.WorldRotation.Angles().WithRoll( 0 );
		fallen.Invoke( Lifetime, body.Destroy );
	}

	/// <summary>Once his player is somebody again the camera is theirs, and he goes, unless the sandbox is told to keep its dead.</summary>
	protected override void OnUpdate()
	{
		if ( over || !Scene.GetAllComponents<PlayerController>().Any( p => p != died && p.Network.Owner == owner ) ) return;
		over = true;
		if ( !ConsoleSystem.GetValue( "sandbox.keepcorpses.players", "false" ).ToBool() ) GameObject.Destroy();
	}

	protected override void OnPreRender()
	{
		if ( over || !mine || !drawn.IsValid() || Scene.Camera is not { } eye ) return;
		look += Input.AnalogLook;
		look.pitch = look.pitch.Clamp( -89, 89 );
		var at = drawn.Bounds.Center + Vector3.Up * 10;
		var back = at - look.Forward * Far;
		// Only the place itself is in the way, not somebody who stands about in it.
		var way = StageCameras.Walls( Scene, Scene.Trace.Ray( at, back ).Radius( 2 ) );
		// Thrown against a wall, he may be halfway in it.
		eye.WorldPosition = way.StartedSolid ? back : way.EndPosition;
		eye.WorldRotation = look;
	}
}
