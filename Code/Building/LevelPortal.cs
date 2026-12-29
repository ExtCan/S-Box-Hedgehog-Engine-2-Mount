using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>A stage a portal can lead to.</summary>
/// <param name="Path">Its map.</param>
/// <param name="Title">What the game calls it.</param>
sealed record PortalStage( string Path, string Title, string Game, string Code );

/// <summary>
/// A gate that takes whoever goes through it to another stage. It looks like the gates in the game's hub: that of a
/// challenge, of a hard one or of a boss, and the portal of Cyber Space for the stages of Sonic Frontiers.
/// </summary>
[Title( "Level Portal" ), Group( "Hedgehog Engine 2 Building" ), Icon( "door_front" )]
public sealed class LevelPortal : BuiltThing
{
	const float M = He2Space.Scale;

	/// <summary>Seconds between going in and the change of the map: enough to see and hear that it worked. Ours.</summary>
	const float Leave = 0.5f;

	/// <summary>Metres before and behind its middle that count as in it.</summary>
	const float Deep = 0.6f;

	/// <summary>The stage it leads to: its name in the game, or its code such as w03a10.</summary>
	[Property, ClientEditable, Sync, Title( "Stage" )] public string Stage { get; set; } = "";

	/// <summary>Size of the gate.</summary>
	[Property, ClientEditable, Sync, Range( 0.3f, 3 ), Title( "Size" )] public float Size { get; set; } = 1;

	protected override int Settings => HashCode.Combine( Stage, Size );

	public override IReadOnlyList<Vector3> Handles => [WorldPosition + WorldRotation.Up * M];

	/// <summary>Where it leads, or null when no mounted game has such a stage.</summary>
	internal PortalStage Target => Stages().FirstOrDefault( s => s.Title.Equals( Stage?.Trim(), StringComparison.OrdinalIgnoreCase ) || s.Code.Equals( Stage?.Trim(), StringComparison.OrdinalIgnoreCase ) );

	static List<PortalStage> stages;

	/// <summary>Every stage of the mounted games. They are the maps the games' mounts list.</summary>
	internal static IReadOnlyList<PortalStage> Stages()
	{
		if ( stages is { Count: > 0 } ) return stages;
		return stages = new[] { "shadowgenerations", "sonicfrontiers" }.Select( He2Mount.Find ).Where( m => m is not null )
			.SelectMany( m => m.GetAll( Sandbox.Mounting.ResourceType.Scene ).OfType<He2StageLoader>()
				.Select( l => new PortalStage( l.Path, l.Title, m.Ident, System.IO.Path.GetFileNameWithoutExtension( l.Path ) ) ) ).ToList();
	}

	/// <summary>For when a game is switched on or off.</summary>
	internal static void Forget() => stages = null;

	/// <summary>The gate the game would have for a stage: the names of its models.</summary>
	static string[] Gate( PortalStage to ) => to switch
	{
		{ Game: "sonicfrontiers" } => ["cmncyb_obj_portalgate1", "cmncyb_obj_portalgate2", "cmncyb_obj_portalgate3", "cmncyb_obj_portalgate4"],
		{ Code: [_, _, _, 'b', ..] } => ["w09_obj_bossgate"],
		{ Code: [_, _, _, 'h', ..] } => ["w09_obj_challengeactgate_eclipse"],
		// The entrance of an act in the White Space is a round floor 41 m wide with scenery on it, nothing to put up elsewhere.
		_ => ["w09_obj_challengeactgate"],
	};

	/// <summary>Width and height of these gates in metres, for the preview; measured from the models.</summary>
	internal static (float Wide, float High) Room( PortalStage to ) => to switch
	{
		{ Game: "sonicfrontiers" } => (3.6f, 3.8f),
		{ Code: [_, _, _, 'b', ..] } => (13, 11.2f),
		{ Code: [_, _, _, 'h', ..] } => (5.3f, 5.3f),
		_ => (3.1f, 4.8f),
	};

	/// <summary>What the gate's own effect is called, or null.</summary>
	static string Glow( PortalStage to ) => to switch
	{
		{ Game: "sonicfrontiers" } => "ef_ob_portalgate_def01",
		{ Code: [_, _, _, 'c' or 'h', ..] } => "ef_w09_ob_challengeactgate01",
		_ => null,
	};

