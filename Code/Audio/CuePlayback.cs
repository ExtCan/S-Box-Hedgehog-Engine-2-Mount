using System;
using HedgehogEngine2.Formats;
using Sandbox.Audio;

namespace HedgehogEngine2;

/// <summary>One play of a cue. Stays valid while it loads, plays or fades out. Main thread only.</summary>
public sealed class CuePlayback : IValid
{
	/// <summary>How far ahead a repeat is handed to the mixer, which then starts it on the exact sample.</summary>
	const double Ahead = 0.25;

	/// <summary>One voice of the cue with this play's random volume and pitch.</summary>
	sealed class Part
	{
		public CuePlanVoice Voice;
		public float Gain, Ratio;
		public SoundFile File;
		public CueStream Stream;
		public double Next;      // seconds after the start
		public int Left;         // plays still to come, -1 = endless
		public bool Stopped;
		public int Distance;     // the control its own curve for the distance listens to, -1 = none
		public readonly List<(SoundHandle Handle, double Start)> Handles = new();
	}

	readonly List<Part> parts = new();
	readonly Dictionary<int, float> controls = new();
	CuePlace place;
	readonly CuePlace asked;    // the place as it was asked for, for the cue that plays at this one's end
	readonly Scene scene;       // where the voices are made: the scene of what the cue plays on
	GameObject anchor;          // stands in for a target when a cue repeats without end
	readonly float fadeIn;
	readonly bool music;
	double began = -1;
	double acted = -1;           // milliseconds after the start up to which its actions have run
	float level = 1, levelGoal = 1, levelStep; // a fade that another cue asked for; the step is per second
	bool over;

	internal He2Mount Mount { get; }
	internal CuePlan Plan { get; }

	public string Name => Plan.Name;
	public string Sheet => Plan.Sheet.FileName;

	/// <summary>True until the last voice is silent.</summary>
	public bool IsValid => !over;

	/// <summary>True once the waves are loaded and the first voice has been started.</summary>
	public bool Started => began >= 0;

	/// <summary>Seconds since the cue started.</summary>
	public double Time => began < 0 ? 0 : RealTime.NowDouble - began;

	public bool Stopping { get; private set; }

	/// <summary>Volume on top of the cue's own.</summary>
	public float Volume { get; set; } = 1;

	/// <summary>Speed on top of the cue's own.</summary>
	public float Pitch { get; set; } = 1;

	/// <summary>The engine's handles that are sounding now.</summary>
	public IEnumerable<SoundHandle> Handles => parts.SelectMany( p => p.Handles ).Select( h => h.Handle );

	internal CuePlayback( He2Mount mount, CuePlan plan, List<CuePlanVoice> voices, CuePlace place, Random random, float volume, float fadeIn, bool music )
	{
		Mount = mount;
		Plan = plan;
		Volume = volume;
		this.place = asked = place;
		scene = place.Target.IsValid() ? place.Target.Scene : Game.ActiveScene;
		this.fadeIn = fadeIn;
		this.music = music;

		// A random range set above several voices is drawn once for all of them.
		var drawn = new Dictionary<CuePlanRandom, (float Volume, float Cents)>();
		foreach ( var voice in voices )
		{
			float gain = voice.Volume * voice.SheetVolume, cents = voice.PitchCents;
			foreach ( var r in voice.Randoms )
			{
				if ( !drawn.TryGetValue( r, out var draw ) ) drawn[r] = draw = (r.DrawVolume( random ), r.DrawPitchCents( random ));
				gain *= draw.Volume;
				cents += draw.Cents;
			}
			parts.Add( new Part
			{
				Voice = voice,
				Gain = gain,
				Ratio = MathF.Pow( 2, cents / 1200 ),
				Next = voice.StartMs / 1000.0,
				Distance = place.Placed && voice.Is3D ? voice.DistanceControl( mount.Sounds?.Config ) : -1,
				Left = voice.RepeatPeriodMs <= 0 ? 1 : voice.RepeatCount < 0 ? -1 : voice.RepeatCount + 1,
			} );
		}
		// Repeats without end would go on in the next scene: an object of this one goes away with it and takes them along
		if ( place.Target is null && scene.IsValid() && parts.Any( p => p.Left < 0 ) )
		{
			using ( scene.Push() ) anchor = new GameObject( true, $"cue {plan.Name}" ) { Flags = GameObjectFlags.Hidden | GameObjectFlags.NotSaved, WorldPosition = place.Offset };
			this.place.Target = anchor;
			this.place.Offset = default;
		}
	}

