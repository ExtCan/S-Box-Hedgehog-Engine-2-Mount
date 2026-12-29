using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

// What he looks like. The one who plays him decides which move is shown; every machine draws it.
public sealed partial class PlayableCharacter
{
	HedgehogAnimator animator, rolling;
	Vector3 shownUp = Vector3.Up, shownFacing = Vector3.Forward;
	float lean;
	readonly Queue<(float Time, Vector3 Way)> ways = new();

	/// <summary>What his machine, clips and effect lists are called.</summary>
	string Machine => string.IsNullOrEmpty( Moves ) ? Character[(Character.LastIndexOf( '/' ) + 1)..] : Moves;

	void MakeBody()
	{
		Body = Make( GameObject, "Character", Character );
		// Told nothing, it would pick a clip of someone standing, and from a clip alone the machine leads nowhere.
		Body.GetComponent<HedgehogAnimator>().StartWith = "STAND";
		MakeBall();
		if ( string.IsNullOrEmpty( Moves ) ) return;
		Borrow( Body, Moves, Moves );
		// The ball's machine is chr_shadow_spin, its one bone and its clips belong to chr_shadowspin.
		Borrow( Ball, Moves + "_spin", Moves + "spin" );
	}

	/// <summary>Moves a body by another one's files.</summary>
	static void Borrow( GameObject body, string machine, string skeleton )
	{
		if ( body.IsValid() && body.GetComponent<HedgehogAnimator>( true ) is { } found ) (found.Machine, found.Skeleton) = (machine, skeleton);
	}

	/// <summary>The machine with a clip for every move.</summary>
	const string Complete = "chr_shadow";

	/// <summary>
	/// The game gave Movie Shadow clips for what his own stage asks of him; the other five hundred entries of his machine all
	/// point at one of him standing. Here he gets everywhere, so there he moves the way Shadow does.
	/// </summary>
	static async Task FillGaps( MotionLibrary motion, string character )
	{
		int cut = character.LastIndexOf( '/' );
		await GameTask.RunInThreadAsync( () =>
		{
			try
			{
				if ( motion.Find( character[..cut], character[(cut + 1)..] )?.Machine is not { } his || motion.Find( "character/shadow", Complete )?.Machine is not { } all ) return;
				foreach ( var clip in his.Clips )
					if ( all.FindClip( clip.Name ) is { ResourceName: { } file } && Move( file ) != Move( clip.ResourceName ) ) clip.ResourceName = file;
			}
			catch ( Exception e ) { Log.Warning( $"{character}: the moves he lacks stay as they are: {e.Message}" ); }
		} );
		static string Move( string clip ) => clip[(clip.IndexOf( '@' ) + 1)..];
	}

	GameObject Make( GameObject parent, string name, string model )
	{
		var made = new GameObject( parent, true, name );
		var renderer = made.AddComponent<SkinnedModelRenderer>();
		// Without a model it would show the engine's box.
		renderer.Enabled = false;
		renderer.UseAnimGraph = false;
		made.AddComponent<HedgehogAnimator>().Renderer = renderer;
		_ = Dress( renderer, Host.Asset( model + ".vmdl" ) );
		return made;
	}

	/// <summary>Without waiting in place: this may run while something else loads.</summary>
	async Task Dress( SkinnedModelRenderer renderer, string path )
	{
		if ( Host?.GetByPath( path ) is not { } loader || await loader.GetOrCreate() is not Model model || !renderer.IsValid() ) return;
		(renderer.Model, renderer.Enabled) = (model, true);
		if ( this.IsValid() ) GameObject.Network.Refresh();
	}

	/// <summary>His own animation graph. Null until the body is there.</summary>
	public HedgehogAnimator Animator => animator.IsValid() ? animator : null;

	void FindBody()
	{
		if ( !animator.IsValid() && Body.IsValid() && Body.GetComponent<HedgehogAnimator>() is { } found ) Listen( animator = found );
		if ( !rolling.IsValid() && Ball.IsValid() && Ball.GetComponent<HedgehogAnimator>( true ) is { } ball ) Listen( rolling = ball );
	}

	/// <summary>The engine's own animation of the old body has nothing to do.</summary>
	public override void UpdateAnimator( SkinnedModelRenderer renderer ) { }
	protected override void OnRotateRenderBody( SkinnedModelRenderer renderer ) { }

	protected override void OnUpdate()
	{
		// The game was unmounted.
		if ( !IsProxy && Host is null )
		{
			Leave();
			return;
		}
		bool mine = !IsProxy;
		StepOutsideTime();
		if ( mine && !aside && !Gone ) LookForUse();
		// Beaten, or what he used has changed him into somebody else.
		if ( mine && Gone ) return;
		DrawHud();
		if ( !Body.IsValid() ) return;
		FindBody();
		// The steps of the game are longer than a frame: he turns smoothly from one to the next.
		float follow = 1 - MathF.Exp( -30 * CameraDelta );
		var (up, ahead) = Stance();
		shownUp = Vector3.Slerp( shownUp, up, follow ).Normal;
		shownFacing = Vector3.Slerp( shownFacing, ahead, follow ).Normal;
		if ( shownUp.IsNearZeroLength ) shownUp = Up;
		if ( shownFacing.IsNearZeroLength ) shownFacing = Facing;
		Body.WorldPosition = Middle - shownUp * FeetBelow;
		Body.WorldRotation = Rotation.LookAt( shownFacing, shownUp );
		if ( Controller.GetComponentInParent<Sandbox.Movement.ISitTarget>() is not null ) SitDown();
		if ( !IsProxy ) Animate();
		HoldOn();
		if ( climbing && animator.IsValid() ) climbed += animator.WorldRotation * animator.RootMotion.Position;
		if ( Ball.IsValid() && Ball.Enabled != Rolled ) Roll( Rolled );
		ShowEffects();
	}

