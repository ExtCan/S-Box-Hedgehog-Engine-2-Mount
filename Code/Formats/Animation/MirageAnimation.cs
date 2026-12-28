namespace HedgehogEngine2.Formats.Animation;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>The six Mirage keyframe-animation resources SxSG still uses (identical in layout to HE1 Generations).</summary>
public enum MirageAnimationKind
{
	/// <summary><c>.uv-anim</c> (ResAnimTexSrt, v3): texture offset / rotation / scale per texture slot.</summary>
	Uv,
	/// <summary><c>.pt-anim</c> (ResAnimTexPat, v2): texture pattern (flip-book) as indices into a texture name list.</summary>
	TexturePattern,
	/// <summary><c>.mat-anim</c> (ResAnimMaterial, v2): material parameter components.</summary>
	Material,
	/// <summary><c>.vis-anim</c> (ResAnimVis, v1): mesh / node visibility (0 or 1).</summary>
	Visibility,
	/// <summary><c>.cam-anim</c> (ResAnimCameraContainer, v2): event cameras.</summary>
	Camera,
	/// <summary><c>.lit-anim</c> (ResAnimLightContainer, v2): light parameters.</summary>
	Light,
}

/// <summary>How a keyframe set blends between keys (HedgeDocs: 0 linear, 1 constant).</summary>
public enum MirageInterpolation : byte
{
	Linear = 0,
	/// <summary>Step: the value of the last key at or before the frame.</summary>
	Constant = 1,
}

/// <summary>uv-anim keyframe set types (HedgeDocs / AshDumpLib names). Offsets are in UV units, rotation in radians [INF].</summary>
public static class MirageUvTrack
{
	public const byte OffsetU = 0;
	public const byte OffsetV = 1;
	public const byte Rotation = 2;
	public const byte ScaleU = 3;
	public const byte ScaleV = 4;
}

/// <summary>
/// cam-anim keyframe set types: each indexes the camera's 14 base floats (position xyz 0-2, rotation xyz 3-5, aim
/// point xyz 6-8, twist 9, near 10, far 11, field of view 12, aspect 13). SxSG uses 0-2 and 6-12.
/// </summary>
public static class MirageCameraTrack
{
	public const byte PositionX = 0;
	public const byte RotationX = 3;
	public const byte AimX = 6;
	public const byte Twist = 9;
	public const byte NearClip = 10;
	public const byte FarClip = 11;
	public const byte FieldOfView = 12;
	public const byte Aspect = 13;
}

/// <summary>
/// One keyframe set: a curve for one channel (<see cref="Type"/>, whose meaning depends on the resource kind) made of
/// keys {frame, value} sorted by frame. Frames are in the animation's frame units (see <see cref="MirageAnimation.FrameRate"/>).
/// </summary>
public sealed class MirageKeyframeSet
{
	public byte Type { get; }
	/// <summary>Raw flag byte (pt-anim sets use 1; meaning unknown).</summary>
	public byte Flag { get; }
	/// <summary>Raw interpolation byte: 0 linear, 1 constant (see <see cref="MirageInterpolation"/>).</summary>
	public byte InterpolationRaw { get; }
	/// <summary>Raw second flag byte (always 0 in SxSG).</summary>
	public byte Flag2 { get; }
	/// <summary>Index of the first key in the file's shared key table.</summary>
	public int FirstKey { get; }
	public float[] Frames { get; }
	public float[] Values { get; }

	public MirageInterpolation Interpolation => InterpolationRaw == 1 ? MirageInterpolation.Constant : MirageInterpolation.Linear;
	public int Count => Frames.Length;

	internal MirageKeyframeSet( byte type, byte flag, byte interpolation, byte flag2, int firstKey, float[] frames, float[] values )
	{
		Type = type;
		Flag = flag;
		InterpolationRaw = interpolation;
		Flag2 = flag2;
		FirstKey = firstKey;
		Frames = frames;
		Values = values;
	}

