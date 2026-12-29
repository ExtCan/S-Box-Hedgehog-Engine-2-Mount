using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;
using HedgehogEngine2.Formats.Materials;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

// What is heard and seen of his moves: the marks on his animations, and the sets the game starts from code.
public sealed partial class PlayableCharacter
{
	/// <summary>What the ground under him is made of; footsteps and dust depend on it.</summary>
	public CollisionMaterial Underfoot { get => (CollisionMaterial)GroundNumber; set => GroundNumber = (int)value; }
	/// <summary>The engine sends no enumerations of a mount.</summary>
	[Sync] int GroundNumber { get; set; }

	/// <summary>What the marks on his own clips and on those of the ball have started.</summary>
	readonly Dictionary<HedgehogAnimator, ClipEffects> started = new();
	/// <summary>Effects and sets of them the game keeps going from code, by name.</summary>
	readonly Dictionary<string, List<HedgehogEffect>> shown = new();
	HedgehogTrail trail;
	bool paced;
	float gauge = float.MaxValue;
	int rings = int.MaxValue;
	HedgehogEffect glint;
	HighlightOutline edge;
	/// <summary>How bright the line around him is, where 1 is white.</summary>
	Vector3 edgeLight;
	/// <summary>The move and the boost everyone saw a frame ago.</summary>
	MoveState lastMove;
	bool lastBoost;

	/// <summary>He has filled his Chaos gauge: sparks surround him until he uses it.</summary>
	[Sync] public bool GaugeFull { get; set; }

	internal PacArchive Home => Character.LastIndexOf( '/' ) is var cut and > 0 ? Host?.Library.Get( Character[..cut] ) : null;

	/// <summary>Follows a machine: the marks on its clips are dust, sparks and footsteps.</summary>
	void Listen( HedgehogAnimator from )
	{
		if ( Application.IsHeadless ) return;
		if ( from == animator && Host is { } game ) _ = He2Effects.Preload( game, Home, [.. Kit.Effects, RailSparks, RailLanding, WallKick, RingGlint, .. SetOf( ShoeFire )?.Emitters.Select( e => e.EffectName ) ?? []] );
		var clips = started[from] = new ClipEffects( from, () => Sets( from ), entry => Emit( from.Renderer, entry ), Voice );
		// Switched off and on again he is listened to afresh, and this one has nothing to say any more.
		from.Happened += e =>
		{
			if ( started.GetValueOrDefault( from ) != clips ) return;
			clips.Heard( e );
			// The moment a spear leaves his hand.
			if ( e is { Kind: Formats.AnimGraph.MotionEventKind.Hit, Trigger: { TriggerType: "STATE_ACTION", Name: "spear" } } && Host is { } host )
				He2Effects.PlayOnBone( from.Renderer, "Eff_Hand_R", host, Home, Kit.SpearHand );
		};
	}

	/// <summary>A footstep or another sound of a clip, by what he walks on and how fast he is.</summary>
	CuePlayback Voice( string cue )
	{
		if ( Host is not { } host ) return null;
		const string Walk = "sd_walk";
		if ( cue.StartsWith( Walk, StringComparison.Ordinal ) && Numbers?.Jog is { } jog )
		{
			// His clips only name the steps of walking.
			float speed = Speed.Length / He2Space.Scale;
			if ( speed > jog.SkatingStartSpeed ) cue = "sd_skate";
			else if ( speed > jog.MaxSpeed ) cue = "sd_run" + cue[Walk.Length..];
		}
		return He2Audio.PlayOn( host, Own( host, OnGround( cue, "_dirt", Steps( Underfoot ).Sound, c => He2Audio.Find( host, c, Home ).Sheet is not null ) ), Body, default, 1, Home );
	}

	/// <summary>Where a sound or line of his is, for games that give several characters the same names. The rest is looked for everywhere.</summary>
	string Own( He2Mount host, string cue )
	{
		if ( Kit.Sounds is null ) return cue;
		foreach ( var sheet in new[] { Kit.Sounds, $"{Kit.Lines}_{host.Sounds?.Language}" } )
			if ( He2Audio.Find( host, $"{sheet}/{cue}" ).IsValid ) return $"{sheet}/{cue}";
		return cue;
	}

	EffdbFile Sets( HedgehogAnimator from ) => NpcFiles.Effects( Host, Home, from == rolling ? from.Machine : Machine );

	HedgehogEffect Emit( SkinnedModelRenderer body, EffdbEmitter entry ) => He2Effects.Play( body, Host, Home, entry, Fitting( entry.EffectName ) );

	string Fitting( string effect ) => OnGround( effect, "_ge01", Steps( Underfoot ).Effect, n => He2Effects.Exists( Host, Home, n ) );

