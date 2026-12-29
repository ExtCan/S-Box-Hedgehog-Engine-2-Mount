using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>What the watery creatures share: rays from the head, tentacles that are where their bones are, and melting away.</summary>
public abstract class ChaosCreature : HedgehogEnemy
{
	/// <summary>The block of settings of the way it fights.</summary>
	protected virtual string Way => "normalParam";
	protected float W( string name, float otherwise = 0 ) => P.Number( $"{Way}.{name}", otherwise );

	/// <summary>The files give radians: 4 would take a minute and a half for a turn otherwise.</summary>
	protected static float Degrees( float radians ) => radians * 180 / MathF.PI;

	protected float Turning => Degrees( P.Number( "commonParam.rotateSpeed", 4 ) );
	protected override string DeadEffect => $"ef_en_{Info.Short}_liquid_dead01";
	protected override string DeadSound => "enm_chaos_dead_body";
	protected abstract string FightChoice { get; }

	protected bool UseTentacles()
	{
		if ( FightChoice == "TentacleOnly" ) return true;
		if ( FightChoice == "BeamOnly" || TargetDistance > W( "tentacleParam.attackMaxDistance" ) ) return false;
		return TargetDistance > W( "beamParam.attackMaxDistance" ) || Game.Random.Float( 100 ) < P.Number( "normalParam.tentacleAttackRatio" );
	}

	protected IEnumerator Beam()
	{
		float turn = Degrees( W( "beamParam.rotateSpeed", 4 ) );
		Say( "enm_chaos_charge" );
		yield return Stand( "attack_beams_charge_start", turn, 2 );
		Show( "attack_beams_charge_loop" );
		yield return Stay( W( "beamParam.waitTime" ), turn );
		Motion.SetState( "attack_beams", true );
		yield return Until( "attack_beam", 0.5f );
		var from = Motion.Bone( "Beam_Eff" ).Position;
		var way = TargetAt - from;
		// It can only bend its ray so far from where its body looks.
		if ( Vector3.GetAngle( WorldRotation.Forward, way ) > W( "beamParam.maxDegree", 180 ) ) way = WorldRotation.Forward;
		Fire( "beam", from, way, Target );
		Burst( $"ef_en_{Info.Short}_beam_shot01", from, Rotation.LookAt( way ) );
		Say( "enm_chaos_shot" );
		yield return Stay( 2, 0, () => Motion.Finished );
		Show( "idle_search_loop" );
		yield return Stay( W( "beamParam.intervalTime" ), turn );
	}

	private protected override ShotKind Shot( string name ) => new()
	{
		Speed = W( "beamParam.speed", 20 ), Life = W( "beamParam.lifeTime", 10 ), Trail = $"ef_en_{Info.Short}_beam01", HitEffect = $"ef_en_{Info.Short}_beam_hit01", HitSound = "enm_chaos_bullet_hit",
	};

	/// <summary>Swings its tentacles; whoever they touch is hurt.</summary>
	protected IEnumerator Tentacles( string start, string loop, string swing )
	{
		float turn = Degrees( W( "tentacleParam.rotateSpeed", 2 ) );
		Say( "enm_chaos_ready" );
		yield return Stand( start, turn, 2 );
		Show( loop );
		yield return Stay( W( "tentacleParam.waitTime" ), turn );
		Aim();
		Motion.SetState( swing, true );
		Say( "enm_chaos_attack" );
		var hurt = new HashSet<GameObject>();
		float chase = Degrees( W( "tentacleParam.rotateChaseSpeed", 1 ) );
		for ( float t = 0; t < 4 && !Motion.Finished; t += Time.Delta )
		{
			if ( Target.IsValid() ) TurnTo( TargetAt - WorldPosition, chase );
			if ( t > 0.05f )
				foreach ( var side in sides )
					for ( int i = 2; i <= 8; i++ ) HitAround( Motion.Bone( $"Tentacle{i}_{side}" ).Position, 0.5f * M, "zako_enemy_attack", hurt );
			Mover.Move( 0 );
			yield return null;
		}
		Show( "idle_search_loop" );
		yield return Stay( W( "tentacleParam.intervalTime" ), turn );
	}
	static readonly string[] sides = ["L", "R"];

	/// <summary>Leans the swing to the side its enemy is on.</summary>
	void Aim()
	{
		float off = TurnTo( TargetAt - WorldPosition, 0 );
		Motion.Set( "LR", Math.Clamp( -off / MathF.Max( W( "tentacleParam.attackMaxDegree", 15 ), 1 ), -1, 1 ) );
	}

	/// <summary>Not scrap but a splash.</summary>
	protected override IEnumerator Perish( DamageInfo hit )
	{
		Say( "enm_chaos_down" );
		Motion.SetState( Has( "dead_start" ) ? "dead_start" : "dead", true );
		yield return Wait( 0.5f );
		Dissolve();
		yield return Wait( 0.1f );
	}

