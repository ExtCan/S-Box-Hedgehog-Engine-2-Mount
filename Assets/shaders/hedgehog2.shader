// Materials of Hedgehog Engine 2 games. The mount reads each .material of the installed game and fills in the textures and
// values (Code/Materials/He2Look.cs); Family picks how they combine. The .slangh files beside this one
// hold what all families share, glass and water, far things that are only a picture, and what only a few materials need.
import sbox.surface.v1;

// The engine's table of all textures again, for the stacks of pictures in it: a texture field holds a number in that table,
// whatever stands there. The register is the one material_textures.slang gives its flat and cube textures.
public Texture3D HedgehogStacks[] : register( t16, space4 );

public struct He2Varyings
{
	public float4 Color : COLOR0;
	public float4 Uv23 : TEXCOORD4;
	public float3 Spot : TEXCOORD6;     // written by Vertex: which way an eye's head faces or lava runs, or the position in the model
	public float3 SpotUp : TEXCOORD7;   // the normal that belongs to that position; where in the world lava is
}

[Stream( Stream.Color ), Stream( Stream.SecondaryUv ), Stream( Stream.VertexPaintBlend ), VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "bWantsFBCopyTexture", "Family == 17 || Family == 18" )]
public struct Hedgehog2 : ISurface
{
	typealias Varyings = He2Varyings;

	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState He2Clamp;
	[Sampler( Filter.Anisotropic, Address.Mirror, 8 )] SamplerState He2Mirror;

