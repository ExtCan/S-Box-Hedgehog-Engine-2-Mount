// From an exposed picture to the screen: the game's tone curve (Uchimura's "Gran Turismo" curve) and its
// colour tables, in the order of the game's last pass. Code/Environment/StagePicture.cs sets the values.

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float2 vTexCoord : TEXCOORD0;
	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xy, 0.0f, 1.0f );
	o.vTexCoord = i.vTexCoord;
	return o;
}

#include "sbox/post/common.slangh"
#include "sbox/post/functions.slangh"

RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, false );

Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( false ); >;
Texture2D g_tTable0 < Attribute( "Table0" ); SrgbRead( false ); >;
Texture2D g_tTable1 < Attribute( "Table1" ); SrgbRead( false ); >;

float4 Curve < Attribute( "Curve" ); >;                   // white, slope, start and length of the straight part
float Black < Attribute( "Black" ); Default( 1 ); >;
float2 Tables < Attribute( "Tables" ); >;                 // strength, blend from the first to the second

float3 Tone( float3 x )
{
	float P = Curve.x, a = Curve.y, m = Curve.z;
	float l0 = ( P - m ) * Curve.w / a;
	float3 toe = 1 - smoothstep( 0, m, x );
	float3 shoulder = step( m + l0, x );
	float3 dark = m * pow( max( x / m, 0 ), Black );
	float3 straight = m + a * ( x - m );
	float S1 = m + a * l0;
	float3 bright = P - ( P - S1 ) * exp( -( a * P / ( P - S1 ) ) * ( x - ( m + l0 ) ) / P );
	return dark * toe + straight * ( 1 - toe - shoulder ) + bright * shoulder;
}

float3 Table( Texture2D table, float3 c )
{
	float slice = floor( c.b * 14.9999 );
	float2 uv = float2( c.r * 0.0585938 + slice * 0.0625 + 0.00195312, c.g * 0.9375 + 0.03125 );
	return lerp( table.SampleLevel( g_sBilinearClamp, uv, 0 ).rgb, table.SampleLevel( g_sBilinearClamp, uv + float2( 0.0625, 0 ), 0 ).rgb, saturate( c.b * 15 - slice ) );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = ( i.vPositionSs.xy - g_vViewportOffset ) * g_vInvViewportSize;
	float4 color = g_tColorBuffer.SampleLevel( g_sPointClamp, uv, 0 );
	if ( Curve.x <= 0 ) return color;                     // the engine's own tone mapping pass, made to change nothing
	float3 screen = SrgbLinearToGamma( saturate( Tone( max( color.rgb, 0 ) ) ) );
	if ( Tables.x > 0 )
		screen = lerp( screen, lerp( Table( g_tTable0, screen ), Table( g_tTable1, screen ), Tables.y ), Tables.x );
	return float4( SrgbGammaToLinear( screen ), color.a );
}
