// The ground of the islands of a Hedgehog Engine 2 game. A map gives every square of it one of some forty kinds of ground, and
// each kind has textures to be seen from near and from far. The engine's own terrain cuts the heights into a mesh, finer where
// that shows; this dresses it the way the game does. Code/Models/He2Ground.cs hands over the maps and the numbers.
import sbox.surface.v1;
import terrain.terrain_surface_layers;

[Attribute( "GroundTextures" )] StructuredBuffer<int> GroundTextures;   // five to a kind (see Texel), as numbers in the engine's table
[Attribute( "GroundScale" )] float3 GroundScale;   // how often the near and the far textures repeat across the ground, squares along a side
[Attribute( "GroundFade" )] float2 GroundFade;     // where near starts to turn into far, 1 / the way that takes

public struct GroundVertex
{
	float3 PositionAndLod : POSITION;   // within a block of the mesh
}

public struct GroundVaryings
{
	float3 LocalPosition;
}

[Features( FeatureSet.None ), ClipDistances( 1 )]
public struct He2Ground : ISurface
{
	typealias VertexInput = GroundVertex;
	typealias Varyings = GroundVaryings;

	// The textures of a kind
	static const int NearColor = 0;
	static const int NearShape = 1;     // normal, smoothness, occlusion
	static const int NearHeight = 2;
	static const int FarColor = 3;
	static const int FarSurface = 4;    // reflectance, smoothness, metalness, occlusion

	static Texture2D Texel( uint kind, int which ) { return TerrainTexture( GroundTextures[kind * 5 + which] ); }

	/// The four squares around a point and the share of each. A square fills the gap between four heights, so its middle lies
	/// half a square further than the engine would put it.
	static uint4 Squares( float2 uv, out float4 share )
	{
		Texture2D<uint> map = TerrainControlBits( TerrainInfo().ControlMapTexture );
		int size = TerrainControlSize( map ).x;
		float2 at = uv * GroundScale.z;
		float2 f = frac( at );
		share = float4( ( 1 - f.x ) * ( 1 - f.y ), f.x * ( 1 - f.y ), ( 1 - f.x ) * f.y, f.x * f.y );
		// The engine keeps this map as fine as the heights: a coarser one has its squares in it several times.
		int step = size / int( GroundScale.z );
		int2 second = clamp( int2( floor( at ) ) * step, 0, size - 1 );
		int2 first = max( second - step, 0 );
		return uint4( map.Load( int3( first, 0 ) ), map.Load( int3( second.x, first.y, 0 ) ), map.Load( int3( first.x, second.y, 0 ) ), map.Load( int3( second, 0 ) ) );
	}

	/// Where on its textures a point lies: they run along the game's axes, which are the engine's the other way round.
	static float2 OnTexture( float2 local ) { return TerrainLocalToUv( local ).yx; }

