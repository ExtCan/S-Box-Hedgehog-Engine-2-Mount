using System;
using HedgehogEngine2.Formats.Interface;

namespace HedgehogEngine2.Interface;

/// <summary>Where something of the interface is in the picture: its own steps to the right and up, and its origin, in pixels.</summary>
readonly record struct InterfacePlace( Vector2 Right, Vector2 Up, Vector2 Origin )
{
	public static InterfacePlace On( Vector2 origin, float size ) => new( new Vector2( size, 0 ), new Vector2( 0, -size ), origin );

	public Vector2 Way( Vector2 way ) => Right * way.x + Up * way.y;
	public Vector2 Point( Vector2 point ) => Origin + Way( point );

	public InterfacePlace Of( in SurfRideState cast, Vector2 moved )
	{
		var (sin, cos) = MathF.SinCos( cast.Angle );
		float near = SurfRideProject.CameraDistance / (SurfRideProject.CameraDistance - cast.Depth);
		return new( Way( new Vector2( cos, sin ) * cast.Scale.X * near ), Way( new Vector2( -sin, cos ) * cast.Scale.Y * near ), Point( (new Vector2( cast.Position.X, cast.Position.Y ) + moved) * near ) );
	}
}

/// <summary>Draws layers of a game's interface with the engine's painter.</summary>
static class InterfacePainter
{
	/// <summary>Colours that change across a picture are drawn in this many steps: the painter takes one colour at a time.</summary>
	const int Steps = 8;

	/// <summary>Less than half a step of the 255 there are can't be seen.</summary>
	const float Invisible = 0.5f / 255;

	/// <summary>
	/// Which point of a stretching frame a cast inside it stays with, as a share of its width and height. The file only has numbers
	/// for them. That 3 is the right end is certain from the gauges, whose tips have it.
	/// </summary>
	static readonly Vector2[] anchors = [default, new( 0.5f, 0 ), new( 0, 0 ), new( 1, 0.5f ), new( 0.5f, 0.5f ), new( 0, 0.5f ), new( 1, 1 ), new( 0.5f, 1 ), new( 0, 1 )];

	public static void Draw( Painter hud, InterfaceFiles files, InterfaceLayer layer, InterfacePlace at )
	{
		if ( !layer.Shown || layer.Casts.Length == 0 ) return;
		using ( hud.Scope() )
		{
			hud.Stroke = Stroke.None;
			Casts( hud, files, layer, 0, -1, at, Vector4.One, Vector4.Zero, true );
		}
	}

	static void Casts( Painter hud, InterfaceFiles files, InterfaceLayer layer, int cast, int parent, in InterfacePlace around, Vector4 aroundColor, Vector4 aroundGlow, bool aroundShown )
	{
		for ( ; cast >= 0; cast = layer.Layer.Casts[cast].Next )
		{
			var what = layer.Layer.Casts[cast];
			ref var state = ref layer.Casts[cast];
			Vector2 moved = default;
			if ( parent >= 0 && what.Anchor > 0 && what.Anchor < anchors.Length && layer.Layer.Casts[parent] is { Kind: SurfRideKind.Frame } frame )
			{
				Vector2 size = layer.Casts[parent].Size, pivot = frame.PivotOf( size ), share = anchors[what.Anchor];
				moved = new Vector2( size.x * share.x - pivot.x, pivot.y - size.y * share.y );
			}
			var at = around.Of( state, moved );
			Vector4 color = state.Color, glow = state.Glow;
			if ( what.SharesColor ) color *= aroundColor;
			if ( what.SharesGlow ) glow += aroundGlow;
			bool shown = state.Shown && (aroundShown || !what.SharesShown);
			if ( shown && color.w > Invisible && !what.Masks )
			{
				if ( what.Kind == SurfRideKind.Picture ) Picture( hud, files, layer, cast, at, color, glow );
				else if ( what.Kind == SurfRideKind.Frame ) Frame( hud, files, what, state, at, color, glow );
				else if ( layer.Inside[cast] is { Shown: true } inner && inner.Casts.Length > 0 ) Casts( hud, files, inner, 0, -1, at, color, glow, true );
			}
			if ( what.Child < 0 ) continue;
			if ( !what.Masks || what.Kind is not (SurfRideKind.Picture or SurfRideKind.Frame) )
			{
				Casts( hud, files, layer, what.Child, cast, at, color, glow, shown );
				continue;
			}
			using ( hud.Scope() )
			{
				Vector2 size = state.Size, pivot = what.PivotOf( size );
				hud.Transform = Space( at, new Vector2( 1, 0 ), new Vector2( 0, -1 ), new Vector2( -pivot.x, pivot.y ) );
				hud.Clip( new Rect( 0, 0, MathF.Max( size.x, 0 ), MathF.Max( size.y, 0 ) ) );
				Casts( hud, files, layer, what.Child, cast, at, color, glow, shown );
			}
		}
	}