	/// <summary>Sets one of the cue's own controls (speed of a rail grind, height of a wind noise...), usually 0..1.</summary>
	public void SetControl( int id, float value ) => controls[id] = value;

	/// <summary>Loads the waves on workers, then starts all voices together.</summary>
	internal async void Begin()
	{
		try
		{
			// All at once first; the second round only waits for them.
			foreach ( var part in parts ) if ( !CueWaves.IsStreamed( part.Voice ) ) _ = CueWaves.Get( Mount, part.Voice );
			foreach ( var part in parts )
			{
				if ( CueWaves.IsStreamed( part.Voice ) )
				{
					var opened = await CueStream.Open( part.Voice, Mount.Sounds.Key );
					// Stopped while it opened: nothing else would close it
					if ( over ) { opened.Close(); return; }
					part.Stream = opened;
				}
				else part.File = await CueWaves.Get( Mount, part.Voice );
			}
			await GameTask.MainThread();
			if ( over || Stopping || place.Placed && place.Target is not null && !place.Target.IsValid() ) { Drop(); return; }
			began = RealTime.NowDouble;
			Update( began );
		}
		catch ( TaskCanceledException ) { Drop(); }
		catch ( Exception e )
		{
			Log.Warning( e, $"Cue {Name} can't be played: {e.Message}" );
			Drop();
		}
	}

	internal void Update( double now )
	{
		if ( over || began < 0 ) return;
		if ( !scene.IsValid() ) { Drop(); return; }
		if ( place.Target is not null && !place.Target.IsValid() && !Stopping ) Stop();
		double time = now - began;
		level = level.Approach( levelGoal, levelStep * RealTime.Delta );
		foreach ( var action in Plan.Actions )
			if ( !Stopping && action.AtMs > acted && action.AtMs <= time * 1000 ) He2Audio.Act( this, action, asked );
		acted = time * 1000;
		bool alive = !Stopping && Plan.Actions.Any( a => a.AtMs > acted );
		foreach ( var part in parts )
		{
			while ( part.Left != 0 && !Stopping && !part.Stopped && part.Next <= time + (NeedsFrameStart( part ) ? 0 : Ahead) )
			{
				Play( part, time );
				part.Next += part.Voice.RepeatPeriodMs / 1000.0;
				if ( part.Left > 0 ) part.Left--;
			}
			if ( part.Voice.StopAtMs >= 0 && !part.Stopped && time >= part.Voice.StopAtMs / 1000.0 ) Release( part, -1 );

			part.Handles.RemoveAll( h => !h.Handle.IsValid() );
			if ( part.Handles.Count > 0 )
			{
				var (volume, pitch) = Now( part, time );
				foreach ( var (handle, start) in part.Handles )
				{
					float shape = part.Voice.Envelope is { SustainLevel: not null } e ? e.GainAt( Math.Max( 0, time - start ) * 1000 + (e.AttackMs ?? 0) ) : 1;
					if ( part.Stream is not null ) shape *= FadedIn( part, time - start );
					handle.Volume = volume * shape;
					handle.Pitch = pitch;
				}
			}
			alive |= part.Handles.Count > 0 || part.Left != 0 && !Stopping && !part.Stopped;
		}
		if ( !alive ) Drop();
	}

	/// <summary>A fade-in counts from the moment a voice is made, and a stream can't be told to wait: those are only made when they are due.</summary>
	static bool NeedsFrameStart( Part part ) => part.Stream is not null || part.Voice.Envelope?.AttackMs > 0;

	float FadeIn( Part part ) => Math.Max( fadeIn, (part.Voice.Envelope?.AttackMs ?? 0) / 1000f );

