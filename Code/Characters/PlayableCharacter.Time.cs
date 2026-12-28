using System;

namespace HedgehogEngine2;

// Chaos Control: the world all but stands still, he doesn't.
public sealed partial class PlayableCharacter
{
	/// <summary>Who holds the time in this scene, and how fast it ran before.</summary>
	static PlayableCharacter holder;
	static float usual = 1;

	/// <summary>True on every machine while he holds the time.</summary>
	public bool HoldsTime => holder == this;

	/// <summary>His own seconds: they go on while time stands still around him.</summary>
	public float CameraDelta => HoldsTime ? MathF.Min( RealTime.Delta, 0.1f ) : Time.Delta;

	/// <summary>Everyone's scene slows down alike, so that they stay together.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void HoldTime( bool hold )
	{
		if ( hold && holder is null && Host is { } host )
		{
			(holder, usual) = (this, Scene.TimeScale);
			Scene.TimeScale = NpcFiles.Config( host, "misc/gameparam/timestop" ).Number( "scale", 0.011f );
			He2Audio.SetControl( SlowMotion, 1 );
		}
		else if ( !hold ) FreeTime();
	}

	/// <summary>The control of the game's sound project that muffles everything while time stands still.</summary>
	const int SlowMotion = 1;

	void FreeTime()
	{
		if ( holder != this ) return;
		holder = null;
		if ( Scene.IsValid() ) Scene.TimeScale = usual;
		He2Audio.SetControl( SlowMotion, 0 );
	}

	/// <summary>The engine's physics steps come a hundred times too seldom now, so he moves with the picture.</summary>
	void StepOutsideTime()
	{
		if ( !HoldsTime || IsProxy || motion is null ) return;
		Advance( CameraDelta );
		if ( Gone ) return;
		WorldPosition = wanted;
		if ( Controller.Body.IsValid() ) Controller.Body.Velocity = 0;
	}
}
