using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// Plays a particle effect of the game where its object is. Moving the object moves the effect the way its files say; give it a
/// bone and it follows that. An effect that ends by itself can take its object with it.
/// </summary>
[Title( "Hedgehog Engine Effect" ), Category( "Hedgehog Engine 2" ), Icon( "auto_awesome" )]
public sealed class HedgehogEffect : Component, Component.ExecuteInEditor
{
	/// <summary>Ident of the mounted game.</summary>
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>Archive whose files are looked through first, such as <c>character/shadow</c>.</summary>
	[Property] public string Archive { get; set; }

	/// <summary>Name of the effect, such as <c>ef_ob_ring_get01</c>.</summary>
	[Property] public string Effect { get; set; }

	/// <summary>Multiplies the effect's colour; alpha its opacity.</summary>
	[Property] public Color Tint { get; set; } = Color.White;

	/// <summary>How fast the effect runs.</summary>
	[Property] public float Speed { get; set; } = 1;

	/// <summary>Starts again whenever it is over.</summary>
	[Property] public bool Repeat { get; set; }

	/// <summary>Removes the object once the effect is over.</summary>
	[Property] public bool DestroyWhenOver { get; set; }

	/// <summary>
	/// For an effect nobody will stop: its lights and glows that would shine until then get the life their files name instead.
	/// </summary>
	[Property] public bool EndsItself { get; set; }

	/// <summary>The model and bone the effect sits on; without one it sits on its own object.</summary>
	[Property] public SkinnedModelRenderer Body { get; set; }
	[Property] public string Bone { get; set; }

	/// <summary>Place within the bone's or object's space.</summary>
	[Property] public Transform Offset { get; set; } = global::Transform.Zero;

	/// <summary>Seconds it follows the bone; after that it stays where it is. Negative follows for ever.</summary>
	[Property] public float FollowSeconds { get; set; } = -1;

	/// <summary>Leaves the size of the bone out.</summary>
	[Property] public bool IgnoreBoneScale { get; set; }

	/// <summary>Follows the bone's place but not its turning: the effect faces as the model does.</summary>
	[Property] public bool IgnoreBoneRotation { get; set; }

	/// <summary>The effect is at work: still loading, or with something left to show.</summary>
	public bool IsPlaying => loading || playing is { IsOver: false };

	public int ParticleCount => playing?.ParticleCount ?? 0;

	/// <summary>Called when the last particle is gone.</summary>
	public Action Finished { get; set; }

	PlayingEffect playing;
	EffectBuilder builder;
	readonly List<ScenePointLight> lights = new();
	readonly List<SceneObject> models = new();
	EffectDefinition definition;
	bool loading, stopped, ended;
	float age;
	Transform place;
	int version;

	protected override void OnEnabled() => Play();
	protected override void OnDisabled() => Clear();

	/// <summary>Starts the effect from the beginning.</summary>
	public async void Play()
	{
		Clear();
		int mine = ++version;
		stopped = ended = false;
		if ( string.IsNullOrEmpty( Effect ) || He2Mount.Find( Game ) is not { } host ) return;
		loading = true;
		try
		{
			// A game that is switched on reads its list of files only when something asks for it
			if ( host.Library is null && (!await host.PrepareAsync() || host.Library is null) ) return;
			if ( mine != version || !IsValid ) return;
			var loaded = await EffectDefinition.Load( host, host.Library.Get( Archive ?? "" ), Effect );
			if ( mine != version || !IsValid ) return;
			definition = loaded;
			if ( loaded is null )
			{
				Log.Warning( $"{Game} has no effect called {Effect}" );
				if ( DestroyWhenOver && !Scene.IsEditor ) GameObject.Destroy();
			}
			else if ( Active && !stopped ) Begin();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Effect {Effect} can't be played: {e}" );
		}
		finally
		{
			if ( mine == version ) loading = false;
		}
	}

	void Begin()
	{
		age = 0;
		playing = new PlayingEffect( definition, (uint)System.Random.Shared.Next() ) { EndsItself = EndsItself };
		builder ??= new EffectBuilder();
		place = Where();
		groundFrom = null;
	}

	/// <summary>Ends the effect gently: nothing new appears, what is there fades or lives on as the effect's files say.</summary>
	public void Stop()
	{
		stopped = true;
		playing?.Stop();
		// Stopped before it was read, it never begins, and nothing else would say that it is over.
		if ( loading ) End();
	}

