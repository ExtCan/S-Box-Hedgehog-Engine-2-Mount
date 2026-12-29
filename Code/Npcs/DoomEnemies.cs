using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The creatures of Black Doom: more health than one hit takes, so they flinch, are thrown and die where they land.
/// </summary>
public abstract class DoomEnemy : HedgehogEnemy
{
	/// <summary>Beginning of its cue names.</summary>
	protected abstract string Voice { get; }

	/// <summary>Those cues that aren't called like those of the others.</summary>
	protected virtual string Cue( string what ) => $"enm_{Voice}_{what}";

	protected float Turning => P.Number( "rotateSpeed", C( "rotateSpeed", 180 ) );
	protected override float Patience => 5;

	/// <summary>Busy with something a hit doesn't stop.</summary>
	protected bool Armored { get; set; }

	protected override void Think()
	{
		// Sees further once it fights.
		if ( Senses.IsValid() && P.Number( "eyesightDistanceOnBattle" ) is > 0 and var further ) Senses.SightRange = (Target.IsValid() ? further : SightRange) * M;
		base.Think();
	}

	protected override void Hurt( DamageInfo hit )
	{
		if ( Stunned ) return;
		bool hard = hit.Damage >= MaxHealth * 0.2f || ThrownBy( hit ).Length > M;
		Say( Cue( hard ? "dmg_l" : "dmg_s" ) );
		if ( Armored ) return;
		Interrupted();
		Routine.Start( hard ? Thrown( hit ) : Flinch( hit ) );
	}

	/// <summary>Side a hit came from, as the names of the states have it.</summary>
	string Side( DamageInfo hit )
	{
		var from = WorldRotation.Inverse * ((hit.Attacker.IsValid() ? hit.Attacker.WorldPosition : hit.Origin) - WorldPosition);
		return MathF.Abs( from.y ) < MathF.Abs( from.x ) ? "" : from.y > 0 ? "_L" : "_R";
	}

	IEnumerator Flinch( DamageInfo hit )
	{
		var state = "DAMAGE" + Side( hit );
		yield return Stand( Has( state ) ? state : Has( "DAMAGE" ) ? "DAMAGE" : "DAMAGE_F", 0, 1.5f );
	}

	IEnumerator Thrown( DamageInfo hit )
	{
		yield return Fly( ThrownBy( hit ) is { Length: > M } push ? push : (WorldPosition - hit.Origin).WithZ( 0 ).Normal * 6 * M + Vector3.Up * 4 * M );
		if ( Has( "DOWN_START" ) ) { yield return Stand( "DOWN_START", 0, 1.5f ); Show( "DOWN" ); yield return Stay( C( "downTime", 1 ) ); yield return Stand( "DOWN_END", 0, 2 ); }
		else yield return Stay( 0.3f );
	}

	/// <summary>True when it came to an end at a wall.</summary>
	bool atWall;

