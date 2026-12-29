using System;
using System.Globalization;

namespace HedgehogEngine2;

/// <summary>What one object can tell another.</summary>
public enum StageSignal { On, Off, Finish }

/// <summary>
/// An object of the stage that does something. Its numbers come from the <see cref="StageObject"/> beside it; whoever
/// touches its trigger arrives as an <see cref="IStageActor"/>.
/// </summary>
public abstract class StageGimmick : Component, Component.ITriggerListener
{
	StageObject source;

	/// <summary>The settings the designers gave the object.</summary>
	protected StageParameters P => (source ??= GetComponent<StageObject>( true ))?.Values ?? empty;
	static readonly StageParameters empty = new( "" );

	// What a player can change in the sandbox's inspector are properties that read and write the settings of the object beside
	// them, so everything that goes by the settings sees the change, and copies and saved games have it too.
	protected void Change( string name, float value ) => Source?.Set( name, value.ToString( CultureInfo.InvariantCulture ) );
	protected void Change( string name, bool value ) => Source?.Set( name, value ? "true" : "false" );
	protected void Change( string name, string value ) => Source?.Set( name, value );

	/// <summary>Whether the object shows, for those that can work unseen.</summary>
	protected bool IsSeen => !P.Has( "isVisible" ) || P.Flag( "isVisible" );

	protected void See( bool visible )
	{
		if ( visible == IsSeen ) return;
		Change( "isVisible", visible );
		foreach ( var model in GetComponentsInChildren<ModelRenderer>( true ).ToArray() ) model.Enabled = visible;
	}

	/// <summary>The object it belongs to; null for one made by hand.</summary>
	protected StageObject Source => source ??= GetComponent<StageObject>( true );

	/// <summary>The game it is from, or null while that is switched off.</summary>
	protected He2Mount Mount => StageInfo.GameOf( GameObject );

	/// <summary>How its game's player falls, grinds and is hurt.</summary>
	protected StageRules Rules => rules ??= StageRules.Of( Mount );
	StageRules rules;

	bool begun, waiting;

	protected sealed override void OnStart() => Ready();

	/// <summary>
	/// Sets the object up, once: when it starts, or before its first signal, which may come while it still sleeps far away.
	/// </summary>
	void Ready()
	{
		if ( begun ) return;
		Source?.Keep();
		begun = true;
		Begin();
		// Some don't show before another object calls them, or before the ring in front of them was passed. Others only wait to
		// make an entrance when their layer comes; nobody calls those.
		waiting = P.Flag( "isWaitAppear" ) && Source?.Called == true || P.Flag( "challengeParam.isWait" ) || P.Flag( "isHideUntilEvent" ) || P.Is( "eventDriven", "EVENT_HIDE" );
		if ( waiting ) Show( false );
		ready = true;
	}

	/// <summary>Set up; what happens from now on is somebody's doing.</summary>
	bool ready;

	void Use()
	{
		if ( ready && Source is { } source ) source.UsedAt = Time.Now;
	}

	/// <summary>Puts a new one in its place that knows nothing of what has happened.</summary>
	internal void Renew()
	{
		var type = TypeLibrary.GetType( GetType() );
		var fresh = Components.Create( type, false );
		foreach ( var p in type.Properties )
			if ( p.HasAttribute<PropertyAttribute>() && !p.HasAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() && p.CanRead && p.CanWrite ) p.SetValue( fresh, p.GetValue( this ) );
		bool on = Enabled;
		Destroy();
		fresh.Enabled = on;
	}

	/// <summary>Takes the starting state from the settings.</summary>
	protected virtual void Begin() { }

	/// <summary>In the middle of something (carrying someone, counting down), so it must not fall asleep.</summary>
	internal virtual bool Busy => false;

	/// <summary>A signal arrived from another object, however far away this one is.</summary>
	internal void Hear( StageSignal signal )
	{
		Ready();
		Use();
		if ( waiting && signal == StageSignal.On )
		{
			waiting = false;
			Show( true );
		}
		Signal( signal );
	}

