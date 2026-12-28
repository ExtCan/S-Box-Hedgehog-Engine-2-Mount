// Particle effects of Hedgehog Engine 2 games. One draw holds every particle of one playing effect: a vertex names its particle,
// the particle names its emitter, and both lie in buffers filled by Code/Effects/EffectDrawing.cs.
// HEADER: Description = "Hedgehog Engine 2 particles";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );   // only for what bends the picture: the engine needs its depth to know what lies behind it
#include "sbox/common_features.slangh"
#include "sbox/shared.slangh"

struct Particle
{
	float4 Centre;     // world position, how the corners are placed (see MainVs)
	float4 X;          // axes with the particle's size; w: emitter number
	float4 Y;          // w: how far towards the camera depth is tested
	float4 Z;          // w: share of the next picture of an animated texture
	float4 Color1;     // colour with brightness, opacity: both colours of the first stage, then of the second
	float4 Color2;
	float4 Color3;
	float4 Color4;
	float4 Turn0;      // uv = u * xy + v * zw + shift
	float4 Turn1;
	float4 TurnD;
	float4 Shift0;     // zw: shift of the next picture
	float4 Shift1;
	float4 ShiftD;     // zw: exponents of the two textures' opacity
};

struct Emitter
{
	float4 Textures;     // bindless numbers of the two colour textures and the distortion, -1 for none; w: address modes
	float4 Source1;      // the texture's share: its rgb, its red as grey, its alpha, its red as alpha
	float4 Source2;
	float4 ColorCombine1; // xyz: how texture and colours combine; w: stages multiply
	float4 AlphaCombine1;
	float4 ColorCombine2; // w: stages add
	float4 AlphaCombine2;
	float4 Merge;        // opacities multiply, add; the textures are stored squared
	float4 Soft;         // distance, offset, on; opacity to throw away
	float4 Fade;         // near start, 1 / range, far end, 1 / range
	float4 Angle;        // fade by angle to the camera: start, scale, on; sides to draw (0 both, 1 front, 2 back)
	float4 Distortion;   // strength; z: an added particle; w: radial blur
	float4 Light;        // x: colours are in the units of a stage's lamps, not relative to the picture's brightness
};

StructuredBuffer<Particle> Particles < Attribute( "Particles" ); >;
StructuredBuffer<Emitter> Emitters < Attribute( "Emitters" ); >;
StructuredBuffer<float> StageBrightness < Attribute( "StageBrightness" ); >;   // what the picture's exposure follows
float4 StageUnits < Attribute( "StageUnits" ); Default4( 1, 1, 1, 0.333 ); >;     // least, most, factor of that brightness; factor of absolute colours

struct VS_INPUT
{
	float3 pos : POSITION < Semantic( None ); >;
	float3 normal : NORMAL < Semantic( None ); >;
	float4 uv : TEXCOORD0 < Semantic( None ); >;      // z: the mesh's own opacity at this corner
	float4 which : TEXCOORD1 < Semantic( None ); >;   // x: the particle's number; yzw: the mesh's own colour at this corner
};

struct PS_INPUT
{
	float4 vPositionPs : SV_Position;
	float3 worldPosition : TEXCOORD0;
	float3 normal : TEXCOORD1;
	float4 uv01 : TEXCOORD2;
	float4 uvNextD : TEXCOORD3;
	float4 color1 : TEXCOORD4;
	float4 color2 : TEXCOORD5;
	float4 color3 : TEXCOORD6;
	float4 color4 : TEXCOORD7;
	nointerpolation float4 misc : TEXCOORD8;   // emitter, next picture's share, opacity exponents
	float fade : TEXCOORD9;
	float3 tint : TEXCOORD10;
};

