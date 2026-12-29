using System;

namespace HedgehogEngine2;

/// <summary>
/// A floating platform of the islands that does more than stay or move: one that shows when it is called, that hums on its
/// way, or that gives way under whoever steps on it.
/// </summary>
[Title( "Floating Platform" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "layers" )]
public sealed class AirFloorGimmick : StageGimmick
{
	// Seconds it holds someone, falls, and stays away. Its settings only say that it falls, so these are estimates.
	const float Holds = 1, Falls = 3, Away = 5;

	float fallAt = float.PositiveInfinity, speed;
	Vector3 home;
	bool gone;
	CuePlayback rattle, hum;

	internal override bool Busy => !gone && !float.IsPositiveInfinity( fallAt );

	protected override void OnEnabled()
	{
		if ( P.Flag( "isPlayMovingSE" ) ) hum = StageSounds.Loop( GameObject, "obj_airfloor_fly" );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		hum?.Stop();
		hum = null;
		// The game makes its platforms anew for whoever comes near.
		Return();
	}

	public override void Signal( StageSignal signal )
	{
		// The others are only told to set off, which their mover hears itself.
		if ( !P.Is( "eventDriven", "EVENT_HIDE" ) ) return;
		bool shows = signal == StageSignal.On;
		Show( shows );
		Sound( shows ? "obj_airfloor_appear" : "obj_airfloor_vanish" );
	}

	protected override void Stood( IStageActor who )
	{
		if ( !P.Flag( "isFall" ) || !float.IsPositiveInfinity( fallAt ) ) return;
		(home, fallAt) = (WorldPosition, Time.Now + Holds);
		rattle = StageSounds.Loop( GameObject, "obj_normal_floor_shake" );
	}

	protected override void OnFixedUpdate()
	{
		if ( Time.Now < fallAt ) return;
		if ( !gone )
		{
			rattle?.Stop();
			rattle = null;
			if ( GetComponent<MoverGimmick>( true ) is { } mover ) mover.Enabled = false;
			speed += Rules.Gravity * Time.Delta;
			WorldPosition += Vector3.Down * speed * Time.Delta;
			if ( Time.Now < fallAt + Falls ) return;
			gone = true;
			Show( false );
		}
		if ( Time.Now < fallAt + Falls + Away ) return;
		Return();
		Sound( "obj_airfloor_appear" );
	}

	/// <summary>Back to where it was before it fell.</summary>
	void Return()
	{
		rattle?.Stop();
		rattle = null;
		if ( float.IsPositiveInfinity( fallAt ) ) return;
		WorldPosition = home;
		if ( GetComponent<MoverGimmick>( true ) is { } mover ) mover.Enabled = true;
		if ( gone ) Show( true );
		(gone, speed, fallAt) = (false, 0, float.PositiveInfinity);
	}
}

/// <summary>An effect that belongs to an object and goes on for as long as the object shows, and the sound that goes with it.</summary>
[Title( "Glow" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "flare" )]
public sealed class GlowGimmick : StageGimmick
{
	[Property] public string Effects { get; set; }
	[Property] public string Hum { get; set; }

	HedgehogEffect glow;
	CuePlayback hum;

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || hum is not null || glow is not null && Hum is null ) return;
		// All objects of a stage are awake for a moment when it begins; those far away don't light up for that.
		if ( Source is not { } place || !Scene.Camera.IsValid() || place.Range > 0 && WorldPosition.Distance( Scene.Camera.WorldPosition ) > place.Range * M ) return;
		if ( !GetComponentInChildren<ModelRenderer>().IsValid() || Mount is not { } mount ) return;
		// Once it is there, an effect sleeps and wakes with its object. A sound doesn't.
		glow ??= He2Effects.PlayOn( GameObject, mount, null, Effects );
		if ( Hum is not null ) hum = StageSounds.Loop( GameObject, Hum );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		hum?.Stop();
		hum = null;
	}
}