	/// <summary>How many colliders of each visitor are inside: a player has several.</summary>
	readonly Dictionary<IStageActor, int> inside = new();
	protected IEnumerable<IStageActor> Inside => inside.Keys.Where( a => a.GameObject.IsValid() );

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		// A trigger that was just switched off still hears of the visitor's other colliders. What only a tool gets hold of is no trigger.
		if ( IsProxy || !self.Active || !self.IsTrigger || StageActor.Of( other.GameObject ) is not { } actor ) return;
		Ready();
		Use();
		int count = inside.GetValueOrDefault( actor );
		inside[actor] = count + 1;
		if ( count == 0 ) Touched( actor );
	}

	void ITriggerListener.OnTriggerExit( Collider self, Collider other )
	{
		if ( !other.IsValid() || self is { IsTrigger: false } || other.GetComponentInParent<IStageActor>() is not { } actor || !inside.TryGetValue( actor, out int count ) ) return;
		if ( count > 1 ) inside[actor] = count - 1;
		else
		{
			inside.Remove( actor );
			Left( actor );
		}
	}

	protected override void OnDisabled() => inside.Clear();

	/// <summary>Someone came into the trigger.</summary>
	protected virtual void Touched( IStageActor who ) { }

	/// <summary>Someone went out of the trigger.</summary>
	protected virtual void Left( IStageActor who ) { }

	/// <summary>A player stands on it; told every step.</summary>
	protected virtual void Stood( IStageActor who ) { }

	internal void StoodOn( IStageActor who )
	{
		Ready();
		Use();
		Stood( who );
	}

	/// <summary>Another object of the stage sent a signal.</summary>
	public virtual void Signal( StageSignal signal ) { }

	/// <summary>What the object last told the others, for conditions that wait for several.</summary>
	public bool IsOn { get; protected set; }

	/// <summary>Sends the signals the designers connected to this object.</summary>
	protected void Fire( string list = "actions", bool opposite = false )
	{
		IsOn = !opposite;
		Use();
		var events = StageEvents.Get( Scene );
		for ( int i = 0, n = P.Count( list ); i < n; i++ )
		{
			var targets = P.Ids( $"{list}[{i}].objectIds" ).ToList();
			if ( targets.Count == 0 ) continue;
			var signal = P.Text( $"{list}[{i}].action" ) switch { "Off" => StageSignal.Off, "Finish" => StageSignal.Finish, _ => StageSignal.On };
			if ( opposite ) signal = signal == StageSignal.On ? StageSignal.Off : StageSignal.On;
			events.Send( targets, signal, P.Number( $"{list}[{i}].delayTime" ) );
		}
		events.Changed( Source );
	}

	/// <summary>A direction of the object in the world: the game's X is left, Y up, Z forward.</summary>
	protected Vector3 Direction( float x, float y, float z ) => WorldRotation * new Vector3( z, x, y );

	/// <summary>Shows or hides everything the object consists of, itself staying awake.</summary>
	protected void Show( bool visible )
	{
		Use();
		foreach ( var part in GetComponentsInChildren<Component>( true ).ToArray() )
			if ( part is ModelRenderer or Collider or ShapedModel or Light or HedgehogEffect or CueEmitter or StagePath { Kind: StagePathKind.Grind } ) part.Enabled = visible;
		if ( visible ) return;
		// A trigger that is switched off sends no word that its visitors left. Kept, they would count as still inside when it
		// comes back, and it would ignore them: an item box that returns couldn't be burst again.
		foreach ( var gimmick in GetComponentsInChildren<StageGimmick>( true ).ToArray() ) gimmick.inside.Clear();
	}

	/// <summary>Plays a sound of the game where the object is.</summary>
	protected void Sound( string cue ) => StageSounds.Play( GameObject, cue );

	/// <summary>Plays an effect of the game where the object is; the offset is in the game's axes and metres.</summary>
	protected void Effect( string name, float x = 0, float y = 0, float z = 0, float scale = 1 ) =>
		StageSounds.Effect( GameObject, name, new Vector3( z, x, y ) * M, scale );

	/// <summary>Metres to units.</summary>
	protected const float M = He2Space.Scale;
}

/// <summary>For objects that do nothing but appear when another one calls them.</summary>
[Title( "Appears on Signal" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "visibility" )]
public sealed class AppearGimmick : StageGimmick
{
	public override void Signal( StageSignal signal ) => Show( signal == StageSignal.On );
}

/// <summary>Carries signals between the objects of a stage, which know each other by id.</summary>
public sealed class StageEvents : GameObjectSystem<StageEvents>
{
	readonly Dictionary<Guid, StageObject> objects = new();
	readonly List<(float At, Guid Target, StageSignal Signal)> waiting = new();
	readonly List<EventConditionGimmick> conditions = new();
	int known = -1;

	public StageEvents( Scene scene ) : base( scene ) => Listen( Stage.StartFixedUpdate, 0, Deliver, "Stage events" );

	/// <summary>An object by its id, also one that is switched off.</summary>
	public StageObject Find( Guid id )
	{
		if ( objects.TryGetValue( id, out var hit ) && hit.IsValid() ) return hit;
		int count = Scene.Directory.ComponentCount;
		if ( known == count ) return null;
		known = count;
		objects.Clear();
		foreach ( var o in Scene.GetComponentsInChildren<StageObject>( true ) ) objects.TryAdd( o.ObjectId, o );
		return objects.GetValueOrDefault( id );
	}