	IEnumerator Fly( Vector3 speed )
	{
		var facing = WorldRotation.Inverse * speed;
		Show( speed.z > speed.WithZ( 0 ).Length * 1.5f ? "BLOW_AWAY_U" : facing.x > 0 ? "BLOW_AWAY_F" : "BLOW_AWAY_B", 0.05f );
		atWall = false;
		for ( float t = 0; t < 4; t += Time.Delta )
		{
			var step = speed * Time.Delta;
			var way = Scene.Trace.Sphere( Size.x * 0.8f, Middle, Middle + step ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
			WorldPosition += way.EndPosition - way.StartPosition;
			speed += Vector3.Down * StageRules.Current.Gravity * Time.Delta;
			if ( way.Hit && t > 0.05f )
			{
				if ( MathF.Abs( way.Normal.z ) < 0.6f ) { atWall = true; WorldRotation = Rotation.LookAt( way.Normal.WithZ( 0 ) ); break; }
				if ( speed.z < 0 ) break;
				speed = speed.WithZ( 0 );
			}
			yield return null;
		}
		if ( !Mover.Flies ) Mover.Drop( M );
		Say( Cue( "land" ) );
	}

	protected override IEnumerator Perish( DamageInfo hit )
	{
		Say( Cue( "death_scream" ) );
		var push = ThrownBy( hit );
		if ( push.Length > M || Mover.Flies )
		{
			yield return Fly( push.Length > M ? push : (WorldPosition - hit.Origin).WithZ( 0 ).Normal * 8 * M );
			Motion.SetState( First( atWall ? ["DEAD_IMPACT_WALL", "DEAD_WALL_IMPACT"] : ["DEAD_IMPACT_GROUND", "DEAD_GROUND_IMPACT"] ), true );
		}
		else
		{
			var state = "DEAD_DAMAGE" + Side( hit );
			yield return PlayOut( Has( state ) ? state : First( ["DEAD_DAMAGE", "DEAD"] ), 3 );
		}
		yield return Wait( C( "killWaitTime", 1.5f ) );
		Vanish( atWall );
		yield return Wait( 0.1f );
	}

	string First( string[] names ) => names.FirstOrDefault( Has ) ?? names[0];

	[Rpc.Broadcast]
	void Vanish( bool wall )
	{
		if ( Application.IsHeadless || Mount is null ) return;
		if ( Renderer.IsValid() ) Renderer.Enabled = false;
		if ( Weapon.IsValid() ) Weapon.Enabled = false;
		var effect = new[] { $"ef_en_{Info.Short}_damage_dead_{(wall ? "wall" : "ground")}01", $"ef_en_{Info.Short}_damage_dead01_anim" }.FirstOrDefault( e => He2Effects.Exists( Mount, Home, e ) );
		if ( effect is not null ) He2Effects.Play( Mount, Home, effect, new Transform( WorldPosition, WorldRotation ) );
		He2Audio.PlayAt( Mount, Cue( "dead" ), Middle, 1, Home );
	}

	protected override void Interrupted() => Armored = false;
}

/// <summary>Black Warrior: walks up to someone and strikes with its black sword.</summary>
[Title( "Black Warrior" ), Category( "Hedgehog Engine 2" ), Icon( "pest_control" )]
public sealed class DoomSoldier : DoomEnemy
{
	protected override string Voice => "dwarrior";

	protected override IEnumerator Live()
	{
		float reach = P.Number( "attackableDistance" );
		while ( true )
		{
			if ( !Target.IsValid() ) { yield return Wander( "", 0, "", P.Number( "moveSpeed" ), Turning, "IDLE", "MOVE_LOOP" ); continue; }
			yield return Stay( 2, Turning, () => Off < 10 );
			if ( TargetDistance > reach )
			{
				if ( WorldPosition.Distance( Post.Position ) > P.Number( "movableDistance" ) * M ) { Show( "IDLE_SEEK" ); yield return Stay( 0.5f, Turning ); continue; }
				yield return Stand( "MOVE_READY", Turning, 1.5f );
				Motion.SetState( "MOVE_START", true );
				for ( float t = 0; t < 8 && Target.IsValid() && TargetDistance > reach; t += Time.Delta )
				{
					if ( Motion.State == "MOVE_START" && Motion.Finished ) Show( "MOVE_LOOP" );
					TurnTo( Mover.Towards( Target.WorldPosition ), C( "rotateSpeedWhileMoving" ) );
					Mover.Move( WorldRotation.Forward * P.Number( "moveSpeed" ) * M );
					if ( Mover.AtEdge || Mover.Blocked.IsValid() && t > 1 && Mover.Velocity.Length < 0.3f * M ) break;
					yield return null;
				}
				yield return Stand( "MOVE_END", Turning, 1 );
				if ( !Target.IsValid() || TargetDistance > reach + 0.5f ) { yield return Stay( 0.3f, Turning ); continue; }
			}
			yield return Strike();
		}
	}

