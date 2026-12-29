using System;
using System.Runtime.InteropServices;
using HedgehogEngine2.Formats.Effects;

namespace HedgehogEngine2;

/// <summary>What differs between draws of the particle shader; one effect is one draw per pass it uses, nearly always one.</summary>
[Flags]
enum EffectPass
{
	/// <summary>Mix and add together: colour is multiplied by opacity first, and an added particle covers nothing.</summary>
	Blend = 0,
	Solid = 1,
	Multiply = 2,
	Subtract = 3,
	BlendMask = 3,
	/// <summary>No depth test.</summary>
	OnTop = 4,
	/// <summary>Bends what is behind it.</summary>
	Screen = 8,
}

/// <summary>A particle as the shader reads it (struct Particle in he2_particle.shader).</summary>
[StructLayout( LayoutKind.Sequential )]
struct GpuParticle
{
	public Vector4 Centre, X, Y, Z, Color1, Color2, Color3, Color4, Turn0, Turn1, TurnD, Shift0, Shift1, ShiftD;
}

/// <summary>An emitter's settings as the shader reads them (struct Emitter in he2_particle.shader).</summary>
[StructLayout( LayoutKind.Sequential )]
struct GpuEmitter
{
	public Vector4 Textures, Source1, Source2, ColorCombine1, AlphaCombine1, ColorCombine2, AlphaCombine2, Merge, Soft, Fade, Angle, Distortion, Light;
}

/// <summary>
/// The two buffers all effects share: one row per emitter file, written when it loads, and a ring of particles, written every
/// frame. A vertex carries its particle's place in the ring, so what a frame in flight still draws isn't touched: the ring
/// holds several frames.
/// </summary>
static class EffectTables
{
	const int Frames = 4;

	// An array and not a List: a hot reload of this code leaves lists of its own structs broken
	static GpuEmitter[] rows = new GpuEmitter[512];
	static int rowCount;
	static GpuBuffer<GpuEmitter> emitters;
	static GpuBuffer<GpuParticle> particles;
	static int next;
	static Material material;

	public static GpuBuffer<GpuEmitter> Emitters => emitters;
	public static GpuBuffer<GpuParticle> Particles => particles;
	public static Material Material => material ??= Material.FromShader( "shaders/he2_particle.shader" );

	/// <summary>Makes room for a frame's particles and returns where they start. Main thread.</summary>
	public static int Reserve( int count )
	{
		if ( particles is null || !particles.IsValid || particles.ElementCount < count * Frames )
		{
			particles?.Dispose();
			particles = new GpuBuffer<GpuParticle>( Math.Max( 8192, (int)System.Numerics.BitOperations.RoundUpToPowerOf2( (uint)(count * Frames) ) ), GpuBuffer.UsageFlags.Structured, "He2 particles" );
			next = 0;
		}
		if ( next + count > particles.ElementCount ) next = 0;
		int start = next;
		next += count;
		return start;
	}

	public static EffectPass PassOf( EffectDefinition d )
	{
		var e = d.Emitter;
		var pass = e.DepthMode is 2 or 3 ? EffectPass.Solid : e.Blend switch
		{
			EffectBlend.Multiply => EffectPass.Multiply,
			EffectBlend.Subtract => EffectPass.Subtract,
			_ => EffectPass.Blend,
		};
		if ( e.DepthMode == 1 && !d.IsMark ) pass |= EffectPass.OnTop;
		if ( d.First is null && d.Bend is { Role: 4 or 512 } ) pass |= EffectPass.Screen;
		return pass;
	}

