using System;

namespace HedgehogEngine2;

/// <summary>
/// An object of the game placed in a stage. Every placement gets one, also those with nothing to see (volumes, cameras,
/// enemies), so anything can look up what the designers put where and with which settings.
/// </summary>
[Title( "Stage Object" ), Group( "Hedgehog Engine 2" ), Icon( "category" )]
public sealed class StageObject : Component, IFromGame
{
	/// <summary>The game it is from: its mount's ident.</summary>
	[Property] public string Game { get; set; }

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

	/// <summary>Switched off because nobody is near. Saved with the scene, because most objects of a stage begin like this.</summary>
	[Property, Hide] public bool Asleep { get; set; }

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

	/// <summary>Changes one setting. It acts at once, and copies and saved games have it too.</summary>
	public void Set( string name, string value )
	{
		var lines = (Parameters ?? "").Split( '\n', StringSplitOptions.RemoveEmptyEntries ).ToList();
		int at = lines.FindIndex( l => l.StartsWith( name + "=", StringComparison.OrdinalIgnoreCase ) );
		if ( at < 0 ) lines.Add( $"{name}={value}" );
		else lines[at] = $"{name}={value}";
		Parameters = string.Join( '\n', lines ) + "\n";
	}

	// How it and everything on it was before anything happened, for a player who starts again at a checkpoint.
	List<(GameObject Part, Transform Place, bool On)> parts;
	List<(Component Piece, bool On)> pieces;

	/// <summary>When somebody, or another object, last had to do with it.</summary>
	internal float UsedAt { get; set; } = float.NegativeInfinity;

	/// <summary>Remembers how it is now, once: before its behaviour begins.</summary>
	internal void Keep()
	{
		if ( parts is not null ) return;
		parts = GameObject.GetAllObjects( false ).Select( o => (o, o.LocalTransform, o.Enabled) ).ToList();
		pieces = GetComponentsInChildren<Component>( true ).Where( c => c is not (StageGimmick or StageObject) ).Select( c => (c, c.Enabled) ).ToList();
	}

	/// <summary>As if nobody had been here yet: a ring lies there again, an eagle waits again, an enemy is back.</summary>
	internal void Restart()
	{
		UsedAt = float.NegativeInfinity;
		if ( parts is null ) return;
		foreach ( var gimmick in GetComponentsInChildren<StageGimmick>( true ).ToArray() ) gimmick.Renew();
		var first = parts.Select( p => p.Part ).ToHashSet();
		foreach ( var added in GameObject.GetAllObjects( false ).Where( o => !first.Contains( o ) ).ToArray() ) added.Destroy();
		foreach ( var (part, place, on) in parts )
		{
			if ( !part.IsValid() ) continue;
			part.LocalTransform = place;
			part.Transform.ClearInterpolation();
			if ( part != GameObject ) part.Enabled = on; // whether the whole thing is awake is the clock's business
			if ( part.GetComponent<Rigidbody>( true ) is { } body ) body.Velocity = body.AngularVelocity = 0;
		}
		foreach ( var motion in GetComponentsInChildren<ObjectMotion>( true ).Where( m => !pieces.Any( p => p.Piece == m ) ).ToArray() ) motion.Destroy();
		foreach ( var (piece, on) in pieces )
			if ( piece.IsValid() ) piece.Enabled = on;
	}

	protected override void OnEnabled() => Watch();

	/// <summary>
	/// The engine calls this for everything it reads, also for what is switched off: when a map opens, and when the sandbox
	/// brings back something that was removed. In the editor's own scenes everything stays visible.
	/// </summary>
	protected override void OnValidate()
	{
		if ( !Asleep ) return;
		if ( Scene.IsEditor ) Wake();
		else Watch();
	}

	/// <summary>Has the clock look after it from now on.</summary>
	void Watch()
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