	/// <summary>
	/// The curve's value at <paramref name="frame"/>: clamped to the first / last key outside the key range; between keys
	/// linear or constant according to <see cref="Interpolation"/>. An empty set returns <paramref name="fallback"/>.
	/// </summary>
	public float Sample( float frame, float fallback = 0 ) =>
		Interpolation == MirageInterpolation.Constant ? SampleStep( frame, fallback ) : SampleLinear( frame, fallback );

	/// <summary>Linear interpolation between the bracketing keys, clamped at the ends.</summary>
	public float SampleLinear( float frame, float fallback = 0 )
	{
		int n = Frames.Length;
		if ( n == 0 ) return fallback;
		if ( !(frame > Frames[0]) ) return Values[0];
		if ( frame >= Frames[n - 1] ) return Values[n - 1];
		int lo = Bracket( frame );
		float f0 = Frames[lo], f1 = Frames[lo + 1];
		float t = (frame - f0) / (f1 - f0);
		return Values[lo] + (Values[lo + 1] - Values[lo]) * t;
	}

	/// <summary>The value of the last key at or before <paramref name="frame"/> (the first key before the range).</summary>
	public float SampleStep( float frame, float fallback = 0 )
	{
		int n = Frames.Length;
		if ( n == 0 ) return fallback;
		if ( !(frame > Frames[0]) ) return Values[0];
		if ( frame >= Frames[n - 1] ) return Values[n - 1];
		return Values[Bracket( frame )];
	}

	/// <summary>Index lo with Frames[lo] &lt;= frame &lt; Frames[lo + 1], for a frame strictly inside the key range.</summary>
	int Bracket( float frame )
	{
		int lo = 0, hi = Frames.Length - 1;
		while ( hi - lo > 1 )
		{
			int mid = (lo + hi) >> 1;
			if ( Frames[mid] <= frame ) lo = mid;
			else hi = mid;
		}
		return lo;
	}

	/// <summary>True if the key frames never decrease.</summary>
	public bool IsSorted()
	{
		for ( int i = 1; i < Frames.Length; i++ )
			if ( !(Frames[i] >= Frames[i - 1]) ) return false;
		return true;
	}
}

/// <summary>
/// One animation of a Mirage *-anim file: a name (its target, see the kinds), a frame rate, a frame range and keyframe
/// sets. <see cref="MirageCameraAnimation"/> and <see cref="MirageLightAnimation"/> add their base values.
/// </summary>
public class MirageAnimation
{
	/// <summary>
	/// uv-anim v3 / pt-anim: material texture names (<c>&lt;material&gt;-NNNN</c>), joined with '/' when one animation drives
	/// several; mat-anim: usually "default"; vis-anim: the mesh / node name; cam-anim / lit-anim: the camera / light name.
	/// </summary>
	public string Name { get; }
	/// <summary>Frames per second (60 in SxSG, 30 or 24 for a few).</summary>
	public float FrameRate { get; }
	public float StartFrame { get; }
	public float EndFrame { get; }
	public MirageKeyframeSet[] Sets { get; }

	/// <summary>(EndFrame - StartFrame) / FrameRate seconds.</summary>
	public float Duration => FrameRate > 0 ? (EndFrame - StartFrame) / FrameRate : 0;

	internal MirageAnimation( string name, float frameRate, float startFrame, float endFrame, MirageKeyframeSet[] sets )
	{
		Name = name;
		FrameRate = frameRate;
		StartFrame = startFrame;
		EndFrame = endFrame;
		Sets = sets;
	}

	/// <summary>The '/'-separated names in <see cref="Name"/> (one entry when there is no '/').</summary>
	public string[] TargetNames => string.IsNullOrEmpty( Name ) ? Array.Empty<string>() : Name.Split( '/', StringSplitOptions.RemoveEmptyEntries );

	/// <summary>The first keyframe set of this type, or null.</summary>
	public MirageKeyframeSet Find( byte type )
	{
		foreach ( var set in Sets )
			if ( set.Type == type ) return set;
		return null;
	}

	/// <summary>The value of the set of this type at <paramref name="frame"/>, or <paramref name="fallback"/> if there is no such set.</summary>
	public float Sample( byte type, float frame, float fallback )
	{
		var set = Find( type );
		return set == null ? fallback : set.Sample( frame, fallback );
	}

