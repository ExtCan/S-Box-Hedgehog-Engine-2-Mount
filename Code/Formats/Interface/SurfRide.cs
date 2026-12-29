namespace HedgehogEngine2.Formats.Interface;

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// The interface of a Hedgehog Engine 2 game (.swif, made with a tool called SurfRide). A project has textures with the parts
/// that are used of them, fonts made of such parts, and layers. A layer is a tree of casts (a picture, a frame that stretches,
/// writing, another layer) and its animations. The screen is 1920 x 1080 with the origin in its middle and y up. Offsets are
/// from the start of the file, 0 for none.
/// </summary>
public sealed class SurfRideProject
{
	public const int ScreenWidth = 1920, ScreenHeight = 1080;

	/// <summary>How far the camera is from the screen it shows whole: casts nearer to it look bigger.</summary>
	public const float CameraDistance = 1303.68f;

	const uint FileMark = 0x46495753, ProjectMark = 0x52505753;

	public string Name { get; private set; }
	/// <summary>By the lists they are in, as parts name them.</summary>
	public SurfRideTexture[][] Textures { get; private set; }
	public IReadOnlyCollection<SurfRideLayer> Layers => layers.Values;

	readonly Dictionary<int, SurfRideLayer> layers = new();
	readonly Dictionary<int, SurfRideFont> fonts = new();
	DataReader data;

	public static SurfRideProject Read( byte[] bytes )
	{
		var project = new SurfRideProject { data = new DataReader( bytes ) };
		project.ReadAll();
		project.data = null;
		return project;
	}

	public SurfRideLayer Layer( string name )
	{
		foreach ( var layer in layers.Values )
			if ( layer.Name == name ) return layer;
		return null;
	}

	int Offset( int at ) => (int)data.U64( at );
	string Text( int at ) => Offset( at ) is var to and not 0 ? data.CString( to ) : null;
	Vector4 Color( int at ) => new Vector4( data.U8( at ), data.U8( at + 1 ), data.U8( at + 2 ), data.U8( at + 3 ) ) / 255;

	void ReadAll()
	{
		if ( data.Length < 0x20 || data.U32( 0 ) != FileMark ) throw new InvalidDataException( "not a SurfRide project" );
		int at = data.I32( 12 );
		for ( int chunk = 0; chunk < data.I32( 8 ); chunk++ )
		{
			if ( data.U32( at ) == ProjectMark ) ReadProject( at + data.I32( at + 8 ) );
			at += 8 + data.I32( at + 4 );
		}
		if ( Textures is null ) throw new InvalidDataException( "a SurfRide file without a project" );
	}

	void ReadProject( int at )
	{
		Name = Text( at );
		Textures = new SurfRideTexture[data.I16( at + 12 )][];
		int lists = Offset( at + 24 );
		for ( int i = 0; i < Textures.Length; i++ ) Textures[i] = ReadTextures( lists + i * 32 );
		int scenes = Offset( at + 16 );
		for ( int i = 0; i < data.I16( at + 8 ); i++ )
		{
			int scene = scenes + i * 80, first = Offset( scene + 24 );
			for ( int layer = 0; layer < data.I32( scene + 20 ); layer++ ) ReadLayer( first + layer * 72 );
		}
	}

	SurfRideTexture[] ReadTextures( int at )
	{
		var textures = new SurfRideTexture[data.I32( at + 12 )];
		int first = Offset( at + 16 );
		for ( int i = 0; i < textures.Length; i++ )
		{
			int texture = first + i * 48, parts = Offset( texture + 32 );
			textures[i] = new SurfRideTexture { File = Text( texture + 8 ), Width = data.U16( texture + 20 ), Height = data.U16( texture + 22 ), Parts = new Vector4[data.I32( texture + 28 )] };
			for ( int part = 0; part < textures[i].Parts.Length; part++ ) textures[i].Parts[part] = data.Vec4( parts + part * 16 );
		}
		return textures;
	}

	SurfRidePart Part( int at ) => new( Textures[data.I16( at )][data.I16( at + 2 )], data.I16( at + 4 ) );

