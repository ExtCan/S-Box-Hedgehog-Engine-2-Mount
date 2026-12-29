using System;
using System.Collections;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Animation;
using HedgehogEngine2.Formats.AnimGraph;
using Sandbox.Npcs;

namespace HedgehogEngine2;

/// <summary>
/// Everyone in the game who isn't played: enemies and friendly characters. Shows the model with its state machine, starts
/// the effects and sounds its clips ask for, and runs what the NPC does as a routine (see <see cref="NpcRoutine"/>).
/// </summary>
public abstract class HedgehogNpc : BaseNpc, IFromGame
{
	/// <summary>Name in <see cref="NpcCatalogue"/>.</summary>
	[Property] public string Kind { get; set; } = "";

	/// <summary>The settings the game's designers gave it, one <c>name=value</c> per line, as in <see cref="StageObject"/>.</summary>
	[Property, TextArea] public string Parameters { get; set; } = "";

	[Property] public HedgehogAnimator Motion { get; set; }

	[Property] public ModelRenderer Weapon { get; set; }

	protected const float M = He2Space.Scale;

	StageParameters settings;
	protected StageParameters P => settings ??= new StageParameters( Parameters );

	NpcKind info;
	internal NpcKind Info => info ??= NpcCatalogue.Find( Kind );

	protected He2Mount Mount => mount ??= NpcFiles.MountOf( Info );
	He2Mount mount;
	string IFromGame.Game => Info?.Game;

	/// <summary>How things fall in its game.</summary>
	private protected StageRules Rules => rules ??= StageRules.Of( Mount );
	StageRules rules;

	/// <summary>The archive with its files.</summary>
	protected PacArchive Home => home ??= Mount?.Library.Get( Info?.Archive ?? "" );
	PacArchive home;

	private protected NpcRoutine Routine { get; } = new();
	private protected NpcMover Mover { get; private set; }
	protected bool Dying { get; private set; }

	/// <summary>Something else moves it: a physics gun, or a push that threw it.</summary>
	protected bool Carried => held || Body.IsValid() && Body.MotionEnabled;
	bool held;
	protected Rigidbody Body { get; private set; }

	/// <summary>Radius and height of the solid body, and its middle over the feet, in units.</summary>
	[Property] public Vector3 Size { get; set; } = new( 16, 64, 32 );

	protected Vector3 Middle => WorldPosition + WorldRotation.Up * Size.z;

	/// <summary>What the children are called that show what it stands on, and these.</summary>
	internal const string Piece = "piece";
	protected IEnumerable<ModelRenderer> Under => GameObject.Children.Where( c => c.Name == Piece ).Select( c => c.GetComponent<ModelRenderer>( true ) ).Where( r => r.IsValid() );

	protected override void OnStart()
	{
		Body = GetComponent<Rigidbody>();
		Mover = new NpcMover( this, Size.x, Size.z + Size.y / 2 ) { Gravity = Rules.Gravity };
		if ( Motion.IsValid() ) Motion.Happened += Heard;
		base.OnStart();
		if ( !Application.IsHeadless ) ReadEffects();
	}

	/// <summary>
	/// An explosion that has to be read first comes too late, so all its effects are read when it appears. Its picture in the menu
	/// needs none of them.
	/// </summary>
	async void ReadEffects()
	{
		if ( Info is not { } kind || Mount is not { } mount || Home is not { } files ) return;
		var own = files.OfExtension( "cemt" ).Select( e => e.Name ).Where( n => n.StartsWith( $"ef_en_{kind.Short}_", StringComparison.OrdinalIgnoreCase ) );
		try { await He2Effects.Preload( mount, files, [.. own, .. kind.Effects] ); }
		catch ( Exception e ) { Log.Warning( $"{kind.Name}: its effects can't be read ahead: {e.Message}" ); }
	}

	protected override void OnDisabled()
	{
		clips?.Stop();
		foreach ( var (sound, _, _) in lasting ) sound.Stop();
		lasting.Clear();
		hum?.Stop();
		(hum, humming) = (null, "");
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		if ( Motion.IsValid() ) Motion.Happened -= Heard;
		base.OnDestroy();
	}

