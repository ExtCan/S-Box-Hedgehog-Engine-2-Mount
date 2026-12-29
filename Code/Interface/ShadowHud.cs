using System;
using HedgehogEngine2.Formats.Interface;

namespace HedgehogEngine2.Interface;

/// <summary>What the numbers and gauges of an act show.</summary>
struct ActValues
{
	public int Rings;
	/// <summary>Seconds since the act began.</summary>
	public float Time;
	/// <summary>From 0 to 1.</summary>
	public float Boost, Chaos;
	public bool TimeStopped;
	/// <summary>Seconds until time goes on, and where the number for them belongs, in pixels.</summary>
	public float StoppedFor;
	public Vector2 Above;
	/// <summary>Chaos Control is switched off, or was asked for before the gauge was full.</summary>
	public bool ChaosLocked, ChaosRefused;
	public Texture BoostKey, ChaosKey;
	/// <summary>From 0 to 1, below 0 without a boss.</summary>
	public float BossLife;
	public string BossName;
}

/// <summary>
/// The screen of an act in SONIC X SHADOW GENERATIONS: rings, time, boost, the gauge of Chaos Control and the cursors on what he
/// can attack. Pictures, places and animations are the game's own, read from its files. When it plays which follows its program
/// where that can be read; for Chaos Control at work and for the cursors only the names of the animations say it.
/// </summary>
sealed class ShadowHud
{
	const string Archive = "ui/ui_gamemodestage";

	/// <summary>The layers of the game's layout that an ordinary act shows, and where they go when the window isn't 16:9.</summary>
	static readonly (string Place, string Layer, Vector2 Edge)[] parts =
	[
		("lay_ingame_ring", "ref_ingame_ring", new( -1, 1 )),
		("lay_ingame_timer", "ref_ingame_timer", new( -1, 1 )),
		("lay_ingame_boost_gauge", "ref_ingame_boost_gauge", new( -1, -1 )),
		("lay_ingame_boost_gauge", "ref_ingame_boost_gauge_gain_eff", new( -1, -1 )),
		("lay_ingame_light_gauge", "ref_ingame_light_gauge_shake", new( 0, -1 )),
		("lay_lightgauge_timer", "ref_chaoscontrol_timer", default),
	];

	public const string Homing = "HomingAttack", Spear = "chaos_spear_Attack";

	/// <summary>Below this share of the gauge the bar shakes while it empties, and below this one its plate warns. The program's own values.</summary>
	const float ShakesBelow = 0.5f, WarnsBelow = 0.1f;

	/// <summary>Seconds after the last change until the flame at the bar's tip goes out and the shaking stops, and how long the other gauge takes to a new value.</summary>
	const float FlameTime = 0.2f, ShakeTime = 0.3f, FillTime = 0.2f;

	/// <summary>How long what a boss has lost stays visible, how much of the gauge it then runs out by in a second, and how long the empty gauge stays. Estimated.</summary>
	const float LostTime = 0.6f, LostSpeed = 0.5f, BeatenTime = 1;

	readonly InterfaceFiles files;
	SurfRideProject cursorLayers;
	InterfaceLayer screen, ring, timer, boost, plate, loss, flame, gained, chaos, blue, chaosGained, shaken, cover, countdown;
	InterfaceContent ringNumber, clock, hundredths, tens, tenths, boostKey, chaosKey;
	int countdownPlace;
	InterfaceLayer bossLife, bossGauge, bossLost;
	InterfaceContent bossName;
	string bossCalled;
	float bossShown, bossLeft, sinceBossHit;

	int rings = -1;
	float boostShown = -1, sinceSpent = 10, chaosShown = -1, chaosFrom, chaosTo, sinceChaos, stoppedAt;
	bool stopped, locked, full;

	public ShadowHud( He2Mount host )
	{
		files = host.Interface;
		_ = Load();
	}

	/// <summary>It has been read and can be drawn.</summary>
	public bool Ready => screen is not null;

	/// <summary>The game's files don't have it, or not in a way that can be read: then something else has to show what he has.</summary>
	public bool Failed { get; private set; }