	IEnumerator Strike()
	{
		Armored = true;
		Motion.SetState( "ATTACK_READY", true );
		Say( "enm_dwarrior_attack_roar" );
		yield return Stay( C( "readyAttackBladeWaitTime" ), Turning );
		Show( "ATTACK" );
		Say( "enm_dwarrior_attack" );
		var middle = WorldTransform.PointToWorld( He2Space.Position( Config.Vector( Config.Ending( "attackBladeColliderPositionOffset" ) ) ) );
		var size = He2Space.ScaleFactors( Config.Vector( Config.Ending( "attackBladeColliderScale" ) ) ) * M;
		var hurt = new HashSet<GameObject>();
		for ( float t = 0; t < C( "attackingBladeTime" ); t += Time.Delta )
		{
			HitBox( middle, size, WorldRotation, "soldier_blade", hurt );
			yield return null;
		}
		yield return Stay( C( "attackedBladeRecoveryTime" ) );
		Armored = false;
		yield return Stay( 1, 0, () => Motion.Finished || Motion.State == "IDLE" );
	}
}

/// <summary>Black Wall: stands behind its barrier, sends reflectors at those far away and a shock wave at those who come close.</summary>
[Title( "Black Wall" ), Category( "Hedgehog Engine 2" ), Icon( "pest_control" )]
public sealed class DoomComet : DoomEnemy
{
	protected override string Voice => "dcomet";

	/// <summary>Metres around it in which its shock wave hurts.</summary>
	float WaveReach => C( "colliderRadius" ) + C( "attackShockWaveColliderRadiusOffset" );

	/// <summary>The barrier in front. It breaks when it is hit and comes back after a while.</summary>
	[Sync, Change( nameof( BarrierChanged ) )] bool Barrier { get; set; }
	HedgehogEffect barrier;
	TimeUntil barrierBack;

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() )
			{
				Barrier = false;
				Show( "IDLE" );
				yield return Stay( 6, 0, () => Target.IsValid() );
				if ( !Target.IsValid() ) yield return Stand( "IDLE_SEEK", 0, 6 );
				continue;
			}
			yield return Stand( "COMBAT_START", Turning, 1.5f );
			while ( Target.IsValid() )
			{
				if ( !Barrier && barrierBack && TargetDistance < P.Number( "barrierStartDistance" ) )
				{
					Say( "enm_dcomet_barrier_deploy" );
					yield return Stand( "SHIELD_START", Turning, 2 );
					Barrier = true;
				}
				if ( TargetDistance < C( "closeContactDistance" ) + Size.x / M )
				{
					Show( Barrier ? "SHIELD" : "IDLE_COMBAT" );
					yield return Stay( C( "closeContactTime" ), Turning );
					yield return ShockWave();
				}
				else yield return Reflector();
			}
			yield return Stand( "COMBAT_END", 0, 2 );
		}
	}

	IEnumerator ShockWave()
	{
		Armored = true;
		Barrier = false;
		Say( "enm_dcomet_shockwave_ready" );
		Motion.SetState( "ATTACK_SHOCK_WAVE", true );
		yield return Stay( C( "readyShockWaveWaitTime" ) );
		Burst( "ef_en_dcomet_shockwave01", WorldPosition, WorldRotation );
		Say( "enm_dcomet_shockwave_burst" );
		var hurt = new HashSet<GameObject>();
		for ( float t = 0; t < C( "attackingShockWaveTime" ); t += Time.Delta )
		{
			HitAround( WorldPosition, WaveReach * M, "comet_shockwave", hurt );
			yield return null;
		}
		yield return Stay( 3, 0, () => Motion.State != "ATTACK_SHOCK_WAVE" || Motion.Finished );
		Armored = false;
		barrierBack = 2;
		yield return Stay( 1.5f, Turning );
	}

	/// <summary>Walls of light that fly at someone.</summary>
	IEnumerator Reflector()
	{
		Show( Barrier ? "SHIELD" : "IDLE_COMBAT" );
		yield return Stay( P.Number( "startReflectorWaitTime" ), Turning );
		Say( "enm_dcomet_reflector_ready" );
		yield return Stand( "ATTACK_REFLECTOR_START", Turning, 2 );
		for ( int i = 0; i < MathF.Max( 1, P.Number( "shootReflectorIndividualParamNum" ) ) && Target.IsValid(); i++ )
		{
			Motion.SetState( "ATTACK_REFLECTOR_SHOT", true );
			var from = WorldPosition + WorldRotation.Forward * C( "shootReflectorPositionZOffset" ) * M + Vector3.Up * C( "shootReflectorPositionYOffsetForFV" ) * M;
			Fire( "reflector", from, (TargetAt - from).WithZ( 0 ), null );
			Say( "enm_dcomet_reflector_fire" );
			yield return Stay( P.Number( "shootReflectorInterval" ), Turning );
		}
		yield return Stand( "ATTACK_REFLECTOR_END", Turning, 2 );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = C( "shootReflectorSpeed" ), Life = P.Number( "shootReflectorLifeTime" ), Wide = C( "shootReflectorWidth" ), Radius = 0.5f,
		Trail = "ef_en_dcomet_reflector01", HitEffect = "ef_en_dcomet_reflector_break01", HitSound = "enm_dcomet_reflector_hit",
	};

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Barrier && !Dying )
		{
			// The barrier takes the first blow, whatever it is.
			e.Cancelled = true;
			Barrier = false;
			barrierBack = C( "barrierRecoveryIntervalTime" );
			Say( "enm_dcomet_barrier_break_all" );
			Burst( "ef_en_dcomet_barrier_break01", Middle + WorldRotation.Forward * C( "barrierPositionFOffset" ) * M, WorldRotation );
			Notice( e.DamageInfo.Attacker );
			return;
		}
		base.OnDamaging( e );
	}

	void BarrierChanged( bool was, bool now )
	{
		if ( Application.IsHeadless ) return;
		if ( barrier.IsValid() ) barrier.Stop();
		barrier = now ? He2Effects.PlayOn( Renderer.GameObject, Mount, Home, "ef_en_dcomet_barrier01" ) : null;
	}

	protected override void Interrupted() { base.Interrupted(); Barrier = false; }
}

