// How bright the picture is, for hedgehog2_stage_exposure: the average of the logarithm over the screen, each spot kept
// within the stage's limits, followed slowly as an eye would. One value per camera is kept in Measured[0].

#include "sbox/pass.slangh"

Mode( Default );

#include "sbox/post/shared.slangh"

SamplerState BilinearClamp < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( false ); >;
RWStructuredBuffer<float> Measured < Attribute( "Measured" ); >;
float2 Limits < Attribute( "Limits" ); Default2( 0.0001, 65000 ); >;    // darkest and brightest value that counts
float Follow < Attribute( "Follow" ); Default( 1 ); >;    // share of the difference to take over this frame

[shader( "compute" )] [numthreads( 1, 1, 1 )] void MainCs( uint3 id : SV_DispatchThreadID )
{
	float sum = 0, count = 0;
	for ( int y = 0; y < 18; y++ )
		for ( int x = 0; x < 32; x++ )
		{
			float3 c = g_tColorBuffer.SampleLevel( BilinearClamp, ( float2( x, y ) + 0.5 ) / float2( 32, 18 ), 5 ).rgb;
			float light = dot( c, float3( 0.2126, 0.7152, 0.0722 ) );
			if ( isnan( light ) || isinf( light ) ) continue;
			sum += log( clamp( light, max( Limits.x, 0.0001 ), Limits.y ) );
			count++;
		}
	float now = exp( sum / max( count, 1 ) ), before = Measured[0];
	Measured[0] = before > 0 && !isnan( before ) ? lerp( before, now, saturate( Follow ) ) : now;
}
