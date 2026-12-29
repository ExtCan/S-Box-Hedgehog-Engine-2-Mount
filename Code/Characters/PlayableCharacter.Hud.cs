using System;
using HedgehogEngine2.Characters;
using HedgehogEngine2.Interface;

namespace HedgehogEngine2;

// What is on the screen while he is played: the game's own HUD for Shadow, a plain one for the others, and once the keys.
public sealed partial class PlayableCharacter
{
	static readonly Color Back = new( 0.05f, 0.06f, 0.08f, 0.72f ), Gold = new( 1, 0.8f, 0.25f ), Boost = new( 1, 0.45f, 0.12f ), Dim = new( 1, 1, 1, 0.16f );

	/// <summary>How long the keys stay on the screen after he appeared, seconds.</summary>
	const float HintTime = 14;

	RealTimeSince appeared;
	Vector2 screen;

	ShadowHud own;
	HealthPlace healthPlace;
	float actTime;

	/// <summary>
	/// The sandbox's setting that takes everything off the screen. It is the sandbox's, so it can only be asked for by its name,
	/// and twice a second is enough for that.
	/// </summary>
	bool HudWanted
	{
		get
		{
			if ( hudAsked > 0.5f ) (hudAsked, hudWanted) = (0, ConsoleSystem.GetValue( "sandbox.hud_draw", "1" )?.ToLowerInvariant() is not ("0" or "false"));
			return hudWanted;
		}
	}
	RealTimeSince hudAsked;
	bool hudWanted = true;

	void DrawHud()
	{
		if ( IsProxy || motion is null || Application.IsHeadless ) return;
		actTime += Time.Delta;
		if ( !Scene.Camera.IsValid() || !Controller.UseCameraControls || !HudWanted ) return;
		using var hud = Scene.Camera.BeginHud();
		// The picture being drawn into, which is not always the size of the window.
		screen = hud.Bounds.Size;
		float s = MathF.Min( screen.x / 1920f, screen.y / 1080f );
		float hint = appeared < HintTime ? MathF.Min( 1, (HintTime - appeared) / 1.5f ) : 0;
		if ( Kit.Chaos && !(own ??= new ShadowHud( Host )).Failed )
		{
			DrawAct( hud );
			if ( healthPlace.IsValid() ) healthPlace.Ask();
			else if ( own.Ready ) healthPlace = HealthPlace.Take( Scene );
			if ( hint > 0 && own.Ready ) KeyLines( hud, s, hint );
			return;
		}
		Marks( hud, s );
		DrawPlain( hud, s );
		// The builder writes its own keys there.
		if ( hint > 0 && !StageBuilder.InHand( Scene ) ) Keys( hud, s, hint );
	}

	/// <summary>The game's own screen, with what he has at the moment.</summary>
	void DrawAct( Painter hud )
	{
		float whole = motion.Rules.TimeStop.GaugeMax;
		bool able = (motion.Allowed & MotionAbilities.ChaosControl) != 0;
		// Where the game writes how long time still stands still: over his head.
		OnScreen( Feet + Up * 1.1f * He2Space.Scale, out var above );
		if ( !motion.Grounded && motion.TryGetTarget( out var target ) ) own.Mark( ShadowHud.Homing, target.Id, MotionSpace.Units( target.Position ) );
		foreach ( var locked in motion.Locked ) own.Mark( ShadowHud.Spear, locked.Id, MotionSpace.Units( locked.Position ) );
		own.Draw( hud, this, new ActValues
		{
			Rings = Rings,
			Time = actTime,
			Boost = motion.BoostGauge / ShadowMotion.BoostGaugeMax,
			Chaos = motion.ChaosGauge / whole,
			TimeStopped = motion.TimeStopped,
			StoppedFor = motion.ChaosGauge / (whole * motion.Rules.TimeStop.ConsumptionSpeed),
			Above = above,
			ChaosLocked = !able,
			ChaosRefused = able && !motion.TimeStopped && motion.ChaosGauge < whole && (pressed & MotionButtons.ChaosControl) != 0,
			BoostKey = KeyPicture( MotionButtons.Boost ),
			ChaosKey = KeyPicture( MotionButtons.ChaosControl ),
			BossLife = RivalLife(),
			BossName = rival.IsValid() ? rival.DisplayName : null,
		}, RealTime.Delta );
	}

