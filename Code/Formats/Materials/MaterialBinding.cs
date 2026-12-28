namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>The mesh-group slot a mesh is drawn from (set by the model, not the material).</summary>
public enum MeshRenderSlot
{
	Opaque,
	Transparent,
	PunchThrough,
	/// <summary>A named special slot (none in SxSG).</summary>
	Special,
}

/// <summary>A material texture matched to a shader texture.</summary>
public sealed class TextureBinding
{
	/// <summary>The shader texture name (type + occurrence): diffuse, diffuse1, specular, normal, normal1, emission,
	/// transparency, reflection, reflection1...</summary>
	public string SlotName { get; internal set; }
	public string Type { get; internal set; }
	public int Occurrence { get; internal set; }

	/// <summary>Picture to load (<c>&lt;PictureName&gt;.dds</c>).</summary>
	public string PictureName { get; internal set; }

	/// <summary>Vertex UV set to sample with (the material texture's texcoordIndex). GI textures always use UV1.</summary>
	public int UvSet { get; internal set; }
	public TextureWrapMode WrapU { get; internal set; }
	public TextureWrapMode WrapV { get; internal set; }

	/// <summary>The material's texture entry.</summary>
	public MaterialTexture Source { get; internal set; }

	/// <summary>The PS texture it binds to; null for unbound extras (and when the shader is unknown).</summary>
	public ShaderTexture ShaderTexture { get; internal set; }

	/// <summary>True if the pixel shader samples this slot name.</summary>
	public bool IsBound { get; internal set; }

	public override string ToString() => $"{SlotName}={PictureName}@uv{UvSet}{(IsBound ? "" : " (unbound)")}";
}

/// <summary>A shader constant with the value the material provides for it.</summary>
public sealed class ParameterBinding
{
	public ShaderConstant Constant { get; internal set; }

	/// <summary>Constant name (<c>Luminance</c>, or <c>ambient_color</c> for cbMaterialAnimation).</summary>
	public string Name => Constant.Name;

	/// <summary>The material parameter feeding it: the same name for cbMaterialImmutable; diffuse / ambient / specular
	/// / emissive for the cbMaterialAnimation colours; null for alpha_threshold (from the threshold byte).</summary>
	public string Source { get; internal set; }

	/// <summary>The material's value (first value of the float4); zero when <see cref="FromMaterial"/> is false.
	/// For alpha_threshold: (byte / 255, 0, 0, 0) [U].</summary>
	public Vector4 Value { get; internal set; }

	/// <summary>False when the material lacks the parameter (the engine then leaves the constant at zero [U]).</summary>
	public bool FromMaterial { get; internal set; }

	/// <summary>Components the shader reads (bit 0 = x), 0 if not scanned.</summary>
	public byte Components => Constant.Components;

	public override string ToString() => $"{Name}={Value}{(FromMaterial ? "" : " (missing)")} .{Constant.ComponentText}";
}

/// <summary>
/// Render state of a material on a mesh, by material.md's rules: transparent slot = translucent (alpha blended);
/// blendMode 1 = additive; punch-through slot = alpha test at 0.5 (the engine's global <c>g_alphathreshold.x</c>; the
/// material byte only matters for 15 grass/glass shaders, which may blend it in); noBackFaceCulling = two-sided.
/// </summary>
public sealed class MaterialRenderState
{
	public MeshRenderSlot Slot { get; internal set; }

	/// <summary>Alpha blended (transparent slot).</summary>
	public bool Translucent { get; internal set; }

	/// <summary>Additive blending (blendMode 1).</summary>
	public bool Additive { get; internal set; }

	/// <summary>blendMode 2 (multiply per the HE1 enum, unverified; 3 files).</summary>
	public bool Multiply { get; internal set; }

	/// <summary>Alpha tested (punch-through slot): discard where alpha &lt; <see cref="AlphaTestReference"/>.</summary>
	public bool AlphaTest { get; internal set; }