	/// <summary>Where its weapon is: on the bone that holds it.</summary>
	protected Transform WeaponPlace => Motion.Bone( Info?.WeaponBone );

	/// <summary>Where a bone of the weapon is.</summary>
	protected Vector3 WeaponPoint( string bone ) =>
		Weapon?.Model?.Bones.GetBone( bone ) is { } known ? WeaponPlace.PointToWorld( Weapon.Model.GetBoneTransform( known.Index ).Position ) : WeaponPlace.Position;

	protected override void OnPreRender()
	{
		if ( Weapon.IsValid() && Motion.IsValid() ) Weapon.WorldTransform = WeaponPlace;
		MakeRoom( Renderer, ref flesh );
	}
	float? flesh;

	/// <summary>
	/// Tells the engine how much room a model takes. It takes the box around the bones for all of it, and what has its box out of
	/// sight, or one too small to see, isn't drawn: The End is a ball of 76 metres around a single point.
	/// </summary>
	internal static void MakeRoom( SkinnedModelRenderer renderer, ref float? flesh )
	{
		if ( renderer.IsValid() && renderer.SceneModel is { } shown && renderer.Model is { } model ) shown.Bounds = renderer.Bounds.Grow( flesh ??= Flesh( model ) );
	}

	/// <summary>How far a model sticks out of the box around its bones.</summary>
	static float Flesh( Model model )
	{
		var bones = BBox.FromPoints( model.Bones.AllBones.Select( b => model.GetBoneTransform( b.Index ).Position ) );
		var (low, high) = (bones.Mins - model.Bounds.Mins, model.Bounds.Maxs - bones.Maxs);
		return MathF.Max( 0, MathF.Max( MathF.Max( low.x, MathF.Max( low.y, low.z ) ), MathF.Max( high.x, MathF.Max( high.y, high.z ) ) ) );
	}

	// ---------------------------------------------------------------- what it does

	/// <summary>What it does from the start on. When it comes to an end it begins again.</summary>
	protected abstract IEnumerator Live();

	/// <summary>
	/// Bodies that can dissolve bring the motion for it along under their material's name, and motions named like that run on and
	/// on. On a copy of its own it stays at the beginning: nothing of the body is missing.
	/// </summary>
	void StayWhole()
	{
		foreach ( var entry in Home?.OfExtension( "mat-anim" ) ?? [] )
		{
			if ( !entry.Name.EndsWith( "_vanish", StringComparison.OrdinalIgnoreCase ) ) continue;
			var file = MirageAnimationFile.Read( entry.Read(), MirageAnimationKind.Material );
			foreach ( var shown in Under.Prepend( Renderer ) ) foreach ( var own in He2MaterialMotion.CopyFor( shown, file.Target ) ) own.Show( file, 0, false );
		}
	}
	bool whole;