	async Task Load()
	{
		try
		{
			var stage = await files.Open( Archive, "ui_ingame" );
			if ( stage?.Layer( "ingame_layout" ) is not { } layout )
			{
				Failed = true;
				return;
			}
			await files.Load( Archive, parts.Select( p => stage.Layer( p.Layer ) ) );
			Begin( new InterfaceLayer( layout ) );
			// What isn't needed at once comes after what is.
			if ( await files.Open( Archive, "ui_lockoncursor" ) is { } cursors )
			{
				await files.Load( Archive, [cursors.Layer( Homing ), cursors.Layer( Spear )] );
				cursorLayers = cursors;
			}
			if ( (await files.Open( Archive, "ui_bosslife" ))?.Layer( "LifeGauge" ) is { } life )
			{
				await files.Load( Archive, [life] );
				BeginBoss( new InterfaceLayer( life ) );
			}
		}
		catch ( Exception e )
		{
			Failed = screen is null;
			Log.Warning( $"The game's HUD can't be shown: {e.Message}" );
		}
	}

	void Begin( InterfaceLayer all )
	{
		foreach ( var inner in all.Inside )
			if ( inner is not null ) inner.Shown = parts.Any( p => p.Layer == inner.Layer.Name );
		(ring, timer, boost, gained) = (all.Find( "ref_ingame_ring" ), all.Find( "ref_ingame_timer" ), all.Find( "ref_ingame_boost_gauge" ), all.Find( "ref_ingame_boost_gauge_gain_eff" ));
		(plate, loss, flame) = (boost.Find( "ref_ingame_boost_gauge_plate" ), boost.Find( "ref_ingame_boost_gauge_loss" ), boost.Find( "ref_ingame_boost_gauge_boost_eff" ));
		shaken = all.Find( "ref_ingame_light_gauge_shake" );
		(chaos, blue, chaosGained, cover) = (shaken.Find( "ref_ingame_light_gauge" ), shaken.Find( "ref_ingame_light_gauge_blue" ), shaken.Find( "ref_ingame_light_gauge_gain_eff" ), shaken.Find( "ref_ingame_light_gauge_cover" ));
		countdown = all.Find( "ref_chaoscontrol_timer" );
		(ringNumber, clock, hundredths) = (ring.Content( "num_ring" ), timer.Content( "num_timer_1" ), timer.Content( "num_timer_2" ));
		(tens, tenths, countdownPlace) = (countdown.Content( "num_count_10" ), countdown.Content( "num_count_01" ), countdown.Layer.Cast( "pos" ));
		(boostKey, chaosKey) = (boost.Content( "sysf_guide_1" ), chaos.Content( "sysf_guide_1" ));
		if ( boost.Content( "sysf_boost" ) is { } name ) name.Words = "Boost";
		if ( chaos.Content( "sysf_light_gauge" ) is { } other ) other.Words = "Chaos Control";
		// Left out where the game has nothing to say with them: a second key, and the effects until something happens.
		chaos.Content( "sysf_guide_2" );
		(gained.Shown, flame.Shown, chaosGained.Shown, cover.Shown, countdown.Shown, blue.Shown) = (false, false, false, false, false, false);
		timer.Play( "in", "loop" );
		shaken.Play( "loop" );
		boost.Play( "in", "loop" );
		plate.Play( "loop" );
		loss.Play( "loop" );
		screen = all;
	}

	void BeginBoss( InterfaceLayer all )
	{
		(bossGauge, bossLost) = (all.Find( "ref_LifeGauge_gauge" ), all.Find( "ref_LifeGauge_gauge_sub" ));
		bossName = all.Find( "ref_bossname" )?.Content( "sysf_name" );
		if ( all.Find( "ref_LifeGauge_gauge_max" ) is { } whole ) whole.Shown = false;
		if ( bossGauge is null || bossLost is null ) return;
		bossGauge.Play( "loop" );
		bossLost.Play( "loop" );
		(all.Shown, bossLife) = (false, all);
	}

