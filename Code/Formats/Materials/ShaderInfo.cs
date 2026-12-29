namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;

/// <summary>What a shader texture is fed with.</summary>
public enum ShaderTextureKind
{
	/// <summary>A material texture (bound by the type + occurrence name of a material texture).</summary>
	Material,
	/// <summary>An engine texture (<c>s_*</c>: IBL, shadow maps, SH light field, exposure...).</summary>
	Engine,
	/// <summary>The GI atlas (<c>gi_texture</c>, <c>gi_shadow_texture</c>), always sampled with vertex UV1.</summary>
	GlobalIllumination,
}

/// <summary>How the pixel shader gets a texture's UVs. Whatever the route, a port samples a material texture with
/// vertex UV set = its <see cref="MaterialTexture.TexcoordIndex"/> : both engine mechanisms do that.</summary>
public enum UvRouting
{
	/// <summary>Not from a UV interpolant the material picks: computed (matcap, projection) or effect-driven.</summary>
	None,
	/// <summary>A fixed interpolant named by the .shader-list slot; the engine routes the material's UV set into it.</summary>
	Interpolant,
	/// <summary>The PS selects the UV set itself through the one-hot <c>TexcoordIndex_&lt;texture&gt;</c> constant.</summary>
	TexcoordIndexConstant,
}

/// <summary>A texture a shader's pixel shader declares (union over all variants).</summary>
public sealed class ShaderTexture
{
	/// <summary>Name without the Needle suffix, e.g. <c>diffuse1</c>: the name material textures bind to.</summary>
	public string Name { get; internal set; }

	/// <summary>The resource name as compiled (<c>diffuse1_NedSmpignorenametexture</c>).</summary>
	public string ResourceName { get; internal set; }

	/// <summary>Tex2D, TexCube, Tex3D, Tex2DArray, ...</summary>
	public string ResourceType { get; internal set; }

	/// <summary>Register t# in the first variant that declares it.</summary>
	public int Register { get; internal set; }

	/// <summary>The sampler named <c>&lt;Name&gt;_sampler</c> if the shader declares one, else null.</summary>
	public string Sampler { get; internal set; }
	public ShaderTextureKind Kind { get; internal set; }

	/// <summary>How many variants declare (sample) it.</summary>
	public int VariantCount { get; internal set; }

	/// <summary>The .shader-list slot for this name (0 TEXCOORD0.xy, 1 TEXCOORD1.xy, 2 TEXCOORD1.zw), or -1.</summary>
	public int InterpolantSlot { get; internal set; } = -1;

	/// <summary><c>TexcoordIndex_&lt;Name&gt;</c> is read by some variant: the PS picks the UV set per texture.</summary>
	public bool UsesTexcoordIndexConstant { get; internal set; }

	/// <summary><c>TexcoordMtx_&lt;Name&gt;</c> is read by some variant: a 2x2 + offset UV transform (uv-anim / SRT):
	/// u' = u*M0.x + v*M0.z + M1.x, v' = u*M0.y + v*M0.w + M1.y; identity M0 = (1,0,0,1), M1 = (0,0).</summary>
	public bool UsesUvTransform { get; internal set; }

	public UvRouting Routing => UsesTexcoordIndexConstant ? UvRouting.TexcoordIndexConstant : InterpolantSlot >= 0 ? UvRouting.Interpolant : UvRouting.None;
	public string Interpolant => ShaderList.InterpolantOfSlot( InterpolantSlot );
	public override string ToString() => $"{Name} t{Register} {Routing}{(InterpolantSlot >= 0 ? ":" + InterpolantSlot : "")}";
}

/// <summary>
/// A constant a shader's pixel or vertex shader declares, with the compiler's "used" flags and the components the
/// programs actually read (from the token stream; bit 0 = x ... bit 3 = w, relative to the constant's start).
/// </summary>
public sealed class ShaderConstant
{
	/// <summary>Constant buffer: <c>cbMaterialImmutable</c> (material parameters by name), <c>cbMaterialAnimation</c>
	/// (standard colours), or another non-engine buffer (<c>cbWhiteSpace</c>, <c>cbImpostor</c>, <c>cbEmitter</c>...).</summary>
	public string Buffer { get; internal set; }
	public string Name { get; internal set; }
	public int Offset { get; internal set; }
	public int Size { get; internal set; }

	/// <summary>Declared (in the RDEF) by some pixel / vertex shader variant, used or not.</summary>
	public bool InPixelShader { get; internal set; }
	public bool InVertexShader { get; internal set; }

