using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// Him rolled up: a model and a state machine of their own. And how he gets at whom he attacks, where the ball isn't seen.
public sealed partial class PlayableCharacter
{
	/// <summary>What is seen while he is rolled up.</summary>
	[Property] public GameObject Ball { get; set; }

	void MakeBall()
	{
		// Named after him as a rule: chr_shadow rolls up into the model chr_shadowspin, moved by the machine chr_shadow_spin.
		var (model, states) = Kit.Ball ?? (Character + "spin", NameOf( Character ) + "_spin");
		if ( Host.GetByPath( Host.Asset( model + ".vmdl" ) ) is null ) return;
		Ball = Make( Body, "Ball", model );
		var machine = Ball.GetComponent<HedgehogAnimator>();
		machine.Machine = states;
		machine.StartWith = "SPIN";
	}

	static string NameOf( string path ) => path[(path.LastIndexOf( '/' ) + 1)..];

	/// <summary>The move he was last seen as a ball in.</summary>
	MoveState rolledIn;

	/// <summary>
	/// Shows or hides him as a ball. Only the picture is switched: the ball's object stays, so its machine is ready the moment
	/// he rolls up.
	/// </summary>
	void Roll( bool on )
	{
		if ( !rolling.IsValid() || rolling.Renderer is not { Model: not null } ball ) return;
		on &= !gone;
		bool was = ball.Enabled;
		if ( was != on ) ball.Enabled = on;
		// A model that isn't seen isn't moved either, and nothing would read the ball's clip before it is needed: the first
		// ball would be there a moment before its glow.
		if ( !on && !was && rolling.Player is { Starting: true } waiting )
		{
			waiting.Update( 0 );
			waiting.Events.Clear();
		}
		// Nearly every move goes straight to the turning ball; the second jump rolls up with a swing of its own.
		if ( on && (!was || State != rolledIn) ) rolling.SetState( State switch { MoveState.DoubleJump => "SPINJUMP", MoveState.SpinCharge => "SPIN_CHARGE", MoveState.SpinDash => "SPINBOOST", _ => "SPIN" }, restart: !was );
		rolledIn = State;
		if ( on || !was ) return;
		// The streaks around the ball go with it, its glow and light take a moment longer.
		started.GetValueOrDefault( rolling )?.Stop();
	}

	// ---------------------------------------------------------------- gone and back again

	/// <summary>He is back this far from whom he attacks at the latest: what he flies while the light of his return stays on him.</summary>
	const float BackBefore = 10 * He2Space.Scale;

	/// <summary>
	/// A homing attack at somebody he hits. The game has him vanish and come out in front of them; as a ball he only flies to
	/// what catches him, such as a spring.
	/// </summary>
	[Sync] bool Warps { get; set; }

	/// <summary>What a homing attack would go for right now, or goes for. Known only where he is played.</summary>
	MotionTarget aim;
	/// <summary>Nothing is seen of him: he is on his way.</summary>
	bool gone;
	/// <summary>How far he had to go when he vanished.</summary>
	float way;

	void LookAtTarget()
	{
		if ( State != MoveState.Homing && !motion.TryGetTarget( out aim ) ) aim = default;
	}

	/// <summary>Every frame: his picture while a homing attack takes him to somebody.</summary>
	void ShowWarp()
	{
		bool was = gone;
		gone = Warps && State == MoveState.Homing && Rolled;
		float left = IsProxy || aim.Id is null ? 0 : Middle.Distance( MotionSpace.Units( aim.Position ) );
		if ( gone && !was )
		{
			way = left;
			HedgehogGhost.Leave( animator.Renderer );
			StartSet( "warp_in01" );
		}
		// For the last part of the way he is there again; everyone else sees it by what his graph shows.
		if ( gone && !IsProxy && left <= MathF.Min( way / 2, BackBefore ) )
		{
			animator.SetState( "CHAOS_WARP_END", true );
			gone = false;
		}
		if ( gone || !was ) return;
		StartSet( "warp_out01" );
		Voice( "sd_telepo_out" );
	}

	/// <summary>True while the graph shows him as a ball, or is just being told to.</summary>
	public bool Rolled => animator.IsValid() && animator.Player?.Machine?.FindState( animator.State )?.FlagNames.Contains( "ball" ) == true;
}
