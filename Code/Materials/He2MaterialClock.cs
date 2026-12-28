using System;

namespace HedgehogEngine2;

/// <summary>What the materials of mounted games need while a scene runs, in play and in the editor.</summary>
public sealed class He2MaterialClock : GameObjectSystem
{
	readonly Dictionary<Model, bool> seesThrough = new();
	RealTimeUntil nextLook;

	public He2MaterialClock( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 0, Tick, "He2MaterialClock" );
	}

	void Tick()
	{
		He2MaterialMotion.Tick( Time.Now );
		if ( !nextLook ) return;
		nextLook = 0.25f;
		ShowBackgrounds();
	}

	/// <summary>
	/// Glass and water draw what's behind them from the engine's copy of the picture so far. The engine makes one when an
	/// object asks for it, and asks by itself only for materials that come from a file, not for ones made in code like ours.
	/// </summary>
	void ShowBackgrounds()
	{
		foreach ( var thing in Scene.SceneWorld.SceneObjects )
		{
			if ( !thing.IsValid() || thing.Model is not { } model || thing.Flags.WantsFrameBufferCopy ) continue;
			if ( !seesThrough.TryGetValue( model, out bool wants ) ) seesThrough[model] = wants = model.Materials.Any( He2Look.SeesThrough );
			if ( wants ) thing.Flags.WantsFrameBufferCopy = true;
		}
	}
}
