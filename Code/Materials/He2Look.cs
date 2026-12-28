using System;
using HedgehogEngine2.Formats.Materials;
using Float4 = System.Numerics.Vector4;

namespace HedgehogEngine2;

/// <summary>
/// How the surface shader (Assets/shaders/hedgehog2.shader) has to be set up to look like a material of the game: which way
/// its textures combine, and the material's textures and values under the names of the shader's fields.
/// </summary>
sealed class He2Look
{
	/// <summary>The ways the surface shader combines its textures, in its own order.</summary>
	public enum Family { Standard, Blend, Rim, Skin, Eye, Fur, Unlit, Ball, Cube, Foliage, Flow, Sky, Slope, Rainbow, Halo, Planet, Kaleidoscope, Glass, Water, Impostor }

	public Dictionary<string, int> Features { get; } = new();
	public Dictionary<string, Vector4> Values { get; } = new();

	/// <summary>Shader texture field to picture name.</summary>
	public Dictionary<string, string> Textures { get; } = new();

	/// <summary>The material's own name for a texture (<c>name-0001</c>), which its animations use, and the shader field showing it.</summary>
	public List<(string Name, string Field)> TextureNames { get; } = new();

	/// <summary>Textures that run on by themselves, and how far each second.</summary>
	public List<(string Field, Vector2 Speed)> Scrolls { get; } = new();

	/// <summary>
	/// Rails, wires and wind roads are built along a path: their v is the way along it divided by this many metres. 0 for
	/// anything else.
	/// </summary>
	public float RepeatLength { get; private set; }

	readonly MaterialBinding binding;
	readonly MaterialFile file;
	readonly string shader;

	He2Look( MaterialBinding binding )
	{
		this.binding = binding;
		file = binding.Material;
		shader = file.ShaderName ?? "";
	}

	bool Is( params string[] starts ) => starts.Any( s => shader.StartsWith( s, StringComparison.OrdinalIgnoreCase ) );
	bool Mentions( string text ) => shader.Contains( text, StringComparison.OrdinalIgnoreCase );

	// "WhiteSpace" materials turn from bleached to their real colours as the player frees a stage; they are shown freed.
	Family FamilyOf() => shader switch
	{
		_ when Is( "Blend_", "BlendDetail", "WhiteSpaceBlend" ) => Family.Blend,
		_ when Is( "DirectionBlend", "WhiteSpaceDirectionBlend" ) => Family.Slope,
		_ when Is( "ChrAlbedoFalloff", "ChrFalloff", "ChrAlbedoEmissionFalloff", "EnmEmissionTone", "FalloffEmissionTone", "Dpower", "Mephiles", "MariaEye", "VanishDarkFalloff", "cyber" ) => Family.Rim,
		_ when Is( "ChrSkin", "ChrMouth", "MariaHair" ) => Family.Skin,
		_ when Is( "ChrEye" ) => Family.Eye,
		_ when Is( "Fur" ) => Family.Fur,
		_ when Is( "IgnoreLight", "unlit", "TransIgnoreSmoke" ) => Family.Unlit,
		_ when Is( "Ring", "Jewel" ) => Family.Ball,
		_ when Is( "Cube_" ) => Family.Cube,
		_ when Is( "Vegetation_", "Grass_", "Tree_", "TransThin", "WhiteSpaceVegetation" ) => Family.Foliage,
		_ when Is( "Indirect", "Amoeba", "WhiteSpaceAmoeba", "Cloud" ) => Family.Flow,
		_ when Is( "Sky_" ) => Family.Sky,
		_ when Is( "Iridescence", "WhiteSpaceIridescence" ) => Family.Rainbow,
		_ when Is( "SearchLight", "SonicAura", "SuperSonicShape", "CyberHologram" ) => Family.Halo,
		_ when Is( "Earth", "Building" ) => Family.Planet,
		_ when Is( "Kaleidoscope" ) => Family.Kaleidoscope,
		_ when Is( "Glass", "FakeGlass", "WhiteSpaceGlass", "Bubbles", "Chaos_" ) => Family.Glass,
		_ when Is( "FlowWater", "Ocean", "WaterRefraction" ) => Family.Water,
		_ when Is( "Impostor" ) => Family.Impostor,
		_ => Family.Standard,
	};