	/// <summary>Gives a running effect another place on its bone, and so many seconds from now to stay on it.</summary>
	internal void Reseat( Transform offset, float followSeconds ) => (Offset, FollowSeconds) = (offset, followSeconds < 0 ? -1 : age + followSeconds);

	/// <summary>Removes the effect at once.</summary>
	public void Clear()
	{
		version++;
		loading = false;
		playing = null;
		RemoveDrawn();
	}

	void RemoveDrawn()
	{
		if ( builder is not null )
			foreach ( var batch in builder.Batches ) batch.Object?.Delete();
		builder = null;
		foreach ( var light in lights ) light.Delete();
		lights.Clear();
		foreach ( var model in models ) model.Delete();
		models.Clear();
	}

	Transform Where()
	{
		if ( playing is not null && FollowSeconds >= 0 && age > FollowSeconds ) return place;
		var at = WorldTransform;
		if ( Body.IsValid() )
			at = !string.IsNullOrEmpty( Bone ) && Body.TryGetBoneTransform( Bone, out var bone ) ? bone : Body.WorldTransform;
		if ( IgnoreBoneScale ) at.Scale = 1;
		if ( IgnoreBoneRotation && Body.IsValid() ) at.Rotation = Body.WorldRotation;
		return at.ToWorld( Offset );
	}

	// ---- One frame, in three steps called by EffectSystem

	internal bool Before( Vector3 camera, float pixelsPerMetre, EffectLight light )
	{
		if ( playing is null ) return false;
		place = Where();
		builder.LightUnits = light.LampUnits;
		builder.SurfaceLight = light.Surface;
		var rotation = new System.Numerics.Quaternion( place.Rotation.y, place.Rotation.z, place.Rotation.x, place.Rotation.w );
		playing.Root = System.Numerics.Matrix4x4.CreateScale( Math.Max( MathF.Abs( place.Scale.y ), 1e-4f ), Math.Max( MathF.Abs( place.Scale.z ), 1e-4f ), Math.Max( MathF.Abs( place.Scale.x ), 1e-4f ) )
			* System.Numerics.Matrix4x4.CreateFromQuaternion( rotation ) * System.Numerics.Matrix4x4.CreateTranslation( ToGame( place.Position ) );
		if ( definition.MarkReach > 0 && (groundFrom is not { } last || last.Distance( place.Position ) > 2) ) FindGround();
		playing.Camera = ToGame( camera );
		playing.PixelsPerMetre = pixelsPerMetre;
		return true;
	}

	Vector3? groundFrom;

	/// <summary>Finds what the effect's marks lie on: the next solid thing below it, but nobody's body. Below is the effect's own down.</summary>
	void FindGround()
	{
		groundFrom = place.Position;
		var (up, reach) = (place.Rotation.Up, definition.MarkReach * MathF.Abs( place.Scale.z ) * He2Space.Scale);
		var hit = Scene.Trace.Ray( place.Position + up * MathF.Min( reach, He2Space.Scale ), place.Position - up * reach ).IgnoreDynamic().WithoutTags( "trigger", "debris", "ragdoll", "player", "npc" ).Run();
		playing.Ground = hit.Hit && !hit.StartedSolid ? (ToGame( hit.EndPosition ), new System.Numerics.Vector3( hit.Normal.y, hit.Normal.z, hit.Normal.x )) : null;
	}

	static System.Numerics.Vector3 ToGame( Vector3 v ) => new System.Numerics.Vector3( v.y, v.z, v.x ) / He2Space.Scale;

	/// <summary>Moves and builds the effect. On any thread.</summary>
	internal void Work( float seconds )
	{
		age += seconds * Speed;
		playing.Update( seconds * Speed );
		builder.Build( playing, Tint );
	}

	internal int RecordCount => builder.RecordCount;

	/// <summary>Copies the particles to their place in the frame's list and names it in the corners. On any thread.</summary>
	internal void Gather( GpuParticle[] all, int at, int start )
	{
		Array.Copy( builder.Records, 0, all, at, builder.RecordCount );
		foreach ( var batch in builder.Batches )
			for ( int i = 0; i < batch.Count; i++ ) batch.Vertices[i].TexCoord1.x += start + at;
	}