	[Rpc.Broadcast]
	void Dissolve()
	{
		if ( Application.IsHeadless || Mount is null ) return;
		if ( Renderer.IsValid() ) Renderer.Enabled = false;
		He2Effects.Play( Mount, Home, DeadEffect, new Transform( WorldPosition, WorldRotation ) );
		He2Audio.PlayAt( Mount, DeadSound, Middle, 1, Home );
	}
}

/// <summary>Artificial Chaos P-1: stands where it is. Some shield themselves with their tentacles and are only open after an attack or a Chaos Spear.</summary>
[Title( "Artificial Chaos P-1" ), Category( "Hedgehog Engine 2" ), Icon( "water_drop" )]
public sealed class ChaosPillar : ChaosCreature
{
	bool Guards => P.Is( "chaospillarType", "Guard" );
	protected override string Way => Guards ? "guardParam" : "normalParam";
	protected override string FightChoice => Guards ? "TentacleOnly" : P.Text( "chaospillarNormalAttackType" );

	[Sync] bool Shielded { get; set; }
	protected override bool Guarded => Shielded;
	protected override float StunTime => Guards ? P.Number( "guardParam.stunTime", 1 ) : base.StunTime;

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() ) { Show( "idle_loop" ); yield return Stay( 0.3f ); continue; }
			Say( "enm_chaos_change" );
			Show( "idle_search_loop" );
			yield return Stay( P.Number( "commonParam.foundAttackStartTime" ), Turning );
			while ( Target.IsValid() )
			{
				if ( Guards ) yield return Shield();
				else if ( UseTentacles() ) yield return Tentacles( "BS_attack_tentacles_charge_start", "BS_attack_tentacles_charge_loop", "BS_attack_tentacles" );
				else if ( TargetDistance < W( "beamParam.attackMaxDistance" ) ) yield return Beam();
				else yield return Stay( 0.3f, Turning );
			}
		}
	}

	IEnumerator Shield()
	{
		Shielded = true;
		yield return Stand( "defense_start", Turning, 2 );
		Show( "defense_loop" );
		yield return Stay( 2, Turning );
		if ( TargetDistance < W( "tentacleParam.attackMaxDistance" ) ) yield return Tentacles( "BS_defense_tentacles_charge_start", "BS_defense_tentacles_charge_loop", "BS_defense_tentacles" );
	}

	/// <summary>
	/// The game has nothing but the Chaos Spear against this shield, and not everybody here can throw one. Other weapons wear it
	/// down: after as much harm as would kill a person it opens as it does for the spear.
	/// </summary>
	const float ShieldStrength = 100;
	float worn;
	static readonly string[] bouncing = [HomingTags.Homing, HomingTags.Spin, HomingTags.Stomp, HomingTags.Slide, HomingTags.Boost];

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Shielded && e.DamageInfo.Tags.Contains( HomingTags.Spear ) ) Shielded = false; // the spear opens it
		else if ( Shielded && !bouncing.Any( e.DamageInfo.Tags.Contains ) && (worn += e.DamageInfo.Damage) >= ShieldStrength )
		{
			worn = 0;
			e.Cancelled = true;
			Notice( e.DamageInfo.Attacker );
			Stun( StunTime );
			return;
		}
		else if ( Shielded && Motion.State == "defense_loop" ) Motion.SetState( "defense_damage", true );
		base.OnDamaging( e );
	}

	protected override void Interrupted() => Shielded = false;
}

/// <summary>Artificial Chaos P-100: the kind that hovers. One kind splits into many small ones when somebody comes near.</summary>
[Title( "Artificial Chaos P-100" ), Category( "Hedgehog Engine 2" ), Icon( "water_drop" )]
public sealed class ChaosFly : ChaosCreature
{
	protected override string FightChoice => P.Text( "chaosflyNormalAttackType" );

	protected override IEnumerator Live()
	{
		Mover.Flies = true;
		Hum = "enm_chaos_move";
		// Its place is that of its middle. Set down on the ground, as the spawn menu does it, it would be half in the earth.
		if ( !Marker.IsValid() ) yield return Rise( Size.y / 2 / M + 0.4f );
		while ( true )
		{
			if ( !Target.IsValid() ) { Show( "idle_loop" ); yield return Stay( 0.3f ); continue; }
			Show( "idle_battle" );
			yield return Stay( P.Number( "commonParam.foundAttackStartTime" ), Turning );
			while ( Target.IsValid() )
			{
				if ( P.Is( "chaosflyType", "Division" ) )
				{
					if ( TargetDistance < P.Number( "divisionParam.distance" ) ) yield return Divide();
					else yield return Stay( 0.3f, Turning );
				}
				else if ( UseTentacles() ) yield return Tentacles( "attack_tentacles_charge_f_start", "attack_tentacles_charge_f_loop", "attack_tentacles_f" );
				else if ( TargetDistance < W( "beamParam.attackMaxDistance" ) ) yield return Beam();
				else yield return Stay( 0.3f, Turning );
			}
		}
	}