	/// <summary>A boss farther away than this has nothing to do with him, metres. Estimated.</summary>
	const float RivalNear = 60;

	Boss rival;
	RealTimeSince rivalAsked;

	/// <summary>How much life the nearest boss has left, from 0 to 1, or below 0 when there is none.</summary>
	float RivalLife()
	{
		if ( rivalAsked > 0.25f )
		{
			rivalAsked = 0;
			var near = Scene.GetAllComponents<Boss>().Where( b => b.Health >= 1 && b.WorldPosition.Distance( WorldPosition ) < RivalNear * He2Space.Scale ).MinBy( b => b.WorldPosition.Distance( WorldPosition ) );
			// One that is beaten stays until its gauge has emptied, one that is only far away doesn't.
			if ( near is not null || rival.IsValid() && rival.Health >= 1 ) rival = near;
		}
		if ( rival is null ) return -1;
		return rival.IsValid() && rival.Health >= 1 ? rival.Health / MathF.Max( rival.MaxHealth, 1 ) : 0;
	}

	/// <summary>Two rows in the corner the game leaves free, only for the first moments.</summary>
	void KeyLines( Painter hud, float s, float alpha )
	{
		float right = screen.x - 32 * s, low = screen.y - 40 * s;
		Key( hud, LeaveKey, "Change Back" );
		for ( int i = Mine.Length - 1; i >= 0; i-- ) Key( hud, KeyPicture( Mine[i].Button ), Mine[i].Title );

		void Key( Painter hud, Texture picture, string title )
		{
			if ( picture is null ) return;
			hud.TextStyle = TextStyle.Default.WithSize( 15 * s ).WithWeight( 600 ).WithAlignment( TextFlag.LeftCenter ).WithColor( Color.White.WithAlpha( alpha * 0.8f ) );
			float tall = 22 * s, wide = tall * picture.Width / MathF.Max( picture.Height, 1 ), words = hud.MeasureText( title ).x;
			// The Chaos gauge is in the middle: the row ends before it.
			if ( right - words - wide - 6 * s < screen.x / 2 + 130 * s ) (right, low) = (screen.x - 32 * s, low - 32 * s);
			right -= words;
			hud.Text( title, new Rect( right, low - tall / 2, words + 4, tall ) );
			right -= wide + 6 * s;
			hud.Texture( picture, new Rect( right, low - tall / 2, wide, tall ), Color.White.WithAlpha( alpha * 0.8f ) );
			right -= 20 * s;
		}
	}

	static Texture LeaveKey => LeavePicture;

	/// <summary>Our own design, nothing of a game's.</summary>
	void DrawPlain( Painter hud, float s )
	{
		var box = new Rect( screen.x / 2 - 230 * s, screen.y - 104 * s, 460 * s, 64 * s );
		Box( hud, box, Back, 14 * s );
		// Without rings the next hit is the last: the number blinks.
		var number = Rings == 0 && RealTime.Now % 0.8f < 0.4f ? new Color( 1, 0.3f, 0.25f ) : Color.White;
		(hud.Fill, hud.Stroke) = (Gold, Stroke.None);
		hud.Ring( new Vector2( box.Left + 32 * s, box.Center.y ), 8 * s, 12 * s );
		Write( hud, $"{Rings}", 30 * s, number, new Rect( box.Left + 54 * s, box.Top, 80 * s, box.Height ) );
		Bar( hud, "Boost", motion.BoostGauge / ShadowMotion.BoostGaugeMax, Boosting ? Color.Lerp( Boost, Color.White, 0.35f ) : Boost, new Rect( box.Left + 140 * s, box.Top + 24 * s, 300 * s, 16 * s ), s );
	}

	static void Box( Painter hud, Rect at, Color color, float round )
	{
		(hud.Fill, hud.Stroke) = (color, Stroke.None);
		hud.Rect( at, round );
	}