	SurfRidePart[] ReadParts( int at, int count )
	{
		var parts = new SurfRidePart[count];
		for ( int i = 0; i < count; i++ ) parts[i] = Part( at + i * 6 );
		return parts;
	}

	SurfRideFont ReadFont( int at )
	{
		if ( fonts.TryGetValue( at, out var font ) ) return font;
		fonts[at] = font = new SurfRideFont();
		int letters = Offset( at + 24 );
		for ( int i = 0; i < data.U16( at + 18 ); i++ ) font.Letters[(char)data.U16( letters + i * 8 )] = Part( letters + i * 8 + 2 );
		return font;
	}

	SurfRideLayer ReadLayer( int at )
	{
		if ( layers.TryGetValue( at, out var layer ) ) return layer;
		layers[at] = layer = new SurfRideLayer { Name = Text( at ), Casts = new SurfRideCast[data.I32( at + 16 )] };
		// Flat layers keep the places of their casts in another way. None of the ones shown here is.
		if ( (data.U32( at + 12 ) & 15) == 0 && layer.Casts.Length > 0 ) throw new NotSupportedException( $"{layer.Name}: a flat SurfRide layer" );
		int casts = Offset( at + 24 ), places = Offset( at + 32 );
		for ( int i = 0; i < layer.Casts.Length; i++ ) layer.Casts[i] = ReadCast( casts + i * 40, places + i * 64 );
		layer.Animations = new SurfRideAnimation[data.I32( at + 40 )];
		int animations = Offset( at + 48 );
		for ( int i = 0; i < layer.Animations.Length; i++ ) layer.Animations[i] = ReadAnimation( animations + i * 48, layer );
		return layer;
	}

	SurfRideCast ReadCast( int at, int place )
	{
		uint flags = data.U32( at + 12 );
		var cast = new SurfRideCast
		{
			Name = Text( at ),
			Id = data.I32( at + 8 ),
			Kind = (flags & 15) switch { 1 => SurfRideKind.Picture, 2 => SurfRideKind.Frame, 3 => SurfRideKind.Layer, _ => SurfRideKind.Nothing },
			Child = data.I16( at + 24 ),
			Next = data.I16( at + 26 ),
			SharesColor = (flags & 0x20) != 0,
			SharesShown = (flags & 0x40) != 0,
			SharesGlow = (flags & 0x80) != 0,
			Masks = (flags & 0x1000) != 0,
			Anchor = (int)(flags >> 19 & 15),
		};
		var depth = data.Vec3( place + 16 );
		var scale = data.Vec3( place + 48 );
		cast.Start = new SurfRideState
		{
			Color = Color( place ),
			Glow = Color( place + 4 ),
			Shown = data.U8( place + 8 ) != 0,
			Position = new Vector2( depth.X, depth.Y ),
			Depth = depth.Z,
			// Turned away from the screen it only looks narrower.
			Scale = new Vector2( scale.X * MathF.Cos( Turn( data.I32( place + 36 ) ) ), scale.Y * MathF.Cos( Turn( data.I32( place + 32 ) ) ) ),
			Angle = Turn( data.I32( place + 40 ) ),
		};
		int body = Offset( at + 16 );
		if ( body == 0 ) return cast;
		if ( cast.Kind == SurfRideKind.Layer ) cast.Layer = ReadLayer( Offset( body ) );
		else if ( cast.Kind != SurfRideKind.Nothing ) ReadBody( cast, body );
		return cast;
	}

	/// <summary>A whole turn is 65536.</summary>
	static float Turn( int angle ) => angle * MathF.Tau / 65536;