[shader( "vertex" )] PS_INPUT MainVs( const VS_INPUT v )
{
	Particle p = Particles[(int)(v.which.x + 0.5)];
	Emitter e = Emitters[(int)(p.X.w + 0.5)];

	PS_INPUT o;
	int mode = (int)(p.Centre.w + 0.5);
	float3 toCamera = g_vCameraPositionWs.xyz - p.Centre.xyz;
	float3 x = p.X.xyz, y = p.Y.xyz, z = p.Z.xyz;
	if ( mode == 1 )
	{
		// Flat to the screen; the axes are given in the plane of the picture
		float3 right = normalize( cross( g_vCameraDirWs.xyz, g_vCameraUpDirWs.xyz ) );
		float3 up = normalize( cross( right, g_vCameraDirWs.xyz ) );
		x = right * p.X.x + up * p.X.y;
		y = right * p.Y.x + up * p.Y.y;
		z = -g_vCameraDirWs.xyz;
	}
	else if ( mode == 2 )
	{
		// Turns about y to face the camera; x and z are the sprite's axes within that frame (side, y, towards the camera)
		float3 side = cross( y, toCamera );
		side = dot( side, side ) < 1e-8 ? normalize( cross( y, float3( 0.12, 0.99, 0.07 ) ) ) : normalize( side );
		float3 facing = cross( side, y );
		x = side * p.X.x + y * p.X.y + facing * p.X.z;
		y = side * p.Z.x + y * p.Z.y + facing * p.Z.z;
		z = normalize( cross( x, y ) ) * length( x );
	}
	else if ( mode == 3 )
	{
		// A ribbon: x runs along it, its width (y.x) lies across the line of sight
		float3 side = cross( x, toCamera );
		side = dot( side, side ) < 1e-8 ? float3( 0, 0, 1 ) : normalize( side );
		z = normalize( cross( side, x ) );
		x = side * p.Y.x;
		y = 0;
	}

	float3 world = p.Centre.xyz + x * v.pos.x + y * v.pos.y + z * v.pos.z;
	float3 normal = dot( v.normal, v.normal ) > 0.5 ? x * v.normal.x / max( dot( x, x ), 1e-8 ) + y * v.normal.y / max( dot( y, y ), 1e-8 ) + z * v.normal.z / max( dot( z, z ), 1e-8 ) : cross( x, y );
	o.normal = dot( normal, normal ) > 1e-20 ? normalize( normal ) : z;

	o.worldPosition = world;
	o.vPositionPs = Position3WsToPs( world );
	if ( p.Y.w != 0 )
	{
		float3 ray = g_vCameraPositionWs.xyz - world;
		float distanceToCamera = length( ray );
		float4 nearer = Position3WsToPs( world + ray * min( p.Y.w / max( distanceToCamera, 1e-3 ), 0.95 ) );
		o.vPositionPs.z = nearer.z / nearer.w * o.vPositionPs.w;
	}

	float depth = dot( -toCamera, g_vCameraDirWs.xyz );
	float fade = 1;
	if ( e.Fade.y != 0 ) fade = saturate( (depth - e.Fade.x) * e.Fade.y );
	if ( e.Fade.w != 0 ) fade = min( fade, saturate( (e.Fade.z - depth) * e.Fade.w ) );
	o.fade = fade * fade * v.uv.z;
	o.tint = v.which.yzw;
	if ( fade <= 1e-6 ) o.vPositionPs = float4( 0, 0, -1, 1 );

	float2 uv = v.uv.xy;
	float2 turned = uv.x * p.Turn0.xy + uv.y * p.Turn0.zw;
	o.uv01 = float4( turned + p.Shift0.xy, uv.x * p.Turn1.xy + uv.y * p.Turn1.zw + p.Shift1.xy );
	o.uvNextD = float4( turned + p.Shift0.zw, uv.x * p.TurnD.xy + uv.y * p.TurnD.zw + p.ShiftD.xy );
	o.color1 = p.Color1;
	o.color2 = p.Color2;
	o.color3 = p.Color3;
	o.color4 = p.Color4;
	o.misc = float4( p.X.w, p.Z.w, p.ShiftD.zw );
	return o;
}

#define CUSTOM_MATERIAL_INPUTS 1
#include "sbox/pixel.slangh"

DynamicCombo( D_BLEND, 0..3, Sys( ALL ) );    // 0 mix and add in one, 1 solid, 2 multiply, 3 subtract
DynamicCombo( D_ON_TOP, 0..1, Sys( ALL ) );   // drawn over everything
DynamicCombo( D_SCREEN, 0..1, Sys( ALL ) );   // bends what is behind

RenderState( CullMode, NONE );
RenderState( DepthEnable, D_ON_TOP == 0 );
RenderState( DepthWriteEnable, D_BLEND == 1 || S_MODE_DEPTH == 1 );
#if D_BLEND == 1
	RenderState( BlendEnable, false );
#elif D_BLEND == 2
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ZERO );
	RenderState( DstBlend, SRC_COLOR );
	RenderState( SrcBlendAlpha, ZERO );
	RenderState( DstBlendAlpha, ONE );
#elif D_BLEND == 3
	RenderState( BlendEnable, true );
	RenderState( BlendOp, REV_SUBTRACT );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
	RenderState( SrcBlendAlpha, ZERO );
	RenderState( DstBlendAlpha, ONE );
#else
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( SrcBlendAlpha, ONE );
	RenderState( DstBlendAlpha, INV_SRC_ALPHA );