	/// <summary>0.5: the engine's global cutoff. The game also applies a 16x16 ordered dither to surviving alpha.</summary>
	public float AlphaTestReference { get; internal set; }

	/// <summary>The material's own threshold byte / 255 (0.502 for the usual 128).</summary>
	public float MaterialAlphaThreshold { get; internal set; }

	/// <summary>Draw both faces (noBackFaceCulling = 1).</summary>
	public bool TwoSided { get; internal set; }

	/// <summary>SCA TrnsPrio: transparent sort priority (signed; 0 = default).</summary>
	public int SortPriority { get; internal set; }

	/// <summary>SCA TrnsType = 1: billboard (wiki, unverified).</summary>
	public bool Billboard { get; internal set; }

	public override string ToString() =>
		$"{Slot}{(Translucent ? " translucent" : "")}{(Additive ? " additive" : "")}{(Multiply ? " multiply" : "")}{(AlphaTest ? $" alphatest {AlphaTestReference}" : "")}{(TwoSided ? " two-sided" : "")}";
}

/// <summary>
/// A material bound to its shader (material.md 1, 3.1, 5): every material texture gets the shader texture name
/// type + occurrence (<c>diffuse</c>, <c>diffuse1</c>, ... counted in file order); it is bound if the pixel shader
/// declares that name, otherwise it is an extra the engine ignores (e.g. <c>transparency</c> on ChrAlbedoFalloff_dpn).
/// Each texture is sampled with vertex UV set = its texcoordIndex. PS material textures with no material texture are
/// listed as missing (use neutral defaults: white albedo, PRM (0.5, 0.8, 0, 1), flat normal). Parameters list every
/// constant the shader reads with the material's value.
/// </summary>
public sealed class MaterialBinding
{
	public MaterialFile Material { get; private set; }

	/// <summary>The shader, or null when the game has no data for it (then every texture counts as bound).</summary>
	public ShaderInfo Shader { get; private set; }

	/// <summary>Bound textures, in material order.</summary>
	public IReadOnlyList<TextureBinding> Textures { get; private set; }

	/// <summary>Material textures the shader never samples.</summary>
	public IReadOnlyList<TextureBinding> Unbound { get; private set; }

	/// <summary>Material-kind PS textures no material texture feeds.</summary>
	public IReadOnlyList<ShaderTexture> Missing { get; private set; }

	/// <summary>cbMaterialImmutable parameters the shader reads, then the cbMaterialAnimation fields it reads.</summary>
	public IReadOnlyList<ParameterBinding> Parameters { get; private set; }

	/// <summary>Two bound textures share a shader-list interpolant slot but ask for different UV sets (the engine can
	/// feed only one; 5 sample cases: InstancedGrind_dpnEa, TimeEater_dnn). The port rule samples each with its own set.</summary>
	public bool UvSlotConflict { get; private set; }

	public TextureBinding FindTexture( string slotName )
	{
		foreach ( var t in Textures ) if ( t.SlotName == slotName ) return t;
		return null;
	}

	public ParameterBinding FindParameter( string name )
	{
		foreach ( var p in Parameters ) if ( p.Name == name ) return p;
		return null;
	}