	/// <summary>RDEF "used" flag in any pixel / vertex shader variant.</summary>
	public bool PixelUsed { get; internal set; }
	public bool VertexUsed { get; internal set; }

	/// <summary>Components read in any pixel / vertex shader variant (0 when not read or not scanned).</summary>
	public byte PixelComponents { get; internal set; }
	public byte VertexComponents { get; internal set; }

	/// <summary>Some read indexes the constant dynamically (array access), so components are a lower bound.</summary>
	public bool DynamicIndex { get; internal set; }

	/// <summary>The RDEF default value, if stored.</summary>
	public float[] DefaultValue { get; internal set; }

	/// <summary>For <c>TexcoordIndex_x</c> / <c>TexcoordMtx_x</c>: the texture name x; else null.</summary>
	public string Texture { get; internal set; }

	public bool IsUsed => PixelUsed || VertexUsed;
	public byte Components => (byte)(PixelComponents | VertexComponents);
	public string ComponentText => DxbcConstantReads.MaskText( Components );
	public override string ToString() => $"{Buffer}.{Name}{(IsUsed ? "." + ComponentText : " (unused)")}";
}

/// <summary>
/// Everything the glue needs to know about one material shader, gathered from NeedleShader.pac: the PS textures
/// (binding names, registers, samplers, UV routing), the material parameters the PS and VS read (by name, with
/// components), the standard colours read from <c>cbMaterialAnimation</c>, the .shader-list (UV slots, vertex shader,
/// custom transform) and the variant switches. Aggregated over every variant, so a texture or parameter listed here
/// is used by at least one variant. Engine buffers (<see cref="IsEngineBuffer"/>) are left out.
/// </summary>
public sealed class ShaderInfo
{
	public string Name { get; internal set; }

	/// <summary>The .shader-list, or null if the game has none for this shader.</summary>
	public ShaderList List { get; internal set; }
	public bool HasPixelShader { get; internal set; }

	/// <summary>The vertex shader: the list's <c>VertexShader</c> entry, else a .vso of the same name (assumed to be
	/// the custom transform), else null = the default <c>common_vs</c> compiled into the executable.</summary>
	public string VertexShaderName { get; internal set; }

	/// <summary>True if <see cref="VertexShaderName"/> came from the shader list.</summary>
	public bool VertexShaderFromList { get; internal set; }
	public bool VertexShaderFound { get; internal set; }
	public bool CustomTransform { get; internal set; }

	public IReadOnlyList<string> Features { get; internal set; }
	public IReadOnlyList<int> Permutations { get; internal set; }
	public int VariantCount { get; internal set; }

	/// <summary>The deferred variant (permutation[1 &lt;&lt; enable_deferred_rendering]) or variant 0 when the shader has
	/// no such feature: the one to disassemble when studying a material's look.</summary>
	public int MainVariant { get; internal set; }

	/// <summary>Every texture any PS variant declares, in first-seen order (variant order, then register order).</summary>
	public IReadOnlyList<ShaderTexture> Textures { get; internal set; }

	/// <summary>Sampler names in first-seen order.</summary>
	public IReadOnlyList<string> Samplers { get; internal set; }

	/// <summary><c>cbMaterialImmutable</c> constants except TexcoordIndex_/TexcoordMtx_, in declaration order:
	/// material float parameters map onto these by name.</summary>
	public IReadOnlyList<ShaderConstant> Parameters { get; internal set; }

	/// <summary><c>TexcoordIndex_&lt;tex&gt;</c> / <c>TexcoordMtx_&lt;tex&gt;</c> constants.</summary>
	public IReadOnlyList<ShaderConstant> TexcoordConstants { get; internal set; }

	/// <summary><c>cbMaterialAnimation</c>: diffuse_color, ambient_color, specular_color, emissive_color (the material's
	/// diffuse / ambient / specular / emissive parameters, animated by .mat-anim) and alpha_threshold.</summary>
	public IReadOnlyList<ShaderConstant> AnimationParameters { get; internal set; }

	/// <summary>Constants of other non-engine buffers (cbWhiteSpace.WhiteSpaceParam, cbImpostor.Impostor, cbEmitter.*...).</summary>
	public IReadOnlyList<ShaderConstant> OtherConstants { get; internal set; }

	/// <summary>Every non-engine constant above in first-seen order (pixel variants first, then vertex variants).</summary>
	public IReadOnlyList<ShaderConstant> Constants { get; internal set; }

