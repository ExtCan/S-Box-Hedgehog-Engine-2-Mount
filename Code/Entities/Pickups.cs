using System;
using System.Text.Json.Serialization;

namespace HedgehogEngine2;

/// <summary>Rings, keys, clocks and other things that go to whoever touches them.</summary>
[Title( "Pickup" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "paid" )]
public sealed class PickupGimmick : StageGimmick
{
	[Property] public StageItem Item { get; set; }
	[Property, ClientEditable, Title( "Worth" ), Range( 1, 100 ), Step( 1 )] public int Amount { get; set; } = 1;
	[Property] public string Cue { get; set; }

	/// <summary>The effect when it is taken, for things that have one of their own.</summary>
	[Property] public string Effects { get; set; }

	/// <summary>Degrees per second the thing turns.</summary>
	[Property] public float Spin { get; set; }

	bool taken;
	GameObject picture;
	Rotation home;
	Rigidbody body;

	protected override void Begin()
	{
		// Only the picture turns. An object that is just a picture turns itself.
		picture = GameObject.Children.FirstOrDefault( c => c.GetComponent<ModelRenderer>( true ).IsValid() ) ?? GameObject;
		home = picture.LocalRotation;
		body = GetComponent<Rigidbody>();
		// Some wait for a signal before they show.
		if ( P.Is( "visibility", "Invisible" ) || P.Flag( "isHideUntilEvent" ) || P.Flag( "eventDriven" ) || P.Flag( "cyloopDriven" ) || P.Is( "EventType", "EVENT_VISIBLE" ) ) Hide();
	}

	void Hide()
	{
		taken = true;
		Show( false );
	}

	protected override void Touched( IStageActor who )
	{
		if ( taken || !who.Collects ) return;
		Hide();
		who.Collect( Item, Amount );
		StageSounds.Play( GameObject, Cue );
		if ( Effects is not null ) Effect( Effects );
		// A character of the game sparkles himself.
		if ( Item == StageItem.Ring && who is not PlayableCharacter ) Effect( "ef_ob_ring_get01", y: ObjectLooks.RingHeight );
		Fire();
	}

	public override void Signal( StageSignal signal )
	{
		if ( signal != StageSignal.On ) Hide();
		else
		{
			taken = false;
			Show( true );
		}
	}

	protected override void OnUpdate()
	{
		// Not while somebody carries it.
		if ( Spin != 0 && !taken && picture.IsValid() && body is not { MotionEnabled: true } ) picture.LocalRotation = home * Rotation.FromYaw( Time.Now * Spin % 360 );
	}
}

/// <summary>What an item box gives.</summary>
public enum BoxContents { [Title( "10 Rings" )] Rings10, [Title( "20 Rings" )] Rings20, [Title( "Chaos Control Gauge" )] Gauge }

/// <summary>Item boxes and balloons: burst when touched, give what is inside and lift whoever did it.</summary>
[Title( "Item Box" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "redeem" )]
public sealed class BurstGimmick : StageGimmick, IHomingTarget
{
	[Property, Hide, JsonIgnore] public bool IsBox => P.Has( "item" );

