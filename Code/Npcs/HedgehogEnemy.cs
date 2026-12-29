using System;
using System.Collections;
using Sandbox.Npcs;

namespace HedgehogEngine2;

/// <summary>
/// An enemy: looks for players and others it doesn't like, hurts them, can be stunned by a Chaos Spear and is thrown away
/// and blown up when it is beaten.
/// </summary>
public abstract partial class HedgehogEnemy : HedgehogNpc, IHomingTarget
{
	/// <summary>
	/// Engine damage for one unit of the game's. The game takes rings instead of health, so there is no number for it: four
	/// hits of a small robot beat someone with 100 health.
	/// </summary>
	[Property] public float DamagePerPoint { get; set; } = 25;

	/// <summary>The placed object it came from; hears when it is beaten.</summary>
	[Property] public EnemySpawner Marker { get; set; }

	public override string Faction => Factions.Enemy;

	protected StageParameters Config => config ??= NpcFiles.Config( Mount, Info?.Config );
	StageParameters config;

	/// <summary>One of its kind's fixed values, by its name without the blocks it is in.</summary>
	protected float C( string name, float otherwise = 0 )
	{
		if ( Config.Has( name ) ) return Config.Number( name, otherwise );
		return Config.Ending( "." + name ) is { Length: > 0 } full ? Config.Number( full, otherwise ) : otherwise;
	}

	/// <summary>Where it was put; it goes back there.</summary>
	protected Transform Post { get; private protected set; }

	protected GameObject Target { get; private set; }
	/// <summary>Far ahead when it has lost its target: what it fires then goes straight on, wherever on its body it comes from.</summary>
	protected Vector3 TargetAt => Target.IsValid() ? CalculateAimPoint( Target ) : WorldPosition + WorldRotation.Forward * 100 * M;
	protected float TargetDistance => Target.IsValid() ? Target.WorldPosition.Distance( WorldPosition ) / M : float.MaxValue;

	/// <summary>Seconds a lost target is still followed.</summary>
	protected virtual float Patience => P.Number( "lostSightTime", 2 );

	/// <summary>A Chaos Spear stops it for this long; 0 if it doesn't.</summary>
	protected virtual float StunTime => Config.Number( Config.Ending( "stunTime" ) );

	/// <summary>Only what is above its feet counts.</summary>
	protected virtual bool SeesOnlyAbove => P.Text( "searchRangeShape" ).StartsWith( "HalfSphere", StringComparison.OrdinalIgnoreCase );

	/// <summary>How far and how wide a kind looks, metres and degrees. Every class has its own names for it.</summary>
	internal static (float Range, float Angle) Sight( StageParameters placed, StageParameters config )
	{
		float First( string[] names, float otherwise )
		{
			foreach ( var name in names )
			{
				if ( placed.Ending( name ) is { Length: > 0 } own ) return placed.Number( own );
				if ( config.Ending( name ) is { Length: > 0 } common ) return config.Number( common );
			}
			return otherwise;
		}
		return (First( ["searchDistance", "serachDistance", "eyesightDistance", "eyesight.distance", "SerchLength"], 0 ), First( ["searchAngle", "serachAngle", "searchViewAngle", "searchDegree", "eyesight.angle"], 360 ));
	}

	/// <summary>Metres it sees.</summary>
	protected float SightRange { get; private set; }

	/// <summary>The same for a kind whose files say nothing about it.</summary>
	protected virtual float UsualSight => 0;

	protected bool Stunned { get; private set; }
	TimeSince seen;