	internal void After( EffectLight light )
	{
		var world = Scene.SceneWorld;
		foreach ( var (drawn, pixels) in builder.Drawn ) drawn.KeepTextures( pixels );
		foreach ( var batch in builder.Batches ) batch.Show( world, light );

		while ( lights.Count < builder.Lights.Count ) lights.Add( new ScenePointLight( world ) { ShadowsEnabled = false, QuadraticAttenuation = 100 / He2Space.Scale * (100 / He2Space.Scale) } );
		for ( int i = 0; i < lights.Count; i++ )
		{
			lights[i].RenderingEnabled = i < builder.Lights.Count;
			if ( i >= builder.Lights.Count ) continue;
			lights[i].Position = builder.Lights[i].Position;
			lights[i].Radius = builder.Lights[i].Radius;
			lights[i].LightColor = builder.Lights[i].Color;
		}
		for ( int i = 0; i < Math.Max( models.Count, builder.Models.Count ); i++ )
		{
			if ( i >= models.Count ) models.Add( new SceneObject( world, builder.Models[i].Model, builder.Models[i].Place ) );
			models[i].RenderingEnabled = i < builder.Models.Count;
			if ( i >= builder.Models.Count ) continue;
			if ( models[i].Model != builder.Models[i].Model ) models[i].Model = builder.Models[i].Model;
			models[i].Transform = builder.Models[i].Place;
			models[i].ColorTint = builder.Models[i].Tint;
		}

		if ( !playing.IsOver || ended ) return;
		if ( Repeat && !stopped )
		{
			Begin();
			return;
		}
		End();
	}

	void End()
	{
		ended = true;
		RemoveDrawn();
		Finished?.Invoke();
		if ( DestroyWhenOver && !Scene.IsEditor ) GameObject.Destroy();
	}

	/// <summary>True until the last frame of an effect that is over has been shown.</summary>
	internal bool IsWorking => playing is not null && !ended;
}

/// <summary>Moves all effects of a scene at once, on every core, after bones have found their place.</summary>
public sealed class EffectSystem : GameObjectSystem
{
	readonly List<HedgehogEffect> working = new();
	int[] starts = new int[16];
	GpuParticle[] records = new GpuParticle[1024];

	/// <summary>Milliseconds the last frame took for all effects together, and how many particles it had.</summary>
	public static double LastMilliseconds { get; private set; }
	public static int LastParticles { get; private set; }

	public EffectSystem( Scene scene ) : base( scene ) => Listen( Stage.FinishUpdate, 50, Step, "Hedgehog effects" );

	void Step()
	{
		long began = System.Diagnostics.Stopwatch.GetTimestamp();
		working.Clear();
		var camera = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		float pixels = Scene.Camera.IsValid() ? Screen.Height * 0.5f / MathF.Tan( Scene.Camera.FieldOfView.DegreeToRadian() * 0.5f ) : 1300;
		var light = EffectLight.Of( Scene );
		foreach ( var effect in Scene.GetAllComponents<HedgehogEffect>() )
			if ( effect.Active && effect.IsWorking && effect.Before( camera, pixels, light ) ) working.Add( effect );
		if ( working.Count == 0 ) return;

		float seconds = Time.Delta;
		if ( working.Count == 1 ) working[0].Work( seconds );
		else Sandbox.Utility.Parallel.For( 0, working.Count, i => working[i].Work( seconds ) );

		if ( starts.Length < working.Count ) starts = new int[working.Count * 2];
		int total = 0;
		for ( int i = 0; i < working.Count; i++ )
		{
			starts[i] = total;
			total += working[i].RecordCount;
		}
		if ( total > 0 )
		{
			if ( records.Length < total ) records = new GpuParticle[total * 2];
			int first = EffectTables.Reserve( total );
			if ( working.Count == 1 ) working[0].Gather( records, 0, first );
			else Sandbox.Utility.Parallel.For( 0, working.Count, i => working[i].Gather( records, starts[i], first ) );
			EffectTables.Particles.SetData( records.AsSpan( 0, total ), first );
		}
		foreach ( var effect in working ) effect.After( light );
		LastParticles = total;
		LastMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime( began ).TotalMilliseconds;
	}
}