	/// <summary>Parts of the vertex colour some pixel shader variant reads (bit 0 = red ... bit 3 = alpha).</summary>
	public int VertexColorParts { get; internal set; }

	/// <summary>True if components were scanned from the token streams.</summary>
	public bool ComponentsScanned { get; internal set; }

	/// <summary>Variants whose token stream could not be scanned (0 in SxSG).</summary>
	public int ScanFailures { get; internal set; }

	/// <summary>Constants (all buffers, engine included, every variant) where the RDEF used flag and the scanned reads
	/// disagree: a self-check of the token decoder, 0 when it is right.</summary>
	public int ScanMismatches { get; internal set; }

	public IEnumerable<ShaderTexture> MaterialTextures
	{
		get { foreach ( var t in Textures ) if ( t.Kind == ShaderTextureKind.Material ) yield return t; }
	}

	public ShaderTexture FindTexture( string name )
	{
		foreach ( var t in Textures ) if ( t.Name == name ) return t;
		return null;
	}

	/// <summary>A <c>cbMaterialImmutable</c> parameter by name, or null.</summary>
	public ShaderConstant FindParameter( string name )
	{
		foreach ( var c in Parameters ) if ( c.Name == name ) return c;
		return null;
	}

	public ShaderConstant FindAnimationParameter( string name )
	{
		foreach ( var c in AnimationParameters ) if ( c.Name == name ) return c;
		return null;
	}

	/// <summary>True if a PS or VS variant reads the material parameter <paramref name="name"/>.</summary>
	public bool ReadsParameter( string name ) => FindParameter( name )?.IsUsed == true;

	public override string ToString() => $"{Name} ({VariantCount} variants, {Textures.Count} textures, {Parameters.Count} parameters)";

	/// <summary>Buffers bound by the engine for every draw (camera, lights, per-draw transforms), not by the material.</summary>
	public static bool IsEngineBuffer( string name ) => name switch
	{
		"cbWorld" or "cbMaterialDynamic" or "cb_shlightfield_probes" or "cb_local_light_context_data" or "s_LocalLightIndexData" or "cb_instancing" => true,
		_ => false,
	};

	public static ShaderTextureKind KindOfTexture( string name ) =>
		name.StartsWith( "s_", StringComparison.Ordinal ) ? ShaderTextureKind.Engine :
		name == "gi_texture" || name == "gi_shadow_texture" ? ShaderTextureKind.GlobalIllumination : ShaderTextureKind.Material;