	/// <summary>
	/// The animation frame <paramref name="seconds"/> after the start: <c>StartFrame + seconds * FrameRate</c>, wrapped into
	/// [StartFrame, EndFrame) when <paramref name="loop"/>, otherwise clamped to [StartFrame, EndFrame].
	/// </summary>
	public float FrameAt( float seconds, bool loop )
	{
		float length = EndFrame - StartFrame;
		float offset = seconds * FrameRate;
		if ( !(length > 0) ) return StartFrame;
		if ( loop )
		{
			offset %= length;
			if ( offset < 0 ) offset += length;
			return StartFrame + offset;
		}
		return Math.Clamp( StartFrame + offset, StartFrame, EndFrame );
	}

	/// <summary>uv-anim: the texture transform at a frame; missing channels give offset 0, rotation 0, scale 1.</summary>
	public void SampleUv( float frame, out Vector2 offset, out float rotation, out Vector2 scale )
	{
		offset = new Vector2( Sample( MirageUvTrack.OffsetU, frame, 0 ), Sample( MirageUvTrack.OffsetV, frame, 0 ) );
		rotation = Sample( MirageUvTrack.Rotation, frame, 0 );
		scale = new Vector2( Sample( MirageUvTrack.ScaleU, frame, 1 ), Sample( MirageUvTrack.ScaleV, frame, 1 ) );
	}

	/// <summary>vis-anim: true if the target is visible at the frame (set type 0, value &gt;= 0.5); visible if there is no set.</summary>
	public bool SampleVisible( float frame ) => Sample( 0, frame, 1 ) >= 0.5f;
}

/// <summary>
/// A cam-anim camera: <c>{name, u8 rotationOrAim, pad[3], f32 fps, start, end, u32 setCount, f32 base[14], sets}</c>.
/// The base values are used for channels without a keyframe set. Positions are HE2 world space (Y-up, metres); the
/// field of view is stored in radians (0.75..0.87 in SxSG, vertical [INF]); <see cref="RotationOrAim"/> is 1 in every
/// SxSG camera (look at <see cref="Aim"/>, rolled by <see cref="Twist"/> radians).
/// </summary>
public sealed class MirageCameraAnimation : MirageAnimation
{
	public byte RotationOrAim { get; }
	public float[] Base { get; }

	public Vector3 Position => new( Base[0], Base[1], Base[2] );
	public Vector3 Rotation => new( Base[3], Base[4], Base[5] );
	public Vector3 Aim => new( Base[6], Base[7], Base[8] );
	public float Twist => Base[9];
	public float NearClip => Base[10];
	public float FarClip => Base[11];
	public float FieldOfView => Base[12];
	public float Aspect => Base[13];

	internal MirageCameraAnimation( string name, byte rotationOrAim, float frameRate, float startFrame, float endFrame, float[] baseValues,
		MirageKeyframeSet[] sets ) : base( name, frameRate, startFrame, endFrame, sets )
	{
		RotationOrAim = rotationOrAim;
		Base = baseValues;
	}

	/// <summary>Base channel <paramref name="index"/> (0..13, see <see cref="MirageCameraTrack"/>) at a frame.</summary>
	public float SampleChannel( byte index, float frame ) => Sample( index, frame, index < Base.Length ? Base[index] : 0 );

	public Vector3 SamplePosition( float frame ) =>
		new( SampleChannel( 0, frame ), SampleChannel( 1, frame ), SampleChannel( 2, frame ) );

	public Vector3 SampleRotation( float frame ) =>
		new( SampleChannel( 3, frame ), SampleChannel( 4, frame ), SampleChannel( 5, frame ) );

	public Vector3 SampleAim( float frame ) =>
		new( SampleChannel( 6, frame ), SampleChannel( 7, frame ), SampleChannel( 8, frame ) );
}