/// <summary>Black Salvo: a flyer that keeps far away and sends homing rays.</summary>
[Title( "Black Salvo" ), Category( "Hedgehog Engine 2" ), Icon( "pest_control" )]
public sealed class DoomSalvo : DoomEnemy
{
	protected override string Voice => "dsalvo";
	const string L = "homingLaserRapidFire.";

	/// <summary>Metres it keeps between itself and its enemy. The game's 40 to 75 are made for a chase along a stage; here it stays in sight.</summary>
	float Near => MathF.Min( 12, SightRange * 0.4f );

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		while ( true )
		{
			if ( !Target.IsValid() ) { Show( "IDLE" ); yield return Stay( 3, 0, () => Target.IsValid() ); continue; }
			Say( "enm_dsalvo_idle_roar" );
			for ( float t = 0; t < C( "startHomingLaserRapidFireWaitTime" ); t += Time.Delta ) { Keep(); yield return null; }
			Say( "enm_dsalvo_laser_start" );
			Motion.SetState( "ATTACK_RAPID_FIRE_START", true );
			for ( float t = 0; t < C( "readyHomingLaserRapidFireWaitTime" ); t += Time.Delta ) { Keep(); yield return null; }
			for ( int i = 0; i < 5 && Target.IsValid(); i++ )
			{
				Motion.SetState( "ATTACK_RAPID_FIRE_SHOT", true );
				var from = Middle + WorldRotation * He2Space.Position( Config.Vector( Config.Ending( L + "launch_position_offset" ) ) ) * 0.3f + WorldRotation.Forward * Size.x * 1.2f;
				Fire( "laser", from, WorldRotation * He2Space.Direction( Config.Vector( Config.Ending( L + "launch_direction" ) ) ), Target );
				Say( "enm_dsalvo_laser_fire" );
				for ( float t = 0; t < C( "shootHomingLaserRapidFireInterval" ); t += Time.Delta ) { Keep(); yield return null; }
			}
			yield return Stand( "ATTACK_RAPID_FIRE_END", Turning, 2 );
		}
	}

	/// <summary>Faces its enemy, goes back when they come near and after them when they get away.</summary>
	void Keep()
	{
		if ( !Target.IsValid() ) { Mover.Move( 0 ); return; }
		TurnTo( TargetAt - WorldPosition, Turning );
		float off = TargetDistance - Near;
		var way = (TargetAt - WorldPosition).WithZ( 0 ).Normal * Math.Clamp( off * 1.5f, -C( "moveSpeed" ) * 0.25f, C( "moveSpeed" ) * 0.25f );
		way += Vector3.Up * Math.Clamp( (TargetAt.z + 4 * M - WorldPosition.z) / M, -6, 6 );
		Mover.Move( MathF.Abs( off ) < 1 ? way.WithX( 0 ).WithY( 0 ) * M : way * M );
		if ( Motion.State is "IDLE" or "SEEK" or "MOVE_BACK" or "MOVE_FRONT" ) Show( off < -2 ? "MOVE_BACK" : off > 2 ? "MOVE_FRONT" : "SEEK" );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = C( "speedMin" ), EndSpeed = C( "speedMax" ), Life = Config.Number( Config.Ending( L + "lifeTime" ) ), Turn = Config.Number( Config.Ending( L + "angularSpeed" ) ), TurnTime = Config.Number( Config.Ending( L + "onTimeAtStart" ) ),
		Radius = Config.Number( Config.Ending( L + "radius" ) ) / 2, Trail = "ef_en_dsalvo_laser01", HitEffect = "ef_en_dsalvo_laser_hit01", HitSound = "enm_dsalvo_laser_floor",
	};
}

