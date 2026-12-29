namespace HedgehogEngine2.Cameras;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>
/// Decides which camera shows a player and blends from one to the next. One per player: give it the player every frame
/// and use the view it returns.
/// </summary>
public sealed class CameraDirector
{
	// Who wins: volumes marked so, then the shots of moves, then other volumes, then the camera behind the player.
	public const int HighPriority = 2000;
	const int ActionPriority = 1000;

	/// <summary>One camera taking over; those before it go on moving until it has.</summary>
	sealed class Layer
	{
		public StageCamera Camera;
		public float Time, Duration;
		public CameraBlend Kind;
		public CameraMix Mix;
		public CameraArm Arm;
		public bool Collides;
	}

	readonly CameraSettings settings;
	readonly CameraScene scene;
	readonly List<CameraSwitch> switches = new(), arrived = new();
	readonly Dictionary<Guid, CameraSwitch> byId = new();
	readonly Dictionary<CameraSwitch, long> entered = new();
	readonly List<Layer> layers = new();
	readonly Dictionary<StageCamera, CameraPose> poses = new();
	readonly CameraShakes shakes = new();
	readonly List<ShakeTrigger> triggers = new();
	readonly BoostZoom zoom = new();

	long order;
	CameraSwitch winner;
	Vector3? last;
	CameraPose? shown;
	bool cut = true;

	string action;
	ActionShots shots;
	readonly List<ActionCamera> actionCameras = new();
	int shot;
	float shotTime;

	/// <summary>The camera behind the player, for its options.</summary>
	public FollowCamera Follow { get; }

	public IReadOnlyList<CameraSwitch> Switches => switches;

	/// <summary>Placed cameras that can't be used, and why.</summary>
	public IReadOnlyList<(CameraObject Object, string Problem)> Problems => problems;
	readonly List<(CameraObject, string)> problems = new();

	/// <summary>The camera that has, or is getting, the picture.</summary>
	public StageCamera Current => layers.Count > 0 ? layers[^1].Camera : null;
	public bool IsBlending => layers.Count > 1;

	/// <summary>The switch that has it, or null when the camera behind the player or a move has.</summary>
	public CameraSwitch Winner => winner;

	/// <summary>How many times as far off as in the game the player wants the camera, in every camera that hangs on them.</summary>
	public float Zoom { get; set; } = 1;

	/// <summary>Lets the player look about in volumes that allow it: those then don't take the picture.</summary>
	public bool FreeMode { get; set; }

	/// <param name="objects">The camera objects of the stage, or null in a place without any.</param>
	public CameraDirector( CameraSettings settings, CameraScene scene, IEnumerable<CameraObject> objects = null )
	{
		(this.settings, this.scene) = (settings, scene);
		Follow = new FollowCamera( mode => settings.Follow( mode ) );

		var all = new Dictionary<Guid, CameraObject>();
		if ( objects is not null )
			foreach ( var o in objects ) all.TryAdd( o.Id, o );
		var cameras = new Dictionary<Guid, StageCamera>();
		foreach ( var o in all.Values )
			if ( o.Type is "CameraVolume" or "CameraVolumePlayerAction" or "CameraVolumeOnce" or "CameraActivator" )
			{
				if ( CameraOf( o.Fields.Id( "target" ), o ) is not { } camera ) continue;
				var gate = new CameraSwitch( o, camera, scene );
				if ( gate.Shape is { IsValid: false } ) problems.Add( (o, $"path {o.Fields.Text( "volume.pathName" )} of its space not found") );
				switches.Add( gate );
				byId[o.Id] = gate;
			}
		foreach ( var o in all.Values ) if ( o.Type == "CameraShakeTrigger" ) triggers.Add( new ShakeTrigger( o ) );
		foreach ( var o in all.Values )
			if ( o.Type == "CameraVolumeSub" )
			{
				if ( byId.TryGetValue( o.Fields.Id( "target" ), out var parent ) ) parent.MoreShapes.Add( new CameraShape( o, scene ) );
				else problems.Add( (o, "its volume is missing or has no camera") );
			}

		StageCamera CameraOf( Guid id, CameraObject user )
		{
			if ( cameras.TryGetValue( id, out var known ) ) return known;
			if ( !all.TryGetValue( id, out var target ) )
			{
				problems.Add( (user, id == Guid.Empty ? "names no camera" : "its camera is missing") );
				return null;
			}
			var camera = StageCamera.Create( target, scene, settings, out var problem );
			if ( camera is null ) problems.Add( (target, problem) );
			return cameras[id] = camera;
		}
	}

