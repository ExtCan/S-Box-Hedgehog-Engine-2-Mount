using System;

namespace HedgehogEngine2;

/// <summary>
/// The tool a player builds stages with: rails, camera triggers and level portals. The sandbox gives anything a mount tags as
/// a weapon into the player's hands, so it sits in the hotbar like the sandbox's own tools. What each kind of thing needs is
/// in a <see cref="BuilderTool"/>; this shares out the keys and shows what they do.
/// </summary>
[Title( "Stage Builder" ), Group( "Hedgehog Engine 2 Building" ), Icon( "construction" )]
public sealed class StageBuilder : BaseCombatWeapon, IFromGame
{
	/// <summary>The game whose rails and gates it builds with: its mount's ident.</summary>
	[Property] public string Game { get; set; }

	/// <summary>What lies there while nobody holds it.</summary>
	[Property] public GameObject Shown { get; set; }

	BuilderTool[] tools;
	int chosen;

	internal BuilderTool Tool => (tools ??= [new RailTool( this ), new CameraTool( this ), new PortalTool( this )])[chosen];
	BuilderTool Next => tools[(chosen + 1) % tools.Length];

	public StageBuilder() => UsesAmmo = false;

	protected override void OnControl()
	{
		// While a menu is open the clicks are for the menu.
		if ( Mouse.Active ) return;
		var tool = Tool;
		if ( tool.Step() || !Input.Pressed( "Reload" ) ) return;
		tool.Cancel();
		chosen = (chosen + 1) % tools.Length;
	}

	/// <summary>
	/// How far the wheel was turned, up is more. The sandbox changes weapons with it, so it has to be told that it was used. On
	/// a controller the buttons for the next and the last weapon do the same.
	/// </summary>
	internal float TakeWheel()
	{
		float turned = Input.MouseWheel.y;
		if ( turned == 0 ) turned = (Input.Pressed( "SlotPrev" ) ? 1 : 0) - (Input.Pressed( "SlotNext" ) ? 1 : 0);
		Input.MouseWheel = default;
		Input.ReleaseAction( "SlotNext" );
		Input.ReleaseAction( "SlotPrev" );
		return MathF.Sign( turned );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Shown.IsValid() ) Shown.Enabled = !IsHeld;
	}

	// Before anybody holds it: the hotbar asks for the picture at once.
	protected override void OnAwake()
	{
		base.OnAwake();
		if ( !Application.IsHeadless ) DisplayIcon ??= Picture();
	}

	static Texture picture;

	/// <summary>The picture in the hotbar: a bent rail with its points. Drawn here, the games have none for such a tool.</summary>
	static Texture Picture()
	{
		if ( picture is not null ) return picture;
		const int size = 128, steps = 40;
		Vector2 from = new( 16, 104 ), bend = new( 30, 36 ), to = new( 112, 28 );
		var line = Enumerable.Range( 0, steps + 1 ).Select( i => (float)i / steps ).Select( t => from * (1 - t) * (1 - t) + bend * 2 * t * (1 - t) + to * t * t ).ToArray();
		Vector2[] points = [line[0], line[steps / 2], line[steps]];
		var data = new byte[size * size * 4];
		for ( int i = 0; i < size * size; i++ )
		{
			var at = new Vector2( i % size + 0.5f, i / size + 0.5f );
			// Two thin lines beside each other, and a dot on every point.
			float edge = MathF.Min( MathF.Abs( line.Min( p => p.Distance( at ) ) - 7 ) - 2.5f, points.Min( p => p.Distance( at ) ) - 11 );
			(data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = (255, 255, 255, (byte)(255 * (0.5f - edge).Clamp( 0, 1 )));
		}
		return picture = Texture.Create( size, size ).WithName( "he2/stage_builder" ).WithData( data ).Finish();
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		tools?[chosen].Cancel();
	}

	protected override void OnDisabled()
	{
		tools?[chosen].Cancel();
		base.OnDisabled();
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( Mouse.Active ) return;
		var hints = Tool.Hints.ToList();
		if ( hints.All( h => h.Action != "Reload" ) ) hints.Add( ("Reload", $"Next tool: {Next.Title}") );
		BuilderHints.Draw( painter, crosshair, Tool.Title, Tool.Note, hints );
	}

	/// <summary>
	/// Where he points. Someone who plays a character of the game is seen from behind by the game's camera: then it is the
	/// middle of the picture, and it begins beside him, so that what is ahead is ahead of him. The picture is in the camera's
	/// view; the camera object itself stays where the player's own camera is.
	/// </summary>
	public override Ray AimRay
	{
		get
		{
			if ( !Owner.IsValid() || !Owner.GetComponent<PlayableCharacter>().IsValid() || Scene.Camera is not { } camera ) return base.AimRay;
			var (from, way) = (camera.View.Position, camera.View.Rotation.Forward);
			return new Ray( from + way * MathF.Max( 0, Vector3.Dot( Owner.WorldPosition - from, way ) ), way );
		}
	}

	// ---- What the player of this machine has in hand ----

	static (float Time, bool Any, bool Builder) seen;

	static (float Time, bool Any, bool Builder) Look( Scene scene )
	{
		if ( seen.Time == Time.Now ) return seen;
		var me = scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		var held = me.IsValid() ? me.GetComponent<BaseInventoryComponent>()?.ActiveItem : null;
		return seen = (Time.Now, held.IsValid() && !me.GetComponent<PlayableCharacter>().IsValid(), held is StageBuilder && held.IsValid());
	}

	/// <summary>
	/// True while an ordinary player holds anything. Characters of the games run into whatever a line in the world can hit, so
	/// for them the handles of built things aren't there.
	/// </summary>
	internal static bool ToolsOut( Scene scene ) => Look( scene ).Any;

	/// <summary>True while the player holds the builder.</summary>
	internal static bool InHand( Scene scene ) => Look( scene ).Builder;
}