	protected override void OnStart()
	{
		Rise();
		Post = WorldTransform;
		// Each one may have been given eyes of its own. Who is told to look nowhere is woken by a hit or by the stage.
		if ( Senses.IsValid() )
		{
			(SightRange, float angle) = Sight( P, Config );
			if ( SightRange <= 0 ) SightRange = UsualSight;
			(Senses.SightRange, Senses.FieldOfView, Senses.HearingRange) = (SightRange * M, Math.Clamp( angle, 1, 360 ), 0);
			Senses.Enabled = SightRange > 0;
		}
		// A placed one of Sonic Frontiers can be stronger than the one from the menu.
		if ( Marker.IsValid() && Networking.IsHost && P.Number( "level" ) is > 0 and var level ) Health = MaxHealth = MathF.Max( 1, Info.HealthIn( Config, level, MaxHealth ) );
		base.OnStart();
		_ = EnemyPieces.Preload( Mount, Renderer?.Model?.Name );
	}

	/// <summary>
	/// The menu puts the box of the resting pose on the ground. Who hovers goes up from there to where the game has it, or as far as
	/// there is room; who rests on folded legs would stand in the ground up to the knees and is put on its feet.
	/// </summary>
	void Rise()
	{
		if ( Info?.Game != FrontiersCatalogue.Game || IsProxy || !GameObject.Tags.Has( "removable" ) ) return;
		SceneTrace Look( float radius, Vector3 from, Vector3 to ) => Scene.Trace.Sphere( radius, from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris" );
		var ground = Look( 1, WorldPosition + Vector3.Up * MathF.Max( Size.z, M ), WorldPosition + Vector3.Down * M ).Run();
		if ( !ground.Hit || ground.StartedSolid ) return;
		if ( Info.Above > 0 ) WorldPosition = Look( M / 2, ground.EndPosition + Vector3.Up * M, ground.EndPosition + Vector3.Up * Info.Above * M ).Run().EndPosition;
		else if ( ground.EndPosition.z > WorldPosition.z + 0.1f * M ) WorldPosition = ground.EndPosition;
	}

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
		SetRelationship( Factions.Enemy, Disposition.Friendly );
	}

	protected override void Think()
	{
		LookAround();
		base.Think();
	}

	void LookAround()
	{
		if ( Target.IsValid() && !IsLiveTarget( Target ) ) Target = null;
		var best = Senses.IsValid() && Senses.Enabled ? Senses.FindBestTarget() : null;
		if ( best.IsValid() && (!SeesOnlyAbove || best.WorldPosition.z > WorldPosition.z - 0.5f * M) )
		{
			Target = best;
			seen = 0;
		}
		else if ( seen > Patience ) Target = null;
	}

	/// <summary>Knows about someone without having seen them: they hit it.</summary>
	protected void Notice( GameObject who )
	{
		var owner = who.IsValid() ? who.Root : null;
		if ( !owner.IsValid() || owner == GameObject.Root || GetDisposition( owner ) != Disposition.Hostile ) return;
		Target = owner;
		seen = 0;
	}

	// ---------------------------------------------------------------- hurting others

	/// <summary>Whom it has hurt, and how long ago.</summary>
	internal readonly Dictionary<GameObject, TimeSince> Struck = new();

	/// <summary>Hits someone with one of the game's attacks. False when there was nobody to hurt.</summary>
	protected bool Hit( GameObject who, string attack, Vector3 from ) => EnemyHits.Hit( this, who, NpcFiles.Attack( Mount, attack ), from, DamagePerPoint );

	/// <summary>Hits everyone it doesn't like within a ball. Each only once while the same list is passed.</summary>
	protected bool HitAround( Vector3 center, float radius, string attack, HashSet<GameObject> already = null )
	{
		bool any = false;
		foreach ( var other in Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			var who = EnemyHits.Victim( other );
			if ( who is null || already?.Contains( who ) == true || !Harms( who ) ) continue;
			if ( !Hit( who, attack, WorldPosition ) ) continue;
			already?.Add( who );
			any = true;
		}
		return any;
	}

