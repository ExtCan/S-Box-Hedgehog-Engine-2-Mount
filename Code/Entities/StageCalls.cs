using System;

namespace HedgehogEngine2;

/// <summary>Signals that end at objects other parts of the mount look after.</summary>
static class StageCalls
{
	/// <summary>
	/// Passes a signal on to what other parts of the mount do with an object: its camera, its effect, its enemy.
	/// </summary>
	public static void Answer( Scene scene, StageObject target, StageSignal signal )
	{
		if ( target.Class is not { } type ) return;
		bool on = signal == StageSignal.On;
		if ( type.Contains( "Camera" ) )
			foreach ( var player in scene.GetAllComponents<PlayerController>().ToArray() ) StageCameras.Director( player.GameObject )?.Switch( target.ObjectId, on );
		if ( target.GetComponent<StageEffect>( true ) is { } effect )
		{
			if ( on ) effect.Play();
			else effect.Stop();
		}
	}
}