	/// <summary>Shaders whose transparency texture is the pattern things vanish in, not an opacity.</summary>
	bool Dissolves => Mentions( "Vanish" ) || Is( "InstancedGrind" );

	/// <summary>
	/// Where a detail normal map fades out, and half the length of the fade, in metres. Every stage of the game sets them;
	/// these are the values most of them use.
	/// </summary>
	const float DetailDistance = 150, DetailFade = 30;

	/// <summary>How much nearer to the camera decals are drawn: enough to clear the ground at any distance, too little to see.</summary>
	const float DecalLift = 0.0015f;

	Float4 Value( string name, Float4 fallback = default ) => file.GetFloat4( name, fallback );
	/// <summary>A constant the shader has but the material leaves out is zero; one the shader doesn't have gets a value without effect.</summary>
	Float4 ValueOr( string name, Float4 neutral ) => Value( name, binding.FindParameter( name ) is null ? neutral : Float4.Zero );
	bool Reads( string constant ) => binding.FindParameter( constant ) is { FromMaterial: true };
	bool Has( string field ) => Textures.ContainsKey( field );

	/// <summary>Whether a material of the mount bends what's behind it.</summary>
	public static bool SeesThrough( Material material ) =>
		material.IsValid() && (material.ShaderName?.StartsWith( "shaders/hedgehog2." ) ?? false) && (Family)material.GetFeature( "F_FAMILY" ) is Family.Glass or Family.Water;

	public static He2Look Of( MaterialBinding binding, MeshRenderSlot slot )
	{
		var look = new He2Look( binding );
		look.Build( binding.RenderState( slot ) );
		return look;
	}