/// <summary>One kind of thing the <see cref="StageBuilder"/> makes.</summary>
abstract class BuilderTool( StageBuilder builder )
{
	protected const float M = He2Space.Scale;

	/// <summary>Radius of a point one can take hold of.</summary>
	public const float HandleSize = 0.2f * M;

	/// <summary>How far away one can build.</summary>
	const float Reach = 150 * M;

	protected static readonly Color Bright = new( 1, 0.8f, 0.25f ), Calm = new( 0.45f, 0.85f, 1 ), Chosen = new( 1, 0.45f, 0.12f );

	protected StageBuilder Builder => builder;
	protected Scene Scene => builder.Scene;
	protected DebugOverlaySystem Draw => builder.DebugOverlay;

	public abstract string Title { get; }

	/// <summary>What it is about to do, in a line.</summary>
	public virtual string Note => "";

	/// <summary>What the keys do right now: the game's name of the key, and the words.</summary>
	public abstract IEnumerable<(string Action, string Text)> Hints { get; }

	/// <summary>One frame in the player's hands. True if the key that changes the tool has something else to do.</summary>
	public abstract bool Step();

	/// <summary>Leaves whatever isn't finished.</summary>
	public virtual void Cancel() { }

	// ---- Pointing at something ----

	/// <summary>Height above the ground, and distance ahead for what is put into the air. Both are changed with the wheel.</summary>
	protected float Lift = 0.5f * M, Far = 6 * M;

	/// <summary>Whether he points at nothing, or wants it in the air although there is something behind.</summary>
	protected bool InAir { get; private set; }

	protected SceneTraceResult Pointed()
	{
		var way = Scene.Trace.Ray( Builder.AimRay, Reach ).WithoutTags( "noclip", "trigger" );
		if ( Builder.Owner.IsValid() ) way = way.IgnoreGameObjectHierarchy( Builder.Owner.GameObject );
		return way.Run();
	}

	/// <summary>Where the next point goes. Also turns the wheel.</summary>
	protected Vector3 Spot( bool wheel = true )
	{
		var hit = Pointed();
		InAir = !hit.Hit || Input.Down( "Walk" );
		float turned = wheel ? Builder.TakeWheel() : 0;
		if ( InAir )
		{
			Far = (Far + turned * 0.5f * M).Clamp( M, Reach );
			return Builder.AimRay.Project( Far );
		}
		Lift = (Lift + turned * 0.25f * M).Clamp( 0, 60 * M );
		return hit.EndPosition + hit.Normal * Lift;
	}

	protected string SpotText => InAir ? $"In the air, {Far / M:0.0} m ahead" : $"{Lift / M:0.00} m above the ground";
	protected string WheelText => InAir ? "Nearer / farther" : "Lower / higher";

	/// <summary>The handle he points at, of all things of one kind: the thing and which of its handles.</summary>
	protected (T Thing, int Index)? Aimed<T>() where T : BuiltThing
	{
		var ray = Builder.AimRay;
		(T, int)? found = null;
		float best = 1;
		foreach ( var thing in Scene.GetAllComponents<T>() )
		{
			var handles = thing.Handles;
			for ( int i = 0; i < handles.Count; i++ )
			{
				var way = handles[i] - ray.Position;
				float along = Vector3.Dot( way, ray.Forward );
				// Not one he stands in: a fixed camera is put where he stands, and would be pointed at wherever he looks.
				if ( along < M || along > Reach ) continue;
				// Far away it is enough to point roughly at it.
				float off = (way - ray.Forward * along).Length / MathF.Max( HandleSize * 1.3f, along * 0.02f );
				if ( off < best ) (best, found) = (off, (thing, i));
			}
		}
		return found;
	}

	protected void Handle( Vector3 at, Color color, float size = 1 ) => Draw.Sphere( new Sphere( at, HandleSize * size ), color, overlay: true );

	/// <summary>Which way the player looks, level.</summary>
	protected Rotation Facing => Rotation.FromYaw( Rotation.LookAt( Builder.AimRay.Forward ).Yaw() );

	/// <summary>Other people's things stay as they are: this machine may only change its own.</summary>
	protected static bool Mine( BuiltThing thing ) => thing.IsValid() && !thing.IsProxy;
}