/// <summary>
/// A lit-anim light: <c>{name, u32 typeFlags, f32 fps, start, end, u32 setCount, f32 parameters[28], sets}</c>. Set
/// types (15 and 23 in SxSG) are taken as indices into <see cref="Parameters"/> [INF]; the parameter layout is not known.
/// </summary>
public sealed class MirageLightAnimation : MirageAnimation
{
	public uint TypeFlags { get; }
	public float[] Parameters { get; }

	internal MirageLightAnimation( string name, uint typeFlags, float frameRate, float startFrame, float endFrame, float[] parameters,
		MirageKeyframeSet[] sets ) : base( name, frameRate, startFrame, endFrame, sets )
	{
		TypeFlags = typeFlags;
		Parameters = parameters;
	}

	/// <summary>Parameter <paramref name="index"/> at a frame: its keyframe set if any, else the stored value.</summary>
	public float SampleParameter( byte index, float frame ) => Sample( index, frame, index < Parameters.Length ? Parameters[index] : 0 );
}

/// <summary>
/// A Mirage keyframe-animation file (big-endian legacy Mirage container, read with <see cref="MirageResource"/>):
/// <code>
/// 0x00 u32 fileSize, version, dataSize, dataOffset (0x18), offsetTableOffset, 0
/// 0x18 root {u32 data*, dataSize, keys*, keysSize, strings*, stringsSize [, textures*, texturesSize: pt-anim only]}
///      (pointers relative to 0x18; string fields everywhere are offsets into the string table)
/// keys  {f32 frame, f32 value}[keysSize / 8], shared by every set
/// set   {u8 type, u8 flag, u8 interpolation, u8 flag2, u32 keyCount, u32 firstKey} (12 bytes)
/// data  uv/pt-anim {name material, name texset, u32 animCount, u32 anim*[]}
///       mat-anim   {name material, u32 animCount, u32 anim*[]}
///       vis-anim   {name model, name input, u32 animCount, u32 anim*[]}
///       cam-anim   {u32 cameraCount, u32 camera*[]}   lit-anim {u32 lightCount, u32 light*[]}
/// anim  {name, f32 fps, f32 start, f32 end, u32 setCount, set[]} (cameras and lights: see their classes)
/// </code>
/// uv-anim v3 (SxSG): the texset is "none" and each animation's name lists the material's texture names it drives,
/// joined with '/'; <see cref="AnimationsByTexture"/> resolves every animation (later ones win for a texture named
/// twice). pt-anim set type 0 values index <see cref="Textures"/>.
/// </summary>
public sealed class MirageAnimationFile
{
	public MirageAnimationKind Kind { get; }
	/// <summary>The container's data version (uv 3, pt 2, mat 2, vis 1, cam 2, lit 2 in SxSG).</summary>
	public uint Version { get; }
	/// <summary>uv/pt/mat-anim: material name; vis-anim: model name; null for cam/lit-anim.</summary>
	public string Target { get; }
	/// <summary>uv/pt-anim: texset name ("none" in v3); vis-anim: input name; null otherwise.</summary>
	public string SecondaryTarget { get; }
	/// <summary>pt-anim texture names (empty for the other kinds).</summary>
	public string[] Textures { get; }
	public MirageAnimation[] Animations { get; }
	/// <summary>Number of keys in the shared key table.</summary>
	public int KeyCount { get; }

	MirageAnimationFile( MirageAnimationKind kind, uint version, string target, string secondaryTarget, string[] textures,
		MirageAnimation[] animations, int keyCount )
	{
		Kind = kind;
		Version = version;
		Target = target;
		SecondaryTarget = secondaryTarget;
		Textures = textures;
		Animations = animations;
		KeyCount = keyCount;
	}

	/// <summary>The kind for a file extension ("uv-anim" or ".uv-anim" ...), false for anything else.</summary>
	public static bool TryGetKind( string extension, out MirageAnimationKind kind )
	{
		string e = extension == null ? "" : extension.TrimStart( '.' ).ToLowerInvariant();
		switch ( e )
		{
			case "uv-anim": kind = MirageAnimationKind.Uv; return true;
			case "pt-anim": kind = MirageAnimationKind.TexturePattern; return true;
			case "mat-anim": kind = MirageAnimationKind.Material; return true;
			case "vis-anim": kind = MirageAnimationKind.Visibility; return true;
			case "cam-anim": kind = MirageAnimationKind.Camera; return true;
			case "lit-anim": kind = MirageAnimationKind.Light; return true;
			default: kind = MirageAnimationKind.Uv; return false;
		}
	}

