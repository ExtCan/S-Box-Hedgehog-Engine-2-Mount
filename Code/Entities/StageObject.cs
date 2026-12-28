using System;

namespace HedgehogEngine2;

/// <summary>
/// An object of the game placed in a stage. Every placement gets one, also those with nothing to see (volumes, cameras,
/// enemies), so anything can look up what the designers put where and with which settings.
/// </summary>
[Title( "Stage Object" ), Group( "Hedgehog Engine 2" ), Icon( "category" )]
public sealed class StageObject : Component
{
	/// <summary>The game's class, e.g. <c>Spring</c>.</summary>
	[Property] public string Class { get; set; }

	/// <summary>The id other objects refer to it by.</summary>
	[Property] public Guid ObjectId { get; set; }

	/// <summary>The object's settings, one <c>name=value</c> per line; see <see cref="StageParameters"/>.</summary>
	[Property, TextArea] public string Parameters { get; set; }

	/// <summary>Metres within which the game has the object at all; 0: always. See <see cref="StageClock"/>.</summary>
	[Property] public float Range { get; set; }

	/// <summary>How many metres further away it has to be before it goes.</summary>
	[Property] public float Spare { get; set; }

	/// <summary>Another object of the stage sends signals to it.</summary>
	[Property] public bool Called { get; set; }

	/// <summary>Switched off because nobody is near.</summary>
	public bool Asleep { get; private set; }

	StageParameters values;
	string valuesOf;
	bool listed;

	/// <summary>The settings, ready to read.</summary>
	public StageParameters Values
	{
		get
		{
			if ( values is null || valuesOf != Parameters ) values = new StageParameters( valuesOf = Parameters );
			return values;
		}
	}

	protected override void OnEnabled()
	{
		if ( Range <= 0 || listed ) return;
		listed = true;
		StageClock.Get( Scene ).Add( this );
	}

	/// <summary>Switches the object off until someone comes near. False while it is in the middle of something.</summary>
	internal bool Sleep()
	{
		foreach ( var gimmick in GetComponents<StageGimmick>() )
			if ( gimmick.Busy ) return false;
		Asleep = true;
		GameObject.Enabled = false;
		return true;
	}

	internal void Wake()
	{
		Asleep = false;
		GameObject.Enabled = true;
	}
}
