using System;
using System.Globalization;
using HedgehogEngine2.Formats.Animation;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>
/// Moves a model of the game with its own clips. With a state machine (<c>.asm</c>) use <see cref="SetState"/>,
/// <see cref="Send"/> and <see cref="Set"/> and the file decides about blends, speeds, layers and what follows; without one,
/// or to go past it, use <see cref="Play"/>. Everything can be asked for at once: what comes before the files are read waits.
/// On a networked object the owner decides and everyone else sees the same states at the same moments.
/// </summary>
[Title( "Hedgehog Animator" ), Category( "Hedgehog Engine 2" ), Icon( "directions_run" )]
public sealed class HedgehogAnimator : Component, Component.ExecuteInEditor
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>Name of the state machine. Empty finds the model's own, "none" does without.</summary>
	[Property] public string Machine { get; set; } = "";

	/// <summary>Name of the skeleton whose clips are played. Empty finds the model's own.</summary>
	[Property] public string Skeleton { get; set; } = "";

	/// <summary>State or clip to begin with. Empty begins with an idle one.</summary>
	[Property] public string StartWith { get; set; } = "";

	/// <summary>Speed of everything.</summary>
	[Property, Range( 0, 4 ), Sync] public float Speed { get; set; } = 1;

	/// <summary>How fast time passes for this one alone, the blends between states too: Chaos Control slows down everybody but him.</summary>
	[Property, Hide, Sync] public float Pace { get; set; } = 1;

	/// <summary>
	/// Clip whose mouth is seen instead of that of what plays, over and over, as far as it speaks there: for speaking, where
	/// the state machine has no layer for it. Empty for none.
	/// </summary>
	[Property, Sync] public string Mouth { get; set; } = "";

	/// <summary>Moves the object by what the clips say it travels. Few clips do: the game moves its characters itself.</summary>
	[Property] public bool ApplyRootMotion { get; set; }

	/// <summary>
	/// Changes the pose after the clips and before it is shown: the bones in model space, s&amp;box units. Runs on any thread,
	/// for several animators at once.
	/// </summary>
	public event Action<HedgehogAnimator, Transform[]> Posing;

	/// <summary>States starting and finishing, and the triggers on the clips' timelines (sounds, effects, hit windows).</summary>
	public event Action<MotionEvent> Happened;

	// ---------------------------------------------------------------- the owner's word for everyone else

	/// <summary>One line for each layer: number, clip or state, name, loop, fade, speed, start time.</summary>
	[Sync] string Shared { get; set; } = "";
	[Sync] NetDictionary<string, float> Variables { get; set; } = new();

	record struct Order( int Number, bool IsClip, string Name, bool Loop, float Fade, float Speed, float Start );

	readonly List<Order> orders = new();
	string heard = "";

	// Asked for before the files are read, in the order asked. Layer -1 is a state: only the machine knows its layer.
	readonly List<(int Layer, Order Order)> asked = new();
	readonly List<string> sent = new();

	// ----------------------------------------------------------------

	MotionSource source;
	MotionLibrary library;
	MotionPlayer player;
	Model readyFor;
	bool preparing, complained;
	readonly Dictionary<string, float> values = new(); // what Set was told here

	BoneTransform[] local, model;
	He2Pose fit;
	LooseParts loose;
	SpeakingMouth mouth;
	TurningMouth cheek;
	Vector3? eye; // the camera, for the side of the face the mouth is on
	Transform[] pose;
	SideAnimations side;
	ModelPhysics ragdoll;

	// Far off, where a character is a few pixels high, its bones are worked out every second or fourth frame. States and events
	// go on every frame, and whoever asks for a bone or the root motion gets this frame's: only the drawn model moves less often.
	const float HalfBelow = 0.015f, QuarterBelow = 0.0075f; // share of the view's width
	int every = 1, beat;
	float unposed;          // seconds since the bones were last worked out
	bool posed, stale;
	Transform travel = global::Transform.Zero;

	/// <summary>True once clips can play. Until then the model stands in its bind pose.</summary>
	public bool Ready => player is not null;

	/// <summary>What plays underneath, for anything this component doesn't offer. Null until <see cref="Ready"/>.</summary>
	public MotionPlayer Player => player;

	/// <summary>State or clip of the first layer, also when it is still loading.</summary>
	public string State => StateOf( 0 );

	/// <summary>State or clip of a layer, also when it is still loading; "" for none.</summary>
	public string StateOf( int layer )
	{
		// Before the files are read, the last thing asked for. States count as the first layer's until the machine says.
		for ( int i = asked.Count - 1; i >= 0; i-- )
			if ( Math.Max( asked[i].Layer, 0 ) == layer ) return asked[i].Order.Name;
		return layer < orders.Count ? orders[layer].Name ?? "" : player?.StateOf( layer ) ?? "";
	}

	/// <summary>True when a state or clip that doesn't loop has reached its end and nothing followed.</summary>
	public bool Finished => player?.IsFinished() ?? false;

	/// <summary>Passes played of the first layer's state: 0.5 is half-way.</summary>
	public float Progress => player?.Progress() ?? 0;

	/// <summary>How far the character travelled in the last frame, for clips that carry it.</summary>
	public Transform RootMotion
	{
		get
		{
			CatchUp();
			return travel;
		}
	}

	/// <summary>Names of the clips made for this model, or nothing before <see cref="Ready"/>.</summary>
	public IEnumerable<string> ClipNames => source is null ? [] : library.ClipNames( source );

	/// <summary>Whether <see cref="Play"/> knows a clip of this name; false before <see cref="Ready"/>.</summary>
	public bool HasClip( string clip ) => source is not null && !string.IsNullOrEmpty( clip ) && library.Has( source, clip );

	// ---------------------------------------------------------------- asking for things

	/// <summary>
	/// Goes to a state of the state machine with the blend its file gives. Asking again for what the state's layer is already on
	/// does nothing unless <paramref name="restart"/>. <paramref name="fade"/> in seconds overrides the file. A name the machine
	/// doesn't have is ignored.
	/// </summary>
	public void SetState( string state, bool restart = false, float fade = -1 )
	{
		if ( IsProxy ) return;
		var order = new Order( 0, false, state, false, fade, 1, Time.Now );
		if ( player is null )
		{
			if ( restart || State != state ) Wait( -1, order );
			return;
		}
		if ( player.Machine?.FindState( state ) is not { } found ) return;
		int layer = LayerOf( found );
		if ( restart || StateOf( layer ) != state ) Give( layer, order );
	}

	/// <summary>
	/// Plays a clip by name (<c>idle_loop</c>, or with its skeleton <c>chr_shadow@idle_loop</c>), whatever the state machine
	/// says. Higher layers cover lower ones the way the state machine lays them out.
	/// </summary>
	public void Play( string clip, bool loop = true, float fade = 0.2f, float speed = 1, int layer = 0, bool restart = false )
	{
		if ( IsProxy || !restart && StateOf( layer ) == clip ) return;
		Ask( layer, new Order( 0, true, clip, loop, fade, speed, Time.Now ) );
	}

	/// <summary>Lets a layer above the first fade away.</summary>
	public void Stop( int layer, float fade = 0.2f )
	{
		if ( !IsProxy ) Ask( layer, new Order( 0, true, "", false, fade, 1, Time.Now ) );
	}

	/// <summary>
	/// Sends an event to the state machine (<c>END</c>, <c>WATER</c>...). True when the current state reacts to it. An event sent
	/// before the first state plays is kept and sent then; the answer is false.
	/// </summary>
	public bool Send( string eventName )
	{
		if ( IsProxy ) return false;
		if ( player is not null && !player.Starting ) return player.Send( eventName );
		if ( Active ) sent.Add( eventName );
		return false;
	}

	/// <summary>Sets a variable of the state machine: blends and speeds follow it.</summary>
	public void Set( string variable, float value )
	{
		if ( IsProxy ) return;
		if ( !Variables.TryGetValue( variable, out var old ) || MathF.Abs( old - value ) > 0.005f ) Variables[variable] = value;
		values[variable] = value;
		player?.SetVariable( variable, value );
	}

	public float Get( string variable ) => player?.GetVariable( variable ) ?? values.GetValueOrDefault( variable );

	/// <summary>Whether the current state carries a tag of the game (idle, run, climb...).</summary>
	public bool HasFlag( string flag ) => player?.HasFlag( flag ) ?? false;

	/// <summary>Whether a window of this trigger type is open in what plays now.</summary>
	public bool IsOpen( string triggerType ) => player?.IsOpen( triggerType ) ?? false;

	/// <summary>A bone in world space as it is now, clips and ragdoll included.</summary>
	public Transform Bone( string name )
	{
		CatchUp();
		int bone = Renderer.IsValid() ? Renderer.Model?.Bones.GetBone( name )?.Index ?? -1 : -1;
		// The pose is the renderer's, which may sit on a child that is moved or scaled.
		return bone >= 0 && pose is not null ? Renderer.WorldTransform.ToWorld( pose[bone] ) : WorldTransform;
	}

	int LayerOf( AsmState state ) => Math.Clamp( state.DefaultLayerIndex, 0, player.LayerCount - 1 );

	void Ask( int layer, Order order )
	{
		if ( player is null ) Wait( layer, order );
		else Give( layer, order );
	}

	void Wait( int layer, Order order )
	{
		// A later clip replaces an earlier one on its layer, and a state asked for again moves to the end.
		asked.RemoveAll( a => a.Layer == layer && (layer >= 0 || a.Order.Name == order.Name) );
		asked.Add( (layer, order) );
	}

	void Give( int layer, Order order )
	{
		while ( orders.Count <= layer ) orders.Add( default );
		orders[layer] = order with { Number = orders[layer].Number + 1 };
		if ( player is not null ) Carry( layer, orders[layer], 0 );
		Share();
	}

	void Carry( int layer, Order order, float late )
	{
		if ( order.Name is null ) return;
		if ( order.Name == "" ) player.StopLayer( layer, order.Fade );
		else if ( order.IsClip ) player.PlayClip( order.Name, order.Loop, order.Fade, order.Speed, late, layer );
		else player.SetState( order.Name, late, order.Fade );
	}

	void Share()
	{
		if ( !Networking.IsActive || IsProxy ) return;
		Shared = string.Join( '\n', orders.Select( o => string.Create( CultureInfo.InvariantCulture,
			$"{o.Number}|{(o.IsClip ? 1 : 0)}|{o.Name}|{(o.Loop ? 1 : 0)}|{o.Fade}|{o.Speed}|{o.Start}" ) ) );
	}

	/// <summary>Takes over what the owner plays.</summary>
	void Listen()
	{
		foreach ( var (name, value) in Variables ) player.SetVariable( name, value );
		if ( Shared == heard ) return;
		heard = Shared;
		var lines = heard.Split( '\n' );
		for ( int i = 0; i < lines.Length; i++ )
		{
			var p = lines[i].Split( '|' );
			if ( p.Length < 7 ) continue;
			float F( int at ) => float.TryParse( p[at], CultureInfo.InvariantCulture, out var v ) ? v : 0;
			var order = new Order( (int)F( 0 ), p[1] == "1", p[2] == "" && F( 0 ) == 0 ? null : p[2], p[3] == "1", F( 4 ), F( 5 ), F( 6 ) );
			while ( orders.Count <= i ) orders.Add( default );
			if ( orders[i].Number == order.Number ) continue;
			// A state that followed by itself has already begun here.
			bool here = !order.IsClip && player.StateOf( i ) == order.Name && player.Progress( i ) * player.LengthOf( i ) < 0.5f && orders[i].Name != order.Name;
			orders[i] = order;
			if ( !here ) Carry( i, order, MathF.Max( 0, Time.Now - order.Start - 0.1f ) );
		}
	}

	// ---------------------------------------------------------------- getting ready

	protected override void OnEnabled()
	{
		Renderer ??= Components.Get<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants );
	}

	protected override void OnDisabled()
	{
		if ( Renderer.IsValid() && Renderer.SceneModel.IsValid() ) Renderer.SceneModel.ClearBoneOverrides();
		side?.Dispose();
		sent.Clear();
		player = null;
		readyFor = null;
		posed = stale = false;
	}

	protected override void OnValidate()
	{
		if ( !Active || !Scene.IsEditor ) return;
		readyFor = null;
		orders.Clear();
		asked.Clear();
		sent.Clear();
	}

	async Task Prepare( Model model )
	{
		preparing = true;
		readyFor = model;
		player = null;
		posed = stale = false;
		beat = Game.Random.Int( 3 ); // so that far ones don't all take their turn in the same frame
		side?.Dispose();
		side = null;
		try
		{
			// mount://<game>/<archive>/<name>.vmdl
			var path = model.Name.Replace( '\\', '/' );
			int from = path.IndexOf( "://", StringComparison.Ordinal );
			var parts = (from >= 0 ? path[(from + 3)..] : path).Split( '/' );
			if ( from < 0 || parts.Length < 3 || He2Mount.Find( parts[0] ) is not { } mount ) return;
			var archive = string.Join( '/', parts[1..^1] );
			var name = parts[^1].Split( '.' )[0];
			var motion = mount.Motion;
			var (machine, skeleton) = (Machine, Skeleton);
			var found = await GameTask.RunInThreadAsync( () => motion.Find( archive, name, machine, skeleton ) );
			if ( found is null || !this.IsValid() || readyFor != model ) return;
			(source, library) = (found, motion);
			var bones = model.Bones.AllBones.OrderBy( b => b.Index ).Select( b => (b.Name, b.Parent?.Index ?? -1, model.GetBoneTransform( b.Index )) ).ToList();
			fit = new He2Pose( found.Rig.Skeleton, bones );
			pose = bones.Select( b => b.Item3 ).ToArray();
			loose = found.Physics is null ? null : LooseParts.Of( found.Physics, bones.Select( b => b.Name ).ToList() );
			mouth = new SpeakingMouth( motion, found );
			// mount://<game>/<archive>/<name>.vmat, and behind that how it is drawn if it isn't solid
			var materials = model.Materials.Select( m => m?.Name?.Split( ".vmat" )[0].Split( '/' )[^1] ?? "" ).ToArray();
			cheek = await GameTask.RunInThreadAsync( () => TurningMouth.Of( mount, archive, materials, bones ) );
			if ( !this.IsValid() || readyFor != model ) return;
			if ( cheek is not null ) TurningMouth.KeepNose( Renderer );
			local = new BoneTransform[found.Rig.BoneCount];
			this.model = new BoneTransform[found.Rig.BoneCount];
			side = new SideAnimations( Renderer );
			player = new MotionPlayer( found.Rig, found.Machine, clip => motion.Clip( found, clip ) ) { Speed = Speed };
			// Everything set so far, also before the object was switched off. What was set here is the more exact.
			foreach ( var (variable, value) in Variables ) player.SetVariable( variable, value );
			foreach ( var (variable, value) in values ) player.SetVariable( variable, value );
			if ( IsProxy )
			{
				// Everything the owner said has to be heard again.
				heard = "";
				orders.Clear();
				asked.Clear();
				return;
			}
			Resume();
		}
		catch ( Exception e )
		{
			Log.Warning( $"{model.Name} can't be animated: {e.Message}" );
		}
		finally
		{
			preparing = false;
		}
	}

	/// <summary>Starts what the files were waited for with.</summary>
	void Resume()
	{
		// What played before the object was switched off goes on from where it would be by now.
		for ( int i = 0; i < orders.Count; i++ )
		{
			var order = orders[i];
			if ( order.Name is null ) continue;
			// A state of the machine of another model is nothing to this one.
			if ( !order.IsClip && order.Name != "" && player.Machine?.FindState( order.Name ) is null ) orders[i] = order with { Name = null };
			else Carry( i, order, MathF.Max( 0, Time.Now - order.Start ) );
		}
		foreach ( var (layer, order) in asked )
		{
			int on = layer;
			if ( on < 0 )
			{
				if ( player.Machine?.FindState( order.Name ) is not { } state ) continue;
				on = LayerOf( state );
			}
			Give( on, order with { Start = Time.Now } );
		}
		asked.Clear();
		if ( orders.Count == 0 || orders[0].Name is null ) Begin();
	}

	void Begin()
	{
		if ( player.Machine?.FindState( StartWith ) is not null ) SetState( StartWith );
		else if ( !string.IsNullOrEmpty( StartWith ) ) Play( StartWith, fade: 0 );
		else if ( IdleClips.Of( ClipNames ) is { } idle ) Play( idle, fade: 0 );
	}

	// ---------------------------------------------------------------- every frame, called by HedgehogMotionSystem

	/// <summary>On the main thread, before the poses are worked out.</summary>
	internal bool Before()
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } now || now.BoneCount == 0 ) return false;
		if ( readyFor != now && !preparing ) _ = Prepare( now );
		if ( player is null || readyFor != now || !Renderer.SceneModel.IsValid() ) return false;
		player.Speed = Speed; // before anything is heard: joining part-way counts it
		if ( IsProxy ) Listen();
		else if ( Shared == "" ) Share(); // the game may have gone online after the first clip began
		ragdoll = Components.Get<ModelPhysics>( FindMode.EnabledInSelfAndDescendants );
		if ( ragdoll is { MotionEnabled: false } or { PhysicsWereCreated: false } ) ragdoll = null;
		every = Every();
		eye = Scene.Camera.IsValid() ? Scene.Camera.View.Position : null; // not where the camera object stands: a character moves only the view
		return true;
	}

	/// <summary>Every how many frames the bones are worked out, by how large the model is in the view of the main camera.</summary>
	int Every()
	{
		// Root motion moves the object, a handler may count its calls, and the editor looks through a camera of its own.
		if ( ApplyRootMotion || Posing is not null || Scene.IsEditor || Scene.Camera is not { Orthographic: false } eye ) return 1;
		var box = Renderer.Bounds;
		var size = box.Size;
		float across = eye.WorldPosition.Distance( box.Center ) * 2 * MathF.Tan( eye.FieldOfView * MathF.PI / 360 );
		float share = MathF.Max( size.x, MathF.Max( size.y, size.z ) ) / MathF.Max( across, 1 );
		return share < QuarterBelow ? 4 : share < HalfBelow ? 2 : 1;
	}

	/// <summary>Moves the states on and, when it is this frame's turn, the bones. On any thread.</summary>
	internal void Work( float seconds )
	{
		if ( ragdoll is not null )
		{
			Hang( Renderer.SceneModel );
			return;
		}
		seconds *= Pace;
		player.Update( seconds );
		unposed += seconds;
		stale = true;
		if ( !posed || ++beat % every == 0 ) Shape();
	}

	/// <summary>Works the bones out now if this frame left them out.</summary>
	void CatchUp()
	{
		// While all are being worked on at once, another one's bones are not to be touched.
		if ( stale && !HedgehogMotionSystem.Working && player is not null && ragdoll is null && Renderer.IsValid() && Renderer.SceneModel.IsValid() ) Shape();
	}

	/// <summary>Works out the pose and hands it to the renderer.</summary>
	void Shape()
	{
		float seconds = unposed;
		(unposed, stale, posed) = (0, false, true);
		var target = Renderer.SceneModel;
		player.Evaluate( local );
		mouth.Apply( Mouth, seconds, local );
		Pose.LocalToModel( source.Rig.Skeleton.Parents, local, model );
		var moved = player.RootMotion;
		travel = He2Space.Transform( moved.Position, moved.Rotation );

		fit.Fill( model, pose );
		loose?.Apply( pose, fit, Renderer.WorldTransform, seconds, player.PhysicsWeight );
		try
		{
			Posing?.Invoke( this, pose );
		}
		catch ( Exception e )
		{
			// The other models of the scene must not stand still for it.
			if ( !complained ) Log.Warning( $"A Posing handler failed: {e}" );
			complained = true;
		}
		if ( eye is { } from ) cheek?.Apply( pose, Renderer.WorldTransform.PointToLocal( from ) );
		for ( int i = 0; i < pose.Length; i++ ) target.SetBoneOverride( i, in pose[i] );
	}

	/// <summary>
	/// While a ragdoll falls its bodies move their bones. The others (fingers, face) keep the way they were bent on the bone
	/// they hang on.
	/// </summary>
	void Hang( SceneModel target )
	{
		Span<bool> held = stackalloc bool[pose.Length];
		var before = pose.AsSpan().ToArray();
		var world = Renderer.WorldTransform;
		foreach ( var body in ragdoll.Bodies )
		{
			if ( !body.Component.IsValid() || body.Bone < 0 || body.Bone >= pose.Length ) continue;
			held[body.Bone] = true;
			pose[body.Bone] = world.ToLocal( body.Component.WorldTransform ).WithScale( before[body.Bone].Scale );
		}
		for ( int i = 0; i < pose.Length; i++ )
		{
			int parent = fit.ParentOf( i );
			if ( held[i] || parent < 0 ) continue;
			// Scales are absolute here, so they must not count twice.
			var kept = before[parent].WithScale( 1 ).ToLocal( before[i].WithScale( 1 ) );
			pose[i] = pose[parent].WithScale( 1 ).ToWorld( kept ).WithScale( before[i].Scale );
		}
		for ( int i = 0; i < pose.Length; i++ ) target.SetBoneOverride( i, in pose[i] );
	}

	/// <summary>On the main thread again: what the clips bring along besides bones, and the news.</summary>
	internal void After()
	{
		// A listener of another animator may have switched this one off since its pose was worked out.
		if ( ragdoll is not null || player is null ) return;
		// Eyes and parts that come and go wait with the bones: they are of no size where the bones do.
		if ( !stale )
		{
			var lead = player.Lead();
			side.Show( lead.Clip?.Extras as SideAnimation[], lead.Seconds );
		}
		if ( ApplyRootMotion && !IsProxy && RootMotion != global::Transform.Zero ) WorldTransform = WorldTransform.ToWorld( RootMotion ).WithScale( WorldScale );

		if ( !IsProxy )
		{
			if ( sent.Count > 0 && !player.Starting )
			{
				foreach ( var name in sent ) player.Send( name );
				sent.Clear();
			}
			Follow();
		}

		if ( player.Events.Count == 0 ) return;
		var news = player.Events.ToArray();
		player.Events.Clear();
		foreach ( var e in news )
		{
			Happened?.Invoke( e );
			// Switched off or destroyed by that listener: the rest is nobody's business any more.
			if ( player is null ) break;
		}
	}

	/// <summary>Writes down what the machine changed to on its own, for this object and for everyone who listens.</summary>
	void Follow()
	{
		bool changed = false;
		for ( int i = 0; i < player.LayerCount; i++ )
		{
			// What is still waiting was written down when it was asked for.
			if ( player.SettledOn( i ) is not { } name ) continue;
			while ( orders.Count <= i ) orders.Add( default );
			if ( name == (orders[i].Name ?? "") ) continue;
			// A layer that fell silent is written like Stop: no state to look up, only a layer to fade out.
			bool silent = name == "";
			orders[i] = new Order( orders[i].Number + 1, silent, name, false, silent ? 0.2f : -1, 1, Time.Now );
			changed = true;
		}
		if ( changed ) Share();
	}
}

