using System;
using HedgehogEngine2.Formats;
using Sandbox.Mounting;
using Sandbox.Npcs.Layers;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	partial void RegisterNpcs( MountContext context )
	{
		foreach ( var kind in NpcCatalogue.All.Where( k => k.Game == Ident ) )
		{
			if ( Library.Get( kind.Archive )?.Find( kind.Model, "model" ) is null ) continue;
			var loader = new NpcPrefabLoader( kind );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, kind.File, loader );
		}
	}

	partial void ShutdownNpcs()
	{
		NpcCatalogue.Clear();
		FriendlyCharacter.Clear();
		NpcFiles.Clear( this );
		UsualSettings.Clear( this );
	}
}

/// <summary>
/// How a prefab looks in the spawn menu. The engine takes the picture once, of the prefab as it was built, before any animator
/// can have read its files, and keeps it for good; a different camera makes it take a new one.
/// </summary>
static class MenuPicture
{
	/// <summary>How far the engine's picture camera sees, in units, and the picture's size for one that would just fit.</summary>
	const float Sight = 10000, Room = 1.1f;

	/// <summary>
	/// Has it stand as it does when nothing happens, seen from the front and a little to the side. Call it when the prefab is
	/// complete. The clip also shows for the moment between spawning and the animator's first pose. <paramref name="titans"/>:
	/// there may be some among them that are longer than the camera sees.
	/// </summary>
	public static void Arrange( GameObject root, SkinnedModelRenderer renderer, RestingPose rest = null, bool titans = false )
	{
		renderer.Sequence.Name = rest?.Clip ?? renderer.Model.AnimationNames.FirstOrDefault();
		var boxes = new List<BBox>();
		// One without limbs, all of it on one bone, is looked at from the front.
		bool ball = titans && BBox.FromPoints( renderer.Model.Bones.AllBones.Select( b => renderer.Model.GetBoneTransform( b.Index ).Position ) ).Size.Length < renderer.Model.RenderBounds.Size.Length * 0.01f;
		if ( ball ) renderer.GameObject.AddComponent<RoomInPicture>();
		foreach ( var part in root.GetComponentsInChildren<ModelRenderer>( true ) )
			if ( part == renderer && rest is not null ) boxes.AddRange( Posed( part.Model, rest ).Select( b => b.Transform( part.WorldTransform ) ) );
			else boxes.Add( part.Model.RenderBounds.Transform( part.WorldTransform ) );
		Frame( root, Rotation.From( 12, ball ? 180 : 210, 0 ), boxes, titans );
	}

	/// <summary>
	/// The same for a thing, from where the engine would look at it. Left alone, it would leave room for what nobody sees, such as
	/// how high a fan blows. <paramref name="part"/> is the child to show of a thing so long and thin that all of it is only a line.
	/// </summary>
	public static void Arrange( GameObject root, string part )
	{
		var boxes = new List<BBox>();
		foreach ( var at in root.Children.Where( c => c.Enabled && (part is null || c.Name == part) ).Prepend( root ) )
			if ( (at.GetComponent<ModelRenderer>( true )?.Model ?? at.GetComponent<ShapedModel>( true )?.Ready) is { } model )
				boxes.Add( model.RenderBounds.Transform( at.WorldTransform ) );
		if ( boxes.Count > 0 ) Frame( root, Rotation.From( 20, 225, 0 ), boxes );
	}

	static void Frame( GameObject root, Rotation view, List<BBox> boxes, bool titans = false )
	{
		// As the camera sees them: x is away from it.
		BBox Seen() => BBox.FromPoints( boxes.SelectMany( b => b.Corners ).Select( c => view.Inverse * c ) );
		var seen = Seen();
		// The largest straight from the front, and a dragon with its long tail from the side.
		bool huge = titans && seen.Size.x > Sight * 0.75f;
		if ( huge ) { view = Rotation.From( 12, 180, 0 ); seen = Seen(); }
		if ( huge && seen.Size.x > Sight ) { view = Rotation.From( 12, 270, 0 ); seen = Seen(); }
		float half = MathF.Max( seen.Size.y, seen.Size.z ) / 2 * Room;
		// A long lens looks best, but the largest would be out of sight from as far off as that takes.
		float lens = MathF.Max( MathF.Tan( 10f.DegreeToRadian() ), half / (Sight - seen.Size.x) );
		float near = seen.Mins.x;
		// So near that the middle is well in sight; what is farthest may be cut off.
		if ( huge ) (lens, near) = (half / (Sight * 0.6f), seen.Center.x);
		var camera = new GameObject( root, false, "menu picture" ).AddComponent<ThumbnailCamera>();
		camera.FieldOfView = 2 * MathF.Atan( lens ).RadianToDegree();
		(camera.WorldPosition, camera.WorldRotation) = (view * new Vector3( near - half / lens, seen.Center.y, seen.Center.z ), view);
	}

