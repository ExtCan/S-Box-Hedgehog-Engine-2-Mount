using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// Boxes, barriers, walls and bridges that burst: by damage, by a hard hit, by a touch or by a signal. The pieces are the
/// game's own models <c>name_brkA</c>, <c>name_brkB</c>...
/// </summary>
[Title( "Breakable" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "broken_image" )]
public sealed class BreakableGimmick : StageGimmick, Component.IDamageable, Component.ICollisionListener
{
	/// <summary>Mount path of the model whose pieces fly.</summary>
	[Property] public string Pieces { get; set; }

	/// <summary>The part of the object that shows this model; the pieces begin where they are on it.</summary>
	[Property] public GameObject Whole { get; set; }

	[Property] public string Cue { get; set; }

	/// <summary>Damage it takes; the game's own attacks do 10 and more.</summary>
	[Property] public float Health { get; set; } = 1;

	/// <summary>Bursts when someone runs into it.</summary>
	[Property] public bool OnTouch { get; set; }

	/// <summary>Seconds after someone steps on it; not above zero: never.</summary>
	[Property] public float OnStep { get; set; }

	/// <summary>
	/// Seconds until it breaks after another object said "on"; below zero that doesn't break it. Such a one breaks at once when
	/// it hears "off".
	/// </summary>
	[Property] public float OnSignal { get; set; } = -1;

	/// <summary>Speed in units per second at which something thrown breaks it.</summary>
	[Property] public float ImpactSpeed { get; set; } = 5 * He2Space.Scale;

	// How the pieces fly, from the object's file.
	[Property] public float PieceLife { get; set; } = 1;
	[Property] public float PieceGravity { get; set; } = 10;
	[Property] public float PieceImpulse { get; set; } = 0.5f;

	/// <summary>Seconds after which a broken one is whole again; not above zero: never.</summary>
	[Property] public float Respawn { get; set; }

	public bool Broken { get; private set; }
	float breakAt = float.PositiveInfinity, backAt = float.PositiveInfinity, whole;

	/// <summary>An effect of the game that goes with the pieces.</summary>
	[Property] public string Effects { get; set; }

	internal override bool Busy => !float.IsPositiveInfinity( breakAt ) || !float.IsPositiveInfinity( backAt );

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		Health -= damage.Damage;
		if ( Health <= 0 ) Break( damage.Origin );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( collision.Other.GameObject.GetComponentInParent<StageDebris>().IsValid() ) return;
		var speed = collision.Contact.Speed.Length;
		var who = StageActor.Of( collision.Other.GameObject );
		// A hit does as much harm as it has metres per second: boxes burst at once, a wall takes more than one throw.
		if ( who is not null && speed >= ImpactSpeed && OnStep <= 0 ) Health -= speed / M;
		if ( who is not null && (OnTouch || Health <= 0) ) Break( collision.Other.GameObject.WorldPosition );
		else if ( who is not null && OnStep > 0 && float.IsPositiveInfinity( breakAt ) ) breakAt = Time.Now + OnStep;
	}

	protected override void Stood( IStageActor who )
	{
		if ( OnStep > 0 && !Broken && float.IsPositiveInfinity( breakAt ) ) breakAt = Time.Now + OnStep;
	}

	protected override void Touched( IStageActor who )
	{
		if ( OnTouch ) Break( who.GameObject.WorldPosition );
		else if ( OnStep > 0 && float.IsPositiveInfinity( breakAt ) ) breakAt = Time.Now + OnStep;
	}

	public override void Signal( StageSignal signal )
	{
		if ( Broken || signal != StageSignal.Finish && OnSignal < 0 ) return;
		// One that is already giving way because someone stands on it keeps to that, unless it is to go at once.
		if ( signal != StageSignal.On ) breakAt = Time.Now;
		else if ( float.IsPositiveInfinity( breakAt ) ) breakAt = Time.Now + OnSignal;
	}

	protected override void Begin()
	{
		whole = Health;
		_ = Preload();
	}

	protected override void OnFixedUpdate()
	{
		if ( Time.Now >= breakAt ) Break( WorldPosition + Vector3.Up );
		if ( Time.Now < backAt ) return;
		backAt = float.PositiveInfinity;
		(Broken, Health) = (false, whole);
		Show( true );
	}

	/// <summary>Bursts, away from a point in the world.</summary>
	public void Break( Vector3 from )
	{
		if ( Broken || IsProxy ) return;
		Broken = true;
		breakAt = float.PositiveInfinity;
		if ( Respawn > 0 ) backAt = Time.Now + Respawn;
		StageSounds.Play( GameObject, Cue );
		Effect( Effects );
		_ = Burst( from );
		Show( false );
		Fire();
		// The next ones of a row of scaffolds, which fall with this one.
		var events = StageEvents.Get( Scene );
		for ( int i = 0, n = P.Count( "associativeObjects" ); i < n; i++ )
			if ( P.Ids( $"associativeObjects[{i}].objectIds" ).ToList() is { Count: > 0 } next ) events.Send( next, StageSignal.Off, P.Number( $"associativeObjects[{i}].delayTime" ) );
	}

	async Task Burst( Vector3 from )
	{
		if ( string.IsNullOrEmpty( Pieces ) || Mount is not { } mount ) return;
		var (scene, place) = (Scene, (Whole.IsValid() ? Whole : GameObject).WorldTransform);
		var (life, weight, push) = (MathF.Max( PieceLife, 1 ), PieceGravity * M, PieceImpulse * 10 * M);
		var pieces = new List<(Model Model, Transform Place)>();
		foreach ( var piece in Wreckage.Of( mount, Pieces ) )
			if ( mount.GetByPath( piece.Model ) is { } loader && await loader.GetOrCreate() is Model model ) pieces.Add( (model, place.ToWorld( piece.Place )) );
		await GameTask.MainThread();
		if ( !scene.IsValid() ) return;
		foreach ( var (model, at) in pieces )
		{
			var go = new GameObject( scene, true, "Piece" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldTransform = at;
			go.Tags.Add( "debris" );
			go.AddComponent<ModelRenderer>().Model = model;
			go.AddComponent<ModelCollider>().Model = model;
			go.AddComponent<StageDebris>().Life = life;
			var body = go.AddComponent<Rigidbody>();
			body.GravityScale = weight / MathF.Max( scene.PhysicsWorld.Gravity.Length, 1 );
			var away = (at.PointToWorld( model.Bounds.Center ) - from).Normal;
			body.Velocity = (away + Vector3.Up * 0.5f) * push;
			body.AngularVelocity = Vector3.Random * 6;
		}
	}

	/// <summary>Reads the pieces while there is time, so that it bursts at once.</summary>
	async Task Preload()
	{
		if ( string.IsNullOrEmpty( Pieces ) || Mount is not { } mount ) return;
		var model = Pieces;
		foreach ( var path in (await GameTask.RunInThreadAsync( () => Wreckage.Of( mount, model ) )).Select( p => p.Model ).Distinct() )
			if ( mount.GetByPath( path ) is { } loader ) await loader.GetOrCreate();
	}
}