/// <summary>Picks the clip a model stands around with.</summary>
static class IdleClips
{
	/// <summary>A clip that can go on for ever, or null.</summary>
	public static string Resting( IEnumerable<string> names ) =>
		Of( names.Where( n => n.Contains( "idle", StringComparison.OrdinalIgnoreCase ) || n.EndsWith( "_loop", StringComparison.OrdinalIgnoreCase ) ) );

	public static string Of( IEnumerable<string> names )
	{
		var all = names.ToList();
		foreach ( var wish in new[] { "idle_loop", "idle", "idle01_loop", "idle01", "stand_loop", "wait_loop", "hovering_loop", "fly_loop" } )
			if ( all.FirstOrDefault( n => n.Equals( wish, StringComparison.OrdinalIgnoreCase ) ) is { } exact ) return exact;
		return all.Where( n => !n.Contains( "_add" ) && n.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( n => n.Contains( "loop" ) ? 0 : 1 ).ThenBy( n => n.Length ).ThenBy( n => n, StringComparer.Ordinal ).FirstOrDefault()
			?? all.Where( n => n.EndsWith( "_loop", StringComparison.OrdinalIgnoreCase ) ).OrderBy( n => n.Length ).FirstOrDefault()
			?? all.OrderBy( n => n.Length ).FirstOrDefault( n => !n.Contains( "_add" ) );
	}
}

/// <summary>Moves all animated models of a scene at once, on every core, just before the engine works out its bones.</summary>
public sealed class HedgehogMotionSystem : GameObjectSystem
{
	readonly List<HedgehogAnimator> working = new();

	/// <summary>True while the animators are being worked on, on several threads.</summary>
	internal static bool Working { get; private set; }

	/// <summary>Milliseconds the last frame took, for all models together.</summary>
	public static double LastMilliseconds { get; private set; }

	public HedgehogMotionSystem( Scene scene ) : base( scene ) => Listen( Stage.UpdateBones, -100, Step, "Hedgehog animation" );

	void Step()
	{
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		working.Clear();
		foreach ( var animator in Scene.GetAllComponents<HedgehogAnimator>() )
			if ( animator.Active && animator.Before() ) working.Add( animator );
		if ( working.Count == 0 ) return;
		float seconds = Time.Delta;
		Working = true;
		try
		{
			if ( working.Count == 1 ) working[0].Work( seconds );
			else Sandbox.Utility.Parallel.For( 0, working.Count, i => working[i].Work( seconds ) );
		}
		finally
		{
			Working = false;
		}
		foreach ( var animator in working )
		{
			// A listener that throws must not cost the others their events.
			try
			{
				animator.After();
			}
			catch ( Exception e )
			{
				Log.Warning( $"Animation events: {e}" );
			}
		}
		LastMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime( start ).TotalMilliseconds;
	}
}