	protected override void Build()
	{
		var to = Target;
		var title = new GameObject( Parts, true, "Title" );
		var sign = title.AddComponent<TextRenderer>();
		sign.Billboard = TextRenderer.BillboardMode.YOnly;
		sign.TextScope = new TextRendering.Scope( to?.Title ?? (string.IsNullOrEmpty( Stage ) ? "No stage chosen" : $"{Stage}: no such stage"), Color.White, 64, weight: 700 ) { Outline = new() { Enabled = true, Color = Color.Black, Size = 8 } };
		sign.Scale = 0.35f;
		title.LocalPosition = Vector3.Up * 4.2f * M * Size;
		if ( to is not null ) _ = Show( to, Parts, title );
	}

	async Task Show( PortalStage to, GameObject parts, GameObject title )
	{
		// The gates of one game are in its own files, whichever game the builder was from.
		if ( He2Mount.Find( to.Game ) is not { } mount ) return;
		float top = 0;
		foreach ( var name in Gate( to ) )
		{
			var path = ModelPath( mount, name );
			if ( await Read( mount, path ) is not { } model || !parts.IsValid() ) continue;
			var part = new GameObject( parts, true, name );
			part.LocalScale = Size;
			part.AddComponent<ModelRenderer>().Model = model;
			top = MathF.Max( top, model.RenderBounds.Maxs.z * Size );
			opening = new( MathF.Max( model.RenderBounds.Size.y / 2 / M - 0.2f, 1 ), model.RenderBounds.Maxs.z / M );
		}
		if ( !title.IsValid() || !parts.IsValid() ) return;
		if ( top > 0 ) title.LocalPosition = Vector3.Up * (top + 0.4f * M);
		if ( Glow( to ) is { } glow && He2Effects.Exists( mount, null, glow ) ) He2Effects.PlayOn( parts, mount, null, glow );
	}

	// ---- Going through ----

	/// <summary>Half the width of the gate and its height at size 1, in metres. Its model says so once it is there.</summary>
	Vector2 opening = new( 1.5f, 4 );

	/// <summary>Where the player was in the last picture, seen from the gate, in metres at size 1.</summary>
	Vector3? before;

	Transform place;
	TimeUntil? leaves;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Target is not { } to ) return;
		if ( leaves is { } at )
		{
			BuilderHints.Announce( Scene.Camera, to.Title, at.Fraction );
			if ( !at ) return;
			leaves = null;
			Open( to.Path );
			return;
		}
		var me = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		// Whoever stands in a gate that was just put up, or is being moved, has to come in from outside first.
		if ( !me.IsValid() || place != WorldTransform ) { (before, place) = (null, WorldTransform); return; }
		var now = WorldTransform.PointToLocal( me.WorldPosition ) / (M * Size);
		var last = before;
		before = now;
		if ( last is not { } from || !Enters( from, now ) ) return;
		leaves = Leave;
		if ( He2Mount.Find( to.Game ) is not { } mount ) return;
		bool frontiers = to.Game == "sonicfrontiers";
		He2Audio.PlayAt( mount, frontiers ? "obj_portalgate_out01" : "obj_ws_gate_entrance", WorldPosition );
		if ( frontiers ) He2Effects.PlayOn( GameObject, mount, null, "ef_ob_portalgate_absorption01" );
	}

	/// <summary>True for a step that leads into the gate. The fast ones are before it in one picture and behind it in the next.</summary>
	bool Enters( Vector3 from, Vector3 to )
	{
		// Put somewhere else, not walked.
		if ( from.Distance( to ) > 12 ) return false;
		bool Within( Vector3 at ) => MathF.Abs( at.y ) < opening.x && at.z > -1 && at.z < opening.y;
		if ( MathF.Abs( to.x ) < Deep && Within( to ) ) return MathF.Abs( from.x ) >= Deep || !Within( from );
		return from.x * to.x < 0 && Within( Vector3.Lerp( from, to, from.x / (from.x - to.x) ) );
	}

	/// <summary>Only the host can open another map, and everybody comes along.</summary>
	[Rpc.Host]
	void Open( string path )
	{
		if ( Stages().All( s => s.Path != path ) ) return;
		Depart();
		_ = Go( path );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Depart() => BuiltSystem.Remember( Scene );

	/// <summary>The call the sandbox's own map list makes. This gate is gone by the time it is done.</summary>
	static async Task Go( string path )
	{
		if ( !await Sandbox.Game.ChangeSceneAsync( path ) ) Log.Warning( $"Level Portal: {path} didn't open" );
	}
}