	/// <summary>The file extension (without dot) of a kind.</summary>
	public static string ExtensionOf( MirageAnimationKind kind ) => kind switch
	{
		MirageAnimationKind.Uv => "uv-anim",
		MirageAnimationKind.TexturePattern => "pt-anim",
		MirageAnimationKind.Material => "mat-anim",
		MirageAnimationKind.Visibility => "vis-anim",
		MirageAnimationKind.Camera => "cam-anim",
		_ => "lit-anim",
	};

	/// <summary>
	/// uv-anim / pt-anim: texture name to the animation that drives it, over all animations in file order (a later
	/// animation replaces an earlier one for a texture both name). Other kinds: animation name to animation.
	/// </summary>
	public Dictionary<string, MirageAnimation> AnimationsByTexture()
	{
		var map = new Dictionary<string, MirageAnimation>( StringComparer.Ordinal );
		foreach ( var animation in Animations )
			foreach ( var name in animation.TargetNames )
				map[name] = animation;
		return map;
	}

	/// <summary>pt-anim: the texture name shown at a frame (set type 0, step sampled), or null.</summary>
	public string TextureAt( MirageAnimation animation, float frame )
	{
		var set = animation.Find( 0 );
		if ( set == null || set.Count == 0 ) return null;
		int index = (int)MathF.Floor( set.SampleStep( frame ) + 0.5f );
		return index >= 0 && index < Textures.Length ? Textures[index] : null;
	}