	[Property, JsonIgnore, ClientEditable, Title( "Contents" ), ShowIf( nameof( IsBox ), true )]
	public BoxContents Contents
	{
		get => P.Text( "item" ) switch { "Ring_10" => BoxContents.Rings10, "Ring_20" => BoxContents.Rings20, _ => BoxContents.Gauge };
		set
		{
			if ( !IsBox || value == Contents ) return;
			Change( "item", value switch { BoxContents.Rings10 => "Ring_10", BoxContents.Rings20 => "Ring_20", _ => "LightGaugeMax" } );
			ShowContents();
		}
	}
	/// <summary>How fast whoever bursts it is thrown up.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Bounce Up (m/s)" ), Range( 0, 60 ), Step( 1 )]
	public float Up { get => P.Number( "upSpeed" ); set => Change( "upSpeed", value ); }
	/// <summary>How fast they go on at the most.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Bounce Ahead (m/s)" ), Range( 0, 60 ), Step( 1 )]
	public float Ahead { get => P.Number( "speedMax" ); set => Change( "speedMax", value ); }
	/// <summary>How long the player can't steer after it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Control Lock (s)" ), Range( 0, 5 ), Step( 0.05f )]
	public float ControlLock { get => P.Number( "outOfControlTime" ); set => Change( "outOfControlTime", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Comes Back" )]
	public bool ComesBack
	{
		get => P.Number( "respawnTime", -1 ) >= 0 && (!IsBox || P.Flag( "isRespawn" ));
		set
		{
			if ( IsBox ) Change( "isRespawn", value );
			if ( value != P.Number( "respawnTime", -1 ) >= 0 && (value || !IsBox) ) Change( "respawnTime", value ? 5 : -1 );
		}
	}
	[Property, JsonIgnore, ClientEditable, Title( "Comes Back After (s)" ), Range( 0, 60 ), Step( 0.5f ), ShowIf( nameof( ComesBack ), true )]
	public float BackAfter { get => P.Number( "respawnTime" ); set => Change( "respawnTime", value ); }

	/// <summary>Puts the picture of what is in it into the box.</summary>
	async void ShowContents()
	{
		var picture = GameObject.Children.FirstOrDefault( c => c.Name == "Item" )?.GetComponent<ModelRenderer>( true );
		if ( !picture.IsValid() || picture.Model is not { } now || Mount is not { } mount ) return;
		var name = Contents switch { BoxContents.Rings10 => "panelring10", BoxContents.Rings20 => "panelring20", _ => "panellightg" };
		var path = System.Text.RegularExpressions.Regex.Replace( now.ResourcePath, "panel(ring10|ring20|lightg)", name );
		if ( mount.GetByPath( path ) is not { } loader || await loader.GetOrCreate() is not Model model ) return;
		await GameTask.MainThread();
		if ( picture.IsValid() ) picture.Model = model;
	}

	bool gone;
	float backAt;

	Vector3 IHomingTarget.HomingPoint => WorldPosition + Direction( 0, P.Has( "item" ) ? 0.5f : 0, 0 ) * M;
	// Boxes always; balloons only when their setting says so.
	bool IHomingTarget.CanBeTargeted => Active && !gone && (P.Has( "item" ) || P.Flag( "isHorming" ));
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	protected override void Begin()
	{
		if ( P.Flag( "isHideUntilEvent" ) ) Set( false );
	}

	void Set( bool there )
	{
		gone = !there;
		Show( there );
	}

	protected override void Touched( IStageActor who )
	{
		if ( gone ) return;
		var item = P.Text( "item" );
		if ( item.StartsWith( "Ring_" ) && int.TryParse( item[5..], out int rings ) ) who.Collect( StageItem.Ring, rings );
		else if ( item.StartsWith( "Light" ) || item == "" ) who.GameObject.GetComponent<PlayableCharacter>()?.AddChaos( float.MaxValue );
		bool box = P.Has( "item" );
		var before = who.Velocity;
		// Who runs into a box runs on. It throws up only somebody who comes from the air.
		if ( !box || !OnFoot( who ) ) who.Launch( new StageLaunch
		{
			Velocity = before.WithZ( 0 ).ClampLength( P.Number( "speedMin" ) * M, MathF.Max( P.Number( "speedMax" ), 0.01f ) * M ) + Vector3.Up * P.Number( "upSpeed" ) * M,
			NoControl = P.Number( "outOfControlTime" ),
			KeepTime = P.Number( "keepVelocityTime" ),
		} );
		StageSounds.Play( GameObject, box ? "obj_itembox" : "obj_balloon" );
		Effect( box ? "ef_ob_itembox01_break01" : P.Text( "balloonColor" ) switch
		{
			"COLOR_RED" => "ef_ob_balloonR_break02", "COLOR_BLUE" => "ef_ob_balloonB_break02", "COLOR_YELLOW" => "ef_ob_balloonY_break02", "COLOR_GREEN" => "ef_ob_balloonG_break02", _ => "ef_ob_balloon02_break01",
		} );
		Set( false );
		float wait = P.Number( "respawnTime", -1 );
		backAt = wait >= 0 && (!box || P.Flag( "isRespawn" )) ? Time.Now + wait : float.PositiveInfinity;
		Fire();
	}

	static bool OnFoot( IStageActor who ) => who is PlayableCharacter him ? him.Motion is { Grounded: true } : who.GameObject.GetComponent<PlayerController>() is { IsOnGround: true };

	public override void Signal( StageSignal signal ) => Set( signal == StageSignal.On );

	protected override void OnFixedUpdate()
	{
		if ( gone && backAt > 0 && Time.Now >= backAt ) Set( true );
	}
}

/// <summary>Rings that fly out of someone who was hit.</summary>
static class StageRings
{
	/// <param name="game">Whose rings they are.</param>
	public static void Scatter( Scene scene, He2Mount game, Vector3 from, int count )
	{
		var renderers = new List<ModelRenderer>();
		for ( int i = 0; i < count; i++ )
		{
			var go = new GameObject( scene, true, "Dropped Ring" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldPosition = from;
			renderers.Add( go.AddComponent<ModelRenderer>() );
			renderers[i].Enabled = false;
			var ball = go.AddComponent<SphereCollider>();
			ball.Radius = 0.3f * He2Space.Scale;
			go.Tags.Add( "debris" );
			go.AddComponent<StageDebris>().Life = 4;
			go.AddComponent<DroppedRing>().Game = game?.Ident;
			var body = go.AddComponent<Rigidbody>();
			body.Velocity = (Rotation.FromYaw( 360f * i / count ).Forward * 5 + Vector3.Up * 8) * He2Space.Scale;
		}
		_ = Show( game, renderers );
	}

	/// <summary>Without waiting in place: this may run while something else loads.</summary>
	static async Task Show( He2Mount game, List<ModelRenderer> renderers )
	{
		// The archive with what every stage uses has another name in Sonic Frontiers.
		if ( (game?.Library.Get( "ObjectCommon" ) ?? game?.Library.Get( "CommonObject" ))?.Find( "cmn_obj_ring", "model" ) is not { } ring ) return;
		if ( await He2Mount.Load( game.GetByPath( game.Asset( MountPaths.Of( ring, ".vmdl" ) ) ) ) is not Model model ) return;
		foreach ( var renderer in renderers.Where( r => r.IsValid() ) ) (renderer.Model, renderer.Enabled) = (model, true);
	}
}

/// <summary>A ring that flew out of someone who was hit. For as long as it lasts, a player can have it back.</summary>
[Title( "Dropped Ring" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "paid" )]
public sealed class DroppedRing : Component, IFromGame
{
	/// <summary>Whose ring it is.</summary>
	[Property] public string Game { get; set; }

	// Seconds before it can be taken, so whoever just lost it doesn't have it back at once. An estimate: the game's own delay
	// is in no file.
	const float Wait = 0.8f;
	TimeSince age;

	protected override void OnEnabled() => age = 0;

	protected override void OnFixedUpdate()
	{
		if ( age < Wait ) return;
		// Looked for by distance: the ring's own collider is debris, which players pass through.
		float reach = StageRules.Of( GameObject ).RingReach;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( player.IsProxy ) continue;
			var beside = player.WorldPosition + Vector3.Up * (WorldPosition.z - player.WorldPosition.z).Clamp( 0, player.CurrentHeight );
			if ( beside.Distance( WorldPosition ) > reach || StageActor.Of( player.GameObject ) is not { } who ) continue;
			who.Collect( StageItem.Ring, 1 );
			StageSounds.Play( GameObject, "obj_ring" );
			if ( who is not PlayableCharacter ) StageSounds.Effect( GameObject, "ef_ob_ring_get01" );
			GameObject.Destroy();
			return;
		}
	}
}

/// <summary>A loose piece that disappears after a while. Stage objects ignore it.</summary>
[Title( "Stage Debris" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "scatter_plot" )]
public sealed class StageDebris : Component
{
	[Property] public float Life { get; set; } = 1;
	TimeSince age;

	protected override void OnEnabled() => age = 0;

	protected override void OnFixedUpdate()
	{
		if ( age > Life ) GameObject.Destroy();
	}
}