	void Build( MaterialRenderState state )
	{
		var family = FamilyOf();
		TakeTextures( ref family );

		var luminance = ValueOr( "Luminance", Float4.One );
		var ambient = Value( "ambient", Float4.One );
		var emissive = Value( "emissive" );

		// A colour only counts where the game's shader reads it.
		Values["Diffuse"] = family == Family.Unlit && !Has( "Color" ) ? Float4.Zero : Reads( "diffuse_color" ) ? Value( "diffuse", Float4.One ) : Float4.One;
		Values["Ambient"] = ambient;
		Values["Specular"] = Value( "specular", Float4.One );
		Values["Emissive"] = emissive;
		Values["Luminance"] = luminance;
		Values["PbrFactor"] = ValueOr( "PBRFactor", new Float4( 0.04f, 0.2f, 0, 0 ) );
		Values["FalloffFactor"] = Value( "FalloffFactor", new Float4( 0, 1, 0, 0 ) );
		Values["FalloffColor"] = Value( "FalloffColor", Float4.One );

		bool translucent = state.Translucent, additive = state.Additive, cutout = state.AlphaTest;
		bool raw = family == Family.Sky || Is( "EmissionTone_E" );
		float evenGlow = Is( "IgnoreLight_d", "Vanish_dpna", "Jewel", "unlit", "TransIgnoreSmoke", "ChrMouthFlip" ) && !Is( "IgnoreLight_dE" ) ? 1 : 0;
		float ownGlow = 0;
		float special = Is( "Common_dpnm" ) && Has( "Color2" ) ? 1 : Is( "Detail_dpndpn" ) && Has( "Color2" ) ? 2 : Is( "Trans_d" ) ? 3 : 0;

		switch ( family )
		{
			case Family.Rim: ownGlow = BuildRim( luminance ); break;

			case Family.Eye:
				Values["ShapeA"] = Value( "ChrEye1" );
				Values["ShapeB"] = Value( "ChrEye2" );
				Values["ShapeC"] = Value( "ChrEye3" );
				break;

			case Family.Fur:
				Values["ShapeA"] = Value( "FurParam", new Float4( 0, 1, 1, 0 ) );
				Values["ShapeB"] = Value( "FurParam2", new Float4( 0, 1, 0, 1 ) );
				break;

			case Family.Ball:
				bool jewel = Is( "Jewel" );
				Values["ShapeA"] = new Vector4( jewel ? 1 : 0, 1 - Value( "Blend" ).X, 0, 0 );
				if ( Mentions( "Falloff" ) ) ownGlow = luminance.W;
				break;

			case Family.Foliage:
				// The game sways plants with values its stages set; how far and how fast here is chosen by eye.
				bool cloth = Is( "TransThin" ), tree = Mentions( "Tree" );
				Values["ShapeA"] = cloth ? Vector4.Zero : new Vector4( 1.5f, 1.6f, 0.02f, tree ? 0 : 1 );
				Values["ShapeB"] = new Vector4( tree ? 1 : 0, cloth ? 0 : 1, cloth ? 1 : Value( "TransParam" ).X, cloth ? 1 : 0 );
				break;

			case Family.Flow: BuildFlow(); break;

			case Family.Standard:
				if ( Is( "VanishDark_dpnEaa" ) && Has( "Detail" ) ) Values["ShapeA"] = new Vector4( Value( "VanishParam" ).X, 0, 0, 0 );
				if ( Is( "VolcanicAsh" ) ) Values["ShapeB"] = Value( "VolcanicAshParam" );
				break;

			case Family.Slope:
				if ( !Reads( "ambient_color" ) ) Values["Ambient"] = Float4.One;
				var lean = Value( "DirectionParam", new Float4( 0, 1, 0, 0 ) );
				Values["ShapeA"] = new Vector4( He2Space.Direction( new System.Numerics.Vector3( lean.X, lean.Y, lean.Z ) ), 0 );
				Values["ShapeB"] = Value( "NormalBlendParam", new Float4( 1, 0, 0, 0 ) );
				break;

			case Family.Rainbow:
				Values["ShapeA"] = Value( "WPBRFactor" );
				Values["ShapeB"] = Value( "IridescenceOffset" );
				Values["ShapeC"] = Value( "FalloffAndLuminance" );
				Values["ShapeD"] = Value( "IridescenceMask" );
				break;

			case Family.Halo:
				Values["ShapeA"] = Value( "FalloffFactor2" );
				Values["ShapeB"] = new Vector4( Is( "SonicAura" ) ? 0 : Is( "SuperSonicShape" ) ? 1 : Is( "SearchLight" ) ? 2 : 3, 0, 0, 0 );
				Values["Diffuse"] = Value( "diffuse", Float4.One );
				break;

			case Family.Planet:
				var night = Value( "NightMask" );
				Values["ShapeA"] = Value( "FalloffParams" );
				Values["ShapeB"] = new Vector4( night.X, night.Y, Is( "Building" ) ? 1 : 0, 0 );
				Values["ShapeC"] = Value( "Luminance2" );
				Values["ShapeD"] = Value( "Offset" );
				break;

			case Family.Kaleidoscope:
				// Pieces are cut where they leave their wedge.
				if ( !translucent && !cutout ) Values["Vanish"] = new Vector4( -1, 0, 0, 0 );
				cutout = true;
				break;

			case Family.Glass:
				BuildGlass();
				(translucent, additive) = (true, false);
				break;

			case Family.Water:
				bool seeThrough = BuildWater();
				(translucent, additive) = (translucent || seeThrough, additive && !seeThrough);
				break;

			case Family.Impostor:
				Values["ShapeA"] = Value( "Impostor", new Float4( 8, 1, 0, 0.5f ) );
				Values["ShapeB"] = Value( "ImpostorPivot" );
				cutout = !translucent;
				break;
		}

		BuildDetail();
		BuildSecondGlow( luminance );
		if ( Is( "Instanced" ) ) BuildScrolls();

		// Things that can vanish need holes cut into them, even those drawn solid.
		if ( Dissolves && Has( "AlphaMap" ) )
		{
			var width = Value( "VanishParam" );
			var fit = Value( "VanishUVParam" );
			bool solid = !translucent && !cutout;
			Values["Vanish"] = new Vector4( solid ? 2 : 1, Is( "Dpower" ) || fit.W > 9.5f ? 0 : fit.W, Is( "InstancedGrind" ) ? 1 : 0, width.W );
			Values["VanishBox"] = new Vector4( NotZero( fit.X ), NotZero( fit.Y ), NotZero( fit.Z ), 0 );
			if ( Reads( "VanishColor" ) ) Values["VanishColor"] = Value( "VanishColor" ) with { W = 1 };
			cutout |= solid;
		}

		// Eyes, skin, fur, leaves and layered ground keep other data in the vertex colour; layers are blended by its alpha;
		// decals only use its alpha.
		bool decal = Is( "DecalModel" );
		bool painted = family is not (Family.Eye or Family.Skin or Family.Fur or Family.Foliage or Family.Slope or Family.Sky or Family.Kaleidoscope or Family.Glass or Family.Rainbow or Family.Impostor);
		bool opacityMap = Has( "AlphaMap" ) && !Dissolves && family is not (Family.Blend or Family.Rainbow or Family.Planet or Family.Glass);
		Values["Switches"] = new Vector4(
			Has( "Prm" ) ? 1 : 0,
			painted && !raw && !(decal && !Is( "DecalModelWet" )) ? 1 : 0,
			painted && family != Family.Blend ? 1 : 0,
			opacityMap ? 1 : 0 );
		Values["Switches2"] = new Vector4( raw ? 1 : 0, evenGlow, ownGlow, special );
		if ( decal ) Values["Lift"] = new Vector4( DecalLift, 0, 0, 0 );

		Features["F_FAMILY"] = (int)family;
		Features["F_ALPHA_TEST"] = cutout ? 1 : 0;
		Features["F_TRANSLUCENT"] = translucent && !additive && !state.Multiply ? 1 : 0;
		Features["F_ADDITIVE_BLEND"] = additive ? 1 : 0;
		Features["F_MULTIPLY_BLEND"] = state.Multiply ? 1 : 0;
		Features["F_RENDER_BACKFACES"] = state.TwoSided || family == Family.Impostor ? 1 : 0;
	}