	public static MirageAnimationFile Read( byte[] data, MirageAnimationKind kind )
	{
		var resource = MirageResource.Read( data );
		if ( resource.Kind != MirageKind.Legacy ) throw new InvalidDataException( "Mirage *-anim files use the legacy container" );
		int origin = resource.Origin;
		int end = resource.Start + resource.Length;
		var r = resource.Reader();
		int root = resource.DataStart;
		int rootSize = kind == MirageAnimationKind.TexturePattern ? 32 : 24;
		Check( root, rootSize, end, "root" );

		int block = Pointer( r, root, end, 4, "data" );
		int keysAt = origin + (int)r.U32( root + 8 );
		uint keysSize = r.U32( root + 12 );
		int stringsAt = origin + (int)r.U32( root + 16 );
		uint stringsSize = r.U32( root + 20 );
		if ( keysSize % 8 != 0 ) throw new InvalidDataException( $"Mirage key table size {keysSize} is not a multiple of 8" );
		Check( keysAt, keysSize, end, "key table" );
		Check( stringsAt, stringsSize, end, "string table" );
		int keyCount = (int)(keysSize / 8);
		int stringsEnd = stringsAt + (int)stringsSize;

		string Name( int field )
		{
			uint offset = r.U32( field );
			if ( offset >= stringsSize ) throw new InvalidDataException( $"Mirage string offset 0x{offset:X} is outside the string table" );
			int at = stringsAt + (int)offset;
			int stop = Array.IndexOf( data, (byte)0, at, stringsEnd - at );
			return System.Text.Encoding.ASCII.GetString( data, at, (stop < 0 ? stringsEnd : stop) - at );
		}

		var textures = Array.Empty<string>();
		if ( kind == MirageAnimationKind.TexturePattern )
		{
			int texturesAt = origin + (int)r.U32( root + 24 );
			uint texturesSize = r.U32( root + 28 );
			Check( texturesAt, texturesSize, end, "texture list" );
			var names = new List<string>();
			int start = texturesAt, stop = texturesAt + (int)texturesSize;
			for ( int i = texturesAt; i <= stop; i++ )
			{
				if ( i < stop && data[i] != 0 ) continue;
				if ( i > start ) names.Add( System.Text.Encoding.ASCII.GetString( data, start, i - start ) );
				start = i + 1;
			}
			textures = names.ToArray();
		}

		string target = null, secondary = null;
		int countField;
		switch ( kind )
		{
			case MirageAnimationKind.Uv:
			case MirageAnimationKind.TexturePattern:
			case MirageAnimationKind.Visibility:
				Check( block, 12, end, "data block" );
				target = Name( block );
				secondary = Name( block + 4 );
				countField = block + 8;
				break;
			case MirageAnimationKind.Material:
				Check( block, 8, end, "data block" );
				target = Name( block );
				countField = block + 4;
				break;
			default:
				Check( block, 4, end, "data block" );
				countField = block;
				break;
		}
		uint animationCount = r.U32( countField );
		Check( countField + 4, animationCount * 4L, end, "animation list" );

		var animations = new MirageAnimation[animationCount];
		for ( int i = 0; i < animations.Length; i++ )
		{
			int a = Pointer( r, countField + 4 + 4 * i, end, 24, "animation" );
			string name = Name( a );
			switch ( kind )
			{
				case MirageAnimationKind.Camera:
				{
					Check( a, 80, end, "camera" );
					var baseValues = r.Floats( a + 24, 14 );
					var sets = ReadSets( r, a + 80, r.U32( a + 20 ), keysAt, keyCount, end );
					animations[i] = new MirageCameraAnimation( name, r.U8( a + 4 ), r.F32( a + 8 ), r.F32( a + 12 ), r.F32( a + 16 ), baseValues, sets );
					break;
				}
				case MirageAnimationKind.Light:
				{
					Check( a, 136, end, "light" );
					var parameters = r.Floats( a + 24, 28 );
					var sets = ReadSets( r, a + 136, r.U32( a + 20 ), keysAt, keyCount, end );
					animations[i] = new MirageLightAnimation( name, r.U32( a + 4 ), r.F32( a + 8 ), r.F32( a + 12 ), r.F32( a + 16 ), parameters, sets );
					break;
				}
				default:
				{
					Check( a, 20, end, "animation" );
					var sets = ReadSets( r, a + 20, r.U32( a + 16 ), keysAt, keyCount, end );
					animations[i] = new MirageAnimation( name, r.F32( a + 4 ), r.F32( a + 8 ), r.F32( a + 12 ), sets );
					break;
				}
			}
		}
		return new MirageAnimationFile( kind, resource.Version, target, secondary, textures, animations, keyCount );
	}

	static MirageKeyframeSet[] ReadSets( BigEndianReader r, int at, uint count, int keysAt, int keyCount, int end )
	{
		Check( at, count * 12L, end, "keyframe sets" );
		var sets = new MirageKeyframeSet[count];
		for ( int k = 0; k < sets.Length; k++ )
		{
			int o = at + 12 * k;
			uint n = r.U32( o + 4 ), first = r.U32( o + 8 );
			if ( first > keyCount || n > keyCount - first )
				throw new InvalidDataException( $"Mirage keyframe set selects keys {first}..{(long)first + n} of {keyCount}" );
			var frames = new float[n];
			var values = new float[n];
			for ( int i = 0; i < frames.Length; i++ )
			{
				int key = keysAt + 8 * ((int)first + i);
				frames[i] = r.F32( key );
				values[i] = r.F32( key + 4 );
			}
			sets[k] = new MirageKeyframeSet( r.U8( o ), r.U8( o + 1 ), r.U8( o + 2 ), r.U8( o + 3 ), (int)first, frames, values );
		}
		return sets;
	}

	static int Pointer( BigEndianReader r, int field, int end, int size, string what )
	{
		long at = r.Origin + (long)r.U32( field );
		if ( at + size > end ) throw new InvalidDataException( $"Mirage {what} pointer at 0x{field:X} is outside the file" );
		return (int)at;
	}

	static void Check( long at, long size, int end, string what )
	{
		if ( at < 0 || size < 0 || at + size > end ) throw new InvalidDataException( $"Mirage {what} (0x{at:X}, {size} bytes) is outside the file" );
	}
}
