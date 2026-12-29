using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>Starts the game's particle effects. An effect is named as the game names it and looked up near an archive.</summary>
public static class He2Effects
{
	/// <summary>
	/// Plays an effect at a place in the active scene. It removes itself when it is over; one that never ends goes on until
	/// <see cref="HedgehogEffect.Stop"/>.
	/// </summary>
	public static HedgehogEffect Play( He2Mount host, PacArchive near, string name, Transform at, Color? tint = null )
	{
		var effect = Make( host, near, name, tint );
		effect.EndsItself = true;
		effect.WorldTransform = at;
		effect.GameObject.Enabled = true;
		return effect;
	}

	/// <summary>Plays an effect on an object, which it follows and dies with. <paramref name="offset"/> is in the object's space.</summary>
	public static HedgehogEffect PlayOn( GameObject target, He2Mount host, PacArchive near, string name, Transform? offset = null, Color? tint = null )
	{
		var effect = Make( host, near, name, tint );
		BelongsTo( effect, target );
		effect.LocalTransform = offset ?? Transform.Zero;
		effect.GameObject.Enabled = true;
		return effect;
	}

	/// <summary>Plays an effect on a bone of a model.</summary>
	/// <param name="followSeconds">How long it stays on the bone: negative for ever, 0 only starts there.</param>
	public static HedgehogEffect PlayOnBone( SkinnedModelRenderer body, string bone, He2Mount host, PacArchive near, string name, Transform? offset = null, float followSeconds = -1, Color? tint = null )
	{
		var effect = Make( host, near, name, tint );
		BelongsTo( effect, body.GameObject );
		effect.Body = body;
		effect.Bone = bone;
		effect.Offset = offset ?? Transform.Zero;
		effect.FollowSeconds = followSeconds;
		effect.GameObject.Enabled = true;
		return effect;
	}

	/// <summary>
	/// Plays what an entry of an <c>.effdb</c> asks for: the effect a clip's trigger starts, on the bone and with the offset it
	/// names. <paramref name="near"/> is the archive the .effdb lies in, <paramref name="name"/> an effect to play in its place.
	/// </summary>
	public static HedgehogEffect Play( SkinnedModelRenderer body, He2Mount host, PacArchive near, EffdbEmitter entry, string name = null )
	{
		var effect = PlayOnBone( body, entry.BoneName, host, near, name ?? entry.EffectName, OffsetOf( entry ), FollowOf( entry ) );
		effect.IgnoreBoneScale = entry.DisableBoneScale;
		effect.IgnoreBoneRotation = entry.TransType == EffdbTransType.NodePosition;
		return effect;
	}

	/// <summary>Where on its bone an entry wants its effect.</summary>
	internal static Transform OffsetOf( EffdbEmitter entry ) => new(
		entry.UsePosition ? He2Space.Position( entry.Position ) : Vector3.Zero,
		entry.UseRotation ? He2Space.Rotation( entry.Rotation ) : Rotation.Identity,
		entry.UseScale ? He2Space.ScaleFactors( entry.Scale ) : Vector3.One );

	/// <summary>How long the effect of an entry stays on its bone: a number of frames, or for good when there is none.</summary>
	internal static float FollowOf( EffdbEmitter entry ) => !entry.AttachToBone ? 0 : entry.AttachFrames > 0 ? entry.AttachFrames / 60f : -1;

	/// <summary>Reads effects ahead, so that they start without a delay. Main thread; can be awaited.</summary>
	public static Task Preload( He2Mount host, PacArchive near, params string[] names ) =>
		GameTask.WhenAll( names.Select( n => (Task)EffectDefinition.Load( host, near, n ) ).ToArray() );

	/// <summary>True when the game has an effect of this name.</summary>
	public static bool Exists( He2Mount host, PacArchive near, string name ) => host.Library?.Resolve( near, name, "cemt" ) is not null;

	/// <summary>
	/// It goes when its object goes, not before. The sandbox's clean-up takes away what was added to the objects of a map since it
	/// opened, but leaves the engine's hidden helpers alone: a stage's torches would go out.
	/// </summary>
	static void BelongsTo( HedgehogEffect effect, GameObject target )
	{
		effect.GameObject.SetParent( target, false );
		effect.GameObject.Flags |= GameObjectFlags.Hidden;
	}

	static HedgehogEffect Make( He2Mount host, PacArchive near, string name, Color? tint )
	{
		var made = new GameObject( false, name );
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var effect = made.AddComponent<HedgehogEffect>();
		effect.Game = host.Ident;
		effect.Archive = near?.Key;
		effect.Effect = name;
		effect.Tint = tint ?? Color.White;
		effect.DestroyWhenOver = true;
		return effect;
	}
}