	/// <summary>The same within a box. The ground is left out: it can't be hurt, and asking for everything over a height field can hang the game.</summary>
	protected bool HitBox( Vector3 center, Vector3 size, Rotation turned, string attack, HashSet<GameObject> already )
	{
		bool any = false;
		foreach ( var part in Scene.Trace.Box( size, center, center + Vector3.Up * 0.1f ).Rotated( turned ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "debris", "world" ).RunAll() )
		{
			var who = EnemyHits.Victim( part.GameObject );
			if ( who is null || already.Contains( who ) || !Harms( who ) || !Hit( who, attack, WorldPosition ) ) continue;
			already.Add( who );
			any = true;
		}
		return any;
	}

	/// <summary>True for one of <see cref="EnemyHits.Victim"/> that enemies are against: not this one and none of its kind.</summary>
	internal bool Harms( GameObject who ) => who.IsValid() && who.GetComponent<BaseNpc>() is not HedgehogEnemy;

	/// <summary>Throws whoever this machine moves; players are moved by their own.</summary>
	[Rpc.Broadcast]
	internal void Push( GameObject who, Vector3 speed )
	{
		if ( !who.IsValid() || who.IsProxy || speed.IsNearZeroLength ) return;
		if ( who.GetComponent<PlayerController>() is { } player ) player.Jump( speed );
		else if ( who.GetComponent<BaseNpc>() is null && who.GetComponent<Rigidbody>() is { MotionEnabled: true } body ) body.Velocity += speed;
	}

	/// <summary>What its bullets are like. The same on every machine, so only the name is sent.</summary>
	private protected virtual ShotKind Shot( string name ) => null;

	/// <summary>Sends a bullet off, for everyone.</summary>
	[Rpc.Broadcast]
	protected void Fire( string shot, Vector3 from, Vector3 direction, GameObject at )
	{
		if ( Mount is not null && Shot( shot ) is { } kind ) EnemyShot.Launch( this, kind, from, direction, at );
	}

	// ---------------------------------------------------------------- being hurt