	/// <summary>How many small ones at once. The game goes up to its DivisionMax; so many would fill a room here.</summary>
	const int MostCells = 10;
	readonly List<HedgehogNpc> cells = new();

	IEnumerator Divide()
	{
		Motion.SetState( "division_start", true );
		yield return Until( "division", 2.5f );
		Burst( "ef_en_chaosfly_division01", Middle, WorldRotation );
		cells.RemoveAll( c => !c.IsValid() );
		var settings = string.Join( '\n', P.Values.Where( v => v.Key.StartsWith( "divisionParam.cellParam." ) ).Select( v => $"commonParam.{v.Key["divisionParam.cellParam.".Length..]}={v.Value}" ) );
		for ( int i = cells.Count; i < MathF.Min( MostCells, P.Number( "divisionParam.DivisionMax", MostCells ) ); i++ ) Give( settings );
		Show( "division_loop" );
		// Only the bones are left; whole again when its cells are beaten or after a while.
		yield return Stay( 12, Turning, () => cells.Count > 0 && cells.All( c => !c.IsValid() ) );
	}

	async void Give( string settings )
	{
		var way = Rotation.FromYaw( Game.Random.Float( 360 ) );
		// Cells of one that a save leaves out are left out with it.
		bool unsaved = GameObject.Flags.Contains( GameObjectFlags.NotSaved );
		if ( await NpcFiles.Spawn( Mount, Scene, "chaosflycell", new Transform( Middle + way.Forward * M, way ), settings, c => { if ( unsaved ) c.GameObject.Flags |= GameObjectFlags.NotSaved; } ) is { } cell ) cells.Add( cell );
	}
}

/// <summary>A small piece of an Artificial Chaos P-100: hops after someone and jumps at them.</summary>
[Title( "Artificial Chaos Cell" ), Category( "Hedgehog Engine 2" ), Icon( "water_drop" )]
public sealed class ChaosFlyCell : ChaosCreature
{
	protected override string FightChoice => "";
	protected override string DeadEffect => "ef_en_chaosfly_cell_dead01";

	/// <summary>The files don't say how far a piece sees. Without this it would stand where it landed for ever.</summary>
	protected override float UsualSight => 20;

	float V( string name ) => P.Number( "commonParam." + name );

	protected override IEnumerator Live()
	{
		// Thrown out of the big one.
		yield return Hop( "jump_in", "jump_loop", "jump_out", WorldRotation.Forward * V( "spawnSpeed" ) * M * 0.5f, 6 );
		float turn = Degrees( V( "moveRotSpeed" ) );
		while ( true )
		{
			if ( !Target.IsValid() ) { Show( "idle_loop" ); yield return Stay( 0.3f ); continue; }
			if ( TargetDistance > V( "attackDistance" ) )
			{
				Show( "move_loop" );
				var way = Mover.Towards( Target.WorldPosition );
				TurnTo( way, turn );
				Mover.Move( WorldRotation.Forward * V( "moveSpeed" ) * M );
				yield return null;
				continue;
			}
			yield return Stay( 1 + V( "attackStartTime" ), Degrees( V( "rotSpeed" ) ), () => Off < V( "attackMaxDegree" ) );
			yield return Hop( "attack_jump_in", "attack_jump_loop", "attack_jump_out", WorldRotation.Forward * V( "jumpAttackSpeed" ) * M, 5 );
			yield return Stay( 0.6f, turn );
		}
	}

	IEnumerator Hop( string start, string loop, string land, Vector3 speed, float up )
	{
		Motion.SetState( start, true );
		if ( start.StartsWith( "attack" ) ) yield return Until( "jumpAttack", 0.6f );
		Show( loop );
		var hurt = new HashSet<GameObject>();
		speed = speed.WithZ( up * M );
		for ( float t = 0; t < 3; t += Time.Delta )
		{
			var step = speed * Time.Delta;
			var way = Scene.Trace.Sphere( Size.x * 0.8f, Middle, Middle + step ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
			WorldPosition += way.EndPosition - way.StartPosition;
			speed += Vector3.Down * StageRules.Current.Gravity * Time.Delta;
			HitAround( Middle, Size.x + 0.2f * M, "zako_enemy_attack", hurt );
			if ( way.Hit && way.Normal.z > 0.5f && speed.z < 0 ) break;
			if ( way.Hit ) speed = speed.WithX( 0 ).WithY( 0 );
			yield return null;
		}
		yield return Stand( land, 0, 1 );
	}
}