	/// <summary>Moves everything on by a moment and draws it.</summary>
	public void Draw( Painter hud, PlayableCharacter who, in ActValues now, float seconds )
	{
		if ( screen is null ) return;
		Vector2 window = hud.Bounds.Size;
		float size = MathF.Min( window.x / SurfRideProject.ScreenWidth, window.y / SurfRideProject.ScreenHeight );
		ShowRings( now.Rings );
		ShowTime( now );
		ShowBoost( Math.Clamp( now.Boost, 0, 1 ), seconds );
		ShowChaos( now, seconds );
		ShowCountdown( now, window, size );
		ShowBoss( now, seconds );
		(boostKey.Picture, chaosKey.Picture) = (now.BoostKey, now.ChaosKey);
		screen.Step( seconds * 60 );

		DrawCursors( hud, who, size, seconds );
		// The game's screen is 16:9. On another one everything keeps its distance to the edge it is at.
		Vector2 spare = (window / size - new Vector2( SurfRideProject.ScreenWidth, SurfRideProject.ScreenHeight )) / 2;
		foreach ( var (place, _, edge) in parts )
		{
			int cast = screen.Layer.Cast( place );
			if ( cast < 0 ) continue;
			var start = screen.Layer.Casts[cast].Start.Position;
			screen.Casts[cast].Position = new System.Numerics.Vector2( start.X + edge.x * spare.x, start.Y + edge.y * spare.y );
		}
		InterfacePainter.Draw( hud, files, screen, InterfacePlace.On( window / 2, size ) );
		if ( bossLife is not null ) InterfacePainter.Draw( hud, files, bossLife, InterfacePlace.On( new Vector2( window.x / 2, window.y / 2 - spare.y * size ), size ) );
	}

	void ShowRings( int count )
	{
		count = Math.Clamp( count, 0, 999 );
		if ( count == rings ) return;
		string then = count > 0 ? "loop" : "loop_ring000";
		ring.Play( rings < 0 ? "in" : count > rings ? "get_ring" : "damage", then );
		rings = count;
		ringNumber?.Clear().Number( count, 3 );
	}

	void ShowTime( in ActValues now )
	{
		int all = Math.Min( (int)(now.Time * 100), 99 * 6000 + 5999 );
		clock?.Clear().Number( all / 6000, 2 ).Letter( ':' ).Number( all / 100 % 60, 2 ).Letter( '.' );
		hundredths?.Clear().Number( all % 100, 2 );
		if ( now.TimeStopped == timer.Plays( "loop_time_stop" ) ) return;
		if ( now.TimeStopped ) stoppedAt = timer.Plays( "loop" ) ? timer.Frame : 0;
		timer.Play( now.TimeStopped ? "loop_time_stop" : "loop", null, now.TimeStopped ? 0 : stoppedAt );
	}

	void ShowBoost( float value, float seconds )
	{
		const float Least = 0.0005f;
		float before = boostShown < 0 ? value : boostShown;
		bool spends = value < before - Least, gains = value > before + Least;
		sinceSpent = spends ? 0 : sinceSpent + seconds;
		if ( gains )
		{
			// Rings one after the other are one gain that gets longer, not many that all begin.
			if ( !gained.Shown || gained.Frame > 10 ) gained.Play( "in", "loop" );
			gained.Shown = true;
			gained.Set( "add_red_gauge", value * 600 );
			gained.Set( "volume_gain_eff", (value - before) * 600 );
		}
		else if ( gained.Shown && gained.Plays( "loop" ) ) gained.Shown = false;

		if ( spends && !flame.Plays( "in" ) && !flame.Plays( "loop" ) )
		{
			flame.Shown = true;
			flame.Play( "in", "loop" );
		}
		if ( sinceSpent > FlameTime && flame.Shown && !flame.Plays( "out" ) ) flame.Play( "out" );
		if ( flame.Plays( "out" ) && flame.Over ) flame.Shown = false;

		bool shakes = value < ShakesBelow && (spends || boost.Plays( "gauge_shake" ) && sinceSpent < ShakeTime);
		if ( shakes && !boost.Plays( "gauge_shake" ) ) boost.Play( "gauge_shake" );
		if ( !shakes && boost.Plays( "gauge_shake" ) ) boost.Play( "loop" );

		string mood = value is > 0 and < WarnsBelow ? "gauge_loss_loop" : "loop", state = value > 0 ? "normal_gauge" : "empty_gauge";
		foreach ( var part in (ReadOnlySpan<InterfaceLayer>)[plate, loss] )
		{
			if ( !part.Plays( mood ) ) part.Play( mood );
			part.Set( state, 0 );
		}
		if ( value != boostShown )
		{
			boost.Set( "volume_blue_gauge", 0 );
			boost.Set( "volume_add_gauge", 0 );
			boost.Set( "volume_red_gauge", value * 600 );
			boost.Set( state, 0 );
			// The bar has a least width, and what flows in it would show there.
			if ( boost.Layer.Cast( "eff_line" ) is var flow and >= 0 ) boost.Casts[flow].Shown = value > 0;
		}
		boostShown = value;
	}