	void ReadBody( SurfRideCast cast, int at )
	{
		uint flags = data.U32( at );
		cast.Blend = (SurfRideBlend)Math.Min( flags & 15, (uint)SurfRideBlend.Multiply );
		(cast.MirrorX, cast.MirrorY, cast.Turned) = ((flags & 0x10) != 0, (flags & 0x20) != 0, (flags & 0x40) != 0);
		cast.PivotKind = (int)(flags >> 19 & 15);
		cast.Pivot = data.Vec2( at + 12 );
		cast.Start.Size = data.Vec2( at + 4 );
		cast.Start.TopLeft = Color( at + 20 );
		cast.Start.BottomLeft = Color( at + 24 );
		cast.Start.TopRight = Color( at + 28 );
		cast.Start.BottomRight = Color( at + 32 );
		if ( cast.Kind == SurfRideKind.Picture )
		{
			cast.Start.Part = data.I16( at + 36 );
			cast.Parts = ReadParts( Offset( at + 48 ), data.I16( at + 40 ) );
			if ( (flags & 0x100) != 0 && Offset( at + 64 ) is var text and not 0 )
				cast.Writing = new SurfRideWriting
				{
					Align = (int)(data.U32( text ) >> 2 & 3),
					Text = Text( text + 8 ) ?? "",
					Scale = data.Vec2( text + 16 ),
					Spacing = data.I16( text + 32 ),
					Font = ReadFont( Offset( text + 40 ) ),
				};
			return;
		}
		cast.Parts = ReadParts( Offset( at + 56 ), data.I16( at + 52 ) );
		(cast.Columns, cast.Rows) = (data.I16( at + 44 ), data.I16( at + 46 ));
		cast.Slices = new SurfRideSlice[cast.Columns * cast.Rows];
		for ( int i = 0; i < cast.Slices.Length; i++ )
		{
			int slice = at + 80 + i * 40;
			uint fixes = data.U32( slice );
			cast.Slices[i] = new SurfRideSlice
			{
				KeepsWidth = (fixes & 1) != 0,
				KeepsHeight = (fixes & 2) != 0,
				Size = data.Vec2( slice + 4 ),
				Color = Color( slice + 12 ),
				Glow = Color( slice + 16 ),
				TopLeft = Color( slice + 20 ),
				BottomLeft = Color( slice + 24 ),
				TopRight = Color( slice + 28 ),
				BottomRight = Color( slice + 32 ),
				Part = data.I16( slice + 36 ),
			};
		}
	}

	SurfRideAnimation ReadAnimation( int at, SurfRideLayer layer )
	{
		var animation = new SurfRideAnimation { Name = Text( at ), Length = data.I32( at + 16 ), Repeats = data.U8( at + 40 ) != 0 };
		var tracks = new List<SurfRideTrack>();
		int motions = Offset( at + 24 );
		for ( int i = 0; i < data.I32( at + 12 ); i++ )
		{
			int motion = motions + i * 16, first = Offset( motion + 8 ), id = data.U16( motion );
			int cast = Array.FindIndex( layer.Casts, c => c.Id == id );
			for ( int track = 0; track < data.U16( motion + 2 ) && cast >= 0; track++ ) tracks.Add( ReadTrack( first + track * 24, cast ) );
		}
		animation.Tracks = tracks.ToArray();
		return animation;
	}

	SurfRideTrack ReadTrack( int at, int cast )
	{
		uint flags = data.U32( at + 4 );
		int smooth = (int)(flags & 3), value = (int)(flags >> 4 & 15);
		// Curves carry the two slopes of each key, and where every key chooses for itself, its choice.
		int size = 8 + (smooth >= 2 ? 8 : 0) + (smooth == 3 ? 4 : 0);
		var track = new SurfRideTrack
		{
			Cast = cast, Kind = data.I16( at ), Repeats = (flags & 0x100) != 0, First = data.I32( at + 8 ), Last = data.I32( at + 12 ), Keys = new SurfRideKey[data.U16( at + 2 )],
		};
		int keys = Offset( at + 16 );
		for ( int i = 0; i < track.Keys.Length; i++ )
		{
			int key = keys + i * size;
			track.Keys[i] = new SurfRideKey
			{
				Frame = data.I32( key ),
				Value = value switch { 1 => data.F32( key + 4 ), 3 => data.U8( key + 4 ), 5 => 0, _ => data.I32( key + 4 ) },
				Color = value == 5 ? Color( key + 4 ) : default,
				In = smooth >= 2 ? data.F32( key + 8 ) : 0,
				Out = smooth >= 2 ? data.F32( key + 12 ) : 0,
				Smooth = smooth == 3 ? data.I32( key + 16 ) : smooth,
			};
		}
		return track;
	}
}

