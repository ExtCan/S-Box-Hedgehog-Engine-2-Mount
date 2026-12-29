using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>One thing a boss does: a row of states, and who is hurt by it where and when.</summary>
sealed record BossAct( params string[] States )
{
	/// <summary>Metres between it and its enemy.</summary>
	public float From { get; init; }
	public float To { get; init; } = float.MaxValue;

	/// <summary>Which of the states does the harm (counted from 0), and after how many seconds of it.</summary>
	public int Main { get; init; }
	public float After { get; init; }

	/// <summary>Mark on the clip from which on it does, instead of a time, and for how many seconds when that is over before the clip is.</summary>
	public string Mark { get; init; }
	public float Lasts { get; init; } = 6;

	/// <summary>Seconds a state that loops goes on.</summary>
	public float Loop { get; init; } = 1;

	/// <summary>Metres per second it runs or flies at its enemy with meanwhile.</summary>
	public float Rush { get; init; }

	/// <summary>What its settings or its file call these speeds and the time a shot flies: where they have them, those count.</summary>
	public string RushAt { get; init; }
	public string SpeedAt { get; init; }
	public string LifeAt { get; init; }

	/// <summary>Name in the game's table of attacks.</summary>
	public string Attack { get; init; } = "zako_enemy_attack";

	/// <summary>Hurts around these bones while the state plays, this far.</summary>
	public string[] Bones { get; init; } = [];
	public float Reach { get; init; } = 2;

	/// <summary>Hurts around where it stands, this far: a blow on the ground.</summary>
	public float Shock { get; init; }
	public string ShockEffect { get; init; }

	/// <summary>Sends these off from the first bone.</summary>
	public ShotKind Shot { get; init; }
	public int Shots { get; init; } = 1;
	public float Pause { get; init; } = 0.3f;
	/// <summary>Degrees by which the first of them goes too low and the last one still does: they creep up on their enemy.</summary>
	public (float First, float Last) Low { get; init; }

	public string Cue { get; init; }
	public string HitCue { get; init; }
}

/// <summary>How a boss behaves on its own, away from the stage that is built around it.</summary>
sealed record BossManner( string Idle, BossAct[] Acts )
{
	/// <summary>States it flinches with, and those it dies with.</summary>
	public string[] Damage { get; init; } = [];
	public string[] Dead { get; init; } = [];
	/// <summary>States that vanish and appear again, for those who warp.</summary>
	public (string Out, string In)? Warp { get; init; }
	public string Voice { get; init; } = "";
	public string DeadEffect { get; init; }
	/// <summary>Seconds between two acts, and degrees per second it turns with.</summary>
	public float Rest { get; init; } = 2;
	public float Turning { get; init; } = 40;
	public float Walk { get; init; }
	public string WalkState { get; init; }
	public bool Flies { get; init; }
	public float Sight { get; init; } = 100;
	/// <summary>What its settings or its file call that. With neither it sees as far as they say in the usual place.</summary>
	public string SightAt { get; init; }
	/// <summary>Its clips carry it: they say how far it goes with a step or a blow, and its states whether they loop.</summary>
	public bool Strides { get; init; }
	/// <summary>Explosions at the end, and their sound.</summary>
	public int Blasts { get; init; } = 6;
	public string DeadCue { get; init; } = "enm_common_dead";