	/// <summary>
	/// Which way his head and his front are shown. Thrown by a spring, a dash ring or a jump board he flies head first, looking
	/// where he flies, and with his belly down once he flies flat.
	/// </summary>
	(Vector3 Up, Vector3 Ahead) Stance()
	{
		if ( State != MoveState.Launched || Speed.Length < He2Space.Scale ) return (Up, Facing);
		var head = Speed.Normal;
		float tilt = MathF.Acos( Math.Clamp( head.z, -1, 1 ) ).RadianToDegree();
		var front = tilt < 5 ? Facing : tilt < 75 ? Speed.WithZ( 0 ).Normal : Vector3.Down;
		front = (front - head * front.Dot( head )).Normal;
		return front.IsNearZeroLength ? (Up, Facing) : (head, front);
	}

	/// <summary>The hand he hangs by: the one the game puts on the foot of its eagle.</summary>
	const string Hand = "Hand_L";

	/// <summary>What carries him by the hands.</summary>
	[Sync] GameObject HangsFrom { get; set; }

	/// <summary>The hand is on it in every picture, not only once a tick.</summary>
	void HoldOn()
	{
		if ( State != MoveState.Hang || !animator.IsValid() || HangsFrom?.GetComponent<IHandhold>() is not { } hold ) return;
		Body.WorldPosition += hold.Grip.Position - animator.Bone( Hand ).Position;
	}

	/// <summary>How far his hips are above what he sits on, units. By eye.</summary>
	const float SitsAbove = 1.5f;