	EffdbEmitterSet SetOf( string name ) => Sets( animator )?.FindSet( $"trg_{Machine}@{name}" );

	/// <summary>One of the sets of effects the game starts from code.</summary>
	List<HedgehogEffect> StartSet( string name ) => SetOf( name ) is { } set ? set.Emitters.Select( e => Emit( animator.Renderer, e ) ).ToList() : [];

	/// <summary>The same around the ball.</summary>
	List<HedgehogEffect> StartOnBall( string name ) =>
		rolling.IsValid() && Kit.Ball is var ball && Sets( rolling )?.FindSet( $"trg_{NameOf( ball?.Model ?? Character + "spin" )}@{name}" ) is { } set ? set.Emitters.Select( e => Emit( rolling.Renderer, e ) ).ToList() : [];

	/// <summary>An effect the game starts from code by itself: at his feet, or so many metres above them.</summary>
	HedgehogEffect Start( string effect, float above = 0 ) => He2Effects.PlayOn( Body, Host, Home, Fitting( effect ), new Transform( Vector3.Up * above * He2Space.Scale ) );

	/// <summary>The name for the ground he is on, if the game has one, else the one for earth.</summary>
	static string OnGround( string name, string plain, string other, Func<string, bool> exists ) =>
		other is not null && name is not null && name.EndsWith( plain, StringComparison.Ordinal ) && name[..^plain.Length] + other is var fitting && exists( fitting ) ? fitting : name;

	/// <summary>The game's table of endings by material.</summary>
	static (string Effect, string Sound) Steps( CollisionMaterial ground ) => ground.ToString().ToUpperInvariant().Replace( "_", "" ) switch
	{
		"STONE" or "FLOWER0" => ("_st01", "_conc"),
		"WOOD" => (null, "_wood"),
		"GRASS" => ("_gr01", "_gras"),
		"IRON" => ("_mt01", "_mtlp"),
		"SAND" => ("_sa01", "_sand"),
		"GLASS" => ("_gl01", "_glass"),
		"SNOW" => ("_sn01", "_snow"),
		"WATER" or "MUDWATER" => ("_wt01", "_watr"),
		"FLOWER1" => ("_fw02", "_flower"),
		"FLOWER2" => ("_fw03", "_flower"),
		"DEADLEAVES" => ("_gr03", "_gras"),
		"WIREMESH" => (null, "_wire"),
		"DRYGRASS" => ("_gr02", "_gras"),
		"RELIC" => (null, "_relic"),
		"GIANT" => (null, "_giant"),
		"WET1" or "WET2" or "WET3" or "WET4" => ("_we01", null),
		_ => default,
	};

	/// <summary>Every frame: ends what belongs to something that is over, and starts what lasts as long as something goes on.</summary>
	void ShowEffects()
	{
		if ( Application.IsHeadless ) return;
		if ( !IsProxy && motion is not null ) LookAtTarget();
		if ( animator.IsValid() && Host is not null ) ShowWarp();
		Roll( Rolled );
		foreach ( var clips in started.Values ) clips.Step( CameraDelta );
		EndSounds();
		if ( !IsProxy && motion is not null )
		{
			// One that is full from the beginning, as it is outside the stages, is nothing he has earned.
			bool full = motion.ChaosGauge >= motion.Rules.TimeStop.GaugeMax;
			GaugeFull = full && (GaugeFull || gauge < motion.Rules.TimeStop.GaugeMax);
			gauge = motion.ChaosGauge;
			if ( Rings > rings ) Glint();
			rings = Rings;
		}
		if ( animator.IsValid() && Host is { } host ) ShowMoves( host );

		// While the world stands still, what surrounds him runs on with him.
		float pace = CameraDelta / MathF.Max( Time.Delta, 1e-6f );
		if ( pace == 1 && !paced ) return;
		paced = pace != 1;
		foreach ( var effect in Body.GetComponentsInChildren<HedgehogEffect>() ) effect.Speed = pace;
		if ( rolling.IsValid() ) rolling.Pace = pace;
	}

	// Effects the game's code names itself.
	const string RailSparks = "ef_pl_grind01", RailLanding = "ef_pl_grind_land01",
		WallKick = "ef_ft_wallkick_ge01", RingGlint = "ef_ob_ring_get01";
	/// <summary>What Movie Shadow draws through the air in a homing attack, where the others leave streaks.</summary>
	const string FilmTrail = "ef_msd_spinatk02";

	/// <summary>The sets around him while he boosts: on the ground, in the air, and with all Rings.</summary>
	static readonly string[] Auras = ["dash_loop", "air_dash_loop", "powdash_loop"];