	/// <summary>Drops every blend: for a start, a teleport or coming back to life.</summary>
	public void Cut()
	{
		layers.Clear();
		shakes.Clear();
		zoom.Reset();
		(last, shown, cut) = (null, null, true);
	}

	/// <summary>Switches a volume or activator on or off, as events of a stage do. False if there is none with this id.</summary>
	public bool Switch( Guid id, bool on )
	{
		if ( !byId.TryGetValue( id, out var gate ) ) return false;
		gate.Set( on );
		return true;
	}

	/// <summary>Shakes the picture by a name of the game's table; names it doesn't know do nothing.</summary>
	public void Shake( string name, Vector3? from = null )
	{
		if ( !string.IsNullOrEmpty( name ) && settings.Shakes.TryGetValue( name, out var shake ) ) shakes.Start( shake, from );
	}

	public void Shake( in ShakeSettings shake, Vector3? from = null ) => shakes.Start( shake, from );

	public CameraView Update( in CameraPlayer input, float dt )
	{
		var player = input.Checked();
		foreach ( var gate in switches )
		{
			bool was = gate.IsOn;
			gate.Step( player, last ?? player.Position, dt );
			if ( gate.IsOn && !was ) arrived.Add( gate );
		}
		// In several at once, as where a stage begins: the smallest counts as the last one, or the shot of one place would lose to
		// the camera of the whole area.
		foreach ( var gate in arrived.OrderByDescending( g => g.Shape?.Room ?? 0 ) ) entered[gate] = ++order;
		arrived.Clear();
		foreach ( var trigger in triggers ) trigger.Step( last ?? player.Position, player.Position, dt, shakes );
		last = player.Position;

		bool acted = RunAction( player, dt );
		CameraSwitch best = null;
		foreach ( var gate in switches )
			if ( gate.IsOn && (!FreeMode || gate.KeepsWhenFree) && (best is null || gate.Priority > best.Priority || (gate.Priority == best.Priority && entered[gate] > entered[best])) ) best = gate;
		if ( best is not null && shots is not null && best.Priority < ActionPriority ) best = null;

		var camera = best?.Camera ?? (shots is not null ? actionCameras[shot] : (StageCamera)Follow);
		if ( layers.Count == 0 ) Take( camera, 0, CameraBlend.Relative, false, player );
		else if ( camera != Current )
		{
			// Going to a more important camera takes its time in, falling back takes the old one's time out.
			bool rises = best is not null && (winner is null || !winner.IsOn || best.Priority >= winner.Priority);
			if ( winner is { IsOn: false } && best is not null && best.Priority < winner.Priority ) rises = false;
			if ( rises ) Take( camera, best.EaseIn, best.BlendIn, best.Source.Fields.Flag( "enableCollisionEnter" ), player );
			else if ( winner is not null ) Take( camera, winner.EaseOut, winner.BlendOut, winner.Source.Fields.Flag( "enableCollisionLeave" ), player );
			else if ( shots is not null ) Take( camera, shots.Shots[shot].EaseIn, CameraBlend.Relative, false, player );
			else Take( camera, acted ? endEase : 0.5f, CameraBlend.Relative, false, player );
		}
		winner = best;

		// Every camera moves once a frame, also when it is in the blend twice.
		poses.Clear();
		var pose = Pose( layers[0].Camera, player, dt );
		int done = 0;
		for ( int i = 1; i < layers.Count; i++ )
		{
			var layer = layers[i];
			layer.Time += dt;
			var next = Pose( layer.Camera, player, dt );
			if ( layer.Time >= layer.Duration ) (pose, done) = (next, i);
			else
			{
				pose = layer.Mix.Step( pose, next, layer.Time / layer.Duration, layer.Kind );
				if ( layer.Collides ) layer.Arm.Step( ref pose, player, scene.World, dt );
			}
		}
		layers.RemoveRange( 0, done );
		shown = pose;

		var view = pose.View( cut );
		float turned = player.Velocity.LengthSquared() > 1 ? MathF.Acos( CameraMath.Clamp( Vector3.Dot( Vector3.Normalize( player.Velocity ), view.Forward ), -1, 1 ) ) : 0;
		pose.FieldOfView = zoom.Step( player.IsBoosting, pose.FieldOfView, turned, settings.Zoom( player.Mode, player.State ), dt );
		pose.Target += shakes.Step( view, player.Position, dt );
		view = pose.View( cut );
		cut = false;
		return view;
	}