	public void Send( IEnumerable<Guid> targets, StageSignal signal, float delay )
	{
		foreach ( var target in targets ) waiting.Add( (Time.Now + delay, target, signal) );
	}

	internal void Add( EventConditionGimmick condition ) => conditions.Add( condition );
	internal void Remove( EventConditionGimmick condition ) => conditions.Remove( condition );

	/// <summary>Tells the conditions that an object went on, off or broke.</summary>
	internal void Changed( StageObject source )
	{
		foreach ( var condition in conditions.ToArray() ) condition.Check( source );
	}

	void Deliver()
	{
		for ( int i = 0; i < waiting.Count; i++ )
		{
			var (at, id, signal) = waiting[i];
			if ( at > Time.Now ) continue;
			waiting.RemoveAt( i-- );
			if ( Find( id ) is not { } target ) continue;
			foreach ( var gimmick in target.GetComponents<StageGimmick>( true ).ToArray() ) gimmick.Hear( signal );
			StageCalls.Answer( Scene, target, signal );
		}
	}

	/// <summary>
	/// Undoes what has happened to the stage since a time, for a player who starts again at a checkpoint. Only stages that have
	/// checkpoints do that: on an island, and in White Space, everything stays as it is when somebody falls. False there.
	/// </summary>
	public bool Restart( float since )
	{
		if ( StageInfo.Of( Scene ) is not { } stage || stage.Code is ['w', _, 'r', ..] ) return false; // w1r03 and so on are the islands
		var all = Scene.GetComponentsInChildren<StageObject>( true ).ToList();
		if ( !all.Any( o => o.Class == "PointMarker" ) ) return false;
		waiting.Clear();
		foreach ( var used in all.Where( o => o.UsedAt > since ).ToArray() ) used.Restart();
		return true;
	}

	/// <summary>Switches a whole layer of the stage, by the name of its file.</summary>
	public void Layer( string name, bool on )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		foreach ( var stage in Scene.Children.Concat( Scene.Children.SelectMany( c => c.Children ) ).Where( c => c.Name == "Objects" ).ToArray() )
			foreach ( var layer in stage.Children.Where( c => string.Equals( c.Name, name, StringComparison.OrdinalIgnoreCase ) ).ToArray() ) layer.Enabled = on;
	}
}

/// <summary>
/// Sounds and motions of stage objects: the one place that connects them to the sound and animation parts of the mount. They
/// are taken from the game the object is from, or for something else, such as a player, from that of <c>from</c>.
/// </summary>
static class StageSounds
{
	/// <summary>Plays a cue of the game on an object. Nothing happens if the game doesn't have it.</summary>
	public static void Play( GameObject at, string cue, GameObject from = null )
	{
		if ( Application.IsHeadless || !at.IsValid() || StageInfo.GameOf( from ?? at ) is not { } mount ) return;
		// Things that disappear with the sound (rings) must not take it along.
		He2Audio.PlayAt( mount, Named( mount, cue ), at.WorldPosition );
	}

	/// <summary>The sounds of the player's own moves are called alike in both games, but for the hero they begin with.</summary>
	static string Named( He2Mount game, string cue ) => game.Game == He2Game.Frontiers && cue?.StartsWith( "sd_" ) == true ? "sn_" + cue[3..] : cue;

	/// <summary>Plays a cue that goes on, on the object itself; whoever starts it stops it. Null when there is none.</summary>
	public static CuePlayback Loop( GameObject at, string cue, float volume = 1 ) =>
		string.IsNullOrEmpty( cue ) || Application.IsHeadless || !at.IsValid() || StageInfo.GameOf( at ) is not { } mount ? null : He2Audio.PlayOn( mount, Named( mount, cue ), at, volume: volume );

	/// <summary>Plays an effect of the game at an object, in the object's own directions. It outlives the object.</summary>
	public static void Effect( GameObject at, string name, Vector3 offset = default, float scale = 1, GameObject from = null )
	{
		if ( string.IsNullOrEmpty( name ) || Application.IsHeadless || !at.IsValid() || StageInfo.GameOf( from ?? at ) is not { } mount ) return;
		He2Effects.Play( mount, null, name, new Transform( at.WorldPosition + at.WorldRotation * offset, at.WorldRotation, scale ) );
	}

	/// <summary>Plays a motion on an object's model; an empty name is the one called like the model. False when it has none.</summary>
	public static bool Animate( GameObject at, string motion = "", bool loop = false, bool back = false ) =>
		!Application.IsHeadless && at.IsValid() && ObjectMotion.Play( at, motion, loop, back );
}