	/// <summary>
	/// Boxes around a model's parts in a pose. The model's own box is no use, there the arms are spread; but what lies outside
	/// the bones and hit shapes there does so in any pose.
	/// </summary>
	static IEnumerable<BBox> Posed( Model model, RestingPose rest )
	{
		List<BBox> Parts( Func<string, Transform?> at )
		{
			var parts = new List<BBox>();
			foreach ( var bone in model.Bones.AllBones ) if ( at( bone.Name ) is { } place ) parts.Add( new BBox( place.Position, place.Position ) );
			int bare = parts.Count;
			foreach ( var hit in model.HitboxSet.All )
				if ( hit.Shape is Capsule c && at( hit.Bone.Name ) is { } place ) parts.Add( BBox.FromPoints( [place.PointToWorld( c.CenterA ), place.PointToWorld( c.CenterB )], c.Radius * 2 ) );
				else if ( hit.Shape is Sphere s && at( hit.Bone.Name ) is { } middle ) parts.Add( BBox.FromPositionAndSize( middle.PointToWorld( s.Center ), s.Radius * 2 ) );
			// Bones far away from all of it belong to something this model lacks, like the gun of another robot of its kind.
			if ( parts.Count > bare )
			{
				var body = BBox.FromPoints( parts.Skip( bare ).SelectMany( b => b.Corners ) );
				parts.RemoveAll( b => (b.Center - body.Center).Length > body.Size.Length * 3 );
			}
			return parts;
		}
		var spread = BBox.FromPoints( Parts( n => model.GetBoneTransform( n ) ).SelectMany( b => b.Corners ) );
		var (low, high) = (Vector3.Min( model.RenderBounds.Mins - spread.Mins, 0 ), Vector3.Max( model.RenderBounds.Maxs - spread.Maxs, 0 ));
		return Parts( n => rest.Bones.TryGetValue( n, out var place ) ? place : null ).Select( b => new BBox( b.Mins + low, b.Maxs + high ) );
	}
}

/// <summary>
/// Nothing of an NPC itself runs while the menu's picture of it is taken, but one that the engine wouldn't draw needs its room
/// there too, see <see cref="HedgehogNpc.MakeRoom"/>.
/// </summary>
[Title( "Room in the Picture" ), Category( "Hedgehog Engine 2" ), Hide]
public sealed class RoomInPicture : Component, Component.ExecuteInEditor
{
	float? flesh;

	protected override void OnPreRender()
	{
		if ( Scene.IsEditor ) HedgehogNpc.MakeRoom( GetComponent<SkinnedModelRenderer>(), ref flesh );
	}
}

/// <summary>Builds one NPC for the spawn menu, with the settings the game's stages use most for its kind.</summary>
sealed class NpcPrefabLoader( NpcKind kind ) : ResourceLoader<He2Mount>
{
	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		var wish = WishOf( kind );
		var settings = await UsualSettings.Of( host, wish );
		if ( settings is null && wish.Class is not null && wish.Stage is not null ) Log.Warning( $"{kind.Name}: no {kind.Class} with {kind.Like} in {kind.Stage}" );
		settings ??= "";
		var rest = await GameTask.RunInThreadAsync( () => { NpcFiles.Config( host, kind.Config ); return He2StockClip.Of( host, kind ); } );
		await GameTask.MainThread();
		var path = $"{kind.Archive}/{kind.Model}.vmdl";
		await NpcFiles.Preload( host, kind.Extra.Prepend( path ).Concat( kind.Under.Select( u => $"{kind.Archive}/{u.Model}.vmdl" ) ).Append( kind.Weapon ).Concat( kind.Type.IsAssignableTo( typeof( HedgehogEnemy ) ) ? EnemyPieces.Models( host ) : [] ).Where( p => p is not null ) );
		if ( NpcFiles.Loaded( host, path ) is not { } model ) return null;

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", kind.Group )
			.WithMetadata( "PreviewModel", model.Name ).WithMetadata( "PreviewSequence", rest?.Clip ?? "" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			Build( host, kind, model, settings, rest );
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}