	static float NotZero( float x ) => x == 0 ? 1 : x;

	void TakeTextures( ref Family family )
	{
		// Fine normals and those of a second layer come in different orders.
		bool second = binding.FindTexture( "normal2" ) is not null;
		bool fine = Is( "Detail_dpnn", "WhiteSpaceDetail", "ChrAlbedoFalloff_dpnn", "Dpower", "Mephiles", "Chaos_" ) || second;
		string layer = Is( "BlendDetail" ) ? "normal" : second ? "normal2" : fine ? null : "normal1";
		string detail = Is( "BlendDetail" ) ? "normal2" : fine ? "normal1" : null;
		if ( Is( "Detail_dpndpn" ) ) (layer, detail) = (null, "normal1");

		// Liquids keep their current where others keep ripples.
		bool current = family == Family.Water && !Is( "WaterRefraction" ) || Is( "Cloud" );
		string color = Is( "EmissionTone_E" ) ? "emission" : "diffuse";

		float colorUv = Take( family == Family.Cube ? "Surroundings" : "Color", color );
		float prmUv = Take( "Prm", "specular" );
		float normalUv = Take( "Normal", "normal" );
		float glowUv = Take( "Glow", "emission" );
		Values["UvSetsA"] = new Vector4( colorUv, prmUv, normalUv, glowUv );
		float color2Uv = Take( "Color2", "diffuse1" );
		float prm2Uv = Take( "Prm2", "specular1" );
		float normal2Uv = layer is null ? 0 : Take( "Normal2", layer );
		float alphaUv = Take( "AlphaMap", "transparency" );
		Values["UvSetsB"] = new Vector4( color2Uv, prm2Uv, normal2Uv, alphaUv );
		float detailUv = current ? 0 : Take( "Detail", Is( "VanishDark_dpnEaa" ) ? "transparency1" : "reflection" );
		float flowUv = Take( "Flow", current ? "reflection" : "reflection1" );
		float normal3Uv = detail is null ? 0 : Take( "Normal3", detail );
		float glow2Uv = Take( "Glow2", "emission1" );
		Values["UvSetsC"] = new Vector4( detailUv, flowUv, normal3Uv, glow2Uv );

		// Without its second layer a blend is an ordinary surface.
		if ( family is Family.Blend or Family.Slope && !Has( "Color2" ) ) family = Family.Standard;
	}

