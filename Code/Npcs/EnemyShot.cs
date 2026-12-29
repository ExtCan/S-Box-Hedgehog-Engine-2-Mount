using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// The side of a model or an effect that flies ahead. Everything that walks looks along z, and so do some of the shots;
/// most missiles and tracers were made lying along x, and the game's code turns each to suit.
/// </summary>
enum Nose { Z, X, MinusX, Y }

static class NoseTurn
{
	/// <summary>Turns that side to the front.</summary>
	public static Rotation Ahead( this Nose nose ) => nose switch
	{
		Nose.X => Rotation.FromYaw( -90 ),
		Nose.MinusX => Rotation.FromYaw( 90 ),
		Nose.Y => Rotation.FromPitch( 90 ),
		_ => Rotation.Identity,
	};
}

/// <summary>What a bullet, rocket or ray of an enemy is like. Metres, seconds and degrees, as in the game's files.</summary>
sealed record ShotKind
{
	/// <summary>Name in the game's table of attacks.</summary>
	public string Attack { get; init; } = "zako_enemy_attack";
	public float Speed { get; init; } = 10;
	/// <summary>Speed it grows to, if it isn't the same all the time.</summary>
	public float EndSpeed { get; init; }
	public float Life { get; init; } = 10;
	public float Radius { get; init; } = 0.2f;
	/// <summary>Degrees per second it turns after its target, and for how long.</summary>
	public float Turn { get; init; }
	public float TurnTime { get; init; } = float.MaxValue;
	/// <summary>It only turns after someone this near, and this many degrees off its way at most.</summary>
	public float Seek { get; init; } = float.MaxValue;
	public float Cone { get; init; } = 180;
	public bool Falls { get; init; }
	/// <summary>Hurts everyone this close when it bursts.</summary>
	public float Blast { get; init; }

	/// <summary>Metres from one end to the other of something broader than a ball.</summary>
	public float Wide { get; init; }
	/// <summary>Seconds it stands before it flies.</summary>
	public float Delay { get; init; }

	public string Model { get; init; }
	public Nose ModelNose { get; init; }
	/// <summary>State machine and state of a model that moves, and metres it hangs below the middle.</summary>
	public string Machine { get; init; }
	public string State { get; init; }
	public float Drop { get; init; }
	public string Trail { get; init; }
	public Nose TrailNose { get; init; }
	/// <summary>Node of the model the trail belongs to; it is turned the way the trail needs it.</summary>
	public string TrailNode { get; init; }
	public string HitEffect { get; init; }
	public string HitSound { get; init; }
}

/// <summary>
/// A bullet on its way. Every machine flies its own from the same start; only the host's hurts anyone.
/// </summary>
sealed class EnemyShot : Component
{
	const float M = He2Space.Scale;

	HedgehogEnemy by;
	ShotKind kind;
	PacArchive home;
	GameObject target;
	Vector3 velocity;
	float gravity;
	TimeSince age;

	public static void Launch( HedgehogEnemy by, ShotKind kind, Vector3 from, Vector3 direction, GameObject target )
	{
		var mount = NpcFiles.MountOf( by.Info );
		var go = new GameObject( by.Scene, true, "Enemy shot" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( direction );
		var shot = go.AddComponent<EnemyShot>();
		(shot.by, shot.kind, shot.home, shot.target, shot.velocity) = (by, kind, mount.Library.Get( by.Info.Archive ), target, direction.Normal * kind.Speed * M);
		(shot.age, shot.gravity) = (0, StageRules.Of( mount ).Gravity);
		if ( Application.IsHeadless ) return;
		var body = kind.Model is not null && NpcFiles.Loaded( mount, kind.Model ) is { } model ? shot.Look( model ) : null;
		if ( kind.Trail is null ) return;
		if ( kind.TrailNode is not null && body.IsValid() ) He2Effects.PlayOnBone( body, kind.TrailNode, mount, shot.home, kind.Trail );
		else He2Effects.PlayOn( go, mount, shot.home, kind.Trail, new Transform( Vector3.Zero, kind.TrailNose.Ahead() ) );
	}

	SkinnedModelRenderer Look( Model model )
	{
		var shown = new GameObject( GameObject, true, "model" ) { LocalPosition = Vector3.Down * kind.Drop * M, LocalRotation = kind.ModelNose.Ahead() };
		if ( kind.Machine is null && kind.TrailNode is null ) { shown.AddComponent<ModelRenderer>().Model = model; return null; }
		var renderer = shown.AddComponent<SkinnedModelRenderer>();
		(renderer.Model, renderer.UseAnimGraph) = (model, false);
		if ( kind.Machine is null ) return renderer;
		var motion = shown.AddComponent<HedgehogAnimator>();
		(motion.Renderer, motion.Machine, motion.StartWith) = (renderer, kind.Machine, kind.State);
		return renderer;
	}

	protected override void OnUpdate()
	{
		float dt = Time.Delta;
		if ( age < kind.Delay ) return;
		if ( age > kind.Delay + kind.Life ) { Burst( Vector3.Up, null ); return; }
		float speed = velocity.Length;
		if ( kind.EndSpeed > 0 ) speed = MathX.Lerp( kind.Speed, kind.EndSpeed, MathF.Min( 1, age / kind.Life * 2 ) ) * M;
		if ( kind.Falls ) velocity += Vector3.Down * gravity * dt;
		else if ( kind.Turn > 0 && age < kind.TurnTime && target.IsValid() )
		{
			var to = target.GetBounds().Center - WorldPosition;
			var (now, wanted) = (Rotation.LookAt( velocity ), Rotation.LookAt( to ));
			if ( to.Length < kind.Seek * M && now.Distance( wanted ) < kind.Cone ) velocity = Rotation.Slerp( now, wanted, MathF.Min( 1, kind.Turn * dt / MathF.Max( now.Distance( wanted ), 0.01f ) ) ).Forward * speed;
		}
		else velocity = velocity.Normal * speed;

		var next = WorldPosition + velocity * dt;
		var shape = kind.Wide > 0 ? Scene.Trace.Box( new Vector3( kind.Radius, kind.Wide, kind.Radius ) * M, WorldPosition, next ).Rotated( WorldRotation ) : Scene.Trace.Sphere( kind.Radius * M, WorldPosition, next );
		var hit = shape.IgnoreGameObjectHierarchy( by.IsValid() ? by.GameObject : GameObject )
			.WithoutTags( "trigger", "debris", "ragdoll" ).Run();
		// Enemies don't stop each other's bullets.
		if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<HedgehogEnemy>() is null )
		{
			WorldPosition = hit.EndPosition;
			Burst( hit.Normal, hit.GameObject );
			return;
		}
		WorldPosition = next;
		WorldRotation = Rotation.LookAt( velocity );
	}