	static readonly Dictionary<string, BossManner> all = new()
	{
		["biolizard"] = new( "idle01_l_loop", [
			new( "attack_punch_start_l", "attack_punch_swingidle_l", "attack_punch_swingdown_l", "attack_punch_keep_l", "attack_punch_end_l" ) { To = 55, Main = 2, Bones = ["Hand_L"], Reach = 6, Attack = "biolizard_punch", Cue = "bos_biolizard_punch_swing", HitCue = "bos_biolizard_punch_shockwave" },
			new( "attack_punch_start_r", "attack_punch_swingidle_r", "attack_punch_swingdown_r", "attack_punch_keep_r", "attack_punch_end_r" ) { To = 55, Main = 2, Bones = ["Hand_R"], Reach = 6, Attack = "biolizard_punch", Cue = "bos_biolizard_punch_swing", HitCue = "bos_biolizard_punch_shockwave" },
			new( "breath_l_start", "breath_l_loop", "down_l_end" ) { From = 15, Main = 1, Loop = 2.5f, Bones = ["Head"], Shots = 3, Pause = 0.7f, Attack = "biolizard_energyball", Cue = "bos_biolizard_breath_charge", HitCue = "bos_biolizard_breath_shot",
				Shot = new() { Attack = "biolizard_energyball", Speed = 25, Life = 6, Radius = 2, Blast = 4, Trail = "ef_bo_biolizard_energyball01", HitEffect = "ef_bo_biolizard_energyball01_end", HitSound = "bos_biolizard_breath_explosion" } },
			new( "attack_bounce" ) { To = 35, After = 1, Shock = 30, Attack = "biolizard_shockwave", ShockEffect = "ef_bo_biolizard_bodypress01_ed01", Cue = "bos_biolizard_press_jump", HitCue = "bos_biolizard_press_stomp" },
		] ) { Damage = ["damage01_l", "damage01_r"], Dead = ["down_l_start", "down_l_loop"], Voice = "bos_biolizard_damage_shout", DeadEffect = "ef_bo_biolizard_device_explode01", Sight = 150, Turning = 15 },

		["metaloverload"] = new( "idle01_loop", [
			new( "attack_missile_start", "attack_missile_loop", "attack_missile_end" ) { Main = 1, Loop = 2.5f, Bones = ["Spine2"], Shots = 6, Pause = 0.35f, Cue = "boss_overlord_missile_start", HitCue = "boss_overlord_missile_fire",
				Shot = new() { Attack = "metaloverload_missile", Speed = 35, Life = 6, Turn = 60, Radius = 0.6f, Blast = 2.5f, Model = "boss/metaloverload/bos_metaloverload_missile.vmdl", ModelNose = Nose.X, Trail = "ef_bo_metaloverload_missile01_jet01", TrailNose = Nose.X, HitEffect = "ef_bo_metaloverload_missile01_hit01", HitSound = "boss_overlord_missile_explosion" } },
			new( "attack_tail04" ) { To = 45, Bones = ["Tail08", "Tail06", "Tail04", "Hand_L"], Reach = 5, Attack = "metaloverload_tail", Cue = "boss_overlord_tail_charge1", HitCue = "boss_overlord_swing" },
			new( "attack_crystal_start", "attack_crystal_loop", "attack_crystal" ) { From = 20, Main = 2, After = 0.3f, Loop = 1.5f, Bones = ["Claw_U"], Cue = "boss_overlord_crystal_start", HitCue = "boss_overlord_crystal_strike_mol",
				Shot = new() { Attack = "metaloverload_missile", Speed = 40, Life = 5, Turn = 20, Radius = 2, Blast = 4, Model = "boss/metaloverload/bos_metaloverload_crystal.vmdl", Trail = "ef_bo_metaloverload_crystal01", HitEffect = "ef_bo_metaloverload_crystal01_exp01", HitSound = "boss_overlord_crystal_explosion" } },
		] ) { Damage = ["damage_core", "damage02_small"], Dead = ["damage_rush_start", "damage_rush_loop"], Voice = "boss_overlord_damage_s", DeadEffect = "ef_bo_metaloverload_gastank01_exp01", Flies = true, Sight = 200, Turning = 30 },

		["mephiles"] = new( "idle_loop", [
			new( "attack_energy_bullet_charge_start", "attack_energy_bullet_charge_loop", "attack_energy_bullet_shot" ) { From = 6, Main = 2, Bones = ["Eff_Hand_R"], Shots = 3, Pause = 0.15f, Cue = "bos_mephiles_photon_absorb", HitCue = "bos_mephiles_photon",
				Shot = new() { Speed = 25, Life = 5, Turn = 60, Trail = "ef_bo_mephilesmini_energyball01", HitEffect = "ef_bo_mephiles_dive_hit01", HitSound = "bos_mephiles_bombpillar_bomb" } },
			new( "attack_sword_start", "attack_sword" ) { To = 6, Main = 1, Bones = ["Hand_L", "Hand_R", "Cos_Weapon_L", "Cos_Weapon_R"], Reach = 1.2f, Attack = "zako_enemy_attack", Cue = "bos_mephiles_aurasowrd_omen", HitCue = "bos_mephiles_aurasowrd_attack" },
		] ) { Damage = ["damage_spear", "guard_hit"], Dead = ["damage_blow_ground"], Warp = ("move_warp_start", "move_warp_end"), Voice = "bos_mephiles_guard_s", DeadEffect = "ef_bo_mephiles_explosion01", Sight = 60, Turning = 240 },

		["mephilesdemon"] = new( "idle_loop", [
			new( "attack_laser_start", "attack_laser_loop", "attack_laser_end" ) { From = 12, Main = 1, Loop = 2.5f, Bones = ["Eyeball"], Shots = 12, Pause = 0.18f, Cue = "bos_mephiles_golem_lazer_omen", HitCue = "bos_mephiles_golem_lazer_start",
				Shot = new() { Attack = "mpl_demon_laser", Speed = 70, Life = 2, Radius = 0.8f, Trail = "ef_bo_mephiles_demon_laser01", TrailNose = Nose.X, HitEffect = "ef_bo_mephiles_demon_thump01" } },
			new( "attack_thump" ) { To = 30, After = 0.8f, Bones = ["Hand_L", "Hand_R"], Reach = 5, Shock = 15, Attack = "mpl_demon_hand_thump", ShockEffect = "ef_bo_mephiles_demon_shockwave01", Cue = "bos_mephiles_golem_roar", HitCue = "bos_mephiles_golem_drum" },
		] ) { Damage = ["damage_start", "damage_end"], Dead = ["dead"], Voice = "bos_mephiles_golem_arm_bounce", DeadEffect = "ef_bo_mephiles_demon_dead01", Sight = 150, Turning = 25 },

		["mephilesmini"] = new( "move", [
			new( "attack_pounce01" ) { To = 3, Bones = ["Hand_L", "Hand_R", "Head"], Reach = 0.7f, Cue = "bos_mephiles_mini_attack_start", HitCue = "bos_mephiles_mini_roar" },
		] ) { Damage = ["damage01"], Voice = "bos_mephiles_mini_damaged", DeadEffect = "ef_bo_mephiles_dive_splash01", Sight = 25, Turning = 240, Walk = 3, WalkState = "move", Rest = 0.8f },

		["perfectblackdoom"] = new( "idle01_f_loop", [
			new( "attack_ameba_rain_start", "attack_ameba_rain_loop", "attack_ameba_rain_end" ) { Main = 1, Loop = 2.5f, Bones = ["Mouth_F", "Head_F"], Shots = 8, Pause = 0.25f, Cue = "bos_blackdoom_multirain_omen", HitCue = "bos_blackdoom_multirain_fire",
				Shot = new() { Attack = "pbd_amoeba_block_damage", Speed = 40, Life = 6, Turn = 25, Radius = 1, Blast = 3, Model = "boss/perfectblackdoom/bos_perfectblackdoom_multirain.vmdl", Trail = "ef_bo_perfectblackdoom_multirain01_trail01", HitEffect = "ef_bo_perfectblackdoom_multirain01_exp01", HitSound = "bos_blackdoom_multirain_hit" } },
			new( "attack_blow01" ) { To = 50, Bones = ["Hand_L", "Hand_R"], Reach = 6, Attack = "pbd_amoeba_block_damage", Cue = "bos_blackdoom_arm_gesture", HitCue = "bos_blackdoom_blow" },
			new( "attack_blow02" ) { To = 50, Bones = ["Hand_L", "Hand_R"], Reach = 6, Attack = "pbd_amoeba_block_damage", Cue = "bos_blackdoom_arm_gesture", HitCue = "bos_blackdoom_blow" },
			new( "attack_tornado_breath_start", "attack_tornado_breath_loop" ) { From = 20, Main = 1, Loop = 2, Bones = ["Mouth_F", "Head_F"], Shots = 3, Pause = 0.6f, Cue = "bos_blackdoom_flap",
				Shot = new() { Attack = "pbd_wingtornado", Speed = 30, Life = 5, Radius = 2.5f, Trail = "ef_bo_perfectblackdoom_windtornado01" } },
		] ) { Damage = ["damage01_core_f"], Dead = ["down_start", "down_loop"], Warp = ("move01_warp_f_start", "move01_warp_f_end"), Voice = "bos_blackdoom_damage_s", DeadEffect = "ef_bo_perfectblackdoom_damage01_exp01", Flies = true, Sight = 250, Turning = 30 },

		["devildoom"] = new( "idle01_loop", [
			new( "attack_fire_bomb_start", "attack_fire_bomb_charge_loop", "attack_fire_bomb_throw01_l" ) { Main = 2, After = 0.4f, Bones = ["Hand_L"], Cue = "bos_blackdoom_fireball_omen", HitCue = "bos_blackdoom_fireball_throw",
				Shot = new() { Attack = "perfectblackdoom_fire_bomb", Speed = 45, Life = 6, Turn = 20, Radius = 2, Blast = 5, Trail = "ef_bo_devildoom_firebomb01", HitEffect = "ef_bo_devildoom_firebomb01_hit01", HitSound = "bos_blackdoom_fireball_clash" } },
			new( "attack_fire_beam_start", "attack_fire_beam_loop", "attack_fire_beam_end" ) { Main = 1, Loop = 2.5f, Bones = ["Mouth_F", "Head_F"], Shots = 12, Pause = 0.18f, Cue = "bos_blackdoom_firebeam_start", HitCue = "bos_blackdoom_firebeam_loop",
				Shot = new() { Attack = "perfectblackdoom_fire_beam", Speed = 80, Life = 3, Radius = 1.2f, Trail = "ef_bo_devildoom_firebomb01", HitEffect = "ef_bo_devildoom_firebomb01_hit01" } },
			new( "attack_meteor_throw_start", "attack_meteor_throw_loop", "attack_meteor_throw_end" ) { From = 20, Main = 2, After = 0.2f, Bones = ["Handitem_R", "Hand_R"], Cue = "bos_blackdoom_building_throw_omen", HitCue = "bos_blackdoom_building_throw_start",
				Shot = new() { Attack = "perfectblackdoom_meteorite_hockey", Speed = 50, Life = 6, Turn = 10, Radius = 3, Blast = 6, Model = "boss/devildoom/bos_devildoom_cella.vmdl", HitEffect = "ef_bo_devildoom_firebomb01_hit01", HitSound = "bos_blackdoom_building_throw_break" } },
		] ) { Damage = ["damage01_core"], Dead = ["damage02_rush_start", "damage02_rush_loop"], Voice = "bos_blackdoom_damage_s", DeadEffect = "ef_bo_devildoom_damage01_exp01", Flies = true, Sight = 250, Turning = 30 },
	};