/// <summary>Black Flash: vanishes, appears elsewhere and sends copies of itself through its enemy.</summary>
[Title( "Black Flash" ), Category( "Hedgehog Engine 2" ), Icon( "pest_control" )]
public sealed class DoomFlash : DoomEnemy
{
	protected override string Voice => "dflash";
	protected override string Cue( string what ) => what == "dead" ? "enm_flash_death" : base.Cue( what );

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() )
			{
				Show( "IDLE" );
				yield return Stay( 5, 0, () => Target.IsValid() );
				if ( !Target.IsValid() ) yield return Stand( "IDLE_SEEK", 0, 5 );
				continue;
			}
			yield return Teleport();
			yield return Stay( P.Number( "readyCloneWaitTime", 0.5f ), Turning );
			Say( "enm_flash_attack_roar" );
			yield return Stand( "SUMMON_START", Turning, 2 );
			Show( "SUMMON_LOOP" );
			for ( int i = 0; i < 3 && Target.IsValid(); i++ )
			{
				SendClone( i );
				yield return Stay( C( "shootCloneInterval" ) / 3, Turning );
			}
			Show( "IDLE" );
			yield return Stay( C( "shootCloneInterval" ), Turning );
		}
	}

	/// <summary>To another place around its enemy, if there is ground.</summary>
	IEnumerator Teleport()
	{
		Say( "enm_flash_vanish" );
		Burst( "ef_en_dflash_teleport01", Middle, WorldRotation );
		yield return Stand( "TELEPORT_START", 0, 1.5f );
		Hidden = true;
		yield return Wait( 0.4f );
		if ( Target.IsValid() )
			for ( int i = 0; i < 8; i++ )
			{
				var at = Target.WorldPosition + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( 7, 12 ) * M;
				if ( !Mover.HasGround( at ) || Scene.Trace.Sphere( Size.x, at + Vector3.Up * Size.z, at + Vector3.Up * (Size.z + 1) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "debris" ).Run().Hit ) continue;
				if ( Scene.Trace.Ray( Target.WorldPosition + Vector3.Up * M, at + Vector3.Up * M ).IgnoreGameObjectHierarchy( Target ).WithoutTags( "trigger", "debris", "npc" ).Run().Hit ) continue;
				WorldPosition = at;
				break;
			}
		if ( Target.IsValid() ) WorldRotation = Rotation.LookAt( (Target.WorldPosition - WorldPosition).WithZ( 0 ) );
		Hidden = false;
		Burst( "ef_en_dflash_teleport01", Middle, WorldRotation );
		yield return Stand( "TELEPORT_END", 0, 2 );
	}

	void SendClone( int turn )
	{
		var from = WorldPosition + WorldRotation.Right * (turn - 1) * 3 * M + WorldRotation.Forward * M + Vector3.Up * Size.z;
		Fire( "clone", from, (TargetAt - from).WithZ( 0 ), null );
		Say( "enm_flash_attack_start" );
	}

	/// <summary>The copy is a model with a clip of its own, but flies like a bullet.</summary>
	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = C( "cloneSpeed" ), Life = 1.2f, Radius = C( "cloneRadius" ), Delay = 0.8f, Model = Info.Extra.FirstOrDefault(), Machine = "enm_dflash", State = "CLONE_ATTACK", Drop = Size.z / M,
		Trail = "ef_en_dflash_clone_attack_slash01", HitEffect = "ef_en_dflash_clone_vanish01", HitSound = "enm_flash_afterimage_vanish",
	};

	protected override void Interrupted() { base.Interrupted(); Hidden = false; }
}