	CameraPose Pose( StageCamera camera, in CameraPlayer player, float dt )
	{
		if ( poses.TryGetValue( camera, out var pose ) ) return pose;
		camera.Zoom = Zoom;
		pose = camera.Step( player, dt, scene );
		if ( Zoom > 1 && camera.Hangs && !camera.AvoidsWalls ) KeepClear( ref pose, dt );
		// Shots of moves don't say how wide they are: they keep the player's normal view.
		if ( pose.FieldOfView <= 0 ) pose.FieldOfView = settings.Follow( player.Mode ).View;
		return poses[camera] = pose;
	}

	float room = 1;

	/// <summary>
	/// Where the game puts a camera there is nothing in its way. Farther out than that there may be a wall: it stays before it.
	/// </summary>
	void KeepClear( ref CameraPose pose, float dt )
	{
		float near = pose.Distance / Zoom;
		var eye = pose.Eye;
		float free = scene.World is { } world ? world.Sweep( pose.Target + pose.Direction * near, eye, 0.3f ) : 1;
		// In at once, or the picture would be in the wall; out slowly.
		room = free < room ? free : room + (free - room) * CameraMath.RateWeight( 4, dt );
		pose.Distance = CameraMath.Lerp( near, pose.Distance, room );
	}

	void Take( StageCamera camera, float ease, CameraBlend kind, bool collides, in CameraPlayer player )
	{
		bool running = false;
		foreach ( var layer in layers ) running |= layer.Camera == camera;
		// A camera that is still part of the blend goes on from where it is.
		camera.Zoom = Zoom;
		if ( !running ) camera.Start( player, shown );
		if ( ease <= 0 )
		{
			cut |= layers.Count > 0;
			layers.Clear();
		}
		layers.Add( new Layer { Camera = camera, Duration = MathF.Max( ease, 0 ), Kind = kind, Collides = collides } );
	}

	float endEase;

	/// <summary>Plays the shots of the move the player is in. True in the frame they end.</summary>
	bool RunAction( in CameraPlayer player, float dt )
	{
		if ( !string.Equals( player.Action, action, StringComparison.OrdinalIgnoreCase ) )
		{
			action = player.Action;
			(shot, shotTime) = (0, 0);
			bool ended = shots is not null;
			if ( ended ) endEase = shots.EaseOut;
			shots = action is not null && settings.Actions.TryGetValue( action, out var found ) && found.Shots.Count > 0 ? found : null;
			actionCameras.Clear();
			if ( shots is not null )
				foreach ( var s in shots.Shots ) actionCameras.Add( new ActionCamera( s ) );
			return ended && shots is null;
		}
		if ( shots is null ) return false;
		shotTime += dt;
		while ( shotTime >= shots.Shots[shot].Time )
		{
			if ( shot + 1 >= shots.Shots.Count )
			{
				(endEase, shots) = (shots.EaseOut, null);
				return true;
			}
			shotTime -= shots.Shots[shot++].Time;
		}
		return false;
	}
}