	/// <summary>
	/// Notes the picture of a texture slot the game's shader samples. Returns the uv set it reads, plus 4 and 32 times how it
	/// continues outside 0..1 along u and v, as the shader expects them.
	/// </summary>
	float Take( string field, string slot )
	{
		if ( binding.FindTexture( slot ) is not { } texture || string.IsNullOrEmpty( texture.PictureName ) ) return 0;
		Textures[field] = texture.PictureName;
		if ( !string.IsNullOrEmpty( texture.Source.Name ) ) TextureNames.Add( (texture.Source.Name, field) );
		return texture.UvSet + 4 * (int)texture.WrapU + 32 * (int)texture.WrapV;
	}

	/// <summary>Light on the silhouette. Returns how much of its own colour the surface gives off.</summary>
	float BuildRim( Float4 luminance )
	{
		bool painted = Is( "Dpower" );
		Values["ShapeA"] = new Vector4( painted ? 1 : 0, Is( "FalloffEmissionTone" ) ? 1 : 0, 0, 0 );
		if ( Is( "DpowerVanish" ) )
		{
			// This shader keeps its two strengths in other values.
			Values["Luminance"] = new Vector4( Value( "ChaosWaveParamEx" ).Y, luminance.Y, 0, 0 );
			return Value( "VanishUVParam" ).W;
		}
		if ( Is( "EnmEmissionTone", "VanishDarkFalloff" ) ) return Value( "Luminance2" ).W;
		if ( Is( "Mephiles", "FalloffEmissionTone", "cyber", "ChrFalloffVanishCyber" ) || !Reads( "Luminance" ) ) return 0;
		return luminance.W;
	}

	void BuildFlow()
	{
		var ripple = Value( "Offset" );
		if ( Is( "Cloud" ) )
		{
			var flow = Value( "FlowParam", new Float4( 1, 1, 0, 0 ) );
			Values["ShapeA"] = new Vector4( 0, 0, flow.X > 0 ? flow.X : 1, MathF.Max( flow.Y, 0.001f ) );
			Values["ShapeB"] = new Vector4( 1, flow.Z, flow.W > 0.5f ? 0.25f : 0, 0 );
			return;
		}
		var current = Has( "Flow" ) ? Value( "WaterFlowParam" ) : default;
		Values["ShapeA"] = new Vector4( ripple.X, ripple.Y, current.X, current.Y );
		Values["ShapeB"] = new Vector4( 0, 0, 0.25f, 0 );
	}

	void BuildGlass()
	{
		if ( Is( "Bubbles" ) )
		{
			Values["Bending"] = new Vector4( Value( "Refraction2" ).Y, 2, 0, 0 );
			Values["ShapeA"] = Value( "FalloffColor2" );
		}
		else if ( Is( "Chaos_" ) )
		{
			var wave = Value( "ChaosWaveParamEx" );
			Values["Bending"] = new Vector4( wave.Y, 1, wave.Z, wave.W );
		}
		else Values["Bending"] = new Vector4( Value( "Refraction" ).X, 0, 0, 0 );
	}

