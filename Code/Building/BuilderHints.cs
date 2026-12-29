using System;

namespace HedgehogEngine2;

/// <summary>What the builder writes on the screen: its keys, and where a portal leads. Our own design.</summary>
static class BuilderHints
{
	static readonly Color Back = new( 0.05f, 0.06f, 0.08f, 0.72f ), Gold = new( 1, 0.8f, 0.25f );

	public static void Draw( Painter hud, Vector2 crosshair, string title, string note, List<(string Action, string Text)> keys )
	{
		float s = hud.Bounds.Height / 1080f, row = 32 * s, wide = 400 * s, left = 28 * s, tall = (keys.Count + 1) * row + (note.Length > 0 ? row : 0) + 26 * s, top = hud.Bounds.Height / 2 - tall / 2;
		(hud.Fill, hud.Stroke) = (Back, Stroke.None);
		hud.Rect( new Rect( left, top, wide, tall ), 12 * s );
		(hud.Fill, hud.Stroke) = (Color.White, Stroke.Solid( Color.Black, 1 ));
		hud.Circle( crosshair, 2.5f * s );
		top += 12 * s;
		Write( hud, title, 21 * s, Gold, new Rect( left + 18 * s, top, wide - 30 * s, row ) );
		top += row;
		if ( note.Length > 0 )
		{
			Write( hud, note, 16 * s, Color.White.WithAlpha( 0.8f ), new Rect( left + 18 * s, top, wide - 30 * s, row ) );
			top += row;
		}
		foreach ( var (action, text) in keys )
		{
			if ( Input.GetGlyph( action, InputGlyphSize.Small, true ) is { } glyph )
			{
				float high = 24 * s, across = high * glyph.Width / MathF.Max( glyph.Height, 1 );
				hud.Texture( glyph, new Rect( left + 42 * s - across / 2, top + (row - high) / 2, across, high ), Color.White );
			}
			Write( hud, text, 16 * s, Color.White, new Rect( left + 78 * s, top, wide - 90 * s, row ) );
			top += row;
		}
	}

	static void Write( Painter hud, string text, float size, Color color, Rect at )
	{
		hud.TextStyle = TextStyle.Default.WithSize( size ).WithWeight( 600 ).WithColor( color ).WithAlignment( TextFlag.LeftCenter );
		hud.Text( text, at );
	}

	/// <summary>The name of the stage somebody is about to enter, and how far along he is.</summary>
	public static void Announce( CameraComponent camera, string title, float done )
	{
		if ( !camera.IsValid() || Application.IsHeadless ) return;
		using var hud = camera.BeginHud();
		float s = hud.Bounds.Height / 1080f, wide = 560 * s;
		var box = new Rect( hud.Bounds.Width / 2 - wide / 2, hud.Bounds.Height * 0.68f, wide, 84 * s );
		(hud.Fill, hud.Stroke) = (Back, Stroke.None);
		hud.Rect( box, 12 * s );
		hud.TextStyle = TextStyle.Default.WithSize( 26 * s ).WithWeight( 700 ).WithColor( Color.White ).WithAlignment( TextFlag.Center );
		hud.Text( title, new Rect( box.Left, box.Top + 8 * s, wide, 44 * s ) );
		var bar = new Rect( box.Left + 24 * s, box.Bottom - 22 * s, wide - 48 * s, 8 * s );
		hud.Fill = Color.White.WithAlpha( 0.16f );
		hud.Rect( bar, 4 * s );
		hud.Fill = Gold;
		if ( done > 0.02f ) hud.Rect( new Rect( bar.Left, bar.Top, bar.Width * done.Clamp( 0, 1 ), bar.Height ), 4 * s );
	}
}