	void ShowChaos( in ActValues now, float seconds )
	{
		float value = Math.Clamp( now.Chaos, 0, 1 );
		bool isFull = value >= 1;
		if ( chaosShown < 0 )
		{
			(chaosShown, chaosFrom, chaosTo, full) = (value, value, value, isFull);
			chaos.Play( "in", isFull ? "loop_max" : "loop" );
		}
		if ( now.TimeStopped != stopped )
		{
			stopped = now.TimeStopped;
			(blue.Shown, full) = (stopped, isFull && !stopped);
			if ( stopped ) blue.Play( "loop" );
			chaos.Play( stopped ? "loop_gauge_decrease" : full ? "loop_max" : "loop" );
		}
		if ( stopped )
		{
			(chaosShown, chaosFrom, chaosTo) = (value, value, value);
			chaos.Set( "volume_red_gauge", 0 );
			chaos.Set( "volume_blue_gauge", value * 100 );
			blue.Set( "volume_blue_gauge_increase", Math.Clamp( (1 - value) * 100, 0, 26 ) );
		}
		else
		{
			if ( value != chaosTo )
			{
				if ( value > chaosTo )
				{
					chaosGained.Shown = true;
					chaosGained.Set( "volume_gain_eff", (value - chaosTo) * 100 );
					chaosGained.Set( "add_red_gauge", value * 100 );
					chaosGained.Play( "in" );
				}
				(chaosFrom, chaosTo, sinceChaos) = (chaosShown, value, 0);
			}
			sinceChaos += seconds;
			chaosShown = MathX.Lerp( chaosFrom, chaosTo, Math.Clamp( sinceChaos / FillTime, 0, 1 ) );
			chaos.Set( "volume_blue_gauge", 0 );
			chaos.Set( "volume_red_gauge", chaosShown * 100 );
			if ( isFull != full )
			{
				full = isFull;
				if ( full ) chaos.Play( "gauge_max", "loop_max" );
				else chaos.Play( "loop" );
			}
		}
		if ( chaosGained.Shown && chaosGained.Over ) chaosGained.Shown = false;
		chaos.Set( full && !now.ChaosLocked ? "PRM_guide_on" : "PRM_guide_off", 0 );
		chaos.Set( "PRM_guide_1", 0 );

		if ( now.ChaosRefused && !shaken.Plays( "gauge_shake" ) ) shaken.Play( "gauge_shake", "loop" );
		if ( now.ChaosLocked != locked )
		{
			locked = now.ChaosLocked;
			cover.Shown = true;
			cover.Play( locked ? "in" : "out", locked ? "loop" : null );
		}
		if ( !locked && cover.Shown && cover.Over ) cover.Shown = false;
	}