	/// <summary>The jets of air shoes: five to a sole. Characters who run have no such set.</summary>
	const string ShoeFire = "footfire01";
	/// <summary>Metres a second forwards at which the jets light, and at which they go out again.</summary>
	const float JetsLight = 20, JetsOut = 10;

	/// <summary>The jets burn only while he skates on the ground, boosting or not: a jump, a drift, a brake or a slide puts them out.</summary>
	bool Burns( bool already ) => State == MoveState.Run && Vector3.Dot( Speed, Body.WorldRotation.Forward ) / He2Space.Scale > (already ? JetsOut : JetsLight);

	/// <summary>The effects his clips say nothing about: the game starts and ends them with his moves.</summary>
	void ShowMoves( He2Mount host )
	{
		bool loose = Loose( State ), spins = State == MoveState.SpinDash;
		var aura = Kit.Aura( Boosting && !spins, loose, PowerBoosting );
		foreach ( var name in Auras ) Keep( name, name == aura, StartSet );
		Keep( "spinboost_charge", State == MoveState.SpinCharge, StartOnBall );
		Keep( "spinboost_loop", spins && Boosting && !PowerBoosting, StartOnBall );
		Keep( "spinboost_pow_loop", spins && Boosting && PowerBoosting, StartOnBall );
		Keep( "aura_lightgauge", GaugeFull, StartSet );
		Keep( ShoeFire, Burns( shown.ContainsKey( ShoeFire ) ), StartSet );
		ShowEdge();
		Keep( RailSparks, State == MoveState.Grind, n => [Start( n )] );
		bool film = Home?.Find( FilmTrail, "cemt" ) is not null;
		bool ball = State == MoveState.Homing && !Warps;
		Keep( FilmTrail, film && ball, n => [Start( n, 0.25f )] );
		trail ??= new HedgehogTrail( host, Home, Table, Kit.Streaks );
		// A spring he came at sends him off from its own place.
		if ( State == MoveState.Launched && lastMove != State ) trail.Forget();
		trail.Step( Scene, !film && (ball || State is MoveState.JumpDash or MoveState.Stomp), Body.WorldPosition + Body.WorldRotation.Up * FeetBelow, Body.WorldRotation, CameraDelta );

		// Where the air has a set of its own, the burst belongs to that.
		if ( Boosting && !lastBoost && (!loose || Kit.AirAura == "dash_loop") ) Start( Kit.Burst( mode, spins, PowerBoosting ) );
		if ( State != lastMove )
		{
			if ( State == MoveState.Grind ) Start( RailLanding );
			if ( State == MoveState.WallJump && !Rolled ) Start( WallKick );
			if ( State == MoveState.DoubleJump && rolling.IsValid() && Kit.SecondJump is { } swing ) He2Effects.PlayOnBone( rolling.Renderer, "Reference", host, Home, swing );
			if ( Loose( lastMove ) && OnFeet( State ) )
			{
				StartSet( "jump_e" );
				// Only the clip for landing on the spot has the sound.
				if ( State != MoveState.Stand ) Voice( Kit.LandSound );
			}
		}
		(lastMove, lastBoost) = (State, Boosting);
	}

	/// <summary>
	/// The line of light around him while his gauge is full; the ball has none. The game draws a glowing double of him, blurs it
	/// and keeps what lies outside him. The engine's outline looks the same. By eye from the game: how much of the glow is
	/// left in the line, and that it gets thinner the smaller he is on the screen.
	/// </summary>
	void ShowEdge()
	{
		const float Left = 0.33f;
		bool on = GaugeFull && !Rolled && !gone;
		if ( on && !edge.IsValid() && Home?.Find( NameOf( Character ) + "_aurabody", "material" ) is { } file )
		{
			var glow = MaterialFile.Read( file.Read(), file.Name );
			var color = glow.GetFloat4( "diffuse" );
			edgeLight = new Vector3( color.X, color.Y, color.Z ) * glow.GetFloat4( "Luminance" ).X * Left;
			edge = Body.AddComponent<HighlightOutline>();
			(edge.OverrideTargets, edge.Targets, edge.ObscuredColor) = (true, [animator.Renderer], Color.Transparent);
		}
		if ( !edge.IsValid() ) return;
		edge.Enabled = on;
		if ( !on || Scene.Camera is not { } camera ) return;
		var light = edgeLight * EffectLight.White( Scene );
		edge.Color = new Color( light.x, light.y, light.z );
		// The part of the picture's height that he takes up
		float metre = camera.PointToScreenNormal( Middle + camera.WorldRotation.Up * He2Space.Scale ).y - camera.PointToScreenNormal( Middle ).y;
		edge.Width = 0.06f + 0.55f * Math.Clamp( MathF.Abs( metre ), 0, 1 );
	}

