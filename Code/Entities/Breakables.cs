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
	[Property] public string Cue { get; set; }

	/// <summary>Damage it takes; the game's own attacks do 10 and more.</summary>
	[Property] public float Health { get; set; } = 1;

	/// <summary>Bursts when someone runs into it.</summary>
	[Property] public bool OnTouch { get; set; }

	/// <summary>Seconds after someone steps on it; not above zero: never.</summary>
	[Property] public float OnStep { get; set; }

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
		if ( signal == StageSignal.Finish || signal == StageSignal.On && OnStep > 0 ) breakAt = Time.Now + (signal == StageSignal.On ? P.Number( "waitlTimeEvent" ) : 0);
	}

	protected override void Begin() => whole = Health;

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
		Fire( "associativeObjects" );
	}

	async Task Burst( Vector3 from )
	{
		if ( string.IsNullOrEmpty( Pieces ) ) return;
		var stem = Pieces.Replace( ".vmdl", "" );
		var place = WorldTransform;
		var mount = Sandbox.Mounting.Directory.Get( "shadowgenerations" );
		// Scaffolds come in several heights and bridges in several kinds; those share one set of pieces, named without that part.
		int cut = stem.LastIndexOf( '_' );
		var last = stem[(cut + 1)..];
		if ( mount?.GetByPath( $"{stem}_brkA.vmdl" ) is null && cut > 0 && last.Length > 1 && char.IsDigit( last[0] ) ) stem = stem[..cut];
		stem += "_brk";
		for ( char letter = 'A'; letter <= 'Z'; letter++ )
		{
			if ( mount?.GetByPath( $"{stem}{letter}.vmdl" ) is not { } loader || await loader.GetOrCreate() is not Model model ) break;
			if ( !this.IsValid() ) return;
			var go = new GameObject( Scene, true, System.IO.Path.GetFileName( stem ) + letter );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldTransform = place;
			go.Tags.Add( "debris" );
			go.AddComponent<ModelRenderer>().Model = model;
			go.AddComponent<ModelCollider>().Model = model;
			go.AddComponent<StageDebris>().Life = MathF.Max( PieceLife, 1 );
			var body = go.AddComponent<Rigidbody>();
			body.GravityScale = PieceGravity * M / MathF.Max( Scene.PhysicsWorld.Gravity.Length, 1 );
			var away = (place.PointToWorld( model.Bounds.Center ) - from).Normal;
			body.Velocity = (away + Vector3.Up * 0.5f) * PieceImpulse * 10 * M;
			body.AngularVelocity = Vector3.Random * 6;
		}
	}
}
