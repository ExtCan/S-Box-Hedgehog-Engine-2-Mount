using System;

namespace HedgehogEngine2;

/// <summary>
/// An effect placed in a stage: fire, steam and splashes at a spot (<c>Particle</c>), and dust or sparks that fill the air
/// around the camera while it is inside a volume (<c>ParticleVolume</c>). Plays while the camera is near or inside, and lets
/// what is there fade when it leaves. Reads its settings from the <see cref="StageObject"/> beside it.
/// </summary>
[Title( "Stage Effect" ), Category( "Hedgehog Engine 2" ), Icon( "local_fire_department" )]
public sealed class StageEffect : Component
{
	/// <summary>Ident of the mounted game.</summary>
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>Archive the effect is looked up near: the stage's.</summary>
	[Property] public string Archive { get; set; }

	/// <summary>Metres from the camera within which an effect at a spot plays (the object's spawn range, where it has one).</summary>
	[Property] public float Range { get; set; } = 200;

	/// <summary>The effect at work, or null.</summary>
	public HedgehogEffect Playing { get; private set; }

	bool played;

	/// <summary>
	/// Adds the effect of a placed object. False when the object has none, or one that isn't in the stage: with EMIT_ORIGIN
	/// it is water on the lens, measured in points of the screen, which can't be shown yet.
	/// </summary>
	public static bool Add( StageObject info, string game, string archive, float range = 0 )
	{
		if ( info.Class is not ("Particle" or "ParticleVolume" or "WhiteSpaceParticleVolume") || info.Values.Text( "effectName" ) == "" || info.Values.Is( "emitPointType", "EMIT_ORIGIN" ) ) return false;
		var made = info.GameObject.AddComponent<StageEffect>();
		made.Game = game;
		made.Archive = archive;
		if ( range > 0 ) made.Range = range;
		return true;
	}

	/// <summary>Starts it whatever the distance; for effects that wait for a message.</summary>
	public void Play()
	{
		var p = GetComponent<StageObject>()?.Values;
		if ( p is null || He2Mount.Find( Game ) is not { } host ) return;
		if ( host.Library is null )
		{
			// Switched on but not asked for anything yet: have it read its list of files, and try again next frame
			_ = host.PrepareAsync();
			return;
		}
		var tint = new Color( p.Number( "colorR", 255 ) / 255, p.Number( "colorG", 255 ) / 255, p.Number( "colorB", 255 ) / 255, p.Number( "colorA", 255 ) / 255 );
		Playing = He2Effects.PlayOn( GameObject, host, host.Library.Get( Archive ?? "" ), p.Text( "effectName" ), global::Transform.Zero.WithScale( p.Number( "scale", 1 ) ), tint );
		played = true;
		Follow( p );
	}

	/// <summary>Lets what is there fade.</summary>
	public void Stop()
	{
		if ( Playing.IsValid() ) Playing.Stop();
		Playing = null;
	}

	protected override void OnDisabled() => Stop();

	protected override void OnUpdate()
	{
		if ( !Scene.Camera.IsValid() || GetComponent<StageObject>()?.Values is not { } p ) return;
		if ( Playing is not null && !Playing.IsValid() ) Playing = null;
		if ( !p.Is( "trigger", "MESSAGE" ) && !p.Flag( "bIsEventPlay" ) )
		{
			bool near = p.Has( "shapeType" ) ? Inside( p ) : WorldPosition.Distance( Scene.Camera.WorldPosition ) < Range * He2Space.Scale;
			if ( near && !played ) Play();
			else if ( !near )
			{
				if ( played ) Stop();
				played = false;
			}
		}
		if ( Playing is not null ) Follow( p );
	}

	/// <summary>In a volume the effect goes with the camera.</summary>
	void Follow( StageParameters p )
	{
		// These effects lie along the game's -z, where its cameras look
		if ( p.Is( "emitPointType", "EMIT_CAMERA" ) && Scene.Camera.IsValid() )
			Playing.WorldTransform = Scene.Camera.WorldTransform.WithRotation( Scene.Camera.WorldRotation * Rotation.FromYaw( 180 ) ).WithScale( Playing.WorldScale );
	}

	bool Inside( StageParameters p )
	{
		var at = WorldTransform.PointToLocal( Scene.Camera.WorldPosition ) / He2Space.Scale;
		float width = p.Number( "width" ) / 2;
		return p.Is( "shapeType", "SHAPE_SPHERE" ) ? at.Length <= width
			: MathF.Abs( at.y ) <= width && MathF.Abs( at.z ) <= p.Number( "height" ) / 2 && MathF.Abs( at.x ) <= p.Number( "depth" ) / 2;
	}
}