	/// <summary>Something that is on exactly as long as its reason.</summary>
	void Keep( string name, bool on, Func<string, List<HedgehogEffect>> start )
	{
		if ( on && !shown.ContainsKey( name ) ) shown[name] = start( name );
		else if ( !on && shown.Remove( name, out var old ) )
			foreach ( var effect in old ) if ( effect.IsValid() ) effect.Stop();
	}

	static bool Loose( MoveState move ) => move is MoveState.Jump or MoveState.DoubleJump or MoveState.Fall or MoveState.AirBoost or MoveState.JumpDash or MoveState.Homing or MoveState.Bounce or MoveState.Stomp or MoveState.Launched or MoveState.WallJump or MoveState.WallLeave;

	static bool OnFeet( MoveState move ) => move is MoveState.Stand or MoveState.Run or MoveState.Brake or MoveState.QuickTurn or MoveState.Squat or MoveState.Slide or MoveState.Slip or MoveState.Spin or MoveState.Step or MoveState.Drift;

	/// <summary>This one has an end, but the game breaks it off with the move.</summary>
	string HomingSound => Kit.HomingSound;

	/// <summary>Sounds that end with something, and the move each belongs to.</summary>
	readonly List<(CuePlayback Sound, bool Boost, MoveState Move, RealTimeSince Age)> lasting = new();

	/// <summary>A sound of a move, for everyone. One without an end goes on as long as the move.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Say( string cue, int move = 0 )
	{
		if ( Application.IsHeadless || Host is not { } host || !Body.IsValid() ) return;
		var own = Own( host, cue );
		var made = He2Audio.PlayOn( host, own, Body, default, 1, Home );
		if ( cue == HomingSound || He2Audio.Find( host, own, Home ).Cue?.IsInfinite == true ) lasting.Add( (made, Kit.BoostSounds.Contains( cue ), (MoveState)move, 0) );
	}

	void EndSounds()
	{
		for ( int i = lasting.Count - 1; i >= 0; i-- )
		{
			var (sound, boost, move, age) = lasting[i];
			// On other machines the move arrives a moment after its sound.
			if ( (boost ? Boosting : State == move) || age < 0.2f && IsProxy ) continue;
			sound?.Stop();
			lasting.RemoveAt( i );
		}
	}

	/// <summary>
	/// By eye from the game: the sparks of a ring make an upright circle around his body, while by the file alone they would lie
	/// flat at his feet.
	/// </summary>
	static readonly Transform AroundHim = new( new Vector3( -0.3f, 0, 0.4f ) * He2Space.Scale, Rotation.FromPitch( 90 ) );

	/// <summary>The sparkle of a ring he got. The game shows one of them at a time.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Glint()
	{
		if ( !Application.IsHeadless && !glint.IsValid() && animator.IsValid() && Host is { } host ) glint = He2Effects.PlayOnBone( animator.Renderer, "Eff_Cmn", host, Home, RingGlint, AroundHim );
	}

	/// <summary>One of the sets, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Flash( string set )
	{
		if ( !Application.IsHeadless && animator.IsValid() ) Keep( set, true, StartSet );
	}

	void Silence()
	{
		foreach ( var clips in started.Values ) clips.Stop();
		foreach ( var effect in shown.Values.SelectMany( s => s ) ) if ( effect.IsValid() ) effect.Stop();
		foreach ( var (sound, _, _, _) in lasting ) sound?.Stop();
		trail?.Clear();
		if ( edge.IsValid() ) edge.Destroy();
		started.Clear();
		shown.Clear();
		lasting.Clear();
		(animator, rolling) = (null, null);
	}

	/// <summary>What happened in a step of the movement.</summary>
	void Hear( IReadOnlyList<Characters.MotionEvent> events )
	{
		foreach ( var e in events )
			switch ( e.Kind )
			{
				case Characters.MotionEventKind.Action:
					animator?.SetState( e.Name, true );
					break;
				case Characters.MotionEventKind.Sound:
					if ( e.Name == HomingSound ) Warps = Kit.Chaos && motion.State == MoveState.Homing && aim is { Id: not null, TakesOver: false };
					Say( e.Name == HomingSound && Warps ? "sd_telepo_in" : e.Name, (int)motion.State );
					break;
				case Characters.MotionEventKind.Hit:
					Arrive( e.Target );
					break;
				case Characters.MotionEventKind.Spear:
					Throw( e.Target );
					break;
				case Characters.MotionEventKind.RingsLost:
					DropRings( e.Amount );
					break;
				case Characters.MotionEventKind.TimeStopped:
					HoldTime( true );
					break;
				case Characters.MotionEventKind.TimeResumed:
					HoldTime( false );
					break;
			}
	}
}
