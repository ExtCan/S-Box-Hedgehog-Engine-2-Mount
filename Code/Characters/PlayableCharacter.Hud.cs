using System;
using HedgehogEngine2.Characters;

namespace HedgehogEngine2;

// Rings, boost and Chaos gauge, the mark on what he can attack, and once the keys. Our own design, nothing of the game's.
public sealed partial class PlayableCharacter
{
	static readonly Color Back = new( 0.05f, 0.06f, 0.08f, 0.72f ), Gold = new( 1, 0.8f, 0.25f ), Boost = new( 1, 0.45f, 0.12f ), Chaos = new( 0.35f, 0.9f, 0.7f ), Dim = new( 1, 1, 1, 0.16f );

	/// <summary>How long the keys stay on the screen after he appeared, seconds.</summary>
	const float HintTime = 14;

	RealTimeSince appeared;
	Vector2 screen;

	void DrawHud()
	{
		if ( IsProxy || motion is null || Application.IsHeadless || !Scene.Camera.IsValid() || !Controller.UseCameraControls ) return;
		using var hud = Scene.Camera.BeginHud();
		// The picture being drawn into, which is not always the size of the window.
		screen = hud.Bounds.Size;
		float s = screen.y / 1080f;
		Marks( hud, s );

		var box = new Rect( screen.x / 2 - 230 * s, screen.y - 104 * s, 460 * s, 64 * s );
		Box( hud, box, Back, 14 * s );
		// Without rings the next hit is the last: the number blinks.
		var number = Rings == 0 && RealTime.Now % 0.8f < 0.4f ? new Color( 1, 0.3f, 0.25f ) : Color.White;
		(hud.Fill, hud.Stroke) = (Gold, Stroke.None);
		hud.Ring( new Vector2( box.Left + 32 * s, box.Center.y ), 8 * s, 12 * s );
		Write( hud, $"{Rings}", 30 * s, number, new Rect( box.Left + 54 * s, box.Top, 80 * s, box.Height ) );
		Bar( hud, "Boost", motion.BoostGauge / ShadowMotion.BoostGaugeMax, Boosting ? Color.Lerp( Boost, Color.White, 0.35f ) : Boost, new Rect( box.Left + 140 * s, box.Top + 12 * s, 300 * s, 16 * s ), s );
		float chaos = motion.ChaosGauge / motion.Rules.TimeStop.GaugeMax;
		bool ready = chaos >= 1 || motion.TimeStopped;
		Bar( hud, "Chaos Control", chaos, ready ? Color.Lerp( Chaos, Color.White, 0.25f + 0.25f * MathF.Sin( RealTime.Now * 6 ) ) : Chaos, new Rect( box.Left + 140 * s, box.Top + 37 * s, 300 * s, 16 * s ), s );

		if ( appeared < HintTime ) Keys( hud, s, MathF.Min( 1, (HintTime - appeared) / 1.5f ) );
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

	/// <summary>A turning diamond on what the homing attack would hit, a small one on everything the spears are locked on.</summary>
	void Marks( Painter hud, float s )
	{
		if ( !motion.Grounded && motion.TryGetTarget( out var target ) && OnScreen( MotionSpace.Units( target.Position ), out var at ) ) Diamond( hud, at, (30 + 4 * MathF.Sin( RealTime.Now * 8 )) * s, 4 * s, Gold );
		foreach ( var locked in motion.Locked )
			if ( OnScreen( MotionSpace.Units( locked.Position ), out var there ) ) Diamond( hud, there, 20 * s, 3 * s, Chaos );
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
	bool OnScreen( Vector3 point, out Vector2 at )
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
		bool pad = Input.UsingController;
		var lines = Controls.Select( c => (c.Title, pad ? c.Gamepad : c.Keyboard) ).Append( ("Change Back", pad ? LeaveActionGamepad : LeaveAction) ).ToList();
		float row = 34 * s, left = 28 * s, top = screen.y / 2 - lines.Count * row / 2;
		Box( hud, new Rect( left, top - 12 * s, 290 * s, lines.Count * row + 24 * s ), Back.WithAlpha( Back.a * alpha ), 14 * s );
		foreach ( var (title, action) in lines )
		{
			if ( Input.GetGlyph( action, InputGlyphSize.Small, true ) is { } glyph )
			{
				float tall = 24 * s, wide = tall * glyph.Width / MathF.Max( glyph.Height, 1 );
				hud.Texture( glyph, new Rect( left + 48 * s - wide / 2, top + (row - tall) / 2, wide, tall ), Color.White.WithAlpha( alpha ) );
			}
			Write( hud, title, 17 * s, Color.White.WithAlpha( alpha ), new Rect( left + 96 * s, top, 190 * s, row ) );
			top += row;
		}
	}
}