/// <summary>
/// The core of the Black Macho. In the game it sits in a giant that a stage builds around it; on its own it keeps away, throws
/// fire and beats the ground.
/// </summary>
[Title( "Black Macho Core" ), Category( "Hedgehog Engine 2" ), Icon( "pest_control" )]
public sealed class DoomCore : DoomEnemy
{
	protected override string Voice => "dmacho";
	protected override string Cue( string what ) => what switch { "dead" => "enm_dmacho_core_death", "dmg_l" or "dmg_s" => $"enm_dmacho_{what}_core", _ => base.Cue( what ) };

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() ) { Show( "IDLE" ); yield return Stay( 1, 0, () => Target.IsValid() ); continue; }
			yield return Stay( C( "startProjectileWaitTime" ), Turning );
			if ( TargetDistance < 5 )
			{
				Say( "enm_dmacho_omen" );
				Burst( "ef_en_dcore_shockwave01_start01", WorldPosition, WorldRotation );
				yield return Stay( C( "readyShockWaveWaitTime" ), Turning );
				Burst( "ef_en_dcore_shockwave01", WorldPosition, WorldRotation );
				Say( "enm_dmacho_bomb" );
				var hurt = new HashSet<GameObject>();
				// The file's 15 metres are the giant's.
				for ( float t = 0; t < C( "attackingShockWaveTime" ); t += Time.Delta ) { HitAround( WorldPosition, 6 * M, "coremacho_shockwave", hurt ); yield return null; }
			}
			else
			{
				Say( "enm_dmacho_eyes" );
				yield return Stay( C( "readyProjectileWaitTime" ), Turning );
				var from = Middle + WorldRotation.Forward * Size.x * 1.5f;
				Fire( "ball", from, TargetAt - from, Target );
				Say( "enm_dmacho_shot" );
			}
			yield return Stay( C( "moveTime" ), Turning );
		}
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = C( "attackProjectileSpeed" ), Life = C( "attackProjectileLifeTime" ), Turn = C( "attackProjectileHomingAngularSpeed" ), TurnTime = C( "attackProjectileHomingOnTime" ), Radius = C( "attackProjectileRadius" ) / 2,
		Trail = "ef_en_dcore_bullet01", HitEffect = "ef_en_dcore_bullet01_hit01", HitSound = "enm_dmacho_bullet_hit",
	};
}