	[Engine( EngineResource.FrameBufferCopy )] Texture2D FrameBufferCopy;   // the solid world drawn so far
	[Sampler( Filter.Trilinear, Address.Mirror )] SamplerState ScreenEdge;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, Blend( BlendMode.Multiply )] bool MultiplyBlend;
	[Feature, TwoSided] bool RenderBackfaces;

	[Feature, Options( "Standard | Blend | Rim | Skin | Eye | Fur | Unlit | Ball | Cube | Foliage | Flow | Sky | Slope | Rainbow | Halo | Planet | Kaleidoscope | Glass | Water | Impostor | Hologram | Film | Fuzz | Stack" ), Range( 0, 23 )] int Family;

	// The game's textures hold gamma-space colour in linear formats; the surface applies the curve itself.
	[Opacity, Srgb( false )] Texture2D Color;
	[Srgb( false )] Texture2D Color2;
	[Srgb( false )] Texture2D Prm;      // reflectance, smoothness, metalness, occlusion
	[Srgb( false )] Texture2D Prm2;
	[Srgb( false )] Texture2D Normal;
	[Srgb( false )] Texture2D Normal2;  // of the second layer
	[Srgb( false )] Texture2D Normal3;  // fine detail laid over Normal
	[Srgb( false )] Texture2D Glow;
	[Srgb( false )] Texture2D Glow2;
	[Srgb( false )] Texture2D AlphaMap;
	[Srgb( false )] Texture2D Detail;   // fur strands, eye highlights, ripples, a rainbow
	[Srgb( false )] Texture2D Flow;     // which way fur is combed or a liquid runs, how light fades on skin
	[Srgb( false )] TextureCube Surroundings;

	// Which of the mesh's uv sets each texture reads, plus 4 and 32 times what happens outside 0..1 along u and v (0 repeat,
	// 1 mirror, 2 clamp, 3 mirror once)
	float4 UvSetsA = float4( 0, 0, 0, 0 );   // Color, Prm, Normal, Glow
	float4 UvSetsB = float4( 0, 0, 0, 0 );   // Color2, Prm2, Normal2, AlphaMap
	float4 UvSetsC = float4( 0, 0, 0, 0 );   // Detail, Flow, Normal3, Glow2

	// Where an animation has moved each texture: uv = uv.x * Turn.xy + uv.y * Turn.zw + Shift.xy
	float4 ColorTurn = float4( 1, 0, 0, 1 );
	float4 Color2Turn = float4( 1, 0, 0, 1 );
	float4 PrmTurn = float4( 1, 0, 0, 1 );
	float4 Prm2Turn = float4( 1, 0, 0, 1 );
	float4 NormalTurn = float4( 1, 0, 0, 1 );
	float4 Normal2Turn = float4( 1, 0, 0, 1 );
	float4 Normal3Turn = float4( 1, 0, 0, 1 );
	float4 GlowTurn = float4( 1, 0, 0, 1 );
	float4 Glow2Turn = float4( 1, 0, 0, 1 );
	float4 AlphaMapTurn = float4( 1, 0, 0, 1 );
	float4 DetailTurn = float4( 1, 0, 0, 1 );
	float4 FlowTurn = float4( 1, 0, 0, 1 );
	float4 ColorShift = float4( 0, 0, 0, 0 );
	float4 Color2Shift = float4( 0, 0, 0, 0 );
	float4 PrmShift = float4( 0, 0, 0, 0 );
	float4 Prm2Shift = float4( 0, 0, 0, 0 );
	float4 NormalShift = float4( 0, 0, 0, 0 );
	float4 Normal2Shift = float4( 0, 0, 0, 0 );
	float4 Normal3Shift = float4( 0, 0, 0, 0 );
	float4 GlowShift = float4( 0, 0, 0, 0 );
	float4 Glow2Shift = float4( 0, 0, 0, 0 );
	float4 AlphaMapShift = float4( 0, 0, 0, 0 );
	float4 DetailShift = float4( 0, 0, 0, 0 );
	float4 FlowShift = float4( 0, 0, 0, 0 );

	// The four colours of a material that animations can change
	float4 Diffuse = float4( 1, 1, 1, 1 );
	float4 Ambient = float4( 1, 1, 1, 1 );
	float4 Specular = float4( 1, 1, 1, 1 );
	float4 Emissive = float4( 0, 0, 0, 0 );

	float4 Luminance = float4( 1, 1, 0, 0 );        // how bright the glow is; how bright the edge of a hole is
	float4 PbrFactor = float4( 0.04, 0.2, 0, 0 );   // reflectance, smoothness, metalness where there's no Prm texture
	float4 FalloffFactor = float4( 0, 1, 0, 0 );    // light on the silhouette: strength, exponent, bias, amount
	float4 FalloffColor = float4( 1, 1, 1, 1 );
	float4 Switches = float4( 0, 1, 0, 0 );         // has Prm, vertex colour multiplies (2: only as far as Ambient red leaves it), vertex alpha multiplies, AlphaMap is an opacity
	float4 Switches2 = float4( 0, 0, 0, 0 );        // Color is stored linear, amount of glow of one colour, of the surface's own colour, 1 where Color2 masks Diffuse, 2 where it is fine detail, 3 where Diffuse red is the opacity, 4 a glowing cable, 5 a drop of water
	float4 DetailFactor = float4( 0, 1, 1, 0 );     // Normal3's tiling (0 for none), metres it fades around, half the fade's length, vertex colour weighs it
	float Cutoff = 0.5;
	float4 Lift = float4( 0, 0, 0, 0 );   // decals: how much of the way to the camera they are drawn nearer, to stay above the ground they lie on; outlines: metres they stand off the body

	// Values with a meaning of their own in each family:
	//   Standard  A Detail cuts holes where it is below this    B a far plume that turns its picture as the camera goes around it: where it stands, a turn to add
	//             C a drop's share of its own picture; a plume: -, 1 where the sun shines through it as Detail says; a swinging cable: as jelly under Glass, with 2 for a cable
	//   Blend     A 0 the vertex alpha, 1 worn away, 2 a fine colour laid over, 3 by distance: how wide the second and third picture are tiled
	//             B 2: PbrFactor of the second layer    3: metres where the second and third take over, half of how long that takes
	//   Skin      A 1 where Flow lights it: across it how far it faces the sun, down it the vertex green
	//   Fur       A step length, strand tiling, steps, shade contrast    B averages the colour, strand strength, root shade, height contrast    C 1 where all of it is fur
	//   Eye       A highlight offset, iris parallax    B highlight parallax right, left, up, down    C the cornea's rim: strength, exponent; reflection parallax
	//             D 1 at the end for eyes with a cornea and a glow of their own: how much, how much for a wild projection
	//   Slope     A the direction the second layer gathers on    B how soft its edge is, how much there is everywhere, 1 where Normal3 lies over both layers; Ambient red says how little the vertex colour tints
	//   Foliage   A sway distance, speed, waves per unit, 1 where the vertex alpha weighs it and not the red
	//             B 1 where the vertex alpha darkens the occlusion, 1 where leaves turn to the viewer, how thin leaves are, 1 for cloth with light shining through, 2 for thin rock and rubber
	//             C light through those: how much only at the edge, how much only against the light, share that shade doesn't stop, how bumpy the edge is
	//   Rim       A the rim's colour comes from Color2, the rim glows instead of colouring, 1 for a body of light    B how much that one glows at least, 1 where Color2 is its rim too
	//   Ball      A 1 where the ball is the whole look and not only its glow
	//   Flow      A ripple size u, v; strength of the current (clouds: below 0 along it, above 0 against it), seconds until it repeats    B 1 for clouds, 2 mist, 3 ice, 4 a small cloud; how much sooner strong currents repeat, jumps between repeats
	//             mist: C how deep its relief is, how finely the eye follows it, how suddenly it fades, metres it fades over    D sunlight from which on the sky's share grows and over how much, that share before and after
	//             ice: A how deep its second picture lies, how far bumps push it    a small cloud: C the sky's light at its edge: strength, exponent; everywhere; of both
	//   Rainbow   A smoothness and metalness where the eye grazes the surface, then of the second layer    B where along the ramp each lookup is, and how the camera turns it
	//             C sharpness, rainbow's glow, texture's glow    D the rainbow's strength    E 1 where the colour's alpha says from when on it glows
	//   Halo      A second falloff    B 0 fades to the silhouette, 1 brightest there, 2 a beam of light
	//   Planet    A light of the air: strength, exponent, bias, amount    B lamps at night: offset, sharpness; 1 for a town seen from above; 1 where the night is on the side away from the sun
	//             C height the ground's light fades from, brightness, exponent, share lost each metre    D the ground's light: west, north, east, south
	//   Glass     A bubbles: colour and share of the narrow rim    crystals and jelly: 1 where the vertex blue darkens them
	//             jelly: C -, how steep the spiral of waves around it is, 1 where it wobbles    D its waves up the body: length, sharpness, metres high, speed    E those of the spiral
	//   Impostor  see he2_impostor.slangh
	//   Hologram  A 1 for its outline, 2 for a figure of dots    B how much of the second picture glows, calm and wild
	//   Film      A second normal (0 the smooth one, 1 Normal2 as it is, 2 Normal2 lying deeper), whether it colours, whether it shines, what it glows by (1 vertex colour, 2 Emissive, 3 Ambient)
	//             B as Rainbow    C sharpness (0 takes FalloffFactor), glow, the second picture's glow, speed of the gaps in a gate's glow
	//             D a road: what isn't there yet, what still glows as it appears; 1 for a road, 2 for a gate    E how deep, how bumpy; how fast it runs
	//   Fuzz      A tiling of the fibres; how far they shine against and with the light    B their colour, how sharp their light is    C 1 where a picture wears them off, then their gloss and how much light brings them out
	//   Water     A strength of the current, seconds until it repeats    B waves on the uv and not the world, their speed, metres until they flatten, how suddenly
	//             C sizes of four waves    D their speeds    E how deep the bed lies, how murky it is
	//             the sea: A rates of foam, waves, fine waves    C depth, how far it slides, murk    a river: A tiling, -, strength of the current, seconds    a fall: A ripple size
	//             a clear river: A tiling, bend, foam's edge, foam's threshold    B strength of the current, seconds, speed of the ripples, seconds for its waves
	//             C light on the bed: tiling, current; the second layer's size, how far it lies aside    D its strength, share lost each metre, -, metres it needs
	//             E its waves: how many a metre, how high, how fast they change, how far the current carries them
	//   Stack     Lava: A strength of the current, seconds until it repeats, tiling of the stacks and of the glow    B pictures in a stack
	//             Mountains: nothing
	float4 ShapeA = float4( 0, 0, 0, 0 );
	float4 ShapeB = float4( 0, 0, 0, 0 );
	float4 ShapeC = float4( 0, 0, 0, 0 );
	float4 ShapeD = float4( 0, 0, 0, 0 );
	float4 ShapeE = float4( 0, 0, 0, 0 );

	// Glass and water: how far what's behind them is bent, then which kind they are, then two values of that kind
	float4 Bending = float4( 0, 0, 0, 0 );

	// A second glow: when it takes over (1 Emissive red over a half, 2 Specular red over a half, 3 where it is brighter, 4 both
	// at once, this one in the colour Specular), its strength, 1 where the vertex colour multiplies it
	float4 SecondGlow = float4( 0, 0, 0, 0 );

	// Projections: how thin the fraying silhouette is, metres they jump, how often, the silhouette again when wild
	float4 Hologram = float4( 0, 0, 0, 0 );

	// Things only drawn far away: metres from where on they are whole, metres they fade over, tiling of the pattern, 1 where the mesh keeps its normal in the tangent
	float4 Near = float4( 0, 0, 0, 0 );

	// Holes eaten into a surface while something vanishes. Specular red says how much is left, AlphaMap gives the pattern.
	float4 Vanish = float4( 0, 0, 0, 0 );       // 1 on, 2 on for something solid (its colour's alpha means nothing), -1 only solid; how the pattern is laid on the model (0 as it is, 1 mirrored, 2 fitted to a box, 3 fitted and scaled by Specular green), 1 for the world instead of the model, width of the glowing edge
	float4 VanishBox = float4( 1, 1, 1, 0 );    // half the box in metres; the sum of 1 where Diffuse red says how much is left, 2 where Glow2 helps or holds up the holes, 4 for an edge that is full light
	float4 VanishColor = float4( 0, 0, 0, 0 );  // of the edge; w 0 takes Emissive instead

	#include "he2_helpers.slangh"
	#include "he2_liquids.slangh"
	#include "he2_impostor.slangh"
	#include "he2_special.slangh"

	/// An S-curve over 0..1 that keeps both ends and the middle in place.
	static float3 Contrast( float3 x, float sharpness )
	{
		float k = max( sharpness, 0.001 );
		return saturate( 0.5 + 0.5 * tanh( k * ( x - 0.5 ) ) / tanh( k * 0.5 ) );
	}

	/// Object space faces +X. Comparing the vertex's frame before and after the engine's transform gives the rotation it had,
	/// skinning included, and with it the direction its bone now faces. Foliage bends with the wind, rivers make waves.
	/// Tangents the game left empty turn into zeros, so that they don't spoil the ones next to them.
	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( !( dot( v.TangentU, v.TangentU ) > 0.25 && dot( v.ObjectTangent.xyz, v.ObjectTangent.xyz ) > 0.25 ) )
		{
			v.TangentU = 0;
			v.TangentV = 0;
		}

		if ( Near.w > 0.5 )
		{
			v.Normal = v.TangentU;
			v.TangentU = 0;
			v.TangentV = 0;
		}
		if ( Hologram.x > 0 ) Tear( v );
		if ( ( Family == 17 || Family == 0 ) && ShapeC.z > 0.5 ) Wobble( v, values );
		v.Position += ( v.Camera - v.Position ) * Lift.x - v.Normal * Lift.y * 39.3701;

		if ( Family == 19 )
		{
			ImpostorCorner( v, values );
		}
		else if ( Family == 4 )
		{
			float3 before = cross( v.ObjectNormal, v.ObjectTangent.xyz );
			float3 after = cross( v.Normal, v.TangentU );
			values.Spot = v.Normal * v.ObjectNormal.x + v.TangentU * v.ObjectTangent.x + after * before.x;
			values.SpotUp = v.ObjectOrigin - v.Camera;
		}
		else if ( Family == 23 )
		{
			// The vertex colour holds the way against the current: the game's x, z and downwards, 127 for none.
			float3 way = float3( values.Color.g, values.Color.r, 1.0 - values.Color.b ) * 2.0 - 1.0 + float3( 0.004, 0.004, -0.004 );
			float3 before = cross( v.ObjectNormal, v.ObjectTangent.xyz );
			float3 after = cross( v.Normal, v.TangentU );
			values.Spot = v.Normal * dot( v.ObjectNormal, way ) + v.TangentU * dot( v.ObjectTangent.xyz, way ) + after * dot( before, way );
			values.Spot = values.Spot.yzx;
			values.SpotUp = Metres( v.Position );
		}
		else if ( Family == 20 && Hologram.x > 0 )
		{
			values.Spot = 0;
			values.SpotUp = v.ObjectOrigin - v.Camera;
		}
		else if ( Family == 16 )
		{
			// Eight wedges of 45 degrees around the model's middle; the red of the vertex says which one a piece may show in.
			float3 p = Metres( v.ObjectPosition );
			float from = radians( min( round( values.Color.r * 255.0 ), 7.0 ) * 45.0 - 22.5 );
			float to = from + radians( 45.0 );
			values.Spot = float3( p.y * cos( from ) - p.x * sin( from ), p.x * sin( to ) - p.y * cos( to ), 0 );
			values.SpotUp = 0;
		}
		else
		{
			values.Spot = Metres( Vanish.z > 0.5 ? v.Position : v.ObjectPosition );
			values.SpotUp = Vanish.z > 0.5 ? v.Normal.yzx : v.ObjectNormal.yzx;
		}

		if ( Family == 18 && Bending.y > 4.5 ) Swell( v, values );
		if ( Family == 9 && ShapeA.x > 0 )
		{
			float phase = dot( v.Position.xy, float2( 0.7, 0.4 ) ) * ShapeA.z + v.Time * ShapeA.y;
			float loose = ShapeA.w > 0.5 ? values.Color.a : values.Color.r;
			v.Position.xy += float2( sin( phase ), sin( phase * 0.73 + 1.7 ) ) * ShapeA.x * loose;
		}
	}

	bool VanishWay( int bit ) { return ( int( VanishBox.w + 0.5 ) & bit ) != 0; }

	/// How much of something that vanishes is left.
	float Share() { return VanishWay( 1 ) ? Diffuse.x : Specular.x; }

	/// What's left of the surface here above the pattern things vanish in: below 0 is a hole.
	float Remaining( SurfaceInput<Varyings> i )
	{
		float3 p = i.Varyings.Spot;
		float3 n = abs( i.Varyings.SpotUp );
		float mode = Vanish.y;
		float3 q = p + ( mode > 2.5 ? 0.1 : saturate( mode ) ) * ( abs( p ) - p );
		q = lerp( q, ( p / VanishBox.xyz + 1.0 ) * 0.5, saturate( mode - 1.0 ) );
		if ( mode > 2.5 ) q *= Specular.y;
		float pattern = i.Sample( AlphaMap, Moved( q.zy, AlphaMapTurn, AlphaMapShift ) ).r * n.x
			+ i.Sample( AlphaMap, Moved( q.xz, AlphaMapTurn, AlphaMapShift ) ).r * n.y
			+ i.Sample( AlphaMap, Moved( q.xy, AlphaMapTurn, AlphaMapShift ) ).r * n.z;
		float left = Share();
		if ( VanishWay( 2 ) )
		{
			float2 mask = Read( i, Glow2, UvSetsC.w, Glow2Turn, Glow2Shift ).rg;
			left = mask.y * ( left + mask.x );
		}
		return left - pattern / max( n.x + n.y + n.z, 0.001 );
	}

	/// The colour seen when looking into fur combed along the flow map: strands sampled along the comb direction.
	/// `cover` says how much of the surface is fur and `height` how close to the strands' tips the eye stops.
	float3 Comb( SurfaceInput<Varyings> i, float3 albedo, float3 rimLight, out float height, out float cover )
	{
		float2 uv = Uv( i, UvSetsA.x );
		float2 strandUv = Uv( i, UvSetsC.x );
		float4 flow = Read( i, Flow, UvSetsC.y, FlowTurn, FlowShift );
		float2 stride = ( flow.xy * 2.0 - 1.0 ) * ShapeA.x * 0.01;
		int steps = clamp( int( ShapeA.z ), 1, 16 );

		float3 shade = 1;
		float3 under = 0;
		height = 0;
		for ( int s = 0; s < steps; s++ )
		{
			float4 strand = At( i, Detail, UvSetsC.x, strandUv * ShapeA.y );
			if ( ShapeB.x > 0.5 ) under += ToLinear( At( i, Color, UvSetsA.x, uv ).rgb );
			float hides = strand.a * ShapeB.y;
			float depth = lerp( ShapeB.z, 1.0, float( s ) / steps );
			shade = shade * ( 1.0 - hides ) + strand.rgb * hides * depth;
			height += strand.a;
			strandUv += stride;
			uv += stride;
		}

		cover = ShapeC.x > 0.5 ? 1.0 : flow.w;
		height = Contrast( height / steps, ShapeB.w ).x;
		if ( ShapeB.x > 0.5 ) albedo = lerp( albedo, under / steps, cover );
		return ( albedo + rimLight ) * lerp( float3( 1, 1, 1 ), Contrast( shade, ShapeA.w ), cover );
	}

	/// How far a liquid has carried its textures. A current can't pull a texture forever, so two copies start over in turn
	/// and each is hidden while it does. `a` and `b` are where they are, `mix` how much of `b` shows, `ripple` only the waver.
	void Currents( SurfaceInput<Varyings> i, out float2 a, out float2 b, out float mix, out float2 ripple )
	{
		ripple = ( Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift ).rg * 2.0 - 1.0 ) * ShapeA.xy;
		a = b = ripple;
		mix = 0;
		if ( ShapeA.w <= 0 ) return;

		float2 current = Read( i, Flow, UvSetsC.y, FlowTurn, FlowShift, ripple ).rg * 2.0 - 1.0;
		float time = i.Time / ShapeA.w;
		if ( ShapeB.x > 0.5 )
		{
			current.y = -current.y;
			time += max( current.x, current.y ) * ShapeB.y;
			float run = frac( time );
			float jump = ( time - run ) * ShapeB.z;
			a = -current * ShapeA.z * run + jump;
			b = current * ShapeA.z * ( 1.0 - run ) + jump + ShapeB.z;
			mix = run;
			return;
		}
		float first = frac( time ), second = frac( time + 0.5 );
		a += current * ShapeA.z * first + ( time - first ) * ShapeB.z;
		b += current * ShapeA.z * second + ( time + 0.5 - second ) * ShapeB.z;
		mix = abs( first * 2.0 - 1.0 );
	}

	/// The glow of the material's own texture, and of the one that can take over from it.
	float3 Glows( SurfaceInput<Varyings> i, float3 glow )
	{
		if ( SecondGlow.x < 0.5 ) return glow * Luminance.x;
		float3 other = Read( i, Glow2, UvSetsC.w, Glow2Turn, Glow2Shift ).rgb * SecondGlow.y;
		if ( SecondGlow.z > 0.5 ) other *= i.Varyings.Color.rgb;
		glow *= Luminance.x;
		if ( SecondGlow.x < 1.5 ) return Emissive.x < 0.5 ? glow : other;
		if ( SecondGlow.x < 2.5 ) return Specular.x < 0.5 ? glow : other;
		if ( SecondGlow.x > 3.5 ) return glow + other * Specular.rgb;
		return dot( glow, 1 ) > dot( other, 1 ) ? glow : other;
	}

	/// Light that isn't from a texture: glowing by how the eye meets the surface.
	float3 Halo( SurfaceInput<Varyings> i )
	{
		float facing = abs( dot( i.Normal, i.View ) );
		if ( ShapeB.x < 0.5 ) return ( 1.0 - pow( saturate( 1.0 - facing ), FalloffFactor.y ) ) * Diffuse.rgb * FalloffFactor.x * Luminance.x;
		if ( ShapeB.x < 1.5 ) return pow( abs( saturate( 1.0 - facing ) * Diffuse.rgb ), FalloffFactor.y ) * FalloffFactor.x * Luminance.x;
		float paint = i.Varyings.Color.a;
		float beam = ( 1.0 - saturate( pow( facing, ShapeA.y ) * ShapeA.x ) ) * saturate( pow( facing, FalloffFactor.y ) * FalloffFactor.x ) * paint;
		return beam * Ambient.rgb * Emissive.rgb * Luminance.x * saturate( paint + Luminance.y ) * ( min( 2.0 * abs( Luminance.y ), 1.0 ) + 1.0 );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 paint = i.Varyings.Color;

		if ( Family == 14 )
		{
			o.Normal = i.Normal;
			o.Albedo = Halo( i ) * i.VertexTint.rgb;
			o.Opacity = 1;
			o.Additive = AdditiveBlend;
			Unlit( o );
			return;
		}

		if ( Family == 18 )
		{
			Water( i, o );
			return;
		}
		if ( Family == 19 )
		{
			Impostor( i, o );
			return;
		}
		if ( Family == 23 )
		{
			if ( ShapeB.x > 0 ) Lava( i, o );
			else Mountains( i, o );
			return;
		}
		if ( Family == 10 && ShapeB.x > 1.5 )
		{
			if ( ShapeB.x < 2.5 ) Mist( i, o );
			else if ( ShapeB.x < 3.5 ) Ice( i, o );
			else SmallCloud( i, o );
			return;
		}

		float2 slide = 0, slide2 = 0, ripple = 0;
		float mix = 0;
		if ( Family == 10 ) Currents( i, slide, slide2, mix, ripple );
		if ( Family == 0 && ShapeB.w > 0 )
		{
			float3 way = Metres( i.Camera ) - ShapeB.xyz;
			slide = float2( atan2( way.z, way.x ) / 6.283185 + ShapeB.w, 0 );
			o.SssMask = Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift, slide ).r;
		}

		float4 color = Read( i, Color, UvSetsA.x, ColorTurn, ColorShift, slide );
		float4 packedNormal = Read( i, Normal, UvSetsA.z, NormalTurn, NormalShift, slide );
		float4 prm = ReadPrm( i, slide );
		float3 glow = Read( i, Glow, UvSetsA.w, GlowTurn, GlowShift, slide ).rgb;
		if ( Family == 10 && mix > 0 )
		{
			color = lerp( color, Read( i, Color, UvSetsA.x, ColorTurn, ColorShift, slide2 ), mix );
			packedNormal = lerp( packedNormal, Read( i, Normal, UvSetsA.z, NormalTurn, NormalShift, slide2 ), mix );
			prm = lerp( prm, ReadPrm( i, slide2 ), mix );
			glow = lerp( glow, Read( i, Glow, UvSetsA.w, GlowTurn, GlowShift, slide2 ).rgb, mix );
		}
		// Liquids carry their colours along but keep their outline; clouds move whole.
		if ( Family == 10 && ShapeA.w > 0 && ShapeB.x < 0.5 ) color.a = Read( i, Color, UvSetsA.x, ColorTurn, ColorShift, ripple ).a;
		float3 normalTs = Unpack( packedNormal.rg );
		if ( Family != 12 || ShapeB.z < 0.5 ) normalTs = AddDetail( i, normalTs );

		if ( Family == 7 && ShapeA.x > 0.5 )
		{
			// The ball's colour already holds its light.
			float2 ball = OnBall( i, World( i, normalTs ) );
			color = i.Sample( Color, ball );
			glow = i.Sample( Glow, ball ).rgb;
		}

		// A few materials keep linear light, everything else has a gamma curve.
		float3 albedo = Switches2.x > 0.5 ? color.rgb : ToLinear( color.rgb );
		float3 tint = i.VertexTint.rgb;
		if ( Hologram.x <= 0 && !VanishWay( 1 ) ) tint *= Diffuse.rgb;
		if ( Switches.y > 0.5 ) tint *= Switches.y > 1.5 ? lerp( paint.rgb, 1.0, Ambient.x ) : paint.rgb;

		if ( Family == 0 && Switches2.w > 0.5 && Switches2.w < 2.5 )
		{
			float4 second = Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift );
			if ( Switches2.w < 1.5 )
			{
				// Only what the mask covers takes the material's colour.
				tint = lerp( tint / max( Diffuse.rgb, 0.0001 ), tint, second.r );
			}
			else
			{
				// Fine colour and gloss laid over the coarse ones, lighter or darker around middle grey.
				float2 fine = Uv( i, UvSetsB.x ) * DetailFactor.x;
				float metres = length( i.Position - i.Camera ) / 39.3701;
				float near = 1.0 - saturate( ( metres - ( DetailFactor.y - DetailFactor.z ) ) / max( 2.0 * DetailFactor.z, 0.001 ) );
				float3 over = lerp( 0.5, At( i, Color2, UvSetsB.x, fine ).rgb, near );
				float4 gloss = lerp( float4( 0.5, 0.5, 0.5, 1 ), At( i, Prm2, UvSetsB.y, fine ), near );
				color.rgb = color.rgb < 0.5 ? 2.0 * color.rgb * over : 1.0 - 2.0 * ( 1.0 - color.rgb ) * ( 1.0 - over );
				albedo = ToLinear( color.rgb );
				float rough = 1.0 - prm.g, roughOver = 1.0 - gloss.g;
				prm.g = 1.0 - ( rough < 0.5 ? 2.0 * rough * roughOver : 1.0 - 2.0 * ( 1.0 - rough ) * ( 1.0 - roughOver ) );
				prm.b = saturate( prm.b + ( gloss.b - 0.5 ) * 2.0 );
				prm.a *= gloss.a;
			}
		}
		float3 plain = albedo;
		albedo *= tint;

		if ( Family == 1 && ShapeA.x > 0.5 )
		{
			if ( ShapeA.x < 1.5 ) Worn( i, tint, albedo, normalTs, prm, glow );
			else if ( ShapeA.x < 2.5 ) Overlaid( i, tint, plain, albedo, prm );
			else ByDistance( i, tint, color.rgb, packedNormal.rg, albedo, normalTs, prm );
		}
		else if ( Family == 1 )
		{
			// The second layer grows with the vertex alpha and the mask, its own alpha shaping the colour's edge.
			float4 second = Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift );
			float w = paint.a * Read( i, AlphaMap, UvSetsB.w, AlphaMapTurn, AlphaMapShift ).r;
			albedo = lerp( albedo, ToLinear( second.rgb ) * tint, w * second.a );
			float3 other = Unpack( Read( i, Normal2, UvSetsB.z, Normal2Turn, Normal2Shift ).rg );
			normalTs = normalize( lerp( normalTs, other, w ) );
			if ( Switches.x > 0.5 ) prm = lerp( prm, Read( i, Prm2, UvSetsB.y, Prm2Turn, Prm2Shift ), w );
		}
		else if ( Family == 12 )
		{
			// The second layer gathers on slopes facing one way where the vertex red allows, and covers all where red is full.
			float4 second = Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift );
			float lean = saturate( min( paint.r, 0.5 ) * 2.0 * color.a * second.a * dot( ShapeA.xyz, World( i, normalTs ) ) );
			float w = min( max( paint.r - 0.5, 0.0 ) * 2.0 + lean, 1.0 );
			w = saturate( w * w + 2.0 * w * ( 1.0 - w ) * ShapeB.x + ShapeB.y );
			albedo = ToLinear( lerp( color.rgb, second.rgb, w ) ) * i.VertexTint.rgb * lerp( paint.rgb, 1.0, saturate( Ambient.x ) );
			float3 other = Unpack( Read( i, Normal2, UvSetsB.z, Normal2Turn, Normal2Shift ).rg );
			normalTs = normalize( lerp( normalTs, other, w ) );
			if ( ShapeB.z > 0.5 ) normalTs = AddDetail( i, normalTs );
			if ( Switches.x > 0.5 ) prm = lerp( prm, Read( i, Prm2, UvSetsB.y, Prm2Turn, Prm2Shift ), w );
		}

		float opacity = Opacity( i, color.a, lerp( slide, slide2, mix ) );
		if ( abs( Vanish.x - 0.5 ) > 1.0 ) opacity = 1;
		if ( Switches2.w > 2.5 && Switches2.w < 3.5 ) opacity *= Diffuse.r;
		if ( Family == 6 && SecondGlow.x > 3.5 ) opacity = max( opacity, saturate( Read( i, Glow2, UvSetsC.w, Glow2Turn, Glow2Shift ).r ) );
		// Some vanishing things are also cut to a shape.
		if ( Family == 0 && ShapeA.x > 0 && Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift ).r < ShapeA.x ) opacity = 0;
		if ( Near.x > 0 )
		{
			float close = Near.x - length( i.Position - i.Camera ) / 39.3701;
			opacity = i.Sample( AlphaMap, i.Varyings.Spot.xy * Near.z ).r < max( close, 0.0 ) / Near.y ? 0.0 : 1.0;
		}
		float3 normal = World( i, normalTs );
		if ( Family == 0 && Switches2.w > 3.5 )
		{
			float rim = Rim( normal, i.View, FalloffFactor );
			if ( Switches2.w > 4.5 ) opacity = saturate( rim + paint.a * color.a * ShapeC.x ) * Read( i, AlphaMap, UvSetsB.w, AlphaMapTurn, AlphaMapShift ).r * paint.a;
			else glow = glow * Read( i, AlphaMap, UvSetsB.w, AlphaMapTurn, AlphaMapShift ).r + rim * Emissive.rgb;
		}
		float3 emission = Glows( i, glow ) * Ambient.rgb + Ambient.rgb * Emissive.rgb * Luminance.x * Switches2.y;
		float reflectance = 0.25;

		if ( Family == 17 )
		{
			Glass( i, o, albedo, normal, prm, emission );
			return;
		}
		if ( Family == 2 && ShapeA.z > 0.5 )
		{
			// A body of light: how much of it glows grows towards the silhouette, where a second picture takes over.
			float4 second = Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift );
			float4 edge = ShapeB.y > 0.5 ? float4( second.rgb, 1 ) : Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift );
			float rim = saturate( edge.a * Rim( normal, i.View, FalloffFactor ) );
			float own = saturate( max( rim, ShapeB.x ) );
			emission = own * ToLinear( lerp( second.rgb, edge.rgb, rim ) ) * paint.rgb;
			prm.a *= 1.0 - own;
		}
		else if ( Family == 2 )
		{
			float rim = saturate( Rim( normal, i.View, FalloffFactor ) * FalloffFactor.w * packedNormal.a );
			emission += albedo * Switches2.z;
			float3 rimColor = FalloffColor.rgb;
			if ( ShapeA.x > 0.5 )
			{
				float4 painted = Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift );
				rimColor = painted.rgb;
				rim = saturate( rim * painted.a );
			}
			if ( ShapeA.y > 0.5 ) emission += Rim( normal, i.View, FalloffFactor ) * Ambient.rgb * Luminance.x;
			else albedo = lerp( albedo, rimColor, rim );
		}
		else if ( Family == 3 )
		{
			float rim = saturate( Rim( normal, i.View, FalloffFactor ) );
			albedo = lerp( albedo, ToLinear( Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift ).rgb ), rim * FalloffFactor.w );
		}
		else if ( Family == 4 )
		{
			// The iris sits behind the cornea and the painted highlights float in front of it, so both slide as the head
			// turns away from the camera.
			float3 facing = normalize( i.Varyings.Spot );
			float3 right, up;
			CameraAxes( i, right, up );
			float2 side = float2( dot( facing, right ), dot( facing, up ) );
			float2 turn = float2( side.x, -side.y );
			if ( ShapeD.w > 0.5 ) turn -= ColorShift.xy;
			float iris = Read( i, Color, UvSetsA.x, ColorTurn, ColorShift, turn * ShapeA.zw ).a;
			float3 mirror = Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift, -turn * ShapeC.zw ).rgb;
			float2 lead = float2( side.x > 0 ? ShapeB.x : ShapeB.y, side.y < 0 ? ShapeB.z : ShapeB.w );
			float spark = Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift, ShapeA.xy + turn * lead ).a;
			float3 body = iris * mirror * prm.a + spark;
			if ( ShapeD.w > 0.5 )
			{
				float own = Hologram.x > 0 ? lerp( ShapeD.x, ShapeD.y, Diffuse.y ) : ShapeD.x;
				emission = emission * iris * prm.a + own * ( body + iris * ToLinear( Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift ).rgb ) );
				prm.a = 1.0 - own;
				// The normal map's alpha says where the clear cornea is.
				if ( packedNormal.a < 1.0 )
				{
					float rim = 0.01 + 0.99 * ShapeC.x * pow( saturate( 1.0 - dot( normal, i.View ) ), ShapeC.y );
					prm.r = rim < 0.9 ? rim : 1.0;
				}
			}
			else
			{
				emission += prm.a * iris * Luminance.rgb * albedo + spark * Luminance.w;
				prm.a = 1;
			}
			albedo = albedo * iris + body;
			opacity = 1;
			if ( Hologram.x > 0 )
			{
				float shown = Shown( i, lerp( 0.1, 0.9, Diffuse.y ) );
				albedo *= max( shown, 0.0 );
				emission *= max( shown, 0.0 );
				opacity = shown < 0 ? 0.0 : 1.0;
			}
			reflectance = 1;
		}
		else if ( Family == 5 )
		{
			// The rim takes the hue of the light around it at unit length; for white light that is 1 / sqrt( 3 ) a channel.
			float rim = Rim( normal, i.View, FalloffFactor );
			rim = ShapeC.x > 0.5 ? saturate( rim ) : saturate( max( rim, FalloffFactor.w ) ) * 0.57735;
			float3 rimLight = ToLinear( Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift ).rgb ) * rim;
			float height, cover;
			albedo = Comb( i, albedo, rimLight, height, cover );
			prm.r *= lerp( 1.0, height, cover );
			prm.g = 1.0 - ( 1.0 - prm.g ) * lerp( 1.0, max( 0.99 - height * 0.99, 0.01 ), cover );
		}
		else if ( Family == 7 && ShapeA.x < 0.5 )
		{
			// The glow texture is a ball lit from every side: look it up by the normal as the camera sees it.
			float2 ball = Moved( OnBall( i, normal ), GlowTurn, GlowShift );
			emission = ToLinear( i.Sample( Glow, ball ).rgb ) * paint.rgb * ShapeA.y;
			emission += albedo * Switches2.z;
			albedo = lerp( albedo, FalloffColor.rgb, saturate( Rim( normal, i.View, FalloffFactor ) * FalloffFactor.w * packedNormal.a ) );
		}
		else if ( Family == 8 )
		{
			// A picture of the surroundings in the game's axes, seen by a normal turned away from the viewer.
			float3 away = normal - 2.0 * dot( normal, i.View ) * i.View;
			albedo = ToLinear( Surroundings.Sample( g_MaterialFiltering, away.yzx ).rgb ) * tint;
			emission = Ambient.rgb * Luminance.x;
		}
		else if ( Family == 9 )
		{
			if ( ShapeB.y > 0.5 )
			{
				float away = dot( normal, i.CameraDirection );
				if ( away > 0 ) normal -= 2.0 * away * i.CameraDirection;
			}
			if ( ShapeB.x > 0.5 ) prm.a *= paint.a;
		}
		else if ( Family == 13 )
		{
			// A film whose colours come from a ramp, looked up by how the eye meets the smooth surface and the rough one.
			float4 second = Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift );
			float w = min( max( paint.r - 0.5, 0.0 ) * 2.0 + saturate( 2.0 * min( paint.r, 0.5 ) * color.a * second.a ), 1.0 );
			float3 smooth = i.FrontFace ? i.Normal : -i.Normal;
			float turn = dot( i.CameraDirection, 1 );
			float seen = dot( smooth, i.View ), seenRough = dot( normal, i.View );
			float graze = pow( max( 1.0 - abs( seen ), 0.0 ), ShapeC.x ) * pow( max( 1.0 - abs( seenRough ), 0.0 ), ShapeC.x );
			float3 film = graze * At( i, Detail, UvSetsC.x, float2( ShapeB.y, turn * ShapeB.w + seen ) ).rgb
				* At( i, Detail, UvSetsC.x, float2( ShapeB.x, turn * ShapeB.z + seenRough ) ).rgb;
			float worn = Read( i, AlphaMap, UvSetsB.w, AlphaMapTurn, AlphaMapShift ).r;
			emission = ( 1.0 - w ) * ( glow * worn * Ambient.rgb * ShapeC.z + film * ShapeD.rgb * ShapeC.y );
			if ( ShapeE.x > 0.5 )
			{
				float lit = color.a <= Ambient.y ? 0.0 : saturate( ( worn < color.a ? color.a : 0.0 ) + Ambient.x * 2.0 - 1.0 );
				emission = ( 1.0 - w ) * lit * ( glow * ShapeC.z + film * ShapeD.rgb * ShapeC.y );
			}
			albedo = ToLinear( lerp( color.rgb + film * ShapeD.rgb, second.rgb, w ) ) * i.VertexTint.rgb;
			// The same texture holds the second layer's normal in blue and alpha.
			float3 other = World( i, Unpack( Read( i, Normal, UvSetsB.x, Color2Turn, Color2Shift ).ba ) );
			normal = normalize( lerp( normal, other, w ) );
			prm.r = lerp( lerp( prm.r, 0.1, graze ), 0.1, w );
			prm.g = lerp( lerp( prm.g, ShapeA.x, graze ), ShapeA.z, w );
			prm.b = lerp( lerp( prm.b, ShapeA.y, graze ), ShapeA.w, w );
			prm.a = 1;
			reflectance = 1;
		}
		else if ( Family == 15 )
		{
			float3 smooth = i.FrontFace ? i.Normal : -i.Normal;
			if ( ShapeB.z > 0.5 )
			{
				// Light from the streets below falls on walls and undersides near the ground.
				float3 p = Metres( i.Position );
				float2 map = -saturate( ( p.xz - ShapeD.xy * 0.1 ) / ( ( ShapeD.zw - ShapeD.xy ) * 0.1 ) );
				float3 street = pow( abs( i.Sample( Glow2, map ).rgb ), ShapeC.z ) * ShapeC.y;
				float low = pow( saturate( 1.0 - ShapeC.w ), abs( p.y - ShapeC.x ) );
				emission = glow * Ambient.rgb * Luminance.x + ( 1.0 - normal.z ) * max( street * low, 0.0 );
			}
			else
			{
				// Towns light up on the night side, and the air glows around the edge.
				float day = dot( i.SunDirection, smooth ) * ( ShapeB.w > 0.5 ? -1.0 : 1.0 );
				float k = max( ShapeB.y + 1.0, 1.0 ) * 0.5;
				float night = saturate( 0.5 + ShapeB.x - 0.5 * tanh( day * k ) / tanh( k ) );
				float air = ShapeA.x * pow( 1.0 - min( abs( dot( i.View, smooth ) ), 1.0 ), max( ShapeA.y, 0.00001 ) ) + ShapeA.z;
				float3 sky = i.Sample( Glow2, float2( ( 1.0 - day ) * 0.499, 0.5 ), He2Clamp ).rgb;
				emission = night * glow * Ambient.rgb * Luminance.x + air * sky * Luminance.y * ShapeA.w;
			}
		}
		else if ( Family == 16 )
		{
			if ( min( i.Varyings.Spot.x, i.Varyings.Spot.y ) < 0 ) opacity = 0;
		}
		else if ( Family == 20 && ShapeA.x > 1.5 )
		{
			// A figure made of dots of light. (A few materials hold 204 where the others hold 0.8.)
			float3 light = min( Diffuse.rgb * Luminance.x, 30.0 );
			albedo = 0;
			emission = light * light * lerp( Specular.z, 1.0, saturate( -dot( i.SunDirection, normal ) ) );
			opacity = Specular.y * 0.75 >= Dice( i.Time * i.ScreenUv ) ? 1.0 : 0.0;
		}
		else if ( Family == 20 )
		{
			bool outline = ShapeA.x > 0.5;
			float shown = Shown( i, outline ? lerp( 0.05, 0.5, Diffuse.y ) : lerp( 0.1, 0.9, Diffuse.y ) );
			albedo *= outline ? 0.0 : max( shown, 0.0 );
			emission = outline ? Emissive.rgb * Luminance.x : ToLinear( glow ) * lerp( ShapeB.x, ShapeB.y, Diffuse.y ) * max( shown, 0.0 );
			opacity = shown < 0 ? 0.0 : 1.0;
		}
		else if ( Family == 21 )
		{
			float graze;
			float3 film = Film( i, packedNormal.rg, normal, graze );
			if ( ShapeA.w > 0.5 && ShapeA.w < 2.5 ) film *= ShapeA.w < 1.5 ? paint.rgb : Emissive.rgb;
			float3 shine = film * ShapeC.y;
			if ( ShapeA.w > 2.5 ) shine *= Ambient.rgb;
			if ( VanishWay( 2 ) ) shine *= Read( i, Glow2, UvSetsC.w, Glow2Turn, Glow2Shift ).b;
			if ( ShapeC.z > 0 ) shine += Read( i, Color2, UvSetsB.x, Color2Turn, Color2Shift ).rgb * ShapeC.z * tint;
			if ( ShapeD.z > 1.5 )
			{
				// Gaps run through a gate's own glow.
				float2 uv = Moved( Uv( i, UvSetsB.w ), AlphaMapTurn, AlphaMapShift );
				emission *= At( i, AlphaMap, UvSetsB.w, uv ).a * At( i, AlphaMap, UvSetsB.w, uv + float2( 0, i.Time * ShapeC.w ) ).b;
			}
			emission += shine;
			if ( ShapeD.z > 0.5 && ShapeD.z < 1.5 )
			{
				float built = Read( i, Glow2, UvSetsC.w, Glow2Turn, Glow2Shift ).r;
				emission *= Read( i, Flow, UvSetsC.y, FlowTurn, FlowShift ).r;
				if ( built < ShapeD.y ) emission = Emissive.rgb * Luminance.y;
				if ( built < ShapeD.x ) opacity = 0;
			}
			albedo += film * ShapeA.y * tint;
			if ( ShapeA.z > 0.5 ) prm.rgb = lerp( prm.rgb, float3( PbrFactor.x * 4.0, PbrFactor.yz ), graze );
		}
		else if ( Family == 22 )
		{
			albedo = Fuzz( i, plain, normal, prm, opacity ) * i.VertexTint.rgb;
		}

		if ( Vanish.x > 0.5 && Share() < 1.0 )
		{
			float left = Remaining( i );
			float edge = Vanish.w > 0 && left < Vanish.w ? VanishWay( 4 ) ? 1.0 : 1.0 - left / Vanish.w : 0.0;
			emission = lerp( emission, ( VanishColor.w > 0.5 ? VanishColor.rgb : Emissive.rgb ) * Luminance.y, edge );
			if ( left < 0 ) opacity = 0;
			else if ( Family != 20 && Family != 21 && AlphaTest && !Translucent ) opacity = 1;
		}

		Finish( o, albedo, normal, prm, emission, opacity, reflectance );
		if ( Family == 6 || Family == 8 || Family == 11 || ( Family == 7 && ShapeA.x > 0.5 ) ) Unlit( o, Family != 11 );

		if ( MultiplyBlend )
		{
			// A shade over what's behind: white where the material isn't there.
			o.Emission = lerp( float3( 1, 1, 1 ), o.Emission + o.Albedo, saturate( opacity ) );
			o.Albedo = 0;
			o.Specular = false;
			o.DiffuseScale = 0;
			o.Fog = false;
		}
	}

	/// Glass and water hold the picture behind them already; some falls fade out at their ends.
	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		if ( Family == 17 || Family == 18 ) shaded.a = Family == 18 && Switches.w > 0.5 ? o.Opacity : 1.0;
		return shaded;
	}

	/// How brightly the engine has the sun light a surface.
	static float Plain( SurfaceOutput o, LightSample sun )
	{
		float power = 1.4 - 0.8 * o.Roughness.x;
		return pow( max( dot( o.Normal, sun.Direction ), 0.0 ), power ) * ( power * 0.5 + 0.5 ) * sun.Visibility;
	}

	/// Sunlight that comes through leaves and cloth to the side facing away from the sun, and under the skin past its edge.
	public float3 SunLight( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample sun )
	{
		if ( Family == 3 && ShapeA.x > 0.5 )
		{
			// Shade moves skin down its curve instead of darkening it. The engine has lit it in its own way already, which comes off.
			float facing = dot( o.Normal, sun.Direction );
			float lit = facing - saturate( facing * 0.5 + 0.5 ) * ( 1.0 - sun.Visibility );
			float3 curve = i.SampleLevel( Flow, float2( lit * 0.5 + 0.5, i.Varyings.Color.g ), 0, He2Clamp ).rgb;
			return o.Albedo * ( 1.0 - o.Metalness ) * sun.Color * sun.Attenuation * ( curve - Plain( o, sun ) );
		}
		// The sun lights only a part of the colour mist and small clouds have for the sky.
		if ( Family == 10 ) return o.Albedo * ( o.SssMask - 1.0 ) * sun.Color * sun.Attenuation * Plain( o, sun );
		if ( Family == 0 && ShapeC.y > 0.5 )
		{
			// A plume of smoke glows from behind, even in the shade.
			float behind = -dot( o.Normal, sun.Direction );
			return pow( o.SssMask, 2.2 ) * sun.Color * sun.Attenuation * ( behind > 0 ? 0.75 * behind + 0.25 : 0.25 * behind + 0.25 ) * 3.14159;
		}
		if ( Family != 9 || ShapeB.z <= 0 ) return 0;
		if ( ShapeB.w > 1.5 )
		{
			// Thin rock and rubber: most where the eye grazes them, and some of it even in the shade.
			float3 soft = lerp( i.FrontFace ? i.Normal : -i.Normal, o.Normal, ShapeC.w );
			float edge = pow( 1.0 - saturate( abs( dot( soft, i.View ) ) ), ShapeC.x );
			float against = lerp( 1.0, saturate( -dot( sun.Direction, i.View ) ), ShapeC.y );
			return o.Albedo * i.Varyings.Color.rgb * sun.Color * sun.Attenuation * lerp( sun.Visibility, 1.0, ShapeC.z ) * edge * against * Luminance.x * 3.14159;
		}
		float facing = dot( o.Normal, sun.Direction );
		float3 light = sun.Color * sun.Attenuation * sun.Visibility;
		if ( ShapeB.w > 0.5 )
		{
			float3 cloth = ToLinear( Read( i, Detail, UvSetsC.x, DetailTurn, DetailShift ).rgb );
			return cloth * light * ( facing < 0 ? -0.75 * facing + 0.25 : -0.25 * facing + 0.25 );
		}
		float thin = ShapeB.z;
		float leaf = Read( i, Normal, UvSetsA.z, NormalTurn, NormalShift ).a;
		return o.Albedo * light * leaf * saturate( facing > 0 ? facing * thin + thin : -facing * ( 1.0 - thin ) + thin );
	}
}