	/// <summary>Puts an NPC together in the active scene.</summary>
	static GameObject Build( He2Mount host, NpcKind kind, Model model, string settings, RestingPose rest )
	{
		const float M = He2Space.Scale;
		var root = new GameObject( true, kind.Title );
		root.Tags.Add( "npc" );
		root.NetworkMode = NetworkMode.Object;

		var shown = new GameObject( root, true, "model" ) { LocalPosition = Vector3.Up * kind.Raised * M };
		var renderer = shown.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		var motion = shown.AddComponent<HedgehogAnimator>();
		(motion.Renderer, motion.Machine, motion.Skeleton, motion.StartWith) = (renderer, kind.Machine, kind.Skeleton, kind.Idle);

		foreach ( var (name, machine, height) in kind.Under )
		{
			if ( NpcFiles.Loaded( host, $"{kind.Archive}/{name}.vmdl" ) is not { } below ) continue;
			var piece = new GameObject( root, true, HedgehogNpc.Piece ) { LocalPosition = Vector3.Up * height * M }.AddComponent<SkinnedModelRenderer>();
			(piece.Model, piece.UseAnimGraph) = (below, false);
			// Something it wears goes along with its bones.
			if ( machine == kind.Machine ) piece.BoneMergeTarget = renderer;
			if ( machine is null || machine == kind.Machine ) continue;
			var moves = piece.GameObject.AddComponent<HedgehogAnimator>();
			(moves.Renderer, moves.Machine, moves.Skeleton, moves.StartWith) = (piece, machine, machine, kind.Idle);
		}

		// Radius, distance between the ends' centres, and middle, in the game's metres.
		var config = NpcFiles.Config( host, kind.Config );
		var body = kind.Solid is not null ? null : config.Values.Keys.FirstOrDefault( k => k.EndsWith( kind.Body + ".collisionRadius", StringComparison.OrdinalIgnoreCase ) )?[..^".collisionRadius".Length];
		float radius = config.Number( config.Ending( ".colliderRadius" ) ), length = config.Number( config.Ending( ".colliderHeight" ) );
		if ( kind.Solid is { } solidity ) (radius, length) = (solidity.Radius, solidity.Length);
		// No body in its file: one around the model. The arms are spread there, so its depth counts.
		else if ( radius <= 0 && body is null ) (radius, length) = (Math.Clamp( model.Bounds.Size.x / M / 2, 0.25f, 1.5f ), MathF.Max( 0, model.Bounds.Size.z / M - Math.Clamp( model.Bounds.Size.x / M, 0.5f, 3 ) ));
		var middle = new System.Numerics.Vector3( 0, kind.Solid?.Middle ?? (kind.Floats ? 0 : radius + length / 2), 0 );
		if ( body is not null ) (radius, length, middle) = (config.Number( body + ".collisionRadius", 0.4f ), config.Number( body + ".collisionHeight" ), config.Vector( body + ".collisionPosOffset" ));
		var size = new Vector3( radius * M, (length + radius * 2) * M, middle.Y * M );

		var solid = new GameObject( root, true, "body" );
		var capsule = solid.AddComponent<CapsuleCollider>();
		var center = He2Space.Position( middle );
		(capsule.Radius, capsule.Start, capsule.End) = (radius * M, center - Vector3.Up * length * M / 2, center + Vector3.Up * length * M / 2);

		var mass = root.AddComponent<Rigidbody>();
		mass.MotionEnabled = false;
		mass.EnableImpactDamage = false;
		mass.Locking = new PhysicsLock { Pitch = true, Roll = true };

		ModelRenderer weapon = null;
		if ( kind.Weapon is not null && NpcFiles.Loaded( host, kind.Weapon ) is { } held )
		{
			weapon = new GameObject( root, true, "weapon" ).AddComponent<ModelRenderer>();
			weapon.Model = held;
			if ( rest?.Bones.TryGetValue( kind.WeaponBone, out var hand ) == true ) weapon.LocalTransform = hand;
		}

		if ( kind.Type.IsAssignableTo( typeof( HedgehogEnemy ) ) ) root.AddComponent<SensesLayer>();

		var npc = (HedgehogNpc)root.Components.Create( TypeLibrary.GetType( kind.Type ) );
		(npc.Kind, npc.Parameters, npc.Motion, npc.Renderer, npc.DisplayName, npc.Size, npc.Weapon) = (kind.Name, settings, motion, renderer, kind.Title, size, weapon);
		npc.EyeHeight = size.z + size.y * 0.25f;
		npc.Health = npc.MaxHealth = kind.Health > 0 ? kind.Health : MathF.Max( 1, kind.HealthIn( config, kind.Level, kind.Type == typeof( FriendlyCharacter ) ? 100 : 1 ) );
		MenuPicture.Arrange( root, renderer, rest, kind.Game == FrontiersCatalogue.Game );
		return root;
	}

	/// <summary>It gets the settings most placements of its kind have in its stage, without what ties them to that place.</summary>
	internal static SettingsWish WishOf( NpcKind kind ) => new( kind.Stage, kind.Class, kind.Like, Alone, Eyes );

	static float Eyes( string settings ) => MathF.Min( HedgehogEnemy.Sight( new StageParameters( settings ), none ).Range, Useful );

	static readonly string[] tied = ["no=", "moveType=", "destOffset=", "pathName=", "eventDriven=", "eventAttack=", "doesSleep=", "appearType=", "actions[", "isEventDriven=", "isRespawn=", "doesRespawn="];

	// Some only wait for a signal and see nothing, or no further than their own nose: of no use on their own.
	const float Useful = 5;
	static readonly StageParameters none = new( "" );

	/// <summary>Leaves out ways to walk, signals to wait for and the like: it works on its own.</summary>
	static string Alone( string text ) =>
		string.Join( '\n', text.Split( '\n' ).Where( line => line.Length > 0 && !tied.Any( t => line.StartsWith( t, StringComparison.OrdinalIgnoreCase ) || line.Contains( "." + t, StringComparison.OrdinalIgnoreCase ) ) ) );
}