	public static MaterialBinding Bind( MaterialFile material, ShaderInfo shader )
	{
		var bound = new List<TextureBinding>();
		var unbound = new List<TextureBinding>();
		var slotUv = new Dictionary<int, int>();
		bool conflict = false;
		var provided = new HashSet<string>( StringComparer.Ordinal );
		foreach ( var t in material.Textures )
		{
			var shaderTexture = shader?.FindTexture( t.SlotName );
			bool isBound = shader == null || shaderTexture != null && shaderTexture.Kind == ShaderTextureKind.Material;
			var binding = new TextureBinding
			{
				SlotName = t.SlotName,
				Type = t.Type,
				Occurrence = t.Occurrence,
				PictureName = t.PictureName,
				UvSet = t.TexcoordIndex,
				WrapU = t.WrapU,
				WrapV = t.WrapV,
				Source = t,
				ShaderTexture = isBound ? shaderTexture : null,
				IsBound = isBound,
			};
			(isBound ? bound : unbound).Add( binding );
			if ( !isBound ) continue;
			provided.Add( t.SlotName );
			if ( shaderTexture != null && shaderTexture.Routing == UvRouting.Interpolant )
			{
				if ( slotUv.TryGetValue( shaderTexture.InterpolantSlot, out int uv ) && uv != t.TexcoordIndex ) conflict = true;
				slotUv.TryAdd( shaderTexture.InterpolantSlot, t.TexcoordIndex );
			}
		}

		var missing = new List<ShaderTexture>();
		var parameters = new List<ParameterBinding>();
		if ( shader != null )
		{
			foreach ( var st in shader.Textures )
				if ( st.Kind == ShaderTextureKind.Material && !provided.Contains( st.Name ) ) missing.Add( st );
			foreach ( var c in shader.Parameters )
			{
				if ( !c.IsUsed ) continue;
				var p = material.FindFloat( c.Name );
				parameters.Add( new ParameterBinding { Constant = c, Source = c.Name, Value = p?.Value ?? default, FromMaterial = p != null } );
			}
			foreach ( var c in shader.AnimationParameters )
			{
				if ( !c.IsUsed ) continue;
				string source = AnimationSource( c.Name );
				if ( source == null )
				{
					bool isThreshold = c.Name == "alpha_threshold";
					parameters.Add( new ParameterBinding
					{
						Constant = c,
						Value = isThreshold ? new Vector4( material.AlphaThreshold / 255f, 0, 0, 0 ) : default,
						FromMaterial = isThreshold,
					} );
					continue;
				}
				var p = material.FindFloat( source );
				parameters.Add( new ParameterBinding { Constant = c, Source = source, Value = p?.Value ?? default, FromMaterial = p != null } );
			}
		}

		return new MaterialBinding
		{
			Material = material,
			Shader = shader,
			Textures = bound,
			Unbound = unbound,
			Missing = missing,
			Parameters = parameters,
			UvSlotConflict = conflict,
		};
	}

	/// <summary>The material parameter behind a cbMaterialAnimation field (verified through .mat-anim values for the
	/// four colours), or null.</summary>
	public static string AnimationSource( string field ) => field switch
	{
		"diffuse_color" => "diffuse",
		"ambient_color" => "ambient",
		"specular_color" => "specular",
		"emissive_color" => "emissive",
		_ => null,
	};

	/// <summary>Render state for a mesh drawn from <paramref name="slot"/> with this material.</summary>
	public MaterialRenderState RenderState( MeshRenderSlot slot ) => RenderStateOf( Material, slot );

	public static MaterialRenderState RenderStateOf( MaterialFile material, MeshRenderSlot slot ) => new()
	{
		Slot = slot,
		Translucent = slot == MeshRenderSlot.Transparent,
		Additive = material.BlendMode == MaterialBlendMode.Additive,
		Multiply = material.BlendMode == MaterialBlendMode.Multiply,
		AlphaTest = slot == MeshRenderSlot.PunchThrough,
		AlphaTestReference = 0.5f,
		MaterialAlphaThreshold = material.AlphaThreshold / 255f,
		TwoSided = material.IsDoubleSided,
		SortPriority = material.SortPriority,
		Billboard = material.TransparencyType == 1,
	};

	/// <summary>Maps a mesh slot name as stored in models (<c>opaque</c>, <c>transparent</c>, <c>punchthrough</c>, or a
	/// special name) to <see cref="MeshRenderSlot"/>.</summary>
	public static MeshRenderSlot SlotFromName( string name ) => name?.ToLowerInvariant() switch
	{
		"opaque" or "opaq" => MeshRenderSlot.Opaque,
		"transparent" or "trans" => MeshRenderSlot.Transparent,
		"punchthrough" or "punch" or "punch-through" => MeshRenderSlot.PunchThrough,
		_ => MeshRenderSlot.Special,
	};
}