	/// <summary>Returns whether what's behind the water shows through it.</summary>
	bool BuildWater()
	{
		if ( Is( "WaterRefraction" ) )
		{
			Values["ShapeA"] = Value( "Offset" );
			Values["Bending"] = new Vector4( Value( "DistortionParam" ).X, 4, 0, 0 );
			return true;
		}
		if ( Is( "FlowWaterWP" ) )
		{
			var tiling = Value( "RiverWaterParam", Float4.One );
			var flow = Value( "RiverFlowParam", Float4.One );
			Values["ShapeA"] = new Vector4( tiling.X, 0, flow.X, flow.Y );
			Values["Bending"] = new Vector4( 0.3f, 3, 0, 0 );
			return true;
		}
		if ( Is( "Ocean" ) )
		{
			Values["ShapeA"] = Value( "FlowParam" );
			Values["ShapeC"] = Value( "ParallaxParam" );
			Values["Bending"] = new Vector4( Value( "DistortionParam" ).X, 2, 0, 0 );
			return false;
		}
		Values["ShapeA"] = Value( "WaterFlowParam", new Float4( 0, 1, 0, 0 ) );
		Values["ShapeB"] = Value( "WaterWaveParam", new Float4( 1, 1, 1000, 1 ) );
		Values["ShapeC"] = Value( "WaterScaleParam", Float4.One );
		Values["ShapeD"] = Value( "WaterSpeedParam" );
		Values["ShapeE"] = Value( "ParallaxParam" );
		Values["Bending"] = new Vector4( 0, 1, 0, 0 );
		return false;
	}

	void BuildDetail()
	{
		if ( !Has( "Normal3" ) ) return;
		var factor = Value( "DetailFactor", new Float4( 1, 0, 0, 0 ) );
		Values["DetailFactor"] = shader switch
		{
			_ when Is( "DpowerVanish", "Mephiles", "Chaos_" ) => new Vector4( 1, 1e6f, 1, Is( "Dpower" ) ? 1 : 0 ),
			_ when Is( "Dpower" ) => new Vector4( factor.X, factor.Y, factor.Z, 1 ),
			_ when Is( "ChrAlbedoFalloff" ) => new Vector4( factor.X, factor.Y, factor.Z, 0 ),
			_ => new Vector4( factor.X, DetailDistance, DetailFade, 0 ),
		};
	}

	/// <summary>One speed for all, and how much of it each uv set of the mesh takes.</summary>
	void BuildScrolls()
	{
		RepeatLength = Value( "TilingDistance" ).X;
		var speed = Value( "UvScroll" );
		var share = Value( "UvScroll2" );
		foreach ( var (fields, sets) in new[] { (new[] { "Color", "Prm", "Normal", "Glow" }, "UvSetsA"), (new[] { "Color2", "Prm2", "Normal2", "AlphaMap" }, "UvSetsB") } )
			for ( int i = 0; i < 4; i++ )
			{
				float part = ((int)Values[sets][i] & 3) switch { 0 => share.X, 1 => share.Y, 2 => share.Z, _ => share.W };
				var run = new Vector2( speed.X, speed.Y ) * part;
				if ( Has( fields[i] ) && run.Length > 0 && !(fields[i] == "AlphaMap" && Dissolves) ) Scrolls.Add( (fields[i], run) );
			}
	}

	void BuildSecondGlow( Float4 luminance )
	{
		if ( !Has( "Glow2" ) ) return;
		if ( Is( "VanishDark_dpnEE" ) ) Values["SecondGlow"] = new Vector4( 1, Value( "Luminance2" ).X, 0, 0 );
		else if ( Is( "EnmEmissionTone" ) ) Values["SecondGlow"] = new Vector4( 2, Value( "Luminance2" ).X, 0, 0 );
		else if ( Is( "Mephiles" ) ) Values["SecondGlow"] = new Vector4( 3, luminance.Y, 1, 0 );
	}
}
