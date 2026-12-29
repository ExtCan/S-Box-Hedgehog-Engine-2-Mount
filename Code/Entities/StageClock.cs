using System;

namespace HedgehogEngine2;

/// <summary>
/// Keeps a stage of thousands of objects cheap, the way the game does: every placement has a range, and an object only
/// exists while someone is within it. Outside of it the object sleeps, switched off with everything it consists of, and
/// goes on where it would be when somebody comes back. It also tells objects who stands on them.
/// </summary>
public sealed class StageClock : GameObjectSystem<StageClock>
{
	/// <summary>Multiplies the ranges of the game. 0 keeps everything awake.</summary>
	[ConVar( "he2_object_range", Help = "How far stage objects of Hedgehog Engine 2 stay awake, times the game's own range. 0: always." )]
	public static float RangeScale { get; set; } = 1;

	/// <summary>In how many steps every object is looked at once, and how many may fall asleep in one step.</summary>
	const int Slices = 8, SleepsPerStep = 96;

	/// <summary>An object and where the designers put it: the range is measured from there and from where it is now.</summary>
	readonly record struct Entry( StageObject Object, Vector3 Home );

	readonly List<Entry> ranged = new();
	readonly List<Vector3> eyes = new();
	int next;

	public StageClock( Scene scene ) : base( scene )
	{
		Listen( Stage.StartFixedUpdate, -10, Look, "Stage objects near and far" );
		Listen( Stage.StartFixedUpdate, 5, FindStanding, "Stage objects stood on" );
	}

	internal void Add( StageObject o ) => ranged.Add( new Entry( o, o.WorldPosition ) );

	/// <summary>
	/// Lets everything in a finished stage begin asleep that is out of reach of the places where one appears. An island has up
	/// to 38,436 objects and about 40 of them near the start: waking them all took seconds in a single frame, and putting them
	/// to sleep again took many more.
	/// </summary>
	internal static void Rest( GameObject root )
	{
		var places = root.GetComponentsInChildren<SpawnPoint>( true ).Select( p => p.WorldPosition ).ToList();
		if ( root.GetComponent<StageInfo>( true ) is { HasStart: true } info ) places.Add( info.Start.Position );
		if ( places.Count == 0 ) return;
		foreach ( var it in root.GetComponentsInChildren<StageObject>( true ).ToArray() )
		{
			float reach = (it.Range + it.Spare) * He2Space.Scale;
			if ( it.Range <= 0 || places.Any( p => p.DistanceSquared( it.WorldPosition ) < reach * reach ) ) continue;
			it.Asleep = true;
			it.GameObject.Enabled = false;
		}
	}

	/// <summary>
	/// Wakes everything that belongs to a place at once, for somebody who is put there from afar. One after the other, a rail
	/// could have taken him before what pushes him along it is there.
	/// </summary>
	internal static void WakeNear( Scene scene, Vector3 place )
	{
		var all = Get( scene ).ranged;
		for ( int i = 0; i < all.Count; i++ )
		{
			var (it, home) = all[i];
			float range = it.IsValid() && it.Asleep ? it.Range * RangeScale * He2Space.Scale : 0;
			if ( range > 0 && home.DistanceSquared( place ) < range * range ) it.Wake();
		}
	}

	/// <summary>How many objects have a range, and how many of them sleep.</summary>
	public (int All, int Asleep) Count => (ranged.Count, ranged.Count( e => e.Object.IsValid() && e.Object.Asleep ));

	void Look()
	{
		// Nobody plays in the editor's own scenes: everything stays visible there.
		if ( Scene.IsEditor || ranged.Count == 0 ) return;
		eyes.Clear();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) eyes.Add( player.WorldPosition );
		if ( Scene.Camera.IsValid() ) eyes.Add( Scene.Camera.WorldPosition );
		if ( eyes.Count == 0 ) return;

		int sleeps = SleepsPerStep;
		for ( int left = ranged.Count / Slices + 1; left > 0 && ranged.Count > 0; left-- )
		{
			if ( next >= ranged.Count ) next = 0;
			var (it, home) = ranged[next];
			if ( !it.IsValid() )
			{
				ranged[next] = ranged[^1];
				ranged.RemoveAt( ranged.Count - 1 );
				continue;
			}
			next++;
			float range = it.Range * RangeScale * He2Space.Scale;
			if ( it.Asleep )
			{
				if ( range <= 0 || Near( home, range ) ) it.Wake();
			}
			else if ( sleeps > 0 && range > 0 && it.Active )
			{
				range += it.Spare * He2Space.Scale;
				if ( Near( home, range ) || Near( it.WorldPosition, range ) || !it.Sleep() ) continue;
				sleeps--;
			}
		}
	}

	bool Near( Vector3 place, float range )
	{
		foreach ( var eye in eyes )
			if ( eye.DistanceSquared( place ) < range * range ) return true;
		return false;
	}

	/// <summary>
	/// A short look below the feet of every player. Players hover a little over the ground, so floors get no collision from
	/// them, and characters of the game don't use the player's own idea of ground at all.
	/// </summary>
	void FindStanding()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( player.IsProxy ) continue;
			var character = player.GetComponent<PlayableCharacter>();
			// A rail holds whoever grinds too high up for a look below the feet.
			if ( player.GetComponent<IStageActor>() is { Rail: { } rail } grinder )
			{
				Tell( rail.GetComponentInParent<StageGimmick>(), grinder );
				continue;
			}
			var up = character.IsValid() ? character.Up : Vector3.Up;
			var feet = character.IsValid() ? character.Feet : player.WorldPosition;
			var trace = Scene.Trace.Sphere( 0.1f * He2Space.Scale, feet + up * 0.3f * He2Space.Scale, feet - up * 0.15f * He2Space.Scale ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
			if ( !trace.Hit || !trace.GameObject.IsValid() || trace.GameObject.GetComponentInParent<StageGimmick>() is not { } first ) continue;
			if ( StageActor.Of( player.GameObject ) is not { } who ) continue;
			Tell( first, who );
		}

		static void Tell( StageGimmick first, IStageActor who )
		{
			if ( !first.IsValid() ) return;
			foreach ( var gimmick in first.GetComponents<StageGimmick>().ToArray() ) gimmick.StoodOn( who );
		}
	}
}