	/// <summary>The engine fades files in by itself but not streams, so their volume is raised here.</summary>
	float FadedIn( Part part, double seconds ) => FadeIn( part ) is > 0 and var fade ? (float)Math.Clamp( seconds / fade, 0, 1 ) : 1;

	/// <summary>Volume and speed this long after the start: the voice's own, the live curves', and the caller's.</summary>
	(float Volume, float Pitch) Now( Part part, double seconds )
	{
		float? Control( int id ) => id == part.Distance ? part.Voice.DistanceControlAt( FromListener( part ) ) : controls.TryGetValue( id, out float own ) ? own : He2Audio.Control( id );
		var (volume, cents) = part.Voice.EvaluateAisacs( Control, seconds * 1000 );
		foreach ( var name in part.Voice.GlobalAisacs )
		{
			if ( Mount.Sounds?.Config?.GlobalAisac( name ) is not { } curve ) continue;
			float x = Control( curve.ControlId ) ?? curve.StartControl;
			volume *= curve.VolumeAt( x );
			cents += curve.PitchAt( x );
		}
		return (part.Gain * volume * Volume * level * (Placed( part ) ? He2Sound.PlacedLevel : He2Sound.FlatLevel( part.Voice )), part.Ratio * MathF.Pow( 2, cents / 1200 ) * Pitch);
	}

	bool Placed( Part part ) => place.Placed && part.Voice.Is3D;

	/// <summary>Metres between a voice and the listener.</summary>
	float FromListener( Part part )
	{
		var at = part.Handles.Count > 0 ? part.Handles[^1].Handle.Position : place.Target.IsValid() ? place.Target.WorldTransform.PointToWorld( place.Offset ) : place.Offset;
		return Vector3.DistanceBetween( at, Sound.Listener.Position ) / He2Space.Scale;
	}

	/// <summary>Lets another cue's action bring it to a volume over some seconds.</summary>
	internal void FadeTo( float goal, float seconds ) => (levelGoal, levelStep) = (goal, seconds > 0 ? Math.Abs( goal - level ) / seconds : float.MaxValue);

	void Play( Part part, double time )
	{
		var (volume, pitch) = Now( part, Math.Max( part.Next, time ) );
		float delay = (float)Math.Max( 0, part.Next - time );
		// A new handle belongs to whatever scene is active, and this runs from a loop of no scene in particular
		using var pushed = scene.Push();
		var handle = part.Stream is not null ? part.Stream.Play( volume * FadedIn( part, 0 ), pitch ) : Sound.PlayFile( part.File, volume, pitch, delay, FadeIn( part ) );
		if ( !handle.IsValid() ) return;
		if ( part.Stream is null && part.Voice.SeekMs > 0 ) handle.Time = part.Voice.SeekMs / 1000f;
		He2Sound.Setup( handle, part.Voice, Placed( part ), music );
		if ( part.Distance >= 0 ) handle.DistanceAttenuation = false; // its own curve says how loud it is from there
		if ( Placed( part ) )
		{
			if ( place.Target is not null )
			{
				handle.Parent = place.Target;
				handle.LocalTransform = new Transform( place.Offset );
				handle.FollowParent = true;
				handle.Position = place.Target.WorldTransform.PointToWorld( place.Offset );
			}
			else handle.Position = place.Offset;
		}
		part.Handles.Add( (handle, Math.Max( part.Next, time )) );
	}

	void Release( Part part, float fade )
	{
		part.Stopped = true;
		if ( fade < 0 ) fade = (part.Voice.Envelope?.ReleaseMs ?? 0) / 1000f;
		foreach ( var (handle, _) in part.Handles ) handle.Stop( Math.Max( fade, He2Sound.ShortestFade ) );
	}

	/// <summary>
	/// Ends the cue: every voice fades over its own release, or over <paramref name="fade"/> seconds when given. Some cues
	/// have another one that plays at their end (a door coming to rest); it starts now.
	/// </summary>
	public void Stop( float fade = -1 ) => Stop( fade, endCues: true );