	void ShowCountdown( in ActValues now, Vector2 window, float size )
	{
		if ( now.TimeStopped && (!countdown.Shown || countdown.Plays( "out" )) )
		{
			countdown.Shown = true;
			countdown.Play( "in", "loop" );
		}
		if ( !countdown.Shown ) return;
		if ( !now.TimeStopped && !countdown.Plays( "out" ) ) countdown.Play( "out" );
		if ( countdown.Plays( "out" ) && countdown.Over ) countdown.Shown = false;
		float left = Math.Clamp( now.StoppedFor, 0, 9.9f );
		tens?.Clear().Number( (int)left, 1 );
		tenths?.Clear().Number( (int)((left - (int)left) * 10 + 0.01f), 1 );
		var from = (now.Above - window / 2) / size;
		if ( countdownPlace >= 0 ) countdown.Casts[countdownPlace].Position = new System.Numerics.Vector2( from.x, 10 - from.y );
	}

	void ShowBoss( in ActValues now, float seconds )
	{
		if ( bossLife is null ) return;
		if ( now.BossLife > 0 && (!bossLife.Shown || bossLife.Plays( "out" )) )
		{
			bossLife.Shown = true;
			bossCalled = null;
			bossLife.Play( "in", "loop" );
		}
		if ( !bossLife.Shown ) return;
		if ( now.BossLife > 0 && now.BossName != bossCalled )
		{
			// Another one is nearer now: it hasn't lost what the first one had more than it.
			(bossCalled, bossShown, bossLeft) = (now.BossName, now.BossLife, now.BossLife);
			if ( bossName is not null ) bossName.Words = now.BossName;
		}
		sinceBossHit += seconds;
		if ( now.BossLife >= 0 )
		{
			if ( now.BossLife < bossShown - 0.0005f )
			{
				sinceBossHit = 0;
				if ( !bossLife.Plays( "in" ) ) bossLife.Play( "damage", "loop" );
			}
			bossShown = now.BossLife;
		}
		if ( sinceBossHit > LostTime ) bossLeft = MathX.Approach( bossLeft, bossShown, seconds * LostSpeed );
		bossGauge.Set( "size", bossShown * 100 );
		bossLost.Set( "size", bossLeft * 100 );
		if ( (now.BossLife < 0 || now.BossLife == 0 && sinceBossHit > BeatenTime) && !bossLife.Plays( "out" ) ) bossLife.Play( "out" );
		bossLife.Step( seconds * 60 );
		if ( bossLife.Plays( "out" ) && bossLife.Over ) bossLife.Shown = false;
	}

	// ---------------------------------------------------------------- cursors

	sealed class Cursor
	{
		public string Kind;
		public object Target;
		public Vector3 Point;
		public InterfaceLayer Layer;
		public bool Wanted;
	}

	/// <summary>Those in use, and those that have been: a new target takes one of them again.</summary>
	readonly List<Cursor> cursors = new();

	/// <summary>Has to be said for every target in every picture. When it isn't any more, its cursor leaves the way the game's does.</summary>
	public void Mark( string kind, object target, Vector3 point )
	{
		if ( screen is null || cursorLayers?.Layer( kind ) is not { } layer ) return;
		Cursor free = null;
		foreach ( var cursor in cursors )
		{
			if ( cursor.Kind != kind ) continue;
			if ( cursor.Target is null ) free ??= cursor;
			else if ( Equals( cursor.Target, target ) && !cursor.Layer.Plays( "out" ) )
			{
				(cursor.Point, cursor.Wanted) = (point, true);
				return;
			}
		}
		if ( free is null ) cursors.Add( free = new Cursor { Kind = kind, Layer = new InterfaceLayer( layer ) } );
		(free.Target, free.Point, free.Wanted) = (target, point, true);
		free.Layer.Play( "in", "loop" );
	}

	void DrawCursors( Painter hud, PlayableCharacter who, float size, float seconds )
	{
		foreach ( var cursor in cursors )
		{
			if ( cursor.Target is null ) continue;
			if ( !cursor.Wanted && !cursor.Layer.Plays( "out" ) ) cursor.Layer.Play( "out" );
			cursor.Wanted = false;
			cursor.Layer.Step( seconds * 60 );
			if ( cursor.Layer.Plays( "out" ) && cursor.Layer.Over ) cursor.Target = null;
			else if ( who.OnScreen( cursor.Point, out var at ) ) InterfacePainter.Draw( hud, files, cursor.Layer, InterfacePlace.On( at, size ) );
		}
	}
}