	/// <summary>A space for the painter: which ways its right and down go, and where it starts.</summary>
	static Matrix Space( in InterfacePlace at, Vector2 right, Vector2 down, Vector2 start )
	{
		(right, down, start) = (at.Way( right ), at.Way( down ), at.Point( start ));
		return new Matrix( right.x, right.y, 0, 0, down.x, down.y, 0, 0, 0, 0, 1, 0, start.x, start.y, 0, 1 );
	}

	static void Picture( Painter hud, InterfaceFiles files, InterfaceLayer layer, int cast, in InterfacePlace at, Vector4 color, Vector4 glow )
	{
		var what = layer.Layer.Casts[cast];
		ref var state = ref layer.Casts[cast];
		var content = layer.Contents[cast];
		Vector2 size = state.Size, pivot = what.PivotOf( size ), corner = new( -pivot.x, pivot.y );
		var corners = new Corners( state.TopLeft, state.TopRight, state.BottomLeft, state.BottomRight );
		if ( what.Writing is { } writing )
		{
			Write( hud, files, what, writing, content, at, corner, size, color, glow, corners );
			return;
		}
		if ( content is not null )
		{
			Fill( hud, what, content, at, corner, size, color );
			return;
		}
		if ( what.Parts.Length == 0 )
		{
			Quad( hud, null, null, default, at, corner, size, what, color, glow, corners );
			return;
		}
		int number = Math.Clamp( (int)MathF.Floor( state.Part ), 0, what.Parts.Length - 1 ), beyond = Math.Min( number + 1, what.Parts.Length - 1 );
		var part = what.Parts[number];
		Vector4 area = part.Area;
		if ( what.Parts[beyond].Texture == part.Texture ) area = Vector4.Lerp( area, what.Parts[beyond].Area, Math.Clamp( state.Part - number, 0, 1 ) );
		if ( files.Picture( part.Texture ) is { } texture ) Quad( hud, texture, files.Silhouette( part.Texture ), area, at, corner, size, what, color, glow, corners );
	}

	static void Write( Painter hud, InterfaceFiles files, SurfRideCast what, SurfRideWriting writing, InterfaceContent content, in InterfacePlace at, Vector2 corner, Vector2 size, Vector4 color, Vector4 glow, in Corners corners )
	{
		var letters = content is null ? writing.Text.AsSpan() : content.Letters.AsSpan( 0, content.Count );
		float space = writing.Spacing * writing.Scale.X, wide = -space;
		foreach ( char letter in letters )
			if ( writing.Font.Letters.TryGetValue( letter, out var part ) ) wide += part.Size.X * writing.Scale.X + space;
		corner.x += (size.x - wide) * writing.Align / 2;
		foreach ( char letter in letters )
		{
			if ( !writing.Font.Letters.TryGetValue( letter, out var part ) ) continue;
			Vector2 own = new( part.Size.X * writing.Scale.X, part.Size.Y * writing.Scale.Y );
			if ( files.Picture( part.Texture ) is { } texture ) Quad( hud, texture, files.Silhouette( part.Texture ), part.Area, at, corner, own, what, color, glow, corners );
			corner.x += own.x + space;
		}
	}