	/// <summary>True while attacks only bounce off.</summary>
	protected virtual bool Guarded => false;

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Dying || Guarded || Hidden ) { e.Cancelled = true; return; }
		if ( e.DamageInfo.Attacker.IsValid() && e.DamageInfo.Attacker.Root.GetComponent<HedgehogEnemy>().IsValid() ) { e.Cancelled = true; return; }
		if ( e.DamageInfo.Tags.Contains( HomingTags.Spear ) && StunTime > 0 )
		{
			// The spear itself does no harm to these.
			e.AcceptedDamage = 0;
			Notice( e.DamageInfo.Attacker );
			Stun( StunTime );
		}
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		if ( e.AcceptedDamage <= 0 ) return;
		Notice( e.Instigator );
		if ( Health >= 1 ) Hurt( e.DamageInfo );
	}

	/// <summary>Took a hit and lives. Only those with more than one point of health get here.</summary>
	protected virtual void Hurt( DamageInfo hit ) { }

	public void Stun( float seconds )
	{
		if ( Dying || Hidden || !Networking.IsHost ) return;
		Stunned = true;
		Interrupted();
		Routine.Start( StayStunned( seconds ) );
	}

	protected virtual IEnumerator StayStunned( float seconds )
	{
		Say( "enm_common_stun" );
		if ( !Mover.Flies ) Mover.Drop( 0 );
		// Two ways to name the same three states.
		var (start, loop, end) = Has( "STUN_START" ) ? ("STUN_START", Has( "STUN_LOOP" ) ? "STUN_LOOP" : "STUN", "STUN_END") : ("damage_stun_start", "damage_stun_loop", "damage_stun_end");
		yield return Stand( start, 0, 2 );
		Show( loop );
		yield return Stay( seconds );
		yield return Stand( end, 0, 3 );
		Recovered();
	}

	protected void Recovered() => Stunned = false;

	/// <summary>Something else begins in the middle of what it did: puts away what belongs to that.</summary>
	protected virtual void Interrupted() { }

	private protected override void BreakOff()
	{
		Interrupted();
		Recovered();
		base.BreakOff();
	}

	/// <summary>Not there yet, or no more: can't be seen, hit or aimed for.</summary>
	[Sync, Change( nameof( HiddenChanged ) )] public bool Hidden { get; protected set; }
	void HiddenChanged( bool was, bool now )
	{
		if ( Renderer.IsValid() ) Renderer.Enabled = !now;
		foreach ( var piece in Under.ToArray() ) piece.Enabled = !now;
		if ( Weapon.IsValid() ) Weapon.Enabled = !now;
		foreach ( var part in GetComponentsInChildren<Collider>( true ).ToArray() ) part.Enabled = !now;
	}

	// ---------------------------------------------------------------- the end

	protected override bool Silent => Hidden;

	/// <summary>Effect and sound of its explosion.</summary>
	protected virtual string DeadEffect => $"ef_en_{Info?.Short}_dead01";
	protected virtual string DeadSound => $"enm_{Info?.Short}_dead";

	/// <summary>Seconds it flies before it blows up at the latest.</summary>
	protected virtual float FlyTime => 1.2f;

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		Interrupted();
		foreach ( var part in GetComponentsInChildren<Collider>().ToArray() ) part.Enabled = false;
		return DieWith( Perish( death.DamageInfo ) );
	}

	/// <summary>Hits that throw send it flying first, the others blow it up where it stands.</summary>
	protected virtual IEnumerator Perish( DamageInfo hit )
	{
		var push = ThrownBy( hit );
		if ( push.Length > 2 * M )
		{
			Show( "damage_roll", 0.05f );
			for ( float t = 0; t < FlyTime; t += Time.Delta )
			{
				push += Vector3.Down * Rules.Gravity * Time.Delta;
				var wall = Scene.Trace.Sphere( Size.x * 0.8f, Middle, Middle + push * Time.Delta ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
				WorldPosition += wall.EndPosition - wall.StartPosition;
				if ( wall.Hit && t > 0.05f ) break;
				yield return null;
			}
		}
		Explode( push * 0.4f );
		yield return null;
	}

	/// <summary>How a hit throws it, units per second. Boosting and explosions throw, a homing attack doesn't.</summary>
	protected virtual Vector3 ThrownBy( DamageInfo hit )
	{
		var away = (WorldPosition - (hit.Attacker.IsValid() ? hit.Attacker.WorldPosition : hit.Origin)).WithZ( 0 ).Normal;
		if ( hit.Tags.Contains( HomingTags.Boost ) || hit.Tags.Contains( HomingTags.Slide ) )
		{
			float speed = hit.Attacker.IsValid() ? GetVelocity( hit.Attacker ).Length : 0;
			return away * Math.Clamp( speed * 1.2f, 20 * M, 60 * M ) + Vector3.Up * 8 * M;
		}
		if ( hit.Tags.Contains( "explosion" ) || hit.Tags.Contains( "impact" ) ) return away * 14 * M + Vector3.Up * 10 * M;
		return 0;
	}

	[Rpc.Broadcast]
	protected void Explode( Vector3 speed )
	{
		if ( Application.IsHeadless || Mount is null ) return;
		var at = Middle;
		if ( Renderer.IsValid() ) Renderer.Enabled = false;
		if ( Weapon.IsValid() ) Weapon.Enabled = false;
		if ( He2Effects.Exists( Mount, Home, DeadEffect ) ) He2Effects.Play( Mount, Home, DeadEffect, new Transform( at, WorldRotation ) );
		He2Audio.PlayAt( Mount, DeadSound, at, 1, Home );
		He2Audio.PlayAt( Mount, "enm_common_dead", at );
		EnemyPieces.Scatter( Mount, Renderer, at, speed, Size.x );
	}

	/// <summary>Nothing stays of a robot.</summary>
	protected override GameObject CreateRagdoll() => null;

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		base.OnDeath( e );
		if ( Marker.IsValid() ) Marker.Beaten();
	}

	// ---------------------------------------------------------------- being aimed for

	public virtual Vector3 HomingPoint => Middle;
	public virtual bool CanBeTargeted => !Dying && !Hidden && Active;
}