	void Burst( Vector3 normal, GameObject struck )
	{
		var mount = NpcFiles.MountOf( by?.Info );
		if ( !Application.IsHeadless && mount is not null )
		{
			if ( kind.HitEffect is not null ) He2Effects.Play( mount, home, kind.HitEffect, new Transform( WorldPosition, Rotation.LookAt( normal ) * Rotation.FromPitch( 90 ) ) );
			if ( kind.HitSound is not null ) He2Audio.PlayAt( mount, kind.HitSound, WorldPosition, 1, home );
		}
		if ( Networking.IsHost && by.IsValid() )
		{
			var attack = NpcFiles.Attack( mount, kind.Attack );
			var hurt = new HashSet<GameObject>();
			if ( EnemyHits.Victim( struck ) is { } direct && by.Harms( direct ) && hurt.Add( direct ) ) EnemyHits.Hit( by, direct, attack, WorldPosition - velocity.Normal * M, by.DamagePerPoint );
			if ( kind.Blast > 0 )
				foreach ( var other in Scene.FindInPhysics( new Sphere( WorldPosition, kind.Blast * M ) ) )
					if ( EnemyHits.Victim( other ) is { } near && by.Harms( near ) && hurt.Add( near ) ) EnemyHits.Hit( by, near, attack, WorldPosition, by.DamagePerPoint );
		}
		GameObject.Destroy();
	}
}

/// <summary>The scrap an enemy leaves. The game has ten small pieces that all robots share, and some have their own.</summary>
static class EnemyPieces
{
	public static IEnumerable<string> Models( He2Mount mount ) => mount.Library.Get( "enemy/enemycommon" )?.OfExtension( "model" )
		.Where( e => e.Name.StartsWith( "enm_cmn_brk", StringComparison.OrdinalIgnoreCase ) ).Select( e => MountPaths.Of( e, ".vmdl" ) ) ?? [];

	/// <summary>Reads the pieces of its own while it is still whole.</summary>
	public static async Task Preload( He2Mount mount, string body )
	{
		if ( mount is null || body is null ) return;
		var pieces = await GameTask.RunInThreadAsync( () => Wreckage.Of( mount, body ) );
		await GameTask.MainThread();
		await NpcFiles.Preload( mount, pieces.Select( p => Short( mount, p.Model ) ).Distinct() );
	}

	static string Short( He2Mount mount, string path ) => path.Replace( mount.Asset( "" ), "", StringComparison.OrdinalIgnoreCase );

	/// <summary>Lets it fall apart: each piece starts where it was on the body, or anywhere around it if the game doesn't say.</summary>
	public static void Scatter( He2Mount mount, SkinnedModelRenderer body, Vector3 at, Vector3 speed, float radius )
	{
		var pieces = body.IsValid() && body.Model is { } whole ? Wreckage.Of( mount, whole.Name ) : [];
		foreach ( var piece in pieces )
			if ( NpcFiles.Loaded( mount, Short( mount, piece.Model ) ) is { } model )
				Throw( model, piece.Bone is not null && body.TryGetBoneTransform( piece.Bone, out var bone ) ? bone.ToWorld( piece.OnBone ) : body.WorldTransform.ToWorld( piece.Place ), speed );
		if ( pieces.Length > 0 ) return;
		foreach ( var path in Models( mount ) )
			if ( NpcFiles.Loaded( mount, path ) is { } model ) Throw( model, new Transform( at + Vector3.Random * radius, Rotation.Random ), speed );
	}

	static void Throw( Model model, Transform from, Vector3 speed )
	{
		var go = new GameObject( Game.ActiveScene, true, "Scrap" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		// Only for show, but the engine hurts a player whom anything hits this fast. The sandbox has a rule for the second tag:
		// players pass through what carries it, and to all else, the ground of every map included, it is solid.
		go.Tags.Add( "debris" );
		go.Tags.Add( "camera_entity" );
		go.WorldTransform = from;
		go.AddComponent<ModelRenderer>().Model = model;
		var box = go.AddComponent<BoxCollider>();
		(box.Center, box.Scale) = (model.Bounds.Center, model.Bounds.Size);
		go.AddComponent<StageDebris>().Life = 2 + Game.Random.Float( 1 );
		var body = go.AddComponent<Rigidbody>();
		body.EnableImpactDamage = false;
		body.Velocity = speed + (Vector3.Random + Vector3.Up * 0.8f) * 8 * He2Space.Scale;
		body.AngularVelocity = Vector3.Random * 12;
	}
}