	/// <summary>Adds an emitter's settings to the table. Main thread.</summary>
	public static int Add( EffectDefinition d )
	{
		var e = d.Emitter;
		// Without a second texture its stage is left out: many such files have it set to black or to no opacity
		bool twoStages = d.Second is not null;
		var row = new GpuEmitter
		{
			Textures = new Vector4( Index( d.Textures[0] ), Index( d.Textures[1] ), Index( d.Textures[2] ),
				Address( d.First ) + 9 * Address( d.Second ) + 81 * Address( d.Bend ) ),
			Source1 = Source( e.ColorSource, e.AlphaSource ),
			Source2 = Source( e.ColorSource2, e.AlphaSource2 ),
			AlphaCombine1 = AlphaCombine( e.AlphaOperation ),
			AlphaCombine2 = AlphaCombine( e.AlphaOperation2 ),
			// Measured from where the particle counts as being, which is nearer to the camera than it is drawn
			Soft = e.SoftMode == 2 && e.SoftDistance > 0 && !d.IsMark
				? new Vector4( e.SoftDistance * He2Space.Scale, (e.SoftOffset + d.Particle.DepthOffset) * He2Space.Scale, 1, 0 ) : default,
		};
		var one = ColorCombine( e.ColorOperation );
		var two = ColorCombine( e.ColorOperation2 );
		row.ColorCombine1 = new Vector4( one, twoStages && e.MergeColor == 0 ? 1 : 0 );
		row.ColorCombine2 = new Vector4( two, !twoStages ? 0 : e.MergeColor switch { 1 => 1, 2 => -1, _ => 0 } );
		row.Merge = new Vector4( twoStages && e.MergeAlpha == 0 ? 1 : 0, !twoStages ? 0 : e.MergeAlpha switch { 1 => 1, 2 => -1, _ => 0 },
			d.First is not null && (d.First.Flags & 0x100) != 0 ? 1 : 0, d.Second is not null && (d.Second.Flags & 0x100) != 0 ? 1 : 0 );
		row.Soft.w = (e.DepthMode is 2 or 4 ? e.AlphaReference / 255f : 0) + 0.0004f;

		if ( (e.Flags & 0x80) != 0 )
		{
			row.Fade.x = e.NearFadeStart * He2Space.Scale;
			row.Fade.y = 1 / Math.Max( (e.NearFadeEnd - e.NearFadeStart) * He2Space.Scale, 0.01f );
		}
		if ( (e.Flags & 0x100) != 0 )
		{
			row.Fade.z = e.FarFadeEnd * He2Space.Scale;
			row.Fade.w = 1 / Math.Max( (e.FarFadeEnd - e.FarFadeStart) * He2Space.Scale, 0.01f );
		}
		if ( e.AngleFade )
		{
			float start = MathF.Cos( e.AngleFadeStart ), range = MathF.Cos( e.AngleFadeEnd ) - start;
			row.Angle = new Vector4( start, range > 1e-6f ? 1 / range : 1, 1, 0 );
		}
		// The file names the side to leave out. For a mark that is a side of the box it is thrown from, not of the card drawn here
		row.Angle.w = d.IsMark ? 0 : e.CullMode switch { 1 => 2, 2 => 1, _ => 0 };
		if ( d.Bend is not null )
		{
			// Within one picture of a sheet when it bends the colour texture, on screen when it bends what is behind
			row.Distortion = new Vector4( d.Bend.Strength.X, d.Bend.Strength.Y, 0, 0 );
			if ( d.First is not null ) row.Distortion = new Vector4( d.Bend.Strength.X / Math.Max( d.First.Columns, 1 ), d.Bend.Strength.Y / Math.Max( d.First.Rows, 1 ), 0, 0 );
			else row.Distortion.w = d.Bend.Role == 512 ? 1 : 0;
		}
		row.Distortion.z = e.Blend == EffectBlend.Add ? 1 : 0;
		row.Light.x = d.Shines || d.IsLit ? 0 : 1;

		if ( rowCount == rows.Length ) Array.Resize( ref rows, rowCount * 2 );
		rows[rowCount++] = row;
		if ( emitters is null || !emitters.IsValid || emitters.ElementCount < rows.Length )
		{
			emitters?.Dispose();
			emitters = new GpuBuffer<GpuEmitter>( rows.Length, GpuBuffer.UsageFlags.Structured, "He2 emitters" );
			emitters.SetData( rows.AsSpan( 0, rowCount ) );
		}
		else emitters.SetData( rows.AsSpan( rowCount - 1, 1 ), rowCount - 1 );
		return rowCount - 1;
	}

	/// <summary>Follows the numbers of an emitter's textures, should the engine give them new ones.</summary>
	public static void Refresh( EffectDefinition d )
	{
		var now = new Vector4( Index( d.Textures[0] ), Index( d.Textures[1] ), Index( d.Textures[2] ), rows[d.Row].Textures.w );
		if ( rows[d.Row].Textures == now ) return;
		rows[d.Row].Textures = now;
		emitters.SetData( rows.AsSpan( d.Row, 1 ), d.Row );
	}

	static int Index( Texture texture ) => texture.IsValid() ? texture.Index : -1;

	// The files say 0 to hold the edge, 1 to repeat (what scrolls), 2 to mirror (quarters of a round picture). The shader has the
	// pairs that occur
	static int Address( EffectTexture t ) => t is null ? 0 : (t.AddressU, t.AddressV) switch
	{
		(1, 1) => 0,
		(1, 0) => 1,
		(0, 1) => 3,
		(0, 0) => 4,
		(2, 1) => 5,
		(1, 2) => 6,
		_ => 2,
	};

	static Vector4 Source( int color, int alpha ) => new( color == 0 ? 1 : 0, color == 1 ? 1 : 0, alpha == 0 ? 1 : 0, alpha == 1 ? 1 : 0 );

	static Vector3 ColorCombine( int operation ) => operation switch
	{
		1 => new Vector3( 1, 0, 0 ),
		2 => new Vector3( 0, 0, 1 ),
		3 => new Vector3( 1, 1, 0 ),
		_ => default,
	};

	static Vector4 AlphaCombine( int operation ) => operation switch
	{
		1 => new Vector4( 1, 0, 0, 0 ),
		2 => new Vector4( 1, 1, 0, 0 ),
		3 => new Vector4( 0, 0, 0, 1 ),
		4 => new Vector4( 0, 0, 1, 1 ),
		_ => default,
	};
}