	public SurfaceVertex BuildVertex( GroundVertex v, VertexStageInput s, out Varyings varyings )
	{
		TerrainData terrain = TerrainInfo();
		float level;
		float3 local = Terrain_ClipmapMeshlet( v.PositionAndLod.xy, g_TerrainMeshlets[s.InstanceId], TerrainTexture( terrain.HeightMapTexture ), terrain.UnitsPerTexel, level );
		local.z *= terrain.HeightScale;

		float2 uv = TerrainLocalToUv( local.xy );
		float4 share;
		uint4 squares = Squares( uv, share );
		SurfaceVertex o = {};
		o.Position = mul( terrain.Transform, float4( local, 1 ) ).xyz;
		o.Normal = TerrainWorldNormal( uv, o.TangentU, o.TangentV );
		o.Uv = uv;
		// Cut away: what lies past the map's edge, and squares without ground, which are the sea and pits
		float edge = min( min( uv.x, 1 - uv.x ), min( uv.y, 1 - uv.y ) );
		o.ClipDistance.x = min( edge, 0.5 - dot( share, float4( ( squares >> 27 ) & 1u ) ) );
		varyings.LocalPosition = local;
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 at = OnTexture( i.Varyings.LocalPosition.xy );
		float2 atDdx = OnTexture( i.VaryingsDdx.LocalPosition.xy ), atDdy = OnTexture( i.VaryingsDdy.LocalPosition.xy );
		float4 share;
		uint4 kinds = ( Squares( at.yx, share ) >> 19 ) & 255u;

		// Nearly everywhere the four squares are of one kind or two: each is read once.
		if ( kinds.y == kinds.x ) { share.x += share.y; share.y = 0; }
		if ( kinds.z == kinds.x ) { share.x += share.z; share.z = 0; }
		else if ( kinds.z == kinds.y ) { share.y += share.z; share.z = 0; }
		if ( kinds.w == kinds.x ) { share.x += share.w; share.w = 0; }
		else if ( kinds.w == kinds.y ) { share.y += share.w; share.w = 0; }
		else if ( kinds.w == kinds.z ) { share.z += share.w; share.w = 0; }

		SamplerState wrap = TerrainLayerSampler();
		float far = saturate( ( length( i.Position - i.Camera ) - GroundFade.x ) * GroundFade.y );
		float3 color = 0, farColor = 0;
		float4 shape = 0, surface = 0;
		if ( far < 1 )
		{
			// Where kinds meet, what stands higher comes through: stones out of sand.
			float2 uv = at * GroundScale.x, x = atDdx * GroundScale.x, y = atDdy * GroundScale.x;
			float4 heights = 0;
			for ( int k = 0; k < 4; k++ )
				if ( share[k] > 0 ) heights[k] = Texel( kinds[k], NearHeight ).SampleGrad( wrap, uv, x, y ).x;
			float highest = max( max( heights.x, heights.y ), max( heights.z, heights.w ) );
			float4 weight = share * saturate( heights - ( highest - 0.25 ) );
			weight /= dot( weight, 1 ) + 0.000001;
			for ( int k = 0; k < 4; k++ )
			{
				if ( weight[k] <= 0 ) continue;
				color += weight[k] * Texel( kinds[k], NearColor ).SampleGrad( wrap, uv, x, y ).rgb;
				shape += weight[k] * Texel( kinds[k], NearShape ).SampleGrad( wrap, uv, x, y );
			}
		}
		if ( far > 0 )
		{
			float2 uv = at * GroundScale.y, x = atDdx * GroundScale.y, y = atDdy * GroundScale.y;
			for ( int k = 0; k < 4; k++ )
			{
				if ( share[k] <= 0 ) continue;
				farColor += share[k] * Texel( kinds[k], FarColor ).SampleGrad( wrap, uv, x, y ).rgb;
				surface += share[k] * Texel( kinds[k], FarSurface ).SampleGrad( wrap, uv, x, y );
			}
		}

		float3 u, v;
		float3 normal = TerrainWorldNormal( at.yx, u, v );
		// The near textures' normals lie along the game's axes: their red runs along v, their green against u.
		float3 bump = float3( shape.xy * 2 - 1, 0.5 * sqrt( 1 - saturate( dot( shape.xy, shape.xy ) ) ) );
		float3 near = far < 1 ? normalize( bump.x * v - bump.y * u + bump.z * normal ) : normal;

		o.Normal = normalize( lerp( near, normal, far ) );
		o.Albedo = lerp( pow( color, 2.2 ), pow( farColor, 2.2 ), far );
		o.Metalness = 0;
		o.Roughness = max( 1 - lerp( shape.z, surface.y, far ), 0.01 );
		o.AmbientOcclusion = lerp( shape.w, surface.w, far );
		// The engine takes 4% reflectance, which is what the game gives everything near; far ground has its own, stored fourfold.
		o.SpecularScale = lerp( 1, surface.x * 0.25 / 0.04, far );
	}
}