	/// <summary>
	/// The player's own body still sits in the seat, only nobody sees it. His hips go where its hips are, down on the seat as it
	/// is drawn: people are placed by eye there, some float above it and some are halfway in it.
	/// </summary>
	void SitDown()
	{
		if ( !animator.IsValid() || !Controller.Renderer.IsValid() || !Controller.Renderer.TryGetBoneTransform( "pelvis", out var pelvis ) ) return;
		var under = Scene.Trace.Ray( pelvis.Position + shownUp * 8, pelvis.Position - shownUp * 12 ).UseRenderMeshes().IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).RunAll().FirstOrDefault( h => h.Hit && !h.StartedSolid );
		Body.WorldPosition += (under.Hit ? under.HitPosition + shownUp * SitsAbove : pelvis.Position) - animator.Bone( "Hips" ).Position;
	}

	/// <summary>Tells the graph how fast he is and how much he turns; the curves are the game's.</summary>
	void Animate()
	{
		if ( motion is null || !animator.IsValid() ) return;
		animator.Pace = CameraDelta / MathF.Max( Time.Delta, 1e-6f );
		var rules = motion.Rules;
		var (jog, skate, run) = (rules.Jog, rules.Skate, rules.Running);
		float v = Speed.Length / He2Space.Scale;
		// Something stops him while he pushes on: he jogs on the spot, at the speed the first push of the stick gives him.
		if ( State == MoveState.Run && stick.LengthSquared >= 0.0025f ) v = MathF.Max( v, jog.StartSpeed );
		if ( rules.Frontiers is { } frontiers )
		{
			animator.Set( "RUN_BLEND", Curve( v, frontiers.RunBlend ) );
			animator.Set( "RUN_SPEED", Curve( v, frontiers.RunRate ) );
		}
		else
		{
			animator.Set( "RUN_BLEND", Curve( v, (0, 0), (jog.MaxSpeed, 0.5f), (jog.SkatingStartSpeed, 1), (skate.MaxSpeed, 2) ) );
			animator.Set( "RUN_SPEED", Curve( v, (0, 0), (jog.StartSpeed, jog.StartAnimSpeed), (jog.MaxSpeed, jog.AnimSpeed), (skate.MaxSpeed, skate.AnimSpeed) ) );
		}
		animator.Set( "SPEED_RATIO", (v / rules.Grind.MaxSpeed).Clamp( 0, 1 ) );
		foreach ( var plain in PlainSpeeds ) animator.Set( plain, 1 );

		// Leans by how far he turned within a moment.
		float now = RealTime.Now;
		ways.Enqueue( (now, Facing) );
		while ( ways.Count > 2 && now - ways.Peek().Time > run.LeanSampleTime ) ways.Dequeue();
		var old = ways.Peek().Way;
		float turned = Vector3.GetAngle( old, Facing ) * -MathF.Sign( Vector3.Dot( Vector3.Cross( old, Facing ), Up ) );
		float wanted = MathF.Sign( turned ) * MathX.LerpInverse( MathF.Abs( turned ), run.LeanAngleMin, run.LeanAngleMax );
		lean = MathX.Approach( lean, wanted, (MathF.Abs( wanted ) < 0.01f ? run.LeanBackSpeed : run.LeanSpeed) * CameraDelta );
		animator.Set( "LR", State == MoveState.Drift ? motion.DriftLean : lean );
		animator.Set( "EAGLE_LR", lean );

		// In the air and along walls every move has an end of its own; only what he threw a spear in goes on.
		if ( animator.Finished && !climbing && !aside && (State is MoveState.Stand or MoveState.Run or MoveState.Grind || State == MoveState.Stomp && rules.Frontiers is not null || animator.State.StartsWith( "SHOT_" )) ) animator.SetState( motion.Onward );
		// Running and boosting have a clip each, and what leads back to running by itself doesn't know which of them it should be.
		else if ( State == MoveState.Run && animator.State is "RUNNING" or "BOOST" or "TAILS_RUN" or "TAILS_BOOST" && animator.State != motion.Onward ) animator.SetState( motion.Onward );
		Fidget();

		if ( State != MoveState.WallRun ) return;
		var side = Vector3.Cross( Up, Vector3.Up ).Normal;
		animator.Set( "WALLRUN_LR", -Vector3.Dot( Facing, side ) );
		animator.Set( "WALLRUN_UD", Facing.z );
	}

	/// <summary>How long he stands about before he makes a gesture, seconds: drawn anew each time, between these two in both games.</summary>
	const float RestMin = 8, RestMax = 15;
	float rested, restsFor;
	string gesture;

	/// <summary>Left standing about, he stretches or looks around now and then.</summary>
	void Fidget()
	{
		bool stands = animator.State == "STAND";
		// Shadow's next one is counted from the beginning of the last, everyone else's from its end.
		if ( State != MoveState.Stand || climbing || aside || !stands && !(Kit.Chaos && animator.State == gesture) ) rested = 0;
		if ( rested == 0 ) restsFor = Random.Shared.Float( RestMin, RestMax );
		rested += CameraDelta;
		if ( rested < restsFor || !stands ) return;
		// He never makes the same one twice in a row; the others may.
		var others = Kit.Gestures( mode ).Where( g => (g != gesture || !Kit.Chaos) && animator.Player.Machine.FindState( g ) is not null ).ToArray();
		rested = 0;
		if ( others.Length > 0 ) animator.SetState( gesture = Random.Shared.FromArray( others ) );
	}

	/// <summary>Rates the game sets from code that can't be read; the clips are right at 1.</summary>
	static readonly string[] PlainSpeeds = ["TEMP_SPEED", "PLAYSPEED_RATIO", "SIDESTEP_SPEED", "WALLRUN_SPEED", "SPEED", "ATTACK_SPEED", "CLIMBING_SPEED"];

	/// <summary>A line through points, flat before the first and after the last.</summary>
	static float Curve( float x, params ReadOnlySpan<(float X, float Y)> points )
	{
		for ( int i = 1; i < points.Length; i++ )
			if ( x <= points[i].X ) return MathX.Remap( x, points[i - 1].X, points[i].X, points[i - 1].Y, points[i].Y );
		return points[^1].Y;
	}

	// ---------------------------------------------------------------- the old body and what it carries

	readonly List<ModelRenderer> hidden = new();

	/// <summary>
	/// Leaves out everything else that is drawn on the player: their own body, clothes, whatever they hold, and bodies other
	/// add-ons put there. Only for the picture, so nothing has to be put back that others may have changed since.
	/// </summary>
	protected override void OnPreRender()
	{
		foreach ( var part in GameObject.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( part.SceneObject is not { RenderingEnabled: true } drawn || Body.IsValid() && (part.GameObject == Body || Body.IsDescendant( part.GameObject )) ) continue;
			drawn.RenderingEnabled = false;
			hidden.Add( part );
		}
		if ( Body.IsValid() && Body.GetComponent<SkinnedModelRenderer>() is { SceneObject: { } self } ) self.RenderingEnabled = !Rolled || !Ball.IsValid();
	}

	void ShowOthers()
	{
		foreach ( var part in hidden )
			if ( part.IsValid() && part.SceneObject is { } drawn ) drawn.RenderingEnabled = true;
		hidden.Clear();
	}

	BaseInventoryItem holstered;

	/// <summary>His hands are his own. Whatever is drawn while he runs about goes away again.</summary>
	void PutWeaponsAway()
	{
		if ( Controller.GetComponent<BaseInventoryComponent>() is not { ActiveItem: { } item } bag || !item.IsValid() || item is StageBuilder ) return;
		holstered ??= item;
		bag.Switch( null, true );
	}

	void TakeWeaponsOut()
	{
		if ( holstered.IsValid() && Controller.GetComponent<BaseInventoryComponent>() is { } bag && !bag.ActiveItem.IsValid() ) bag.Switch( holstered );
		holstered = null;
	}
}
