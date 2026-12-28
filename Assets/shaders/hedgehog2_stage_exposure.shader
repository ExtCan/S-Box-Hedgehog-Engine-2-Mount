// Exposes a stage's picture the way the game does, and adds the glow of what is brighter than white. After this 1 is about
// white, as other effects expect. Code/Environment/StagePicture.cs sets the values.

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
StructuredBuffer<float> Measured < Attribute( "Measured" ); >;

float2 Exposure < Attribute( "Exposure" ); >;             // middle grey; y > 0: fixed exposure
float Glow < Attribute( "Glow" ); Default( 0 ); >;
bool BrightOnly < Attribute( "BrightOnly" ); Default( 0 ); >;   // first pass: only what glows, to be blurred
Texture2D g_tGlowing < Attribute( "Glowing" ); SrgbRead( false ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	// The half is the game's.
	float exposure = Exposure.y > 0 ? Exposure.y : 0.5 * Exposure.x / ( Measured[0] + 0.001 );
	if ( BrightOnly )
	{
		float3 c = clamp( g_tColorBuffer.SampleLevel( g_sTrilinearClamp, i.vTexCoord, 1 ).rgb, 0, 65000 ) * exposure;
		float most = max( max( c.r, c.g ), max( c.b, 0.001 ) );
		return float4( c / most * saturate( most - 1 ), 1 );
	}

	float2 uv = ( i.vPositionSs.xy - g_vViewportOffset ) * g_vInvViewportSize;
	float4 color = g_tColorBuffer.SampleLevel( g_sPointClamp, uv, 0 );
	color.rgb = max( color.rgb, 0 ) * exposure;
	if ( Glow > 0 )
	{
		float2 size;
		g_tGlowing.GetDimensions( size.x, size.y );
		float3 sum = 0;
		for ( int mip = 0; mip < 6; mip++ )
		{
			// Four reads between the texels hide the coarse grid of the small sizes.
			float2 step = 0.5 * exp2( mip ) / size;
			sum += g_tGlowing.SampleLevel( g_sTrilinearClamp, uv + step, mip ).rgb + g_tGlowing.SampleLevel( g_sTrilinearClamp, uv - step, mip ).rgb;
			step.x = -step.x;
			sum += g_tGlowing.SampleLevel( g_sTrilinearClamp, uv + step, mip ).rgb + g_tGlowing.SampleLevel( g_sTrilinearClamp, uv - step, mip ).rgb;
		}
		color.rgb += sum / 24 * Glow;
	}
	return color;
}
