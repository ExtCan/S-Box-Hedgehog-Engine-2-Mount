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
	public enum Family { Standard, Blend, Rim, Skin, Eye, Fur, Unlit, Ball, Cube, Foliage, Flow, Sky, Slope, Rainbow, Halo, Planet, Kaleidoscope, Glass, Water, Impostor, Hologram, Film, Fuzz, Stack }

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

	/// <summary>
	/// Shadow Generations' skin, clouds, planets, lava, few rivers, sulphur rocks, smoke, wobbling balls and vertex colours keep
	/// the look they were first given.
	/// </summary>
	readonly bool keep;

	He2Look( MaterialBinding binding, He2Game game )
	{
		this.binding = binding;
		keep = game == He2Game.ShadowGenerations;
		file = binding.Material;
		shader = file.ShaderName ?? "";
	}

	bool Is( params string[] starts ) => starts.Any( s => shader.StartsWith( s, StringComparison.OrdinalIgnoreCase ) );
	bool Mentions( string text ) => shader.Contains( text, StringComparison.OrdinalIgnoreCase );
	bool IsExactly( string name ) => string.Equals( shader, name, StringComparison.OrdinalIgnoreCase );

	// "WhiteSpace" materials turn from bleached to their real colours as the player frees a stage; they are shown freed.
	Family FamilyOf() => shader switch
	{
		// These begin like others further down but are put together in another way.
		_ when Is( "CyberSpaceNoise" ) => Family.Standard,
		_ when Is( "cyber_eye" ) => Family.Eye,
		_ when Is( "SonicCyber01", "sage01", "GenerateIrie", "Iridescence_dpnnr", "FlyerRoad", "VanishDark_dpnEEar", "EnmEmissionTone_dpnnEr" ) => Family.Film,
		_ when Is( "SonicCyber02" ) => Family.Fur,
		_ when Is( "SonicCyber03" ) => Family.Skin,
		_ when Is( "SuperSonic_", "ChrMouthFlipSuper" ) => Family.Rim,
		_ when Is( "sage02" ) || OnlyGlows => Family.Unlit,
		_ when Is( "LightMaskWeather" ) || Is( "FlowLava" ) && !keep => Family.Stack,
		_ when Is( "Translucent" ) && !keep => Family.Foliage,

		_ when Is( "Blend_", "BlendDetail", "WhiteSpaceBlend", "Giant", "DistanceBlend" ) => Family.Blend,
		_ when Is( "DirectionBlend", "WhiteSpaceDirectionBlend" ) => Family.Slope,
		_ when Is( "ChrAlbedoFalloff", "ChrFalloff", "ChrAlbedoEmissionFalloff", "EnmEmissionTone", "FalloffEmissionTone", "Dpower", "Mephiles", "MariaEye", "VanishDarkFalloff" ) => Family.Rim,
		_ when Is( "ChrSkin", "ChrMouth", "MariaHair" ) => Family.Skin,
		_ when Is( "ChrEye" ) => Family.Eye,
		_ when Is( "Fur" ) => Family.Fur,
		_ when Is( "IgnoreLight", "unlit", "TransIgnoreSmoke" ) => Family.Unlit,
		_ when Is( "Ring", "Jewel" ) => Family.Ball,
		_ when Is( "Cube_" ) => Family.Cube,
		_ when Is( "Vegetation_", "Grass_", "Tree_", "SpeedTree", "TransThin", "WhiteSpaceVegetation" ) => Family.Foliage,
		_ when Is( "Indirect", "Amoeba", "WhiteSpaceAmoeba", "Cloud" ) => Family.Flow,
		_ when Is( "Sky_" ) => Family.Sky,
		_ when Is( "Iridescence", "WhiteSpaceIridescence" ) => Family.Rainbow,
		_ when Is( "SearchLight", "SonicAura", "SuperSonicShape" ) => Family.Halo,
		_ when Is( "Earth", "Building" ) => Family.Planet,
		_ when Is( "Kaleidoscope" ) => Family.Kaleidoscope,
		_ when Is( "cyber" ) => Family.Hologram,
		_ when Is( "Plush" ) => Family.Fuzz,
		_ when Is( "Glass", "FakeGlass", "WhiteSpaceGlass", "Bubbles" ) || IsCrystal => Family.Glass,
		_ when Is( "FlowWater", "Ocean", "WaterRefraction" ) => Family.Water,
		_ when Is( "Impostor" ) => Family.Impostor,
		_ => Family.Standard,
	};

	/// <summary>Shaders whose transparency texture is the pattern things vanish in, not an opacity.</summary>
	bool Dissolves => Mentions( "Vanish" ) && !Is( "NearVanish" ) || Is( "InstancedGrind", "SonicCyber", "sage01", "FlyerRoad", "CyberHologram" );

	/// <summary>The same shader name is a lit surface in one game and only a glow in another; the lit one knows how it reflects.</summary>
	bool OnlyGlows => Is( "EmissionTone_E" ) && binding.FindParameter( "PBRFactor" ) is null;
	bool IsCrystal => Is( "Chaos_", "ChaosShadow" );

	/// <summary>
	/// Which texture of the game's shader goes into a field of ours, where that isn't the one most shaders keep there; null
	/// for none.
	/// </summary>
	static readonly Dictionary<string, (string Field, string Slot)[]> OwnSlots = new( StringComparer.OrdinalIgnoreCase )
	{
		["VanishDark_dpnEaa"] = [("Detail", "transparency1")],
		["cyber"] = [("Glow", "diffuse1"), ("Color2", null)],
		["SonicCyber02"] = [("Glow2", "transparency1")],
		["SonicCyber03"] = [("Glow2", "transparency1")],
		["SonicCyber04"] = [("Glow2", "transparency1")],
		["sage01"] = [("Glow2", "transparency1")],
		["FlyerRoad"] = [("AlphaMap", "transparency2"), ("Glow2", "transparency1"), ("Flow", "transparency")],
		["Giant"] = [("Flow", "transparency1")],
		["SuperSonic_ddpnf"] = [("Detail", "diffuse2")],
		["SuperSonic_ddpf"] = [("Detail", "diffuse2")],
		["ChrMouthFlipSuper_ddpnf"] = [("Detail", "diffuse2")],
		["BlendDetail_dndnd"] = [("Color2", "diffuse2"), ("Flow", "diffuse1"), ("Normal2", null), ("Normal3", "normal1")],
		["DistanceBlend_dpn"] = [("Flow", "diffuse2"), ("Normal2", "normal1"), ("Normal3", "normal2")],
		["DirectionBlend_dpndpnn"] = [("Prm2", "specular"), ("Normal2", "normal1"), ("Normal3", "normal2")],
		["Plush"] = [("Color2", "ambient")],
	};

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
	/// <summary>Whether the shader looks at part <paramref name="part"/> (0..3 for x..w) of a constant.</summary>
	bool ReadsPart( string constant, int part ) => binding.FindParameter( constant ) is { } p && (p.Components >> part & 1) != 0;
	bool Has( string field ) => Textures.ContainsKey( field );

	/// <summary>Whether a material of the mount bends what's behind it.</summary>
	public static bool SeesThrough( Material material ) =>
		material.IsValid() && (material.ShaderName?.StartsWith( "shaders/hedgehog2." ) ?? false) && (Family)material.GetFeature( "F_FAMILY" ) is Family.Glass or Family.Water;

	public static He2Look Of( MaterialBinding binding, MeshRenderSlot slot, He2Game game )
	{
		var look = new He2Look( binding, game );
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
		bool raw = family == Family.Sky || Is( "EmissionTone_E" ) && !OnlyGlows;
		float evenGlow = Is( "IgnoreLight_d", "Vanish_dpna", "Jewel", "unlit", "TransIgnoreSmoke", "ChrMouthFlip_", "wireframe" ) && !Is( "IgnoreLight_dE" ) || IsExactly( "Emission_d" ) ? 1 : 0;
		float ownGlow = 0;
		float special = Is( "Common_dpnm" ) && Has( "Color2" ) ? 1 : Is( "Detail_dpndpn" ) && Has( "Color2" ) ? 2 : Is( "Trans_d", "DecalModel_na" ) ? 3 :
			Is( "BossCable" ) ? 4 : Is( "tear_" ) ? 5 : 0;

		switch ( family )
		{
			case Family.Rim: ownGlow = BuildRim( luminance ); break;

			case Family.Blend: BuildBlend(); break;

			case Family.Eye:
				Values["ShapeA"] = Value( "ChrEye1" );
				Values["ShapeB"] = Value( "ChrEye2" );
				Values["ShapeC"] = Value( "ChrEye3" );
				if ( Is( "ChrEyeCDRF", "ChrEyeSuper", "cyber_eye" ) ) Values["ShapeD"] = new Vector4( Value( "Blend" ).X, Value( "Blend" ).Y, 0, 1 );
				if ( Is( "cyber_eye" ) )
				{
					Values["Hologram"] = Value( "NoiseParam" );
					cutout = true;
				}
				break;

			case Family.Skin:
				// How soft the edge of the light is on skin: the material picks a curve, the vertex green a row of it. Hair has its own.
				if ( !keep && binding.FindParameter( "CDRFParam" ) is not null && !Is( "MariaHair" ) )
				{
					Textures["Flow"] = $"Common_CDRF/{(int)MathF.Round( Value( "CDRFParam" ).X )}";
					Values["ShapeA"] = new Vector4( 1, 0, 0, 0 );
				}
				break;

			case Family.Fur:
				Values["ShapeA"] = Value( "FurParam", new Float4( 0, 1, 1, 0 ) );
				Values["ShapeB"] = Value( "FurParam2", new Float4( 0, 1, 0, 1 ) );
				if ( Is( "SonicCyber" ) || !ReadsPart( "FalloffFactor", 3 ) ) Values["ShapeC"] = new Vector4( 1, 0, 0, 0 );
				break;

			case Family.Ball:
				bool jewel = Is( "Jewel" );
				Values["ShapeA"] = new Vector4( jewel ? 1 : 0, 1 - Value( "Blend" ).X, 0, 0 );
				if ( Mentions( "Falloff" ) ) ownGlow = luminance.W;
				break;

			case Family.Foliage when Is( "Translucent" ):
				Values["ShapeB"] = new Vector4( 0, 0, 1, 2 );
				Values["ShapeC"] = Value( "TranslucentParam" );
				break;

			case Family.Foliage:
				// The game sways plants with values its stages set; how far and how fast here is chosen by eye.
				bool cloth = Is( "TransThin" ), tree = Mentions( "Tree" );
				Values["ShapeA"] = cloth ? Vector4.Zero : new Vector4( 1.5f, 1.6f, 0.02f, tree ? 0 : 1 );
				// How thin leaves are, for the sun to come through. These trees have it too, but their shaders don't look at it.
				float thin = cloth ? 1 : Is( "SpeedTree" ) || IsExactly( "Vegetation_Tree_d" ) ? 0 : Value( "TransParam" ).X;
				Values["ShapeB"] = new Vector4( tree ? 1 : 0, cloth ? 0 : 1, thin, cloth ? 1 : 0 );
				break;

			case Family.Flow: BuildFlow(); break;

			case Family.Standard:
				if ( Is( "VanishDark_dpnEaa" ) && Has( "Detail" ) ) Values["ShapeA"] = new Vector4( Value( "VanishParam" ).X, 0, 0, 0 );
				if ( Is( "VolcanicAsh" ) ) Values["ShapeB"] = Value( "VolcanicAshParam" );
				if ( Is( "VolcanicAsh" ) && !keep ) Values["ShapeC"] = new Vector4( 0, 1, 0, 0 );
				if ( Is( "tear_" ) ) Values["ShapeC"] = new Vector4( Value( "TeaWaveParamEx" ).W, 0, 0, 0 );
				// Its picture only glows while the thing builds up.
				if ( Is( "Generate_" ) ) Values["Ambient"] = Float4.Zero;
				if ( Is( "NearVanish" ) )
				{
					var clip = Value( "NearClip" );
					Values["Near"] = new Vector4( clip.X, NotZero( clip.Y ), clip.Z, Value( "FlipParam" ).X );
					Values["Diffuse"] = Float4.Zero;
					cutout = true;
				}
				if ( Is( "DecalModel_na" ) )
				{
					// Only bends the normals of the ground below, which can't be done from here: better nothing than a white patch.
					Values["Diffuse"] = Float4.Zero;
					translucent = true;
				}
				if ( Is( "BossCable" ) )
				{
					// Its v is the way along the cable in metres. Two glows run along it, each at its own speed.
					var tiling = Value( "TilingDistance" );
					var speed = Value( "UVscrollParam" );
					var wave = Value( "ChaosWaveParamEx" );
					float share = 1 / NotZero( tiling.X );
					foreach ( var field in Textures.Keys ) Values[field + "Turn"] = new Vector4( 1, 0, 0, share );
					Scrolls.Add( ("Normal", new Vector2( tiling.Z, tiling.W * share )) );
					Scrolls.Add( ("Glow", new Vector2( speed.X, speed.Y * share )) );
					Scrolls.Add( ("Glow2", new Vector2( speed.Z, speed.W * share )) );
					Values["Ambient"] = Values["Specular"] = Float4.One;
					Values["FalloffFactor"] = new Vector4( wave.W, wave.Z, 0, 0 );
					BuildWobble();
				}
				break;

			case Family.Slope:
				if ( !Reads( "ambient_color" ) ) Values["Ambient"] = Float4.One;
				var lean = Value( "DirectionParam", new Float4( 0, 1, 0, 0 ) );
				Values["ShapeA"] = new Vector4( He2Space.Direction( new System.Numerics.Vector3( lean.X, lean.Y, lean.Z ) ), 0 );
				Values["ShapeB"] = Value( "NormalBlendParam", new Float4( 1, 0, 0, 0 ) );
				if ( Is( "DirectionBlend_dpndpnn" ) ) Values["ShapeB"] = new Vector4( Values["ShapeB"].x, Values["ShapeB"].y, 1, 0 );
				break;

			case Family.Rainbow:
				Values["ShapeA"] = Value( "WPBRFactor" );
				Values["ShapeB"] = Value( "IridescenceOffset" );
				Values["ShapeC"] = Value( "FalloffAndLuminance" );
				Values["ShapeD"] = Value( "IridescenceMask" );
				if ( Is( "IridescenceStoneTone" ) ) Values["ShapeE"] = new Vector4( 1, 0, 0, 0 );
				break;

			case Family.Halo:
				Values["ShapeA"] = Value( "FalloffFactor2" );
				Values["ShapeB"] = new Vector4( Is( "SonicAura" ) ? 0 : Is( "SuperSonicShape" ) ? 1 : 2, 0, 0, 0 );
				Values["Diffuse"] = Value( "diffuse", Float4.One );
				break;

			case Family.Planet:
				var night = Value( "NightMask" );
				Values["ShapeA"] = Value( "FalloffParams" );
				Values["ShapeB"] = new Vector4( night.X, night.Y, Is( "Building" ) ? 1 : 0, keep ? 0 : 1 );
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

			case Family.Hologram:
				Values["Hologram"] = Value( "NoiseParam" );
				Values["ShapeA"] = new Vector4( Is( "cyber_outline" ) ? 1 : Is( "CyberHologram" ) ? 2 : 0, 0, 0, 0 );
				Values["ShapeB"] = Value( "Blend" );
				Values["Lift"] = new Vector4( 0, Value( "Offset" ).X, 0, 0 );
				cutout = true;
				break;

			case Family.Film: BuildFilm( luminance ); break;

			case Family.Stack when Is( "FlowLava" ):
				var run = Value( "FlowParam" );
				var tiles = Value( "ProjectionScale" );
				Values["ShapeA"] = new Vector4( run.X, NotZero( run.Y ), tiles.X, tiles.Y );
				Values["ShapeB"] = new Vector4( MathF.Max( Value( "VolumeTexNum" ).X, 1 ), 0, 0, 0 );
				break;

			case Family.Fuzz:
				bool cut = Is( "Plush_dpnna" );
				var sheen = Value( "SpecularMask_GrainShadowMask" );
				Values["ShapeA"] = Value( "TilingScale_GrainRange", new Float4( 1, 1, 0, 1 ) );
				Values["ShapeB"] = Value( "GrainParam" );
				Values["ShapeC"] = new Vector4( cut ? 1 : 0, sheen.X, sheen.Y, 0 );
				if ( cut && !translucent ) cutout = true;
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
			int ways = (Is( "SonicCyber01", "SonicCyber03" ) ? 1 : 0) + (Is( "SonicCyber02", "SonicCyber03", "SonicCyber04", "sage01" ) ? 2 : 0) + (Is( "SonicCyber02", "SonicCyber03" ) ? 4 : 0);
			Values["VanishBox"] = new Vector4( NotZero( fit.X ), NotZero( fit.Y ), NotZero( fit.Z ), ways );
			if ( (ways & 4) != 0 ) Values["Luminance"] = luminance with { Y = width.X };
			if ( Reads( "VanishColor" ) ) Values["VanishColor"] = Value( "VanishColor" ) with { W = 1 };
			cutout |= solid;
		}

		// Eyes, skin, fur, leaves and layered ground keep other data in the vertex colour; layers are blended by its alpha;
		// decals only use its alpha.
		bool decal = Is( "DecalModel" );
		bool painted = family is not (Family.Eye or Family.Skin or Family.Fur or Family.Foliage or Family.Slope or Family.Sky or Family.Kaleidoscope or Family.Glass or Family.Rainbow or Family.Impostor or Family.Hologram or Family.Fuzz or Family.Stack);
		bool opacityMap = Has( "AlphaMap" ) && !Dissolves && special != 4 && family is not (Family.Blend or Family.Rainbow or Family.Planet or Family.Glass or Family.Film or Family.Stack) && !Is( "NearVanish" );
		bool tints = painted && !raw && !(decal && !Is( "DecalModelWet" )), fades = painted && family != Family.Blend;
		// Some vertices hold other data than a colour, so theirs only counts where the game's shader looks at it.
		int paint = binding.Shader?.VertexColorParts ?? 15;
		if ( decal || !keep && !Is( "EffAdhoc" ) ) fades &= (paint & 8) != 0;
		if ( !keep && !Is( "EffAdhoc" ) ) tints &= (paint & 7) == 7 && !Is( "GenerateIrie" );
		if ( Is( "SonicCyber02" ) ) fades = true;
		// Ground can say with Ambient red how little of the vertex colour it takes.
		bool partly = tints && family is Family.Standard or Family.Blend && binding.FindParameter( "ambient_color" ) is { Components: 1 };

		Values["Switches"] = new Vector4( Has( "Prm" ) ? 1 : 0, !tints ? 0 : partly ? 2 : 1, fades ? 1 : 0, opacityMap ? 1 : 0 );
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
		bool fine = Is( "Detail_dpnn", "WhiteSpaceDetail", "ChrAlbedoFalloff_dpnn", "Dpower", "Mephiles" ) || IsCrystal || second;
		string layer = Is( "BlendDetail" ) ? binding.FindTexture( "normal1" ) is null ? "normal" : "normal1" : second ? "normal2" : fine ? null : "normal1";
		string detail = Is( "BlendDetail" ) ? "normal2" : fine ? "normal1" : null;
		if ( Is( "Detail_dpndpn" ) ) (layer, detail) = (null, "normal1");

		// Liquids keep their current where others keep ripples.
		bool current = family == Family.Water && !Is( "WaterRefraction" ) || Is( "Cloud" );
		string color = Is( "EmissionTone_E" ) && !OnlyGlows ? "emission" : "diffuse";

		float colorUv = Take( family == Family.Cube ? "Surroundings" : "Color", color );
		float prmUv = Take( "Prm", "specular" );
		float normalUv = Take( "Normal", "normal" );
		float glowUv = Take( "Glow", "emission" );
		Values["UvSetsA"] = new Vector4( colorUv, prmUv, normalUv, glowUv );
		float color2Uv = Take( "Color2", "diffuse1" );
		float prm2Uv = Take( "Prm2", "specular1" );
		float normal2Uv = Take( "Normal2", layer );
		float alphaUv = Take( "AlphaMap", "transparency" );
		Values["UvSetsB"] = new Vector4( color2Uv, prm2Uv, normal2Uv, alphaUv );
		float detailUv = current ? 0 : Take( "Detail", "reflection" );
		float flowUv = Take( "Flow", current ? "reflection" : "reflection1" );
		float normal3Uv = Take( "Normal3", detail );
		float glow2Uv = Take( "Glow2", family == Family.Stack ? "transparency1" : "emission1" );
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
		if ( OwnSlots.TryGetValue( shader, out var own ) )
			foreach ( var (other, name) in own )
				if ( other == field ) slot = name;
		if ( slot is null || binding.FindTexture( slot ) is not { } texture || string.IsNullOrEmpty( texture.PictureName ) ) return 0;
		Textures[field] = texture.PictureName;
		if ( !string.IsNullOrEmpty( texture.Source.Name ) ) TextureNames.Add( (texture.Source.Name, field) );
		return texture.UvSet + 4 * (int)texture.WrapU + 32 * (int)texture.WrapV;
	}

	/// <summary>Light on the silhouette. Returns how much of its own colour the surface gives off.</summary>
	float BuildRim( Float4 luminance )
	{
		if ( Is( "SuperSonic_", "ChrMouthFlipSuper" ) )
		{
			// A steady glow in the colours of one picture, and at the silhouette in those of another.
			Values["ShapeA"] = new Vector4( 0, 0, 1, 0 );
			Values["ShapeB"] = new Vector4( Value( "Blend" ).X, Has( "Detail" ) ? 0 : 1, 0, 0 );
			return 0;
		}
		bool painted = Is( "Dpower" );
		Values["ShapeA"] = new Vector4( painted ? 1 : 0, Is( "FalloffEmissionTone" ) ? 1 : 0, 0, 0 );
		if ( Is( "DpowerVanish" ) )
		{
			// This shader keeps its two strengths in other values.
			Values["Luminance"] = new Vector4( Value( "ChaosWaveParamEx" ).Y, luminance.Y, 0, 0 );
			return Value( "VanishUVParam" ).W;
		}
		if ( Is( "EnmEmissionTone", "VanishDarkFalloff" ) ) return Value( "Luminance2" ).W;
		if ( Is( "Mephiles", "FalloffEmissionTone", "ChrFalloffVanishCyber" ) || !Reads( "Luminance" ) ) return 0;
		return luminance.W;
	}

	/// <summary>Layers of a surface that don't simply grow with the vertex alpha.</summary>
	void BuildBlend()
	{
		if ( Is( "Giant" ) ) Values["ShapeA"] = new Vector4( 1, 0, 0, 0 );
		else if ( Is( "BlendDetail_dndnd" ) )
		{
			Values["ShapeA"] = new Vector4( 2, 0, 0, 0 );
			Values["ShapeB"] = Value( "PBRFactor2" );
		}
		else if ( Is( "DistanceBlend" ) )
		{
			var tiling = Value( "DetailFactor" );
			Values["ShapeA"] = new Vector4( 3, tiling.X, tiling.Y, 0 );
			Values["ShapeB"] = Value( "DistanceBlend" );
		}
	}

	/// <summary>A film of colour over a surface: which normals it is looked up by, what it adds to and what else glows.</summary>
	void BuildFilm( Float4 luminance )
	{
		bool gate = Is( "GenerateIrie" ), sage = Is( "sage01" ), road = Is( "FlyerRoad" ), enemy = Is( "EnmEmissionTone" );
		var shape = Value( gate || Is( "Iridescence" ) ? "FalloffAndParallax" : "FalloffAndLuminance" );
		// First normal (0 the smooth one, 1 the second map as it is, 2 the second map), whether it colours, whether the surface
		// turns shinier under it, what it is multiplied by (1 vertex colour, 2 Emissive, 3 Ambient where it glows), how bright.
		var (normal, colors, shines, tint, glow) = shader switch
		{
			_ when gate => (2, 1, 1, 1, shape.W),
			_ when Is( "Iridescence" ) => (2, 1, 1, 2, luminance.X),
			_ when enemy => (1, 0, 0, 0, Value( "Luminance2" ).X),
			_ when road => (0, 1, 0, 3, shape.Y),
			_ when Is( "VanishDark" ) => (0, 1, 0, 0, shape.Y),
			_ => (1, 0, 0, 3, shape.Y * luminance.X),
		};
		Values["ShapeA"] = new Vector4( normal, colors, shines, tint );
		Values["ShapeB"] = Value( "IridescenceOffset" );
		Values["ShapeC"] = new Vector4( enemy ? 0 : MathF.Max( shape.X, 0.001f ), glow, sage ? luminance.Z * luminance.X : 0, gate ? Value( "GenerateClip" ).Z : 0 );
		if ( normal == 2 ) Values["ShapeE"] = new Vector4( shape.Y, shape.Z, 0, 0 );
		if ( sage )
		{
			var run = Value( "IridescenceScroll" );
			Values["ShapeE"] = new Vector4( 0, 0, run.X, run.Y );
		}
		if ( gate )
		{
			Values["ShapeD"] = new Vector4( 0, 0, 2, 0 );
			Values["Ambient"] = Values["Luminance"] = Float4.One;
		}
		if ( road )
		{
			// The road builds up along a picture of its length, and shines where another one lets it.
			var built = Value( "VanishParam" );
			float strength = Value( "ambient" ).X;
			Values["ShapeD"] = new Vector4( built.X, built.Y, 1, 0 );
			Values["Ambient"] = new Vector4( strength, strength, strength, 0 );
		}
	}

	void BuildFlow()
	{
		var ripple = Value( "Offset" );
		if ( Is( "Indirect_dpnd" ) )
		{
			Values["ShapeA"] = new Vector4( ripple.X, ripple.Y, 0, 0 );
			Values["ShapeB"] = new Vector4( 3, 0, 0, 0 );
			return;
		}
		if ( Is( "Cloud_nfe" ) )
		{
			Values["ShapeB"] = new Vector4( 4, 0, 0, 0 );
			Values["ShapeC"] = Value( "FalloffParams" );
			return;
		}
		if ( Is( "Cloud" ) )
		{
			var flow = Value( "FlowParam", new Float4( 1, 1, 0, 0 ) );
			float strength = flow.X > 0 ? flow.X : 1;
			bool mist = Is( "CloudMist" ) && !keep;
			Values["ShapeA"] = new Vector4( 0, 0, keep ? strength : -strength, flow.Y > 0 ? flow.Y : 1 );
			Values["ShapeB"] = new Vector4( mist ? 2 : 1, flow.Z, flow.W > 0.5f ? 0.25f : 0, 0 );
			if ( mist )
			{
				var relief = Value( "ParallaxOcclusion" );
				Values["ShapeC"] = new Vector4( relief.X > 0 ? relief.X : 0.05f, relief.Y > 0 ? relief.Y : 1.6f, relief.Z > 0 ? relief.Z : 1, relief.W );
				Values["ShapeD"] = Value( "SkyShParam" );
			}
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
		else if ( IsCrystal )
		{
			var wave = Value( "ChaosWaveParamEx" );
			Values["Bending"] = new Vector4( wave.Y, 1, wave.Z, wave.W );
			if ( Is( "ChaosShadow" ) ) Values["ShapeA"] = new Vector4( 1, 0, 0, 0 );
			if ( !keep ) BuildWobble();
		}
		else Values["Bending"] = new Vector4( Value( "Refraction" ).X, 0, 0, 0 );
	}

	/// <summary>Waves that run over the body, in and out.</summary>
	void BuildWobble()
	{
		var rings = Value( "ChaosWaveParamY" );
		var spiral = Value( "ChaosWaveParamZX" );
		Values["ShapeC"] = new Vector4( 0, Value( "ChaosWaveParamEx" ).X, Is( "BossCable" ) ? 2 : 1, 0 );
		Values["ShapeD"] = rings with { X = NotZero( rings.X ) };
		Values["ShapeE"] = spiral with { X = NotZero( spiral.X ) };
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
		if ( Is( "FlowWaterWP" ) && keep )
		{
			var tiling = Value( "RiverWaterParam", Float4.One );
			var flow = Value( "RiverFlowParam", Float4.One );
			Values["ShapeA"] = new Vector4( tiling.X, 0, flow.X, flow.Y );
			Values["Bending"] = new Vector4( 0.3f, 3, 0, 0 );
			return true;
		}
		if ( Is( "FlowWaterWP", "FlowWaterLite" ) )
		{
			bool far = Is( "FlowWaterLiteFar" );
			var flow = Value( "RiverFlowParam" );
			var wave = Value( "RiverWaveParam" );
			Values["ShapeA"] = Value( "RiverWaterParam" );
			Values["ShapeB"] = new Vector4( flow.X, flow.Y, wave.W, flow.W );
			Values["ShapeE"] = new Vector4( wave.X, wave.Y, wave.Z, flow.Z );
			Values["ShapeC"] = Value( "CausticsProjection" );
			Values["ShapeD"] = Value( "CausticsLighting" );
			Values["Bending"] = new Vector4( 0, far ? 6 : Is( "FlowWaterWP" ) ? 7 : 5, 0, 0 );
			return !far;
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
		if ( !Has( "Normal3" ) || Is( "DistanceBlend" ) ) return;
		var factor = Value( "DetailFactor", new Float4( 1, 0, 0, 0 ) );
		Values["DetailFactor"] = shader switch
		{
			_ when Is( "DpowerVanish", "Mephiles", "DirectionBlend_dpndpnn" ) || IsCrystal => new Vector4( 1, 1e6f, 1, Is( "Dpower" ) ? 1 : 0 ),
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
		if ( Is( "VanishDark_dpnEEar" ) ) Values["SecondGlow"] = new Vector4( 1, luminance.X, 0, 0 );
		else if ( Is( "VanishDark_dpnEE" ) ) Values["SecondGlow"] = new Vector4( 1, Value( "Luminance2" ).X, 0, 0 );
		else if ( Is( "EnmEmissionTone" ) ) Values["SecondGlow"] = new Vector4( 2, Value( "Luminance2" ).X, 0, 0 );
		else if ( Is( "Mephiles" ) ) Values["SecondGlow"] = new Vector4( 3, luminance.Y, 1, 0 );
		else if ( Is( "BossCable" ) ) Values["SecondGlow"] = new Vector4( 4, luminance.Y, 0, 0 );
		else if ( Is( "sage02" ) ) Values["SecondGlow"] = new Vector4( 4, Value( "Luminance2" ).X, 0, 0 );
	}
}
