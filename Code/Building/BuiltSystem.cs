using System;

namespace HedgehogEngine2;

/// <summary>What built things need from the scene as a whole.</summary>
public sealed class BuiltSystem : GameObjectSystem<BuiltSystem>
{
	/// <summary>Who somebody was when he left through a portal, to be him again on the other side.</summary>
	static (string Character, string Game, string Moves, GameObject Body, RealTimeUntil Over)? traveller;

	int refreshIn = -1;

	public BuiltSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 0, Tick, "Built things" );
	}

	/// <summary>
	/// The cameras of a scene are read once. A space that was changed or taken away has them read again, two frames later:
	/// what is destroyed is still found until the end of its frame.
	/// </summary>
	internal static void CamerasChanged( Scene scene )
	{
		if ( scene.IsValid() && Get( scene ) is { } system ) system.refreshIn = 2;
	}

	internal static void Remember( Scene scene )
	{
		var me = scene.GetAllComponents<PlayableCharacter>().FirstOrDefault( c => !c.IsProxy );
		traveller = me.IsValid() ? (me.Character, me.Game, me.Moves, me.GameObject, 180) : null;
	}

	void Tick()
	{
		if ( refreshIn >= 0 && refreshIn-- == 0 ) ReadCameras();
		Visit();
		Arrive();
	}

	/// <summary>Has an ordinary player seen by the triggers' cameras, as long as there are any.</summary>
	void Visit()
	{
		var me = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !me.IsValid() ) return;
		bool wanted = !me.GetComponent<PlayableCharacter>().IsValid() && Scene.GetAllComponents<CameraTrigger>().Any();
		var camera = me.GetComponent<VisitorCamera>();
		if ( wanted == camera.IsValid() ) return;
		if ( wanted ) me.AddComponent<VisitorCamera>().Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		else camera.Destroy();
	}

	void ReadCameras()
	{
		var known = Scene.GetAllComponents<StageCameras>().ToArray();
		// A map of the game brings one along. Anywhere else the first camera space does.
		if ( known.Length == 0 )
		{
			if ( !Scene.GetAllComponents<CameraTrigger>().Any() ) return;
			var home = new GameObject( true, "Cameras" );
			home.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			known = [home.AddComponent<StageCameras>()];
		}
		foreach ( var cameras in known ) cameras.Refresh();
	}

	void Arrive()
	{
		if ( traveller is not { } him ) return;
		if ( him.Over ) { traveller = null; return; }
		if ( him.Body.IsValid() || Scene.IsLoading ) return;
		var me = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !me.IsValid() || !me.Body.IsValid() ) return;
		traveller = null;
		PlayableCharacter.Become( me, him.Character, him.Game, him.Moves );
	}
}
