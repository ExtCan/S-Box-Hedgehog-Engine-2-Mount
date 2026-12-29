using System;

namespace HedgehogEngine2;

/// <summary>Draws the space of a camera trigger on the ground, then takes the place of its camera from where the player stands.</summary>
sealed class CameraTool( StageBuilder builder ) : BuilderTool( builder )
{
	enum Step3 { Nothing, Space, Camera }

	Step3 doing;
	Vector3 from, to;
	Rotation turn;
	float high = 4 * M, pressed;
	TriggerCamera kind;

	(CameraTrigger Thing, int Index)? aimed;
	CameraTrigger held;

	public override string Title => "Camera Trigger";

	static string Name( TriggerCamera kind ) => kind switch
	{
		TriggerCamera.Point => "Fixed point, looks at the player",
		TriggerCamera.Fixed => "Fixed view",
		TriggerCamera.Follow => "Follows at this distance and angle",
		_ => "Side view at this distance and angle",
	};

	public override string Note => doing switch
	{
		Step3.Space => $"{MathF.Abs( Size.y ) / M:0.0} x {MathF.Abs( Size.x ) / M:0.0} m, {high / M:0.0} m high",
		Step3.Camera => Name( kind ),
		_ => aimed is { } a ? Name( a.Thing.View ) : "Draw the space it works in",
	};

	public override IEnumerable<(string, string)> Hints
	{
		get
		{
			if ( held.IsValid() ) yield return ("attack2", "Let go");
			else if ( doing == Step3.Space )
			{
				yield return ("attack1", "Let go: the space is done");
				yield return ("SlotNext", "Height of the space");
				yield return ("attack2", "Start again");
			}
			else if ( doing == Step3.Camera )
			{
				yield return ("attack1", "Put the camera where you stand");
				yield return ("SlotNext", "Another kind of camera");
				yield return ("attack2", "Start again");
			}
			else if ( aimed is not null )
			{
				yield return ("attack1", "Put its camera somewhere else");
				yield return ("attack2", "Hold: move the space");
				yield return ("Reload", "Take it away");
			}
			else yield return ("attack1", "Hold and draw the space");
		}
	}

	/// <summary>The drawn space seen along the way the player looked: x is its length, y its width.</summary>
	Vector3 Size => turn.Inverse * (to - from);

	/// <summary>The one whose camera is set anew, or null for one that is just being made.</summary>
	CameraTrigger again;

	public override bool Step()
	{
		if ( !held.IsValid() ) held = null;
		aimed = doing == Step3.Nothing && held is null ? Aimed<CameraTrigger>() : null;
		if ( aimed is { } other && !Mine( other.Thing ) ) aimed = null;
		foreach ( var one in Scene.GetAllComponents<CameraTrigger>() )
		{
			bool hot = aimed is { } a && a.Thing == one || held == one;
			one.Draw( Draw, hot ? Chosen : Calm );
			Handle( one.Handles[0], hot ? Chosen : Calm );
		}

		switch ( doing )
		{
			case Step3.Space: DrawSpace(); return true;
			case Step3.Camera: SetCamera(); return true;
		}
		if ( held is not null )
		{
			Lift = 0;
			held.WorldPosition = Spot( false );
			if ( !Input.Down( "attack2" ) ) held = null;
			return true;
		}
		if ( aimed is { } at )
		{
			if ( Input.Pressed( "attack1" ) ) (doing, again, kind) = (Step3.Camera, at.Thing, at.Thing.View);
			else if ( Input.Pressed( "attack2" ) ) held = at.Thing;
			else if ( Input.Pressed( "Reload" ) ) at.Thing.GameObject.Destroy();
			return true;
		}
		Lift = 0;
		var spot = Spot( false );
		Handle( spot, Bright, 0.6f );
		if ( !Input.Pressed( "attack1" ) ) return false;
		(doing, from, to, turn, pressed, again) = (Step3.Space, spot, spot, Facing, RealTime.Now, null);
		return true;
	}

	BBox Drawn => BBox.FromPoints( [Vector3.Zero, Size.WithZ( high )] );

	void DrawSpace()
	{
		high = (high + Builder.TakeWheel() * 0.5f * M).Clamp( M, 100 * M );
		// Along the floor it began on, so the space stays level on a slope and over a hole.
		var ray = Builder.AimRay;
		if ( new Plane( from, Vector3.Up ).Trace( ray, true, 150 * M ) is { } on ) to = on;
		// Its length lies along the way one looks at its middle, in steps of five degrees so it can be laid along the map's walls.
		var way = ((from + to) / 2 - ray.Position).WithZ( 0 );
		if ( way.Length > M ) turn = Rotation.FromYaw( MathF.Round( way.EulerAngles.yaw / 5 ) * 5 );
		Draw.Box( Drawn, Bright, transform: new Transform( from, turn ) );
		if ( Input.Pressed( "attack2" ) ) { Cancel(); return; }
		// Held and drawn, or one click at each corner.
		bool wide = MathF.Abs( Size.x ) > M && MathF.Abs( Size.y ) > M;
		if ( wide && (Input.Released( "attack1" ) && RealTime.Now - pressed > 0.25f || Input.Pressed( "attack1" ) && RealTime.Now > pressed) ) doing = Step3.Camera;
	}

	void SetCamera()
	{
		if ( Input.Pressed( "attack2" ) || again is not null && !again.IsValid() ) { Cancel(); return; }
		int kinds = Enum.GetValues<TriggerCamera>().Length;
		kind = (TriggerCamera)(((int)kind + (int)Builder.TakeWheel() + kinds) % kinds);
		var space = Drawn;
		var middle = again is not null ? again.WorldPosition : new Transform( from, turn ).PointToWorld( space.Center.WithZ( 0 ) );
		if ( again is null ) Draw.Box( space, Bright, transform: new Transform( from, turn ) );
		var eye = new Transform( Builder.AimRay.Position, Rotation.LookAt( Builder.AimRay.Forward ) );
		Draw.Line( middle + Vector3.Up * 0.9f * M, eye.Position + eye.Rotation.Down * 20 + eye.Rotation.Forward * 30, Bright.WithAlpha( 0.5f ), overlay: true );
		if ( !Input.Pressed( "attack1" ) ) return;

		void Set( CameraTrigger made )
		{
			made.View = kind;
			made.SetEye( eye );
		}
		if ( again is not null ) Set( again );
		else BuiltThing.Place<CameraTrigger>( Builder, "Camera Trigger", new Transform( middle, turn ), made =>
		{
			(made.Length, made.Width, made.Height) = (Metres( space.Size.x ), Metres( space.Size.y ), Metres( space.Size.z ));
			Set( made );
		} );
		(doing, again) = (Step3.Nothing, null);
	}

	static float Metres( float units ) => MathF.Round( (units / M).Clamp( 1, 200 ), 1 );

	public override void Cancel() => (doing, held, again) = (Step3.Nothing, null, null);
}
