using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// The mark where an Action Chain Challenge begins. Whoever runs into it is counted in; from then on the Chain Boosters of the
/// island show in front of them, until the challenge's time is over. Outside of a challenge there are none to be seen.
/// </summary>
/// <remarks>
/// An island has thousands of boosters. They stay plain places in the stage: only the nearest ones get an effect, and what is
/// touched is looked up in a list by place, so that they cost nothing while nobody plays.
/// </remarks>
[Title( "Action Chain Challenge" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "bolt" )]
public sealed class ActionChainGimmick : StageGimmick
{
	// Metres: how near one has to come to a booster (an estimate), and how far away they show (their range in every layer).
	const float Reach = 2, Sight = 100;

	// Seconds from the mark to the start (an estimate), and how many boosters show at once.
	const float CountIn = 3;
	const int MostShown = 40;

	/// <summary>The side of a cell of the list, in units.</summary>
	const float Cell = 25 * M;

	/// <summary>The one that is played: there is only one at a time.</summary>
	static ActionChainGimmick played;

	IStageActor who;
	float startAt, endAt, lookAt;
	bool runs;
	readonly Dictionary<Vector3Int, List<Vector3>> boosters = new();
	readonly Dictionary<Vector3, HedgehogEffect> shown = new();

	internal override bool Busy => who is not null;

	/// <summary>Boosters caught in the challenge that runs or ran last.</summary>
	public int Caught { get; private set; }

	static Vector3Int CellOf( Vector3 at ) => new( (int)MathF.Floor( at.x / Cell ), (int)MathF.Floor( at.y / Cell ), (int)MathF.Floor( at.z / Cell ) );

	protected override void Touched( IStageActor visitor )
	{
		if ( who is not null || played.IsValid() && played.who is not null || !visitor.GameObject.GetComponent<PlayerController>().IsValid() ) return;
		(played, who, runs, startAt, Caught) = (this, visitor, false, Time.Now + CountIn, 0);
		endAt = float.PositiveInfinity;
		foreach ( var o in Scene.GetComponentsInChildren<StageObject>().Where( o => o.Class == "ChainBooster" ) )
		{
			var cell = CellOf( o.WorldPosition );
			if ( !boosters.TryGetValue( cell, out var list ) ) boosters[cell] = list = new();
			list.Add( o.WorldPosition );
		}
		Sound( "sys_actionchain_countdown" );
		Effect( "ef_ob_chainbooster_appear01" );
		_ = ReadTime();
	}

	/// <summary>Seconds a challenge lasts, from the island's own file.</summary>
	async Task ReadTime()
	{
		if ( Mount is not { } mount || StageInfo.Of( Scene )?.Code is not { } code ) return;
		int number = P.Whole( "no" );
		float time = await GameTask.RunInThreadAsync( () =>
			mount.Library.Resolve( null, code + "_actionchain", "rfl" ) is { } entry && RflFile.Read( entry, mount.Templates ).Root.GetArray( "placeParam" ) is { } places && number < places.Length
				? (places[number] as RflObject)?.GetFloat( "time" ) ?? 0 : 0 );
		if ( this.IsValid() && who is not null ) endAt = startAt + (time > 0 ? time : 60);
	}

	protected override void OnFixedUpdate()
	{
		if ( who is null || Time.Now < startAt ) return;
		if ( !who.GameObject.IsValid() || Time.Now >= endAt )
		{
			End();
			return;
		}
		if ( !runs )
		{
			runs = true;
			StageSounds.Play( who.GameObject, "sys_actionchain_start", GameObject );
		}
		var at = who.GameObject.WorldPosition + Vector3.Up * 0.8f * M;
		Catch( at );
		if ( Time.Now < lookAt ) return;
		lookAt = Time.Now + 0.25f;
		Look( at );
	}

	void Catch( Vector3 at )
	{
		var middle = CellOf( at );
		for ( int x = -1; x <= 1; x++ )
			for ( int y = -1; y <= 1; y++ )
				for ( int z = -1; z <= 1; z++ )
				{
					if ( !boosters.TryGetValue( middle + new Vector3Int( x, y, z ), out var list ) ) continue;
					for ( int i = list.Count - 1; i >= 0; i-- )
					{
						if ( list[i].Distance( at ) > Reach * M ) continue;
						var place = list[i];
						list.RemoveAt( i );
						Caught++;
						Away( place, "ef_ob_chainbooster_sphere_vanish01" );
						StageSounds.Play( who.GameObject, "obj_actionchain_booster_get", GameObject );
					}
				}
	}

	/// <summary>Lights the nearest boosters and puts out those left behind.</summary>
	void Look( Vector3 at )
	{
		int cells = (int)MathF.Ceiling( Sight * M / Cell );
		var middle = CellOf( at );
		var near = boosters.Where( b => Math.Abs( b.Key.x - middle.x ) <= cells && Math.Abs( b.Key.y - middle.y ) <= cells && Math.Abs( b.Key.z - middle.z ) <= cells )
			.SelectMany( b => b.Value ).Where( b => b.Distance( at ) < Sight * M ).OrderBy( b => b.DistanceSquared( at ) ).Take( MostShown ).ToHashSet();
		foreach ( var place in shown.Keys.Where( p => !near.Contains( p ) ).ToArray() ) Away( place, null );
		if ( Application.IsHeadless || Mount is not { } mount ) return;
		foreach ( var place in near )
			// On the mark, because an effect on nothing ends with its first sphere, and this one stays until it is caught.
			if ( !shown.ContainsKey( place ) ) shown[place] = He2Effects.PlayOn( GameObject, mount, null, "ef_ob_chainbooster_sphere_appear01", WorldTransform.ToLocal( new Transform( place ) ) );
	}

	void Away( Vector3 place, string effect )
	{
		if ( shown.Remove( place, out var light ) && light.IsValid() ) light.Stop();
		if ( effect is not null && !Application.IsHeadless && Mount is { } mount ) He2Effects.Play( mount, null, effect, new Transform( place ) );
	}

	void End()
	{
		foreach ( var place in shown.Keys.ToArray() ) Away( place, null );
		boosters.Clear();
		if ( who.GameObject.IsValid() ) StageSounds.Play( who.GameObject, "sys_actionchain_finish", GameObject );
		(who, runs) = (null, false);
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		if ( who is not null ) End();
	}
}