	protected override void Think()
	{
		if ( Mover is null || Carried || Motion.IsValid() && !Motion.Ready ) return;
		if ( !Routine.Busy ) Routine.Start( Live() );
		Routine.Step();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !this.IsValid() ) return;
		if ( Dying && Networking.IsHost ) Routine.Step();
		if ( !this.IsValid() ) return;
		// Picked up in the middle of a blow it lets go of it, and with it of the blow's effects.
		if ( Carried && Routine.Busy && !Dying && Networking.IsHost ) BreakOff();
		if ( !whole && Motion.IsValid() && Motion.Ready ) { whole = true; if ( !Application.IsHeadless ) StayWhole(); }
		clips?.Step( Time.Delta );
		Humming();
		EndLasting();
	}

	protected override void OnCarryStarted( GameObject carrier ) => held = true;
	protected override void OnCarryStopped( GameObject carrier ) => held = false;

	/// <summary>Drops what it was doing and hangs there as when nothing happens.</summary>
	private protected virtual void BreakOff()
	{
		Routine.Start( null );
		if ( Motion.IsValid() && Motion.Ready && Info?.Idle is { Length: > 0 } idle ) Show( idle );
	}

	/// <summary>Plays a routine as its death and disappears after it. Return it from <c>BeginDeathSequence</c>.</summary>
	protected bool DieWith( IEnumerator how )
	{
		Dying = true;
		// A save made now would bring it back with no health left, standing and past being hit.
		GameObject.Flags |= GameObjectFlags.NotSaved;
		Routine.Start( Then( how ) );
		return true;
	}

	IEnumerator Then( IEnumerator how )
	{
		yield return how;
		FinishDeath();
	}

	protected static IEnumerator Wait( float seconds )
	{
		for ( float t = 0; t < seconds; t += Time.Delta ) yield return null;
	}

	/// <summary>Plays a state and waits for its end.</summary>
	protected IEnumerator PlayOut( string state, float atMost = 10 )
	{
		if ( !Has( state ) ) yield break;
		Motion.SetState( state, true );
		yield return null;
		for ( float t = 0; t < atMost && Motion.State == state && !Motion.Finished; t += Time.Delta ) yield return null;
	}

	/// <summary>Goes on with a state, if the machine has it.</summary>
	protected void Show( string state, float fade = -1 )
	{
		if ( Motion.State != state && Has( state ) ) Motion.SetState( state, false, fade );
	}

	/// <summary>As fast as the clip that plays carries the body, units per second. In Sonic Frontiers most clips do.</summary>
	protected Vector3 ClipSpeed => WorldRotation * Motion.RootMotion.Position / MathF.Max( Time.Delta, 0.001f );

	protected bool Has( string state ) => Motion?.Player?.Machine?.FindState( state ) is not null;

	/// <summary>Waits until the clip reaches a mark such as <c>start_move</c>.</summary>
	protected IEnumerator Until( string mark, float atMost )
	{
		marks.Remove( mark );
		for ( float t = 0; t < atMost && !marks.Remove( mark ) && !Motion.Finished; t += Time.Delta ) yield return null;
	}

	/// <summary>True once after the clip passed a mark.</summary>
	protected bool Passed( string mark ) => marks.Remove( mark );
	readonly HashSet<string> marks = new();

	/// <summary>Turns about the upright axis; returns how many degrees are left.</summary>
	protected float TurnTo( Vector3 direction, float degreesPerSecond )
	{
		direction = direction.WithZ( 0 );
		if ( direction.IsNearZeroLength ) return 0;
		float left = Rotation.Difference( WorldRotation.Angles().WithPitch( 0 ).WithRoll( 0 ).ToRotation(), Rotation.LookAt( direction ) ).Angles().Normal.yaw;
		float step = Math.Clamp( left, -degreesPerSecond * Time.Delta, degreesPerSecond * Time.Delta );
		if ( step != 0 ) WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() + step );
		return left - step;
	}

	// ---------------------------------------------------------------- effects and sounds

	/// <summary>What the marks on its clips started, for as long as it belongs to what it does.</summary>
	ClipEffects clips;

	/// <summary>What the clips ask for; happens on every machine, since every machine plays them.</summary>
	void Heard( MotionEvent e )
	{
		if ( e.Trigger is not { } trigger ) return;
		if ( trigger.Kind == AnimTriggerKind.Other )
		{
			if ( e.Kind == MotionEventKind.Leave ) return;
			marks.Add( trigger.Name ?? "" );
			Marked( trigger.Name ?? "" );
			if ( Info?.Game == FrontiersCatalogue.Game ) Named( trigger.TriggerType, trigger.Name ?? "" );
			return;
		}
		if ( Application.IsHeadless ) return;
		clips ??= new ClipEffects( Motion, () => NpcFiles.Effects( Mount, Home, Info?.Machine ), entry => He2Effects.Play( Renderer, Mount, Home, entry ),
			cue => He2Audio.PlayOn( Mount, cue, GameObject, Vector3.Up * Size.z, 1, Home ) );
		clips.Heard( e );
	}

	/// <summary>In Sonic Frontiers some of the marks for the code have the name of a sound or an effect in them.</summary>
	void Named( string type, string name )
	{
		if ( Application.IsHeadless || Mount is null ) return;
		if ( name.StartsWith( "EffectPlay_" ) ) { He2Effects.Play( Mount, Home, name[11..], WorldTransform ); return; }
		var cue = name.StartsWith( "SE_" ) ? name[3..] : name.StartsWith( "SoundPlay_" ) ? name[10..] : type is "SE" or "se" ? name : null;
		// One without an end would never be stopped.
		if ( cue is not null && He2Audio.Find( Mount, cue, Home ).Cue?.IsInfinite == false ) He2Audio.PlayAt( Mount, cue, Middle, 1, Home );
	}

	/// <summary>Starts one of the sets of effects that no clip asks for: the game starts them from code. They end with the body.</summary>
	protected List<HedgehogEffect> StartSet( string name ) =>
		NpcFiles.Effects( Mount, Home, Info?.Machine )?.FindSet( $"trg_{Info.Machine}@{name}" ) is { } set ? set.Emitters.Select( e => He2Effects.Play( Renderer, Mount, Home, e ) ).ToList() : [];

	/// <summary>A sound that goes on for as long as its name is here, such as an engine.</summary>
	[Sync] public string Hum { get; protected set; } = "";

	/// <summary>Metres from which an engine is heard. Many enemies hover at once, and each would take a voice.</summary>
	const float HumReach = 40;
	string humming = "";
	CuePlayback hum;
	TimeUntil listen;

	void Humming()
	{
		if ( !listen || Application.IsHeadless || Mount is null ) return;
		listen = 0.15f + Game.Random.Float( 0.1f );
		bool near = Scene.Camera is { } ear && ear.WorldPosition.DistanceSquared( WorldPosition ) < HumReach * HumReach * M * M;
		var wanted = near && !Dying && !Silent ? Hum ?? "" : "";
		if ( wanted == humming ) return;
		humming = wanted;
		hum?.Stop();
		hum = wanted == "" ? null : He2Audio.PlayOn( Mount, wanted, GameObject, Vector3.Up * Size.z, 1, Home );
	}

	/// <summary>Makes no noise at the moment.</summary>
	protected virtual bool Silent => false;

	/// <summary>The clip passed a mark that is meant for the code. Every machine.</summary>
	protected virtual void Marked( string mark ) { }

	/// <summary>Plays a cue of the game on it, for everyone.</summary>
	[Rpc.Broadcast]
	protected void Say( string cue )
	{
		if ( Application.IsHeadless || Mount is null ) return;
		// Cues for charging or being stunned go on for ever: those move along and end with what they belong to.
		bool endless = He2Audio.Find( Mount, cue, Home ).Cue?.IsInfinite == true;
		if ( !endless ) { He2Audio.PlayAt( Mount, cue, Middle, 1, Home ); return; }
		for ( int i = lasting.Count - 1; i >= 0; i-- ) if ( lasting[i].Sound.Name == cue ) { lasting[i].Sound.Stop(); lasting.RemoveAt( i ); }
		if ( !Dying && He2Audio.PlayOn( Mount, cue, GameObject, Vector3.Up * Size.z, 1, Home ) is { } sound ) lasting.Add( (sound, null, Time.Now + 0.3f) );
	}

	readonly List<(CuePlayback Sound, string Act, float From)> lasting = new();

	/// <summary>A cue without an end stops when the motion it began with is over: "stun_start" and "stun_loop" are one.</summary>
	void EndLasting()
	{
		for ( int i = lasting.Count - 1; i >= 0; i-- )
		{
			var (sound, act, from) = lasting[i];
			if ( !Dying && Time.Now < from ) continue;
			var now = Motion.IsValid() ? Stem( Motion.State ) : "";
			if ( act is null && !Dying ) lasting[i] = (sound, now, from);
			else if ( Dying || act != now ) { sound.Stop(); lasting.RemoveAt( i ); }
		}
	}

	static string Stem( string state )
	{
		state ??= "";
		foreach ( var end in new[] { "start", "loop" } ) if ( state.EndsWith( end, StringComparison.OrdinalIgnoreCase ) ) return state[..^end.Length].TrimEnd( '_' );
		return state;
	}

	/// <summary>Plays an effect of the game somewhere, for everyone.</summary>
	[Rpc.Broadcast]
	protected void Burst( string effect, Vector3 at, Rotation turned )
	{
		if ( !Application.IsHeadless && Mount is not null ) He2Effects.Play( Mount, Home, effect, new Transform( at, turned ) );
	}
}