	static void Write( Painter hud, string text, float size, Color color, Rect at )
	{
		hud.TextStyle = TextStyle.Default.WithSize( size ).WithWeight( 600 ).WithColor( color ).WithAlignment( TextFlag.LeftCenter );
		hud.Text( text, at );
	}

	static void Bar( Painter hud, string name, float full, Color color, Rect at, float s )
	{
		Write( hud, name, 13 * s, Color.White.WithAlpha( 0.75f ), new Rect( at.Left, at.Top, 96 * s, at.Height ) );
		at = new Rect( at.Left + 100 * s, at.Top + 3 * s, at.Width - 100 * s, at.Height - 6 * s );
		Box( hud, at, Dim, at.Height / 2 );
		if ( full > 0.01f ) Box( hud, new Rect( at.Left, at.Top, MathF.Max( at.Width * MathF.Min( full, 1 ), at.Height ), at.Height ), color, at.Height / 2 );
	}

	/// <summary>A turning diamond on what the homing attack would hit.</summary>
	void Marks( Painter hud, float s )
	{
		if ( !motion.Grounded && motion.TryGetTarget( out var target ) && OnScreen( MotionSpace.Units( target.Position ), out var at ) ) Diamond( hud, at, (30 + 4 * MathF.Sin( RealTime.Now * 8 )) * s, 4 * s, Gold );
	}

	static void Diamond( Painter hud, Vector2 at, float size, float width, Color color )
	{
		Vector2 up = new( 0, -size ), right = new( size, 0 );
		(hud.Fill, hud.Stroke) = (Fill.None, Stroke.Solid( color, width ));
		// Open at the corners, so the thing itself stays in view.
		foreach ( var (a, b) in new[] { (up, right), (right, -up), (-up, -right), (-right, up) } )
			hud.Line( at + Vector2.Lerp( a, b, 0.15f ), at + Vector2.Lerp( a, b, 0.85f ) );
	}

	/// <summary>Where a point is in the picture. The camera's own answer is about where it stood before the character moved it.</summary>
	internal bool OnScreen( Vector3 point, out Vector2 at )
	{
		var view = Scene.Camera.View;
		var local = view.Rotation.Inverse * (point - view.Position);
		at = default;
		if ( local.x < 1 ) return false;
		float half = MathF.Tan( view.FieldOfView.DegreeToRadian() / 2 );
		float perPixel = half * 2 / (Scene.Camera.FovAxis == CameraComponent.Axis.Vertical ? screen.y : screen.x);
		at = screen / 2 - new Vector2( local.y, local.z ) / local.x / perPixel;
		return at.x > 0 && at.y > 0 && at.x < screen.x && at.y < screen.y;
	}

	void Keys( Painter hud, float s, float alpha )
	{
		var lines = Mine.Select( c => (c.Title, Pictures: Mine.Where( o => o.Button == Kit.First( c.Button ) ).Append( c ).Select( o => KeyPicture( o.Button ) ).ToArray()) )
			.Append( ("Change Back", [LeaveKey]) ).ToList();
		float row = 34 * s, left = 28 * s, top = screen.y / 2 - lines.Count * row / 2;
		Box( hud, new Rect( left, top - 12 * s, 290 * s, lines.Count * row + 24 * s ), Back.WithAlpha( Back.a * alpha ), 14 * s );
		foreach ( var (title, pictures) in lines )
		{
			float tall = 24 * s, middle = left + (48 - 20 * (pictures.Length - 1)) * s;
			foreach ( var picture in pictures )
			{
				if ( picture is { } glyph )
				{
					float wide = tall * glyph.Width / MathF.Max( glyph.Height, 1 );
					hud.Texture( glyph, new Rect( middle - wide / 2, top + (row - tall) / 2, wide, tall ), Color.White.WithAlpha( alpha ) );
				}
				middle += 40 * s;
			}
			if ( pictures.Length > 1 ) Write( hud, "+", 15 * s, Color.White.WithAlpha( alpha ), new Rect( left + 44 * s, top, 12 * s, row ) );
			Write( hud, title, 17 * s, Color.White.WithAlpha( alpha ), new Rect( left + 96 * s, top, 190 * s, row ) );
			top += row;
		}
	}
}