	public static BossManner Of( string name ) => all.GetValueOrDefault( name ) ?? FrontiersManners.Of( name );

	/// <summary>Effects it needs.</summary>
	public static string[] Effects( string name ) => [.. Of( name ).Acts.SelectMany( a => new[] { a.ShockEffect, a.Shot?.Trail, a.Shot?.HitEffect } ).Append( Of( name ).DeadEffect ).Where( e => !string.IsNullOrEmpty( e ) ).Distinct()];

	/// <summary>Models its shots need.</summary>
	public static string[] Models( string name ) => [.. Of( name ).Acts.Select( a => a.Shot?.Model ).Where( m => m is not null )];
}

/// <summary>
/// The bosses. In the game a stage and its scripts make most of their fights; here they stand or hover, face whoever comes
/// near and use those of their attacks that work anywhere. Health, clips, effects, sounds and strength of the hits are the
/// game's; the order of the attacks, their distances and the speed of what they throw are ours.
/// </summary>
[Title( "Boss" ), Category( "Hedgehog Engine 2" ), Icon( "whatshot" )]
public sealed class Boss : HedgehogEnemy
{
	BossManner manner;
	BossManner Way => manner ??= BossManner.Of( Kind );
	int last = -1;
	float hurtSum;

	protected override float StunTime => 0;
	protected override float Patience => 10;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Senses.IsValid() && Way.Sight > 0 ) (Senses.SightRange, Senses.FieldOfView, Senses.Enabled) = (Own( Way.SightAt, Way.Sight ) * M, Way.SightAt is null ? 360 : Senses.FieldOfView, true);
	}

	protected override IEnumerator Live()
	{
		Mover.Flies = Way.Flies;
		while ( true )
		{
			Show( Way.Idle );
			if ( !Target.IsValid() ) { yield return Stay( 0.5f ); continue; }
			yield return Stay( Way.Rest, Way.Turning );
			if ( !Target.IsValid() ) continue;
			float distance = MathF.Max( 0, TargetDistance - Size.x / M );
			// Any act that reaches, but not the same twice when there is another.
			var choice = Enumerable.Range( 0, Way.Acts.Length ).Where( i => distance >= Way.Acts[i].From && distance <= Way.Acts[i].To ).ToList();
			if ( choice.Count > 1 ) choice.Remove( last );
			if ( choice.Count == 0 )
			{
				if ( Way.WalkState is not null ) yield return Approach();
				else if ( Way.Warp is not null ) yield return Warp();
				continue;
			}
			last = Game.Random.FromList( choice );
			yield return Perform( last );
			if ( Way.Warp is not null && Game.Random.Float( 1 ) < 0.5f ) yield return Warp();
		}
	}

	IEnumerator Approach()
	{
		Show( Way.WalkState );
		for ( float t = 0; t < 2 && Target.IsValid() && TargetDistance > 2.5f && !(Way.Strides && Way.Acts.Any( Reaches )); t += Time.Delta )
		{
			TurnTo( Mover.Towards( Target.WorldPosition ), Way.Turning );
			Mover.Move( Way.Strides ? Step : WorldRotation.Forward * Way.Walk * M );
			yield return null;
		}
	}

	/// <summary>A number of its settings or else of its file; without either the one that is written here.</summary>
	float Own( string name, float otherwise ) => name is null ? otherwise : P.Ending( name ) is { Length: > 0 } own ? P.Number( own ) : C( name, otherwise );

	bool Reaches( BossAct act ) => MathF.Max( 0, TargetDistance - Size.x / M ) is var distance && distance >= act.From && distance <= act.To;

	/// <summary>Where its clip takes it in this frame, units per second.</summary>
	Vector3 Step => !Way.Strides ? 0 : Mover.Flies ? ClipSpeed : ClipSpeed.WithZ( 0 );

	/// <summary>Goes along with its clip and turns to its enemy, until something happens.</summary>
	IEnumerator Follow( float turn, Func<bool> until )
	{
		for ( float t = 0; t < 8 && !until(); t += Time.Delta )
		{
			if ( turn > 0 && Target.IsValid() ) TurnTo( TargetAt - WorldPosition, turn );
			Mover.Move( Step );
			yield return null;
		}
	}

	/// <summary>A state that goes on until another one follows, whatever it is called.</summary>
	bool Endless( string state ) => Way.Strides && Motion.Player?.Machine?.FindState( state )?.Loops == true;

	IEnumerator Perform( int number )
	{
		var act = Way.Acts[number];
		if ( act.Cue is not null ) Say( act.Cue );
		for ( int i = 0; i < act.States.Length; i++ )
		{
			if ( i == act.Main )
			{
				yield return Main( act, number, act.States[i] );
				// Only a part of the clip hurts; the rest is played out.
				var state = act.States[i];
				if ( act.Lasts < 6 ) yield return Follow( 0, () => Motion.Finished || Motion.State != state );
			}
			else if ( Endless( act.States[i] ) || act.States[i].Contains( "loop" ) || act.States[i].Contains( "idle" ) || act.States[i].Contains( "keep" ) ) { Show( act.States[i] ); yield return Stay( act.Loop, Way.Turning ); }
			else yield return Stand( act.States[i], Way.Turning, 4 );
		}
		Show( Way.Idle );
	}

	/// <summary>The part of an act that does the harm.</summary>
	IEnumerator Main( BossAct act, int number, string state )
	{
		Motion.SetState( state, true );
		bool loops = state.Contains( "loop" ) || Endless( state );
		if ( act.Mark is null ) yield return Stay( act.After, Way.Turning );
		else
		{
			Passed( act.Mark );
			yield return Follow( Way.Turning, () => Passed( act.Mark ) || Motion.Finished );
		}
		// Who flies goes straight for where its enemy was.
		var ahead = Mover.Flies && Target.IsValid() ? (TargetAt - WorldPosition).Normal : Vector3.Zero;
		float rush = act.Rush > 0 ? Own( act.RushAt, act.Rush ) * M : 0;
		if ( act.HitCue is not null ) Say( act.HitCue );
		var hurt = new HashSet<GameObject>();
		if ( act.Shock > 0 )
		{
			if ( act.ShockEffect is not null ) Burst( act.ShockEffect, WorldPosition, WorldRotation );
			foreach ( var other in Scene.FindInPhysics( new Sphere( WorldPosition, act.Shock * M ) ) )
			{
				// A wave along the ground: who jumps is safe.
				var who = EnemyHits.Victim( other );
				if ( who is null || hurt.Contains( who ) || !Harms( who ) || who.GetComponent<PlayerController>() is { IsOnGround: false } ) continue;
				if ( Hit( who, act.Attack, WorldPosition ) ) hurt.Add( who );
			}
		}
		int sent = 0;
		TimeUntil next = 0;
		for ( float t = 0; t < (loops ? act.Loop : act.Lasts) && (loops || !Motion.Finished && Motion.State == state || sent < Count( act )); t += Time.Delta )
		{
			if ( Target.IsValid() ) TurnTo( TargetAt - WorldPosition, Way.Turning * 0.5f );
			if ( act.Shot is not null )
			{
				if ( next && sent < act.Shots && Target.IsValid() )
				{
					next = act.Pause;
					sent++;
					var from = act.Bones.Select( b => Motion.Bone( b ).Position ).FirstOrDefault( WorldPosition );
					var aim = Rotation.LookAt( TargetAt - from ) * Rotation.FromPitch( MathX.Lerp( act.Low.First, act.Low.Last, (sent - 1f) / MathF.Max( 1, act.Shots - 1 ) ) );
					Fire( number.ToString(), from, aim.Forward, Target );
				}
			}
			else foreach ( var bone in act.Bones ) if ( Known( bone ) ) HitAround( Motion.Bone( bone ).Position, act.Reach * M, act.Attack, hurt );
			Mover.Move( rush == 0 ? Step : (ahead.IsNearZeroLength ? WorldRotation.Forward : ahead) * rush );
			yield return null;
		}
	}

	static int Count( BossAct act ) => act.Shot is null ? 0 : act.Shots;
	bool Known( string bone ) => Renderer?.Model?.Bones.HasBone( bone ) == true;

	private protected override ShotKind Shot( string name )
	{
		if ( !int.TryParse( name, out int number ) || number >= Way.Acts.Length || Way.Acts[number] is not { Shot: { } shot } act ) return null;
		return act.SpeedAt is null && act.LifeAt is null ? shot : shot with { Speed = Own( act.SpeedAt, shot.Speed ), Life = Own( act.LifeAt, shot.Life ) };
	}

	/// <summary>Vanishes and comes back at another place around its enemy.</summary>
	IEnumerator Warp()
	{
		yield return Stand( Way.Warp.Value.Out, 0, 2 );
		Hidden = true;
		yield return Wait( 0.5f );
		if ( Target.IsValid() )
		{
			float far = MathF.Max( 6, Size.x / M * 3 );
			for ( int i = 0; i < 8; i++ )
			{
				var at = Target.WorldPosition.WithZ( Mover.Flies ? WorldPosition.z : Target.WorldPosition.z ) + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( far, far * 1.8f ) * M;
				if ( !Mover.Flies && !Mover.HasGround( at ) || Scene.Trace.Sphere( Size.x, at + Vector3.Up * (Size.z + 2), at + Vector3.Up * (Size.z + 3) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "debris" ).Run().Hit ) continue;
				WorldPosition = at;
				break;
			}
			WorldRotation = Rotation.LookAt( (Target.WorldPosition - WorldPosition).WithZ( 0 ) );
		}
		Hidden = false;
		yield return Stand( Way.Warp.Value.In, 0, 2 );
	}

	/// <summary>Only what adds up to a tenth of its health makes it flinch.</summary>
	protected override void Hurt( DamageInfo hit )
	{
		hurtSum += hit.Damage;
		if ( hurtSum < MaxHealth * 0.1f || Way.Damage.Length == 0 || Hidden ) return;
		hurtSum = 0;
		Say( Way.Voice );
		Routine.Start( Stand( Way.Damage[Game.Random.Int( 0, Way.Damage.Length - 1 )], 0, 3 ) );
	}

	protected override void Interrupted() => Hidden = false;

	protected override IEnumerator Perish( DamageInfo hit )
	{
		Say( Way.Voice );
		foreach ( var state in Way.Dead )
			if ( state.Contains( "loop" ) ) { Show( state ); yield return Wait( 1 ); }
			else if ( Mover.Flies && Has( $"{state}_clash" ) )
			{
				// Shot out of the air: in this clip it drops, and there is another one for where it hits the ground.
				Motion.SetState( state, true );
				Mover.Flies = false;
				Mover.Drop( 0 );
				for ( float t = 0; t < 3 && !Mover.OnGround; t += Time.Delta ) { Mover.Move( 0 ); yield return null; }
				yield return PlayOut( $"{state}_clash", 3 );
			}
			else yield return PlayOut( state, 3 );
		// Explosions all over it, then it is gone.
		float reach = MathF.Max( Size.x, Size.y / 2 );
		for ( int i = 0; i < Way.Blasts; i++ )
		{
			Burst( Way.DeadEffect, Middle + Vector3.Random * reach * 0.8f, WorldRotation );
			Say( Way.DeadCue );
			yield return Wait( 0.25f );
		}
		Gone();
		yield return Wait( 0.1f );
	}

	[Rpc.Broadcast]
	void Gone() { foreach ( var shown in Under.Prepend( Renderer ).ToArray() ) if ( shown.IsValid() ) shown.Enabled = false; }
}