	/// <summary>A key or a word in a place the game keeps for them.</summary>
	static void Fill( Painter hud, SurfRideCast what, InterfaceContent content, in InterfacePlace at, Vector2 corner, Vector2 size, Vector4 color )
	{
		hud.BlendMode = BlendMode.Normal;
		hud.Transform = Space( at, new Vector2( 1, 0 ), new Vector2( 0, -1 ), corner );
		var tint = new Color( color.x, color.y, color.z, color.w );
		if ( content.Picture is { } picture && picture.IsValid() )
		{
			// The game's own pictures of keys fill about half of their place.
			float high = size.y * 0.6f, wide = MathF.Min( high * picture.Width / MathF.Max( picture.Height, 1 ), size.x );
			hud.Texture( picture, new Rect( (size.x - wide) / 2, (size.y - high) / 2, wide, high ), tint );
		}
		if ( content.Words is null ) return;
		// Beside the end that stays where it is when the word gets longer.
		bool right = what.PivotKind % 3 == 2;
		var place = new Rect( right ? -size.x - 7 : 7, 0, size.x * 2, size.y );
		hud.TextStyle = TextStyle.Default.WithSize( size.y * 0.54f ).WithWeight( 700 ).WithAlignment( right ? TextFlag.RightCenter : TextFlag.LeftCenter ).WithColor( Color.Black.WithAlpha( tint.a * 0.7f ) );
		hud.Text( content.Words, place + new Vector2( 1.5f, 1.5f ) );
		hud.TextStyle = hud.TextStyle.WithColor( tint );
		hud.Text( content.Words, place );
	}

	static void Frame( Painter hud, InterfaceFiles files, SurfRideCast what, in SurfRideState state, in InterfacePlace at, Vector4 color, Vector4 glow )
	{
		Vector2 size = state.Size, pivot = what.PivotOf( size );
		if ( size.x <= 0 || size.y <= 0 ) return;
		if ( what.Parts.Length == 0 )
		{
			// The filled part of a gauge: a frame without a texture is one plain area.
			Quad( hud, null, null, default, at, new Vector2( -pivot.x, pivot.y ), size, what, color * what.Slices[0].Color, glow + what.Slices[0].Glow, new Corners( state.TopLeft, state.TopRight, state.BottomLeft, state.BottomRight ) );
			return;
		}
		float top = pivot.y;
		for ( int row = 0; row < what.Rows; row++ )
		{
			float high = Extent( what, row, size.y, true ), left = -pivot.x;
			for ( int column = 0; column < what.Columns; column++ )
			{
				ref var slice = ref what.Slices[row * what.Columns + column];
				float wide = Extent( what, column, size.x, false );
				if ( slice.Part >= 0 && slice.Part < what.Parts.Length && files.Picture( what.Parts[slice.Part].Texture ) is { } texture )
				{
					var part = what.Parts[slice.Part];
					var corners = new Corners( (Vector4)slice.TopLeft * state.TopLeft, (Vector4)slice.TopRight * state.TopRight, (Vector4)slice.BottomLeft * state.BottomLeft, (Vector4)slice.BottomRight * state.BottomRight );
					Quad( hud, texture, files.Silhouette( part.Texture ), part.Area, at, new Vector2( left, top ), new Vector2( wide, high ), what, color * slice.Color, glow + slice.Glow, corners );
				}
				left += wide;
			}
			top -= high;
		}
	}

	/// <summary>How wide a column or how high a row is: the ones that stretch share what the others leave.</summary>
	static float Extent( SurfRideCast what, int number, float whole, bool rows )
	{
		float kept = 0;
		int stretching = 0;
		for ( int i = 0; i < (rows ? what.Rows : what.Columns); i++ )
		{
			ref var other = ref what.Slices[rows ? i * what.Columns : i];
			if ( rows ? other.KeepsHeight : other.KeepsWidth ) kept += rows ? other.Size.Y : other.Size.X;
			else stretching++;
		}
		ref var slice = ref what.Slices[rows ? number * what.Columns : number];
		bool keeps = rows ? slice.KeepsHeight : slice.KeepsWidth;
		if ( kept > whole ) return keeps ? (rows ? slice.Size.Y : slice.Size.X) * whole / kept : 0;
		return keeps ? rows ? slice.Size.Y : slice.Size.X : (whole - kept) / stretching;
	}

	/// <summary>The colours of the four corners.</summary>
	readonly record struct Corners( Vector4 TopLeft, Vector4 TopRight, Vector4 BottomLeft, Vector4 BottomRight )
	{
		public bool Across => TopLeft != TopRight || BottomLeft != BottomRight;
		public bool Down => TopLeft != BottomLeft || TopRight != BottomRight;
		public Vector4 At( float right, float down ) => Vector4.Lerp( Vector4.Lerp( TopLeft, TopRight, right ), Vector4.Lerp( BottomLeft, BottomRight, right ), down );
	}

