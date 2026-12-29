using System;

namespace HedgehogEngine2;

/// <summary>
/// Something a player made with the <see cref="StageBuilder"/>. It keeps only its settings; what is seen and touched is made
/// from them again whenever they change and after a save was loaded, so nothing of the game ends up in a save.
/// </summary>
public abstract class BuiltThing : Component, IFromGame
{
	/// <summary>The game its models are from: its mount's ident.</summary>
	[Property, Sync] public string Game { get; set; }

	protected He2Mount Mount => He2Mount.Find( Game );

	/// <summary>Everything that is made from the settings hangs on this object, which is never saved.</summary>
	protected GameObject Parts { get; private set; }

	/// <summary>Tag of the balls the sandbox's own tools can hit. Nothing in the sandbox bumps into it.</summary>
	const string HandleTag = "noclip";

	readonly List<SphereCollider> handles = new();
	int builtFrom;

	/// <summary>A number that changes with every setting that changes how it is built.</summary>
	protected abstract int Settings { get; }

	/// <summary>Makes what there is to see and to touch, on <see cref="Parts"/>.</summary>
	protected abstract void Build();

	/// <summary>Points in the world the builder can take hold of.</summary>
	public abstract IReadOnlyList<Vector3> Handles { get; }

	protected override void OnUpdate()
	{
		// The place counts as well: things can be moved by hand or put somewhere else by a duplicator.
		int now = HashCode.Combine( Settings, Game, WorldTransform );
		if ( !Parts.IsValid() || now != builtFrom )
		{
			builtFrom = now;
			Clear();
			Parts = new GameObject( GameObject, true, "Parts" );
			Parts.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			Build();
			MakeHandles();
		}
		bool wanted = StageBuilder.ToolsOut( Scene );
		foreach ( var ball in handles )
			if ( ball.IsValid() ) ball.Enabled = wanted;
	}

	protected override void OnDisabled() => Clear();

	void Clear()
	{
		handles.Clear();
		if ( Parts.IsValid() ) Parts.Destroy();
		Parts = null;
	}

	/// <summary>
	/// A rail or a camera's space has nothing solid, so the sandbox's remover and its other tools would pass through. While
	/// somebody has a tool in hand there is a ball at each handle; for everybody else there is nothing.
	/// </summary>
	void MakeHandles()
	{
		if ( !WantsHandles ) return;
		foreach ( var at in Handles )
		{
			var ball = new GameObject( Parts, true, "Handle" );
			ball.WorldPosition = at;
			ball.Tags.Add( HandleTag );
			var round = ball.AddComponent<SphereCollider>( false );
			round.Radius = BuilderTool.HandleSize;
			handles.Add( round );
		}
	}

	/// <summary>False for something that is solid itself.</summary>
	protected virtual bool WantsHandles => true;

	/// <summary>A model of the game by its name, wherever in the game it is. Null when the game has none.</summary>
	protected static string ModelPath( He2Mount mount, params string[] names )
	{
		foreach ( var name in names )
			if ( mount?.Library?.FindAll( name + ".model" ) is { Count: > 0 } found ) return mount.Asset( MountPaths.Of( found[0], ".vmdl" ) );
		return null;
	}

	/// <summary>Reads a model without holding up the game. Null when it isn't there.</summary>
	protected static async Task<Model> Read( He2Mount mount, string path )
	{
		if ( path is null || mount?.GetByPath( path ) is not { } loader ) return null;
		var model = await loader.GetOrCreate() as Model;
		await GameTask.MainThread();
		return model;
	}

	// ---- Placing, as the sandbox does it ----

	/// <summary>
	/// Makes a new thing the way the sandbox treats what players spawn: it can be removed, belongs to who made it and goes
	/// away again with the undo key. In a game without those it is simply there.
	/// </summary>
	internal static T Place<T>( StageBuilder builder, string title, Transform at, Action<T> set ) where T : BuiltThing, new()
	{
		var go = new GameObject( false, title );
		go.WorldTransform = at;
		go.Tags.Add( "removable" );
		var made = go.AddComponent<T>();
		made.Game = builder.Game;
		set( made );
		go.NetworkMode = NetworkMode.Object;
		go.Enabled = true;
		var owner = builder.Network.Owner ?? Connection.Local;
		Sandboxed( () => Sandbox.Game.TypeLibrary.GetType( "Ownable" )?.Methods.FirstOrDefault( m => m.IsStatic && m.Name == "Set" )?.Invoke( null, [go, owner] ) );
		go.NetworkSpawn();
		Sandboxed( () => AddUndo( go, title, builder.Owner ) );
		return made;
	}

	/// <summary>
	/// The sandbox's own undo list. This mount is compiled without the sandbox and can only ask for its classes by name; when
	/// they are called something else one day, or it is another game, there is no undo and nothing worse.
	/// </summary>
	static void AddUndo( GameObject go, string title, PlayerController who )
	{
		var types = Sandbox.Game.TypeLibrary;
		if ( !who.IsValid() || who.Components.GetAll().FirstOrDefault( c => types.GetType( c.GetType() )?.Name == "Player" ) is not { } player ) return;
		if ( types.GetType( player.GetType() ).GetProperty( "Undo" )?.GetValue( player ) is not { } stack ) return;
		if ( types.GetType( stack.GetType() )?.GetMethod( "Create" )?.InvokeWithReturn<object>( stack, [] ) is not { } entry ) return;
		var kind = types.GetType( entry.GetType() );
		kind.GetProperty( "Name" )?.SetValue( entry, "#undo.spawn" );
		kind.GetProperty( "NameTokens" )?.SetValue( entry, new Dictionary<string, string> { ["name"] = title } );
		kind.Methods.FirstOrDefault( m => m.Name == "Add" && m.Parameters.Length == 1 && m.Parameters[0].ParameterType == typeof( GameObject ) )?.Invoke( entry, [go] );
	}

	static void Sandboxed( Action ask )
	{
		try { ask(); }
		catch ( Exception e ) { Log.Info( $"Stage Builder: the game doesn't take part ({e.Message})" ); }
	}
}