/// <summary>
/// Doom's Eye leads the player along a path through a stage and has others fight for it. Its barrier takes a number of hits;
/// after that it is stunned.
/// </summary>
[Title( "Doom's Eye" ), Category( "Hedgehog Engine 2" ), Icon( "visibility" )]
public sealed class DoomsEye : HedgehogEnemy
{
	[Sync] int BarrierLeft { get; set; }
	bool woken;
	internal void Wake() => woken = true;
	/// <summary>How far along its path it is, and whether its barrier has been put up. Both outlast a stun.</summary>
	float along;
	bool shielded;
	protected override float StunTime => P.Number( "stunTime" );

	/// <summary>The haze around it, and the barrier: the game has a look of it for each of the last five hits it takes.</summary>
	List<HedgehogEffect> haze, barrier = [];
	int shown;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !this.IsValid() || Application.IsHeadless || Mount is null || !Motion.IsValid() || !Motion.Ready ) return;
		haze ??= StartSet( "aura_loop" );
		int strength = Dying || Hidden ? 0 : Math.Min( BarrierLeft, 5 );
		if ( strength == shown ) return;
		foreach ( var part in barrier ) if ( part.IsValid() ) part.Stop();
		barrier = strength > 0 ? StartSet( $"barrier0{strength}_loop" ) : [];
		shown = strength;
	}

	/// <summary>There is no wreck of it: beaten, it flees.</summary>
	protected override IEnumerator Perish( DamageInfo hit )
	{
		Say( "enm_doomseye_retreat" );
		yield return PlayOut( "ESCAPE_F", 4 );
	}

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		Hum = "enm_doomseye_fly";
		if ( !shielded ) (BarrierLeft, shielded) = (P.Whole( "barrierHp" ), true);
		if ( StagePath.Find( Scene, P.Text( "pathName" ) ) is { } path ) yield return Lead( path );
		while ( true )
		{
			Show( "COMBAT_IDLE" );
			yield return Stay( 3, 90, () => Target.IsValid() );
			if ( Target.IsValid() ) { yield return Stay( 4, 90 ); Say( "enm_doomseye_appear" ); yield return Stand( "ATTACK_SUMMON", 90, 4 ); }
		}
	}

	/// <summary>Flies ahead and waits when nobody follows.</summary>
	IEnumerator Lead( StagePath path )
	{
		bool waits = P.Flag( "isEventDriven" );
		Show( "IDLE" );
		while ( waits && !woken ) yield return null;
		float speed = P.Number( "speed" ) * M;
		yield return PlayOut( "MOVE_F_START", 1 );
		while ( path.IsValid() && along < path.Length )
		{
			var at = path.At( along );
			float behind = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition.Distance( at.Position ) ).DefaultIfEmpty( 0 ).Min() / M;
			float most = MathF.Max( P.Number( "keepDistanceMaxWhileMoving" ), 30 );
			if ( behind < most ) along += speed * Time.Delta;
			Show( behind < most ? "MOVE_F" : "IDLE" );
			WorldPosition = at.Position;
			if ( behind < most ) WorldRotation = Rotation.LookAt( at.Forward );
			yield return null;
		}
		if ( !P.Flag( "isKillEndMove" ) ) yield break;
		Hidden = true;
		if ( Marker.IsValid() ) Marker.Beaten();
		GameObject.Destroy();
	}

	public override bool CanBeTargeted => base.CanBeTargeted && (P.Values.Count == 0 || P.Flag( "isHomingAttack" ) || StagePath.Find( Scene, P.Text( "pathName" ) ) is null);

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( BarrierLeft > 0 && !Dying && !Hidden )
		{
			e.Cancelled = true;
			if ( --BarrierLeft == 0 )
			{
				Say( "enm_doomseye_barrier_break" );
				Burst( "ef_en_doomseye_barrier01_break01", Middle, WorldRotation );
				Stun( StunTime );
			}
			else Burst( "ef_en_doomseye_barrier_hit01", Middle, WorldRotation );
			return;
		}
		base.OnDamaging( e );
	}
}
