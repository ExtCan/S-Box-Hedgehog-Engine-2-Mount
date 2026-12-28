using System;

namespace HedgehogEngine2;

/// <summary>
/// The sounds of a place: wind, water, machines. Plays while the listener is near enough: at its spot, somewhere in its
/// space, or along its path, wherever that is nearest. How it fades with the distance is part of the cue itself.
/// </summary>
[Title( "Sound Source" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "graphic_eq" )]
public sealed class SoundSourceGimmick : StageGimmick
{
	/// <summary>A space that sounds: its middle and half its size in the space of the object, units. No size: a spot.</summary>
	[Property] public Vector3 Centre { get; set; }
	[Property] public Vector3 Extents { get; set; }

	StagePath path;
	GameObject mouth;
	CuePlayback playing;
	float nextAt;
	bool played;

	protected override void Begin()
	{
		if ( P.Text( "pathName" ) is { Length: > 0 } name ) path = StagePath.Find( Scene, name );
		nextAt = Time.Now + P.Number( "timeOffset" );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		Quiet();
	}

	void Quiet()
	{
		playing?.Stop();
		playing = null;
		mouth?.Destroy();
		mouth = null;
	}

	Vector3 Nearest( Vector3 ear )
	{
		if ( path.IsValid() ) return path.Nearest( ear, P.Number( "hearingRange" ) * M, out float at ) ? path.At( at ).Position : path.At( 0 ).Position;
		if ( Extents == default ) return WorldPosition;
		var local = WorldTransform.PointToLocal( ear ) - Centre;
		return WorldTransform.PointToWorld( Centre + new Vector3( local.x.Clamp( -Extents.x, Extents.x ), local.y.Clamp( -Extents.y, Extents.y ), local.z.Clamp( -Extents.z, Extents.z ) ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( Application.IsHeadless || !Scene.Camera.IsValid() || Time.Now < nextAt ) return;
		var ear = Scene.Camera.WorldPosition;
		var place = Nearest( ear );
		if ( place.Distance( ear ) > P.Number( "hearingRange" ) * M )
		{
			Quiet();
			played = false;
			return;
		}
		if ( mouth.IsValid() ) mouth.WorldPosition = place;
		if ( playing is { IsValid: true } ) return;

		var mode = P.Text( "playMode", "PLAYMODE_LOOP" );
		if ( mode == "PLAYMODE_ONE_SHOT" && played ) return;
		// A cue that doesn't exist must not be asked for on every step.
		if ( mode == "PLAYMODE_PERIODIC" ) nextAt = Time.Now + MathF.Max( P.Number( "playInterval" ), 0.1f );
		else nextAt = Time.Now + 1;
		if ( !mouth.IsValid() )
		{
			mouth = new GameObject( GameObject, true, "Sound" );
			mouth.Flags |= GameObjectFlags.NotSaved;
		}
		mouth.WorldPosition = place;
		playing = StageSounds.Loop( mouth, P.Text( "cueName" ), P.Number( "volume", 1 ) );
		played = true;
	}
}

/// <summary>A single sound when someone passes.</summary>
[Title( "Sound Trigger" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "campaign" )]
public sealed class SoundTriggerGimmick : VolumeGimmick
{
	CuePlayback playing;

	protected override void Enter( IStageActor who )
	{
		if ( Application.IsHeadless || He2Mount.Find( "shadowgenerations" ) is not { } mount ) return;
		var cue = P.Text( "cueName" );
		if ( P.Flag( "isPlay3D" ) ) playing = He2Audio.PlayAt( mount, cue, P.Is( "soundPositionType", "SOUND_POS_MANUAL" ) ? He2Space.Position( P.Vector( "soundPosition" ) ) : WorldPosition, P.Number( "volume", 1 ) );
		else if ( !who.GameObject.IsProxy ) playing = He2Audio.Play( mount, cue, P.Number( "volume", 1 ) );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		if ( P.Flag( "isStopWhenDestroy" ) ) playing?.Stop();
	}
}

/// <summary>Makes everything echo while the player is inside: tunnels and halls.</summary>
[Title( "Echo Volume" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "surround_sound" )]
public sealed class EchoGimmick : VolumeGimmick
{
	protected override void Enter( IStageActor who )
	{
		if ( !who.GameObject.IsProxy ) StageEcho.Get( Scene ).Enter( this, P.Number( "targetAisacValue", 1 ), P.Number( "fadeInTime" ) );
	}

	protected override void Leave( IStageActor who )
	{
		if ( !who.GameObject.IsProxy ) StageEcho.Get( Scene ).Leave( this, P.Number( "fadeOutTime" ) );
	}
}

/// <summary>Volumes with an echo overlap; the sound follows whichever is strongest.</summary>
sealed class StageEcho : GameObjectSystem<StageEcho>
{
	readonly Dictionary<EchoGimmick, float> inside = new();
	float level, fade;

	public StageEcho( Scene scene ) : base( scene ) => Listen( Stage.StartUpdate, 0, Step, "Stage echo" );

	public void Enter( EchoGimmick volume, float value, float seconds ) => (inside[volume], fade) = (value, seconds);

	public void Leave( EchoGimmick volume, float seconds )
	{
		inside.Remove( volume );
		fade = seconds;
	}

	void Step()
	{
		float wanted = inside.Count > 0 ? inside.Values.Max() : 0;
		if ( level == wanted ) return;
		level = fade > 0 ? MathX.Approach( level, wanted, Time.Delta / fade ) : wanted;
		He2Audio.SetControl( He2Audio.IndoorReverbControl, level );
	}

	public override void Dispose()
	{
		if ( level > 0 ) He2Audio.SetControl( He2Audio.IndoorReverbControl, 0 );
		base.Dispose();
	}
}

/// <summary>An alarm that howls while it is switched on.</summary>
[Title( "Alarm" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "notifications_active" )]
public sealed class AlarmGimmick : StageGimmick
{
	CuePlayback howl;

	public override void Signal( StageSignal signal )
	{
		howl?.Stop();
		howl = signal == StageSignal.On ? StageSounds.Loop( GameObject, "obj_z01_alert" ) : null;
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		howl?.Stop();
		howl = null;
	}
}