	/// <summary>
	/// One rectangle with a part of a texture, or plain without one. The game adds the glow to the picture's own colour, which
	/// the painter can't: the shape is drawn in the colour of the glow first and the picture added to it.
	/// </summary>
	static void Quad( Painter hud, Texture texture, Texture silhouette, Vector4 area, in InterfacePlace at, Vector2 corner, Vector2 size, SurfRideCast what, Vector4 color, Vector4 glow, in Corners corners )
	{
		if ( size.x <= 0 || size.y <= 0 ) return;
		// The picture's own right and down, where its top left corner goes, and its size, all before it is turned.
		Vector2 right = new( 1, 0 ), down = new( 0, -1 ), start = corner, own = size;
		if ( what.Turned ) (right, down, start, own) = (new( 0, 1 ), new( 1, 0 ), new( corner.x, corner.y - size.y ), new( size.y, size.x ));
		if ( what.MirrorX ) (start, right) = (start + right * own.x, -right);
		if ( what.MirrorY ) (start, down) = (start + down * own.y, -down);
		hud.Transform = Space( at, right, down, start );

		var usual = what.Blend switch { SurfRideBlend.Add => BlendMode.Lighten, SurfRideBlend.Multiply => BlendMode.Multiply, _ => BlendMode.Normal };
		bool glows = glow.x > Invisible || glow.y > Invisible || glow.z > Invisible;
		if ( texture is null )
		{
			hud.BlendMode = usual;
			Pass( hud, null, area, own, what, color, glow, corners );
			return;
		}
		if ( glows && silhouette is not null )
		{
			hud.BlendMode = usual;
			Pass( hud, silhouette, area, own, what, new Vector4( 0, 0, 0, color.w ), glow, corners );
			if ( color.x <= Invisible && color.y <= Invisible && color.z <= Invisible ) return;
			usual = BlendMode.Lighten;
			color = new Vector4( Rest( color.x, glow.x ), Rest( color.y, glow.y ), Rest( color.z, glow.z ), color.w );
		}
		hud.BlendMode = usual;
		Pass( hud, texture, area, own, what, color, default, corners );
	}

	/// <summary>
	/// What has to be added to a glow to make it look like the sum of both. The game adds the numbers of its colours, while the
	/// screen adds light, and that is less.
	/// </summary>
	static float Rest( float color, float glow ) => MathF.Pow( MathF.Max( MathF.Pow( MathF.Min( color + glow, 1 ), 2.2f ) - MathF.Pow( MathF.Min( glow, 1 ), 2.2f ), 0 ), 1 / 2.2f );

	static void Pass( Painter hud, Texture texture, in Vector4 area, Vector2 own, SurfRideCast what, Vector4 color, Vector4 glow, in Corners corners )
	{
		int across = (what.Turned ? corners.Down : corners.Across) ? Steps : 1, down = (what.Turned ? corners.Across : corners.Down) ? Steps : 1;
		Vector2 step = new( own.x / across, own.y / down ), whole = texture is null ? default : new Vector2( own.x / (area.z - area.x), own.y / (area.w - area.y) );
		for ( int row = 0; row < down; row++ )
			for ( int column = 0; column < across; column++ )
			{
				float x = (column + 0.5f) / across, y = (row + 0.5f) / down;
				if ( what.MirrorX ) x = 1 - x;
				if ( what.MirrorY ) y = 1 - y;
				var here = color * (what.Turned ? corners.At( y, 1 - x ) : corners.At( x, y ));
				if ( here.w <= Invisible ) continue;
				var tint = new Color( MathF.Min( here.x + glow.x, 1 ), MathF.Min( here.y + glow.y, 1 ), MathF.Min( here.z + glow.z, 1 ), MathF.Min( here.w, 1 ) );
				var place = new Rect( column * step.x, row * step.y, step.x, step.y );
				if ( texture is null ) hud.Fill = tint;
				else hud.Fill = Sandbox.Fill.Image( texture, tint, whole.x, whole.y, -area.x * whole.x - place.Left, -area.y * whole.y - place.Top );
				hud.Rect( place );
			}
	}
}
