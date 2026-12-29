using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// The Soldier, a figure made of moving pieces: runs up to someone and swings its arms, sends a wave along the ground at those
/// a little further away, or spins with its arms out. Follows the game's own decision table (man.aism): fight while the
/// target is in its area, otherwise search and go home.
/// </summary>
[Title( "Soldier" ), Category( "Hedgehog Engine 2" ), Icon( "accessibility_new" )]
public sealed class Man : HedgehogEnemy
{
	/// <summary>Metres per second. The clip decides it in the game: this is where the feet don't slide.</summary>
	const float RunSpeed = 6;

	/// <summary>In Sonic Frontiers he is the Soldier: his cues are called otherwise, and his clip carries him.</summary>
	bool Soldier => Info?.Game == FrontiersCatalogue.Game;
	string Cue => Soldier ? "enm_man01" : "enm_human";

	float Turning => C( "rotateSpeedMax", 300 );
	float Reach => C( "attackRange", 4.5f );
	int turn;

	protected override IEnumerator Live()
	{
		while ( true )
		{
			if ( !Target.IsValid() || !InArea( Target.WorldPosition ) )
			{
				bool home = WorldPosition.Distance( Post.Position ) < M;
				yield return Wander( "", 0, "", home ? 0 : 1.5f, C( "rotateSpeedMin", 30 ) * 3, "Idling", "WalkLoop" );
				if ( !Target.IsValid() ) yield return Stand( "Seek", 0, 6 );
				continue;
			}
			// Nearest first: arms, then the spin and the wave, whose places its file gives as distances.
			if ( TargetDistance < Reach )
			{
				if ( turn++ % 3 == 2 ) yield return Lariat();
				else yield return Punch();
			}
			else if ( TargetDistance < 15 && turn++ % 2 == 1 ) yield return Wave();
			else yield return Chase();
		}
	}

	/// <summary>The box around its post in which it fights.</summary>
	bool InArea( Vector3 at )
	{
		var size = P.Vector( "searchRange", new( 30, 10, 30 ) );
		var off = at - Post.Position;
		// A box has its whole size in the file, a ball its radius; both are kept a little longer than they are noticed.
		return off.WithZ( 0 ).Length < MathF.Max( size.X, size.Z ) * 1.3f * M && MathF.Abs( off.z ) < MathF.Max( size.Y, 10 ) * M;
	}

	IEnumerator Chase()
	{
		for ( float t = 0; t < 3 && Target.IsValid() && TargetDistance > Reach * 0.6f && InArea( Target.WorldPosition ); t += Time.Delta )
		{
			Show( "Run" );
			TurnTo( Mover.Towards( Target.WorldPosition ), Turning );
			Mover.Move( Soldier ? ClipSpeed.WithZ( 0 ) : WorldRotation.Forward * RunSpeed * M );
			if ( Mover.AtEdge || Mover.Blocked.IsValid() && t > 0.5f && Mover.Velocity.Length < 0.5f * M ) { Show( "Idling" ); yield return Stay( 0.5f, Turning ); break; }
			yield return null;
		}
	}

	IEnumerator Punch()
	{
		yield return Stay( 1, Turning, () => Off < C( "attackAngle", 30 ) );
		Motion.Set( "ATTACK_SPEED", 1 );
		Motion.Set( "LR", Math.Clamp( -TurnTo( TargetAt - WorldPosition, 0 ) / 90, -1, 1 ) );
		Motion.SetState( "Attack", true );
		Say( Cue + "_arm_attack01" );
		yield return Until( "attacking", 1.5f );
		yield return Swing( 0.3f, "man_punch" );
		yield return Stay( 2, 0, () => Motion.State != "Attack" || Motion.Finished );
		yield return Stay( P.Number( "actionCoolTime[0]", 1 ), Turning * 0.5f );
	}

	IEnumerator Lariat()
	{
		Motion.SetState( "Lariat", true );
		Say( Cue + "_swing_attack" );
		yield return Until( "Lariat", 1.5f );
		yield return Swing( 0.5f, "man_lariat" );
		yield return Stay( 3, 0, () => Motion.Finished );
		yield return Stay( P.Number( "actionCoolTime[1]", 1 ), Turning * 0.5f );
	}

	/// <summary>Hurts where its hands and arms are.</summary>
	IEnumerator Swing( float seconds, string attack )
	{
		var hurt = new HashSet<GameObject>();
		for ( float t = 0; t < seconds; t += Time.Delta )
		{
			foreach ( var bone in arms ) HitAround( Motion.Bone( bone ).Position, 0.8f * M, attack, hurt );
			Mover.Move( 0 );
			yield return null;
		}
	}
	static readonly string[] arms = ["Hand_L", "Hand_R", "ForeArm_L", "ForeArm_R"];

	/// <summary>A wave of needles along the ground.</summary>
	IEnumerator Wave()
	{
		yield return Stay( 1, Turning, () => Off < 5 );
		Say( Cue + "_wave_attack_pre" );
		Motion.SetState( "Wave", true );
		yield return Until( "CreateWave", 1.5f );
		Fire( "wave", WorldPosition + WorldRotation.Forward * M + Vector3.Up * 0.6f * M, WorldRotation.Forward, null );
		Say( Cue + "_wave_attack01" );
		yield return Stay( 1 );
		yield return Stand( "WaveEnd", 0, 2 );
		yield return Stay( P.Number( "actionCoolTime[3]", 1 ), Turning * 0.5f );
	}

	private protected override ShotKind Shot( string name ) => new() { Attack = "man_wave", Speed = C( "straightWaveSpeed", 5 ), Life = C( "waveLifeTime", 2 ), Radius = C( "straightWaveHeight", 1 ) / 2, Wide = C( "straightWaveWidth", 1 ), Trail = "ef_en_man01_wave01_body01", HitEffect = "ef_en_man01_damage_hit01" };

	protected override IEnumerator StayStunned( float seconds )
	{
		Say( "enm_common_stun" );
		yield return Stand( "Stun", 0, 2 );
		Show( "StunLoop" );
		yield return Stay( seconds );
		yield return Stand( "StunEnd", 0, 3 );
		Recovered();
	}

	/// <summary>Falls and comes apart.</summary>
	protected override IEnumerator Perish( DamageInfo hit )
	{
		var push = ThrownBy( hit );
		Say( Soldier ? "enm_man01_explosion" : "enm_human_dead" );
		if ( push.Length > M )
		{
			Show( "BlownFront", 0.05f );
			for ( float t = 0; t < 3; t += Time.Delta )
			{
				var way = Scene.Trace.Sphere( Size.x * 0.8f, Middle, Middle + push * Time.Delta ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
				WorldPosition += way.EndPosition - way.StartPosition;
				push += Vector3.Down * Rules.Gravity * Time.Delta;
				if ( way.Hit && t > 0.05f ) { if ( way.Normal.z > 0.6f && push.z < 0 ) break; push = push.WithX( 0 ).WithY( 0 ); }
				yield return null;
			}
			yield return PlayOut( "BlownFrontEnd", 1.2f );
		}
		else yield return PlayOut( $"Dead0{Game.Random.Int( 1, 3 )}", 2.5f );
		Crumble();
		yield return Wait( 0.1f );
	}

	[Rpc.Broadcast]
	void Crumble()
	{
		if ( Application.IsHeadless || Mount is null ) return;
		if ( Renderer.IsValid() ) Renderer.Enabled = false;
		He2Effects.Play( Mount, Home, "ef_en_man01_dead01", new Transform( WorldPosition, WorldRotation ) );
	}
}