	internal void Stop( float fade, bool endCues )
	{
		if ( over || Stopping ) return;
		Stopping = true;
		if ( began < 0 ) { Drop(); return; }
		foreach ( var part in parts ) Release( part, fade );
		if ( !endCues ) return;
		foreach ( var action in Plan.StopActions ) He2Audio.Act( this, action, asked );
	}

	/// <summary>Ends it at once, without a fade.</summary>
	internal void Drop()
	{
		if ( over ) return;
		over = true;
		foreach ( var part in parts )
		{
			foreach ( var (handle, _) in part.Handles )
			{
				if ( !handle.IsValid() ) continue;
				// A handle that is already fading ignores another Stop, and would sound on under a closed stream
				if ( Stopping || part.Stopped ) handle.Finished = true;
				else handle.Stop( He2Sound.ShortestFade );
			}
			part.Handles.Clear();
			part.Stream?.Close();
		}
		anchor?.Destroy();
		anchor = null;
	}
}

/// <summary>How a voice of the game maps to an engine sound.</summary>
static class He2Sound
{
	/// <summary>Seconds a voice without a release fades over when stopped, so it doesn't end in a click.</summary>
	public const float ShortestFade = 0.01f;

	/// <summary>The game's runtime puts a mono wave straight ahead at -3 dB on each speaker; the engine plays it at full level on both.</summary>
	const float MonoLevel = 0.70710678f;

	/// <summary>Level of a sound placed in the world.</summary>
	public const float PlacedLevel = 1;

	public static float FlatLevel( CuePlanVoice voice ) => voice.Channels == 1 && !CueWaves.IsPanned( voice ) ? MonoLevel : 1;

	static readonly Curve down = new( Line( 0, 1 ), Line( 1, 0 ) );
	static readonly Curve up = new( Line( 0, 0 ), Line( 1, 1 ) );
	static readonly Dictionary<float, Curve> falloffs = new();

	static Curve.Frame Line( float time, float value ) => new( time, value ) { Mode = Curve.HandleMode.Linear };

	public static void Setup( SoundHandle handle, CuePlanVoice voice, bool placed, bool music )
	{
		handle.Fadein = up;
		handle.Fadeout = down;
		handle.TargetMixer = Mixer.FindMixerByName( music || voice.CategoryName == "bgm" ? "music" : voice.IsInCategory( "system_se" ) || voice.IsInCategory( "system_se1" ) ? "ui" : "game" );
		handle.AirAbsorption = false;
		handle.OcclusionEnabled = false;
		handle.DopplerScale = 0;
		// The first of the game's two rooms; Sonic Frontiers calls it by its content
		float reverb = placed ? voice.SendLevel( "BUS1", voice.SendLevel( "BUS1_reverb_01", 0 ) ) : 0;
		handle.ReverbEnabled = reverb > 0;
		handle.Reverb = reverb;
		if ( !placed )
		{
			handle.SpacialBlend = 0;
			handle.DistanceAttenuation = false;
			handle.ListenLocal = music;
			return;
		}
		float min = voice.MinDistance ?? 0, max = Math.Max( voice.MaxDistance ?? 0, min + 0.01f );
		handle.Distance = max * He2Space.Scale;
		handle.FalloffMode = SoundFalloffMode.Curve;
		handle.Falloff = Falloff( min / max );
	}

	/// <summary>The game's attenuation as an engine curve over 0..max distance, by how much of that is full volume.</summary>
	static Curve Falloff( float full )
	{
		if ( falloffs.TryGetValue( full, out var curve ) ) return curve;
		const int Steps = 24;
		var frames = new List<Curve.Frame>();
		if ( full > 0 ) frames.Add( Line( 0, 1 ) );
		for ( int i = 0; i < Steps; i++ )
		{
			float x = full + (1 - full) * i / Steps;
			frames.Add( Line( x, CuePlanVoice.DistanceGain( x, full, 1 ) ) );
		}
		frames.Add( Line( 1, 0 ) );
		return falloffs[full] = new Curve( frames );
	}
}
