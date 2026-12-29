using System;
using HedgehogEngine2.Formats.Interface;

namespace HedgehogEngine2.Interface;

/// <summary>
/// A layer of a game's interface while it is in use: how its casts look right now and which animation plays. An animation only
/// moves what it has key frames for, everything else stays as the one before has left it, as in the game.
/// </summary>
sealed class InterfaceLayer
{
	public readonly SurfRideLayer Layer;
	public readonly SurfRideState[] Casts;

	/// <summary>The layers in it, by the cast that shows them.</summary>
	public readonly InterfaceLayer[] Inside;

	/// <summary>What the game itself puts in, by cast: numbers, names and pictures of keys.</summary>
	public readonly InterfaceContent[] Contents;

	public bool Shown = true;

	SurfRideAnimation playing, next;
	float frame;

	public InterfaceLayer( SurfRideLayer layer )
	{
		Layer = layer;
		Casts = new SurfRideState[layer.Casts.Length];
		Inside = new InterfaceLayer[Casts.Length];
		Contents = new InterfaceContent[Casts.Length];
		for ( int i = 0; i < Casts.Length; i++ )
		{
			Casts[i] = layer.Casts[i].Start;
			if ( layer.Casts[i].Layer is { } inner ) Inside[i] = new InterfaceLayer( inner );
		}
	}

	/// <summary>The layer of this name in here, however deep.</summary>
	public InterfaceLayer Find( string name )
	{
		foreach ( var inner in Inside )
			if ( inner is not null && (inner.Layer.Name == name ? inner : inner.Find( name )) is { } found ) return found;
		return null;
	}

	/// <summary>Null for a cast this version of the game doesn't have.</summary>
	public InterfaceContent Content( string cast ) => Layer.Cast( cast ) is var at and >= 0 ? Contents[at] ??= new() : null;

	/// <summary>Starts an animation. The second one follows when it is over.</summary>
	public void Play( string name, string then = null, float from = 0 )
	{
		(playing, next, frame) = (Layer.Animation( name ), then is null ? null : Layer.Animation( then ), from);
		playing?.Apply( frame, Casts );
	}

	public bool Plays( string name ) => playing?.Name == name;

	/// <summary>It has come to the end of an animation that doesn't go round.</summary>
	public bool Over => playing is null || !playing.Repeats && next is null && frame >= playing.Length;

	/// <summary>How far the animation is, in frames.</summary>
	public float Frame => frame;

	/// <summary>Some animations are scales: the game puts them where a value is, and they stay there.</summary>
	public void Set( string name, float value ) => Layer.Animation( name )?.Apply( value, Casts );

	public void Step( float frames )
	{
		if ( !Shown ) return;
		if ( playing is not null )
		{
			frame += frames;
			if ( playing.Repeats && playing.Length > 0 ) frame %= playing.Length;
			else if ( frame >= playing.Length && next is not null )
			{
				playing.Apply( playing.Length, Casts );
				(frame, playing, next) = (frame - playing.Length, next, null);
			}
			else frame = MathF.Min( frame, playing.Length );
			playing.Apply( frame, Casts );
		}
		foreach ( var inner in Inside ) inner?.Step( frames );
	}
}

/// <summary>Something the game fills in: letters of a font of its interface, or a picture or words in a place it has left for them.</summary>
sealed class InterfaceContent
{
	public readonly char[] Letters = new char[12];
	public int Count;
	public Texture Picture;
	public string Words;

	/// <summary>Writes a number with leading zeros, and what follows it.</summary>
	public InterfaceContent Number( int value, int digits )
	{
		for ( int i = digits - 1; i >= 0; i--, value /= 10 ) Letters[Count + i] = (char)('0' + value % 10);
		Count += digits;
		return this;
	}

	public InterfaceContent Letter( char letter )
	{
		Letters[Count++] = letter;
		return this;
	}

	public InterfaceContent Clear()
	{
		Count = 0;
		return this;
	}
}
