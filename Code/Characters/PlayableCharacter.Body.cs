using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

// What he looks like. The one who plays him decides which move is shown; every machine draws it.
public sealed partial class PlayableCharacter
{
	/// <summary>What is seen while he is rolled up, a model of its own.</summary>
	[Property] public GameObject Ball { get; set; }

	HedgehogAnimator animator, rolling;
	Vector3 shownUp = Vector3.Up, shownFacing = Vector3.Forward;
	float lean;
	readonly Queue<(float Time, Vector3 Way)> ways = new();

	void MakeBody()
	{
		Body = Make( GameObject, "Character", Character );
		// Named after him: chr_shadow rolls up into the model chr_shadowspin, moved by the machine chr_shadow_spin.
		if ( Host.GetByPath( Host.Asset( Character + "spin.vmdl" ) ) is null ) return;
		Ball = Make( Body, "Ball", Character + "spin" );
		Ball.GetComponent<HedgehogAnimator>().Machine = NameOf( Character ) + "_spin";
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
		// The game was unmounted, or whatever he came from is gone.
		if ( !IsProxy && (Host is null || stood && !Stand.IsValid()) )
		{
			Leave();
			return;
		}
		StepOutsideTime();
		DrawHud();
		if ( !Body.IsValid() ) return;
		FindBody();
		// The steps of the game are longer than a frame: he turns smoothly from one to the next.
		float follow = 1 - MathF.Exp( -30 * CameraDelta );
		shownUp = Vector3.Slerp( shownUp, Up, follow ).Normal;
		shownFacing = Vector3.Slerp( shownFacing, Facing, follow ).Normal;
		if ( shownUp.IsNearZeroLength ) shownUp = Up;
		if ( shownFacing.IsNearZeroLength ) shownFacing = Facing;
		Body.WorldPosition = Middle - shownUp * FeetBelow;
		Body.WorldRotation = Rotation.LookAt( shownFacing, shownUp );
		if ( !IsProxy ) Animate();
		if ( Ball.IsValid() && Ball.Enabled != Rolled ) Roll( Rolled );
		ShowEffects();
	}

	/// <summary>Shows or hides him as a ball: a model of its own, with the effect its states start around it.</summary>
	void Roll( bool on )
	{
		Ball.Enabled = on;
		// Every time from the beginning, not from where the last roll would be by now.
		if ( on ) rolling?.SetState( "SPINJUMP", restart: true );
		// Left in place, the last roll's effects would all start over together with the next one.
		else foreach ( var old in Ball.GetComponentsInChildren<HedgehogEffect>( true ).ToArray() ) old.GameObject.Destroy();
	}

	/// <summary>True while the graph shows him as a ball.</summary>
	public bool Rolled => animator.IsValid() && animator.HasFlag( "ball" );

	/// <summary>Tells the graph how fast he is and how much he turns; the curves are the game's.</summary>
	void Animate()
	{
		if ( motion is null || !animator.IsValid() ) return;
		animator.Speed = CameraDelta / MathF.Max( Time.Delta, 1e-6f );
		var rules = motion.Rules;
		var (jog, skate, run) = (rules.Jog, rules.Skate, rules.Running);
		float v = Speed.Length / He2Space.Scale;
		animator.Set( "RUN_BLEND", Curve( v, (0, 0), (jog.MaxSpeed, 0.5f), (jog.SkatingStartSpeed, 1), (skate.MaxSpeed, 2) ) );
		animator.Set( "RUN_SPEED", Curve( v, (0, 0), (jog.StartSpeed, jog.StartAnimSpeed), (jog.MaxSpeed, jog.AnimSpeed), (skate.MaxSpeed, skate.AnimSpeed) ) );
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
		animator.Set( "LR", lean );

		if ( State != MoveState.WallRun ) return;
		var side = Vector3.Cross( Up, Vector3.Up ).Normal;
		animator.Set( "WALLRUN_LR", -Vector3.Dot( Facing, side ) );
		animator.Set( "WALLRUN_UD", Facing.z );
	}

	/// <summary>Rates the game sets from code that can't be read; the clips are right at 1.</summary>
	static readonly string[] PlainSpeeds = ["TEMP_SPEED", "PLAYSPEED_RATIO", "SIDESTEP_SPEED", "WALLRUN_SPEED", "SPEED", "ATTACK_SPEED"];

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
		if ( Controller.GetComponent<BaseInventoryComponent>() is not { ActiveItem: { } item } bag || !item.IsValid() ) return;
		holstered ??= item;
		bag.Switch( null, true );
	}

	void TakeWeaponsOut()
	{
		if ( holstered.IsValid() && Controller.GetComponent<BaseInventoryComponent>() is { } bag && !bag.ActiveItem.IsValid() ) bag.Switch( holstered );
		holstered = null;
	}
}