#endif

SamplerState g_sWrap < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sEdge < Filter( ANISOTROPIC ); AddressU( CLAMP ); AddressV( CLAMP ); >;
SamplerState g_sMirror < Filter( ANISOTROPIC ); AddressU( MIRROR ); AddressV( MIRROR ); >;
SamplerState g_sWrapEdge < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( CLAMP ); >;
SamplerState g_sEdgeWrap < Filter( ANISOTROPIC ); AddressU( CLAMP ); AddressV( WRAP ); >;

SamplerState g_sMirrorWrap < Filter( ANISOTROPIC ); AddressU( MIRROR ); AddressV( WRAP ); >;
SamplerState g_sWrapMirror < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( MIRROR ); >;

Texture2D g_tFrameBufferCopyTexture < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
float4 g_vFrameBufferCopyRectangle < Attribute( "FrameBufferCopyRectangle" ); Default4( 0.0, 0.0, 1.0, 1.0 ); >;

float4 Read( float number, int address, float2 uv, float2 dx, float2 dy )
{
	if ( number < 0 ) return 1;
	Texture2D t = Bindless::GetTexture2D( (int)(number + 0.5) );
	switch ( address )
	{
		case 0: return t.SampleGrad( g_sWrap, uv, dx, dy );
		case 1: return t.SampleGrad( g_sWrapEdge, uv, dx, dy );
		case 3: return t.SampleGrad( g_sEdgeWrap, uv, dx, dy );
		case 4: return t.SampleGrad( g_sEdge, uv, dx, dy );
		case 5: return t.SampleGrad( g_sMirrorWrap, uv, dx, dy );
		case 6: return t.SampleGrad( g_sWrapMirror, uv, dx, dy );
		default: return t.SampleGrad( g_sMirror, uv, dx, dy );
	}
}

// What a stage takes from its texture: rgb and opacity
float4 Taken( float4 t, float4 share, float exponent )
{
	float alpha = t.a * share.z * lerp( 1, t.g, share.y ) + t.r * share.w + 1 - share.z - share.w;
	return float4( t.rgb * share.x + t.r * share.y + 1 - share.x - share.y, alpha == 0 ? 0 : pow( abs( alpha ), exponent ) );
}

float3 CombineColor( float3 t, float3 a, float3 b, float3 how )
{
	float3 less = t - 1;
	return (how.z * less + 1) * (a * (how.x * less + 1) + b * how.y - b) + b;
}

float CombineAlpha( float t, float a, float b, float4 how )
{
	float multiplied = (how.x * (t - 1) + 1) * a * (how.y * (b - 1) + 1);
	float cut = (t - lerp( 1 - a, a, how.z )) * lerp( 2, b, how.z );
	return lerp( multiplied, cut, how.w );
}

/// The picture behind, smoothed. The engine leaves its copy black where a particle covers only part of a pixel, so such pixels
/// are left out one by one: mixed in, they would draw a dotted line along the edges of whatever bends. Black if there is nothing.
float3 Behind( float2 uv )
{
	float2 size;
	g_tFrameBufferCopyTexture.GetDimensions( size.x, size.y );
	float2 at = uv * size - 0.5, corner = floor( at ), part = at - corner;
	float4 sum = 0;
	for ( int n = 0; n < 4; n++ )
	{
		float2 to = float2( n & 1, n >> 1 );
		float3 read = g_tFrameBufferCopyTexture.Load( int3( clamp( corner + to, 0, size - 1 ), 0 ) ).rgb;
		float2 share = lerp( 1 - part, part, to );
		if ( any( read > 0 ) ) sum += float4( read, 1 ) * share.x * share.y;
	}
	return sum.w > 0.01 ? sum.rgb / sum.w : 0;
}