/// <summary>A picture file and the parts of it that are used, each as left, top, right and bottom from 0 to 1.</summary>
public sealed class SurfRideTexture
{
	public string File;
	public int Width, Height;
	public Vector4[] Parts;
}

/// <summary>One part of a texture.</summary>
public readonly record struct SurfRidePart( SurfRideTexture Texture, int Number )
{
	public Vector4 Area => Texture.Parts[Number];
	public Vector2 Size => new( (Area.Z - Area.X) * Texture.Width, (Area.W - Area.Y) * Texture.Height );
}

public sealed class SurfRideFont
{
	public readonly Dictionary<char, SurfRidePart> Letters = new();
}

public sealed class SurfRideWriting
{
	/// <summary>0 left, 1 middle, 2 right.</summary>
	public int Align;
	public string Text;
	public Vector2 Scale;
	public float Spacing;
	public SurfRideFont Font;
}

public sealed class SurfRideLayer
{
	public string Name;
	public SurfRideCast[] Casts;
	public SurfRideAnimation[] Animations;

	public SurfRideAnimation Animation( string name )
	{
		foreach ( var animation in Animations )
			if ( animation.Name == name ) return animation;
		return null;
	}

	/// <summary>The place of a cast in the list, -1 when there is none of this name.</summary>
	public int Cast( string name )
	{
		for ( int i = 0; i < Casts.Length; i++ )
			if ( Casts[i].Name == name ) return i;
		return -1;
	}
}

public enum SurfRideKind { Nothing, Picture, Frame, Layer }

public enum SurfRideBlend { Alpha, Add, Subtract, Multiply }

public sealed class SurfRideCast
{
	public string Name;
	public int Id;
	public SurfRideKind Kind;
	/// <summary>The first cast inside this one and the next one beside it, -1 for none.</summary>
	public int Child, Next;
	/// <summary>What it takes over from the cast it is in: colour, glow, being hidden.</summary>
	public bool SharesColor, SharesGlow, SharesShown;
	/// <summary>Not drawn itself: what is in it can only be seen where it would be.</summary>
	public bool Masks;
	/// <summary>Which point of the stretching frame it is in it stays with.</summary>
	public int Anchor;
	public SurfRideState Start;

	public SurfRideBlend Blend;
	public bool MirrorX, MirrorY;
	/// <summary>The picture is turned by a quarter to the left.</summary>
	public bool Turned;
	public int PivotKind;
	public Vector2 Pivot;
	public SurfRidePart[] Parts;
	public SurfRideWriting Writing;

	/// <summary>A frame in rows from the top, each from the left.</summary>
	public SurfRideSlice[] Slices;
	public int Columns, Rows;

	public SurfRideLayer Layer;

	/// <summary>The point its place is about, from its top left corner, right and down.</summary>
	public Vector2 PivotOf( Vector2 size ) => PivotKind < 9 ? new Vector2( size.X * (PivotKind % 3) / 2, size.Y * (PivotKind / 3) / 2 ) : Pivot;
}

public struct SurfRideSlice
{
	/// <summary>Stays as wide or as high as it is when the frame stretches.</summary>
	public bool KeepsWidth, KeepsHeight;
	public Vector2 Size;
	public Vector4 Color, Glow, TopLeft, BottomLeft, TopRight, BottomRight;
	public int Part;
}

/// <summary>Everything about a cast an animation can change. A cast looks like texture * colour * corner colour + glow.</summary>
public struct SurfRideState
{
	public bool Shown;
	public Vector2 Position, Scale, Size;
	/// <summary>Towards the camera.</summary>
	public float Depth;
	/// <summary>Radians, to the left.</summary>
	public float Angle;
	public Vector4 Color, Glow, TopLeft, BottomLeft, TopRight, BottomRight;
	/// <summary>Which of its parts it shows. Between two numbers it is between those two: that is how a texture flows.</summary>
	public float Part;
}

