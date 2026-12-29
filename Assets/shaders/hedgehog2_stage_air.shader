// What lies between the eye and a stage: light scattered in the air and fog, plus the sky's picture where nothing was
// drawn. The formulas are those of the game's lighting shader. Everything is in the game's own brightness units;
// hedgehog2_stage_tone brings them to the screen. Code/Environment/StagePicture.cs sets the values.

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
#include "sbox/classes/depth.slangh"

RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, false );

Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( false ); >;
TextureCube g_tStageSky < Attribute( "StageSky" ); SrgbRead( false ); >;
bool StageShowSky < Attribute( "StageShowSky" ); Default( 0 ); >;
float StageSkyAmount < Attribute( "StageSkyAmount" ); Default( 1.0 ); >;                     // how bright its picture is shown
float4 StageDiscPlace < Attribute( "StageDiscPlace" ); Default4( 0.0, 0.0, 0.0, 2.0 ); >;    // direction to the disc of the sun, and the cosine at its edge
float3 StageDiscColor < Attribute( "StageDiscColor" ); Default3( 0.0, 0.0, 0.0 ); >;

#include "hedgehog2_stage_air.slangh"

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = ( i.vPositionSs.xy - g_vViewportOffset ) * g_vInvViewportSize;
	float4 color = g_tColorBuffer.SampleLevel( g_sPointClamp, uv, 0 );
	float3 position = Depth::GetWorldPosition( i.vPositionSs.xy );
	if ( Depth::GetNormalized( i.vPositionSs.xy ) > 0 ) color.rgb = StageAir( color.rgb, position );
	else if ( StageShowSky )
	{
		float3 look = position - g_vCameraPositionWs;
		float distance = length( look );
		look /= distance;
		color.rgb = g_tStageSky.SampleLevel( g_sTrilinearClamp, GameCube( look ), 0 ).rgb * StageSkyAmount;
		// The sun sets behind the horizon, which is a little lower than level.
		if ( dot( look, StageDiscPlace.xyz ) > StageDiscPlace.w && look.z > -0.0125 ) color.rgb += StageDiscColor;
		color.rgb = StageLowHaze( color.rgb, look, distance / Metre, position.z / Metre );
	}
	return color;
}