[shader( "pixel" )] float4 MainPs( PS_INPUT i, bool front : SV_IsFrontFace ) : SV_Target0
{
#if S_MODE_DEPTH == 1
	#if !D_SCREEN
		discard;
	#endif
	return 1;
#else
	Emitter e = Emitters[(int)(i.misc.x + 0.5)];
	if ( e.Angle.w == 1 && !front || e.Angle.w == 2 && front ) discard;

	int address = (int)(e.Textures.w + 0.5);
	float2 uv = i.uv01.xy, next = i.uvNextD.xy, second = i.uv01.zw;
	float2 dx0 = ddx( uv ), dy0 = ddy( uv ), dx1 = ddx( second ), dy1 = ddy( second );

	float mask = 1;
	float2 bend = 0;
	if ( e.Textures.z >= 0 )
	{
		float4 map = Read( e.Textures.z, address / 81, i.uvNextD.zw, ddx( i.uvNextD.zw ), ddy( i.uvNextD.zw ) );
		mask = map.a;
		bend = (map.rg * 2 - 1) * e.Distortion.xy;
	}

	float4 first;
#if D_SCREEN
	{
		// The game shifts by strength / distance; its radial blur is the mean of eight reads along that shift
		float metres = dot( i.worldPosition - g_vCameraPositionWs.xyz, g_vCameraDirWs.xyz ) / 39.3701;
		float2 at = CalculateViewportUv( i.vPositionPs.xy ), shift = bend / max( metres, 0.01 );
		float2 halfTexel = g_vInvViewportSize * 0.5;
		static const float steps[8] = { 0.05, 0.03, 0.02, 0.01, -0.01, -0.02, -0.03, -0.05 };
		float3 behind = 0;
		int reads = e.Distortion.w > 0 ? 8 : 1, good = 0;
		for ( int n = 0; n < reads; n++ )
		{
			float2 from = clamp( at + shift * (reads == 1 ? 1 : steps[n]), halfTexel, 1.0 - halfTexel );
			float3 read = Behind( from * g_vFrameBufferCopyRectangle.zw );
			if ( !any( read > 0 ) ) continue;
			behind += read;
			good++;
		}
		if ( good == 0 ) discard;
		first = float4( behind / good, 1 );
	}
#else
	first = Read( e.Textures.x, address % 9, uv + bend, dx0, dy0 );
	if ( i.misc.y > 0 ) first = lerp( first, Read( e.Textures.x, address % 9, next + bend, dx0, dy0 ), i.misc.y );
	if ( e.Merge.z > 0 ) first *= first;
#endif
	float4 t1 = Taken( first, e.Source1, i.misc.z );
	float3 color = CombineColor( t1.rgb, i.color1.rgb, i.color2.rgb, e.ColorCombine1.xyz );
	float alpha = CombineAlpha( t1.a * mask, i.color1.a, i.color2.a, e.AlphaCombine1 );

	float4 other = Read( e.Textures.y, address / 9 % 9, second, dx1, dy1 );
	if ( e.Merge.w > 0 ) other *= other;
	float4 t2 = Taken( other, e.Source2, i.misc.w );
	float3 color2 = CombineColor( t2.rgb, i.color3.rgb, i.color4.rgb, e.ColorCombine2.xyz );
	float alpha2 = CombineAlpha( t2.a, i.color3.a, i.color4.a, e.AlphaCombine2 );
	color = color * lerp( 1, color2, e.ColorCombine1.w ) + color2 * e.ColorCombine2.w;
	alpha = saturate( alpha * lerp( 1, alpha2, e.Merge.x ) + alpha2 * e.Merge.y ) * i.fade;

	if ( e.Soft.z > 0 )
	{
		float3 behind = Depth::GetWorldPosition( i.vPositionPs.xy );
		alpha *= saturate( (dot( behind - i.worldPosition, g_vCameraDirWs.xyz ) + e.Soft.y) / e.Soft.x );
	}
	if ( e.Angle.z > 0 )
	{
		float facing = abs( dot( normalize( i.normal ), normalize( i.worldPosition - g_vCameraPositionWs.xyz ) ) );
		alpha *= saturate( (facing - e.Angle.x) * e.Angle.y );
	}
	if ( alpha <= e.Soft.w ) discard;

	color = max( color, 0 ) * i.tint;
#if !D_SCREEN && D_BLEND != 2   // what is behind already has the light
	color *= e.Light.x > 0 ? StageUnits.w : clamp( StageBrightness[0], StageUnits.x, StageUnits.y ) * StageUnits.z;
#endif

#if D_BLEND == 1
	if ( g_bFogEnabled ) color = Fog::Apply( i.worldPosition, i.vPositionPs.xy, color );
	return float4( color, 1 );
#elif D_BLEND == 2
	return float4( lerp( 1, color, alpha ), 1 );
#elif D_BLEND == 3
	return float4( color * alpha, 0 );
#else
	color *= alpha;
	float cover = e.Distortion.z > 0 ? 0 : alpha;   // an added particle covers nothing
	#if !D_SCREEN
	if ( g_bFogEnabled )
	{
		float3 haze = Fog::Apply( i.worldPosition, i.vPositionPs.xy, 0 );
		color = max( Fog::Apply( i.worldPosition, i.vPositionPs.xy, color ) - haze * (1 - cover), 0 );
	}
	#endif
	return float4( color, cover );
#endif
#endif
}