public sealed class SurfRideAnimation
{
	public string Name;
	/// <summary>In frames, 60 a second.</summary>
	public int Length;
	public bool Repeats;
	public SurfRideTrack[] Tracks;

	/// <summary>Puts the casts of its layer where they are at a moment. What it has no key frames for stays as it is.</summary>
	public void Apply( float frame, SurfRideState[] casts )
	{
		foreach ( var track in Tracks ) track.Apply( frame, ref casts[track.Cast] );
	}
}

public struct SurfRideKey
{
	public float Frame, Value, In, Out;
	public Vector4 Color;
	/// <summary>To the next key: 0 not at all, 1 straight, 2 along a curve with the slopes Out here and In there.</summary>
	public int Smooth;
}

/// <summary>One value of one cast over time.</summary>
public sealed class SurfRideTrack
{
	public int Cast, Kind, First, Last;
	/// <summary>Goes round between First and Last by itself, whatever the animation does.</summary>
	public bool Repeats;
	public SurfRideKey[] Keys;

	const int WholeColor = 9, Shown = 10, WholeGlow = 20;

	public void Apply( float frame, ref SurfRideState cast )
	{
		if ( Keys.Length == 0 ) return;
		if ( Repeats && Last > First )
		{
			float round = (frame - First) % (Last - First);
			frame = First + (round < 0 ? round + Last - First : round);
		}
		int at = 0;
		while ( at < Keys.Length - 1 && Keys[at + 1].Frame <= frame ) at++;
		ref var from = ref Keys[at];
		ref var to = ref Keys[Math.Min( at + 1, Keys.Length - 1 )];
		float length = to.Frame - from.Frame, along = length > 0 ? Math.Clamp( (frame - from.Frame) / length, 0, 1 ) : 0;
		if ( from.Smooth == 0 ) along = 0;
		if ( Kind is WholeColor or WholeGlow or >= 13 and <= 16 )
		{
			var color = Vector4.Lerp( from.Color, to.Color, along );
			switch ( Kind )
			{
				case WholeColor: cast.Color = color; break;
				case WholeGlow: cast.Glow = color; break;
				case 13: cast.TopLeft = color; break;
				case 14: cast.TopRight = color; break;
				case 15: cast.BottomLeft = color; break;
				case 16: cast.BottomRight = color; break;
			}
			return;
		}
		float value = from.Value + (to.Value - from.Value) * along;
		if ( from.Smooth == 2 && along > 0 )
		{
			float two = along * along, three = two * along;
			value = from.Value * (2 * three - 3 * two + 1) + to.Value * (3 * two - 2 * three) + (from.Out * (three - 2 * two + along) + to.In * (three - two)) * length;
		}
		switch ( Kind )
		{
			case 0: cast.Position.X = value; break;
			case 1: cast.Position.Y = value; break;
			case 2: cast.Depth = value; break;
			case 5: cast.Angle = value * MathF.Tau / 65536; break;
			case 6: cast.Scale.X = value; break;
			case 7: cast.Scale.Y = value; break;
			case Shown: cast.Shown = value != 0; break;
			case 11: cast.Size.X = value; break;
			case 12: cast.Size.Y = value; break;
			case 17: cast.Part = value; break;
			case >= 21 and <= 24: Set( ref cast.Color, Kind - 21, value ); break;
			case >= 25 and <= 28: Set( ref cast.TopLeft, Kind - 25, value ); break;
			case >= 29 and <= 32: Set( ref cast.TopRight, Kind - 29, value ); break;
			case >= 33 and <= 36: Set( ref cast.BottomLeft, Kind - 33, value ); break;
			case >= 37 and <= 40: Set( ref cast.BottomRight, Kind - 37, value ); break;
			case >= 41 and <= 44: Set( ref cast.Glow, Kind - 41, value ); break;
		}
	}

	static void Set( ref Vector4 color, int part, float value )
	{
		switch ( part )
		{
			case 0: color.X = value; break;
			case 1: color.Y = value; break;
			case 2: color.Z = value; break;
			default: color.W = value; break;
		}
	}
}