	/// <summary>
	/// Aggregates one shader. <paramref name="pixel"/> and <paramref name="vertex"/> may be null.
	/// <paramref name="scanComponents"/> decodes every variant's token stream to find the components read.
	/// </summary>
	public static ShaderInfo Build( string name, ShaderList list, NeedleShader pixel, NeedleShader vertex, string vertexName,
		bool vertexFromList, bool scanComponents )
	{
		var info = new ShaderInfo
		{
			Name = name,
			List = list,
			HasPixelShader = pixel != null,
			VertexShaderName = vertexName,
			VertexShaderFromList = vertexFromList,
			VertexShaderFound = vertex != null,
			CustomTransform = list?.CustomTransform ?? false,
			ComponentsScanned = scanComponents,
		};

		var textures = new List<ShaderTexture>();
		var textureByName = new Dictionary<string, ShaderTexture>( StringComparer.Ordinal );
		var samplers = new List<string>();
		var samplerSet = new HashSet<string>( StringComparer.Ordinal );
		var constants = new List<ShaderConstant>();
		var constantByKey = new Dictionary<string, ShaderConstant>( StringComparer.Ordinal );
		var features = new List<string>();

		if ( pixel != null )
		{
			foreach ( var f in pixel.Features ) features.Add( f.Name );
			info.Permutations = pixel.Permutations;
			info.VariantCount = pixel.Variants.Count;
			int deferred = pixel.FeatureIndex( "enable_deferred_rendering" );
			info.MainVariant = deferred >= 0 ? pixel.Permutations[1 << deferred] : 0;
			foreach ( var variant in pixel.Variants )
			{
				var globals = variant.ReadGlobals();
				foreach ( var t in globals.Textures )
				{
					string shortName = t.ShortName;
					if ( !textureByName.TryGetValue( shortName, out var texture ) )
					{
						texture = new ShaderTexture
						{
							Name = shortName,
							ResourceName = t.Name,
							ResourceType = t.ResourceTypeName,
							Register = t.Register,
							Kind = KindOfTexture( shortName ),
						};
						textureByName[shortName] = texture;
						textures.Add( texture );
					}
					texture.VariantCount++;
				}
				foreach ( var s in globals.Samplers )
					if ( samplerSet.Add( s.Name ) ) samplers.Add( s.Name );
				Collect( info, variant, true, scanComponents, constants, constantByKey );
			}
		}
		else
		{
			info.Permutations = Array.Empty<int>();
			info.MainVariant = -1;
		}
		if ( vertex != null )
			foreach ( var variant in vertex.Variants )
				Collect( info, variant, false, scanComponents, constants, constantByKey );

		foreach ( var t in textures )
		{
			if ( samplerSet.Contains( t.Name + "_sampler" ) ) t.Sampler = t.Name + "_sampler";
			var input = list?.FindInput( t.Name );
			if ( input != null ) t.InterpolantSlot = input.Slot;
		}

		var parameters = new List<ShaderConstant>();
		var texcoords = new List<ShaderConstant>();
		var animation = new List<ShaderConstant>();
		var other = new List<ShaderConstant>();
		foreach ( var c in constants )
		{
			if ( c.Buffer == "cbMaterialImmutable" )
			{
				string texture = c.Name.StartsWith( "TexcoordIndex_", StringComparison.Ordinal ) ? c.Name["TexcoordIndex_".Length..] :
					c.Name.StartsWith( "TexcoordMtx_", StringComparison.Ordinal ) ? c.Name["TexcoordMtx_".Length..] : null;
				if ( texture == null )
				{
					parameters.Add( c );
					continue;
				}
				c.Texture = texture;
				texcoords.Add( c );
				if ( textureByName.TryGetValue( texture, out var t ) && c.PixelUsed )
				{
					if ( c.Name.StartsWith( "TexcoordIndex_", StringComparison.Ordinal ) ) t.UsesTexcoordIndexConstant = true;
					else t.UsesUvTransform = true;
				}
			}
			else if ( c.Buffer == "cbMaterialAnimation" ) animation.Add( c );
			else other.Add( c );
		}

		info.Features = features;
		info.Textures = textures;
		info.Samplers = samplers;
		info.Parameters = parameters;
		info.TexcoordConstants = texcoords;
		info.AnimationParameters = animation;
		info.OtherConstants = other;
		info.Constants = constants;
		return info;
	}

	/// <summary>Adds one variant's reflected constants (non-engine buffers) and checks the scan against the used flags.</summary>
	static void Collect( ShaderInfo info, NeedleShaderVariant variant, bool isPixel, bool scan, List<ShaderConstant> constants,
		Dictionary<string, ShaderConstant> byKey )
	{
		var dxbc = variant.ReadDxbc();
		if ( isPixel && dxbc.ReadSignature( "ISGN" ) is { } inputs )
			foreach ( var input in inputs )
				if ( input.SemanticName == "COLOR" && input.SemanticIndex == 0 ) info.VertexColorParts |= input.ReadWriteMask;
		var rdef = dxbc.ReadReflection();
		if ( rdef == null ) return;
		DxbcConstantReads reads = null;
		if ( scan )
		{
			try { reads = dxbc.ScanConstantReads(); }
			catch ( InvalidDataException ) { info.ScanFailures++; }
		}

		foreach ( var cb in rdef.ConstantBuffers )
		{
			bool engine = IsEngineBuffer( cb.Name );
			int[] lanes = null;
			bool[] dynamic = null;
			if ( reads != null && cb.BindPoint >= 0 ) lanes = VariableLanes( reads, cb, out dynamic );
			for ( int i = 0; i < cb.Variables.Count; i++ )
			{
				var v = cb.Variables[i];
				int read = lanes?[i] ?? 0;
				if ( reads != null && cb.BindPoint >= 0 && v.IsUsed != (read != 0) ) info.ScanMismatches++;
				if ( engine ) continue;

				string key = cb.Name + "\0" + v.Name;
				if ( !byKey.TryGetValue( key, out var c ) )
				{
					c = new ShaderConstant { Buffer = cb.Name, Name = v.Name, Offset = v.Offset, Size = v.Size, DefaultValue = v.DefaultValue };
					byKey[key] = c;
					constants.Add( c );
				}
				if ( isPixel )
				{
					c.InPixelShader = true;
					c.PixelUsed |= v.IsUsed;
					c.PixelComponents |= (byte)read;
				}
				else
				{
					c.InVertexShader = true;
					c.VertexUsed |= v.IsUsed;
					c.VertexComponents |= (byte)read;
				}
				if ( lanes != null && dynamic[i] ) c.DynamicIndex = true;
			}
		}
	}

	/// <summary>Per variable of <paramref name="cb"/>: the components read (relative to the variable's start, folded
	/// onto 4 lanes) and whether a dynamically indexed read lands in it.</summary>
	static int[] VariableLanes( DxbcConstantReads reads, DxbcConstantBuffer cb, out bool[] dynamic )
	{
		var lanes = new int[cb.Variables.Count];
		dynamic = new bool[cb.Variables.Count];
		foreach ( var r in reads.Reads )
		{
			if ( r.Buffer != cb.BindPoint ) continue;
			for ( int c = 0; c < 4; c++ )
			{
				if ( (r.Mask & (1 << c)) == 0 ) continue;
				int address = r.Element * 16 + c * 4;
				for ( int i = 0; i < cb.Variables.Count; i++ )
				{
					var v = cb.Variables[i];
					if ( address < v.Offset || address >= v.Offset + Math.Max( v.Size, 4 ) ) continue;
					lanes[i] |= 1 << (((address - v.Offset) / 4) & 3);
					if ( r.Relative ) dynamic[i] = true;
					break;
				}
			}
		}
		return lanes;
	}
}

/// <summary>
/// Loads <see cref="ShaderInfo"/> for material shaders from the game's archives (<c>&lt;name&gt;.shader-list</c>,
/// <c>&lt;name&gt;.pso</c> and the vertex shader's <c>.vso</c>, preferring archives whose key starts with
/// NeedleShader) and caches the results. Thread-safe: each shader is built once, by whoever asks first, while the others
/// wait for it (a stage asks for all its materials at once). A shader that can't be read is read once and throws the same
/// for every material. <see cref="Clear"/> drops the cache (call on shutdown / hotload).
/// </summary>
public sealed class ShaderCatalog
{
	readonly PacLibrary library;
	readonly bool scanComponents;
	readonly object gate = new();
	readonly Dictionary<string, Lazy<ShaderInfo>> cache = new( StringComparer.OrdinalIgnoreCase );

	/// <param name="library">The game's archives.</param>
	/// <param name="scanComponents">Decode every variant's token stream to find the components read (slower; about
	/// 10x the reflection-only cost). Without it, <see cref="ShaderConstant.Components"/> stays 0 but the used flags are exact.</param>
	public ShaderCatalog( PacLibrary library, bool scanComponents = true )
	{
		this.library = library;
		this.scanComponents = scanComponents;
	}

	/// <summary>The shader's info, or null if the game has neither a .pso nor a .shader-list for it. Parse errors throw.</summary>
	public ShaderInfo Get( string shaderName )
	{
		if ( string.IsNullOrEmpty( shaderName ) ) return null;
		Lazy<ShaderInfo> info;
		lock ( gate )
			if ( !cache.TryGetValue( shaderName, out info ) ) cache[shaderName] = info = new Lazy<ShaderInfo>( () => Build( shaderName ) );
		return info.Value;
	}

	public void Clear()
	{
		lock ( gate ) cache.Clear();
	}

	ShaderInfo Build( string name )
	{
		var listEntry = Find( name + ".shader-list" );
		var pixelEntry = Find( name + ".pso" );
		if ( listEntry == null && pixelEntry == null ) return null;
		var list = listEntry != null ? ShaderList.Read( listEntry.Read() ) : null;
		var pixel = pixelEntry != null ? NeedleShader.Read( pixelEntry.Read() ) : null;

		string vertexName = list?.VertexShader;
		bool fromList = vertexName != null;
		var vertexEntry = vertexName != null ? Find( vertexName + ".vso" ) : Find( name + ".vso" );
		if ( vertexName == null && vertexEntry != null ) vertexName = name;
		var vertex = vertexEntry != null ? NeedleShader.Read( vertexEntry.Read() ) : null;
		return ShaderInfo.Build( name, list, pixel, vertex, vertexName, fromList, scanComponents );
	}

	/// <summary>
	/// A shader file by name, preferring NeedleShader* archives. Sonic Frontiers has two: the second holds everything of the
	/// first, some of it newer.
	/// </summary>
	public PacEntry Find( string fileName )
	{
		var all = library.FindAll( fileName );
		PacEntry best = null;
		foreach ( var e in all )
			if ( e.Archive.Key.StartsWith( "NeedleShader", StringComparison.OrdinalIgnoreCase ) && (best == null || string.CompareOrdinal( e.Archive.Key, best.Archive.Key ) > 0) ) best = e;
		return best ?? (all.Count > 0 ? all[0] : null);
	}
}
