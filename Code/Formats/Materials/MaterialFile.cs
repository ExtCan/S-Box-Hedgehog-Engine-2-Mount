namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// Texture address mode of a material texture (<c>wrapU</c> / <c>wrapV</c> bytes). SxSG uses 0, 1 and 2 (repeat on
/// 14,687 of 14,928 textures, mirror 139+8, clamp 92+2); 3 and 4 are named after SharpNeedle / he2model.py (unverified).
/// </summary>
public enum TextureWrapMode : byte
{
	Repeat = 0,
	Mirror = 1,
	Clamp = 2,
	MirrorOnce = 3,
	Border = 4,
}

/// <summary>
/// Material blend mode byte. 0 normal (4,443 SxSG files), 1 additive (37), 2 (3 files; multiply per the HE1 enum,
/// unverified), 3 subtract (HE1 enum, unused). Values outside the enum are kept as their number.
/// </summary>
public enum MaterialBlendMode : byte
{
	Normal = 0,
	Additive = 1,
	Multiply = 2,
	Subtract = 3,
}

/// <summary>
/// A Hedgehog Engine 2 material (<c>.material</c>), as SONIC X SHADOW GENERATIONS, Frontiers and Forces store it:
/// a classic sample-chunk v2 Mirage resource (big-endian, offsets relative to 0x10; see <see cref="MirageResource"/>)
/// whose node tree is <c>Material(1) &gt; [SCAParam &gt; leaves] ; Contexts(data version)</c>. All 4,483 SxSG
/// materials are data version 3. <c>ptr</c> = BE u32 origin-relative offset; root struct (v3, 0x24 bytes):
/// <code>
/// +0x00 ptr shaderName      e.g. "Common_dpn" (selects &lt;name&gt;.pso and &lt;name&gt;.shader-list in NeedleShader.pac)
/// +0x04 ptr subShaderName   always equal to shaderName in SxSG
/// +0x08 ptr textureNames    -> ptr[textureCount] -> char*  "&lt;material&gt;-NNNN" (the names .uv-anim tracks target)
/// +0x0C ptr textures        -> ptr[textureCount] -> Texture
/// +0x10 u8  alphaThreshold  128 in 4,469 files (112, 0, 255 otherwise)
/// +0x11 u8  noBackFaceCulling (1 = double-sided)
/// +0x12 u8  blendMode       0 normal, 1 additive, 2 multiply [U]
/// +0x13 u8  reserved        always 0
/// +0x14 u8  floatParamCount   +0x15 u8 intParamCount (always 0)   +0x16 u8 boolParamCount   +0x17 u8 textureCount
/// +0x18 ptr floatParams     -> ptr[] -> Param (values float4[count])
/// +0x1C ptr intParams       -> ptr[] -> Param (values int4[count])
/// +0x20 ptr boolParams      -> ptr[] -> Param (values u32[count], 0/1)
/// Param   (0x0C): u8 flag (2 float, 0 bool), u8 reserved, u8 valueCount (1), u8 reserved, ptr name, ptr values
/// Texture (0x0C): ptr pictureName (&lt;name&gt;.dds), u8 texcoordIndex (vertex UV set), u8 wrapU, u8 wrapV, u8 reserved,
///                 ptr type ("diffuse", "specular", "normal", "emission", "transparency", "reflection", ...)
/// </code>
/// Data versions 1 and 2 (HE1-era) name an external texset instead (+0x08 ptr texsetName; v2 adds +0x0C ptr
/// textureNames and has no texture array); that branch follows he2model.py and is untested (no SxSG, Frontiers or
/// Forces file uses it). SCA parameters are the leaves of <c>Material/SCAParam</c> (8-character name, u32 value).
/// Values are returned exactly as stored; parameters holding positions or planes (e.g. <c>ClippingPlane</c>,
/// <c>MirrorPlane</c>, <c>DirectionParam</c>) are in HE2 space (Y-up, metres).
/// </summary>
public sealed class MaterialFile
{
	/// <summary>Size of the version-3 root struct.</summary>
	public const int RootSize = 0x24;

	/// <summary>Name given by the caller (normally the file name without <c>.material</c>), or null.</summary>
	public string Name { get; }

	/// <summary>The parsed resource: node tree, raw bytes and offset table, for anything not surfaced here.</summary>
	public MirageResource Resource { get; }

	/// <summary>Material data version (the <c>Contexts</c> node value): 3 for every SxSG file.</summary>
	public uint DataVersion { get; }

	public string ShaderName { get; }
	public string SubShaderName { get; }

	/// <summary>Versions 1 and 2 only: the external texset name. Null in version 3.</summary>
	public string TexsetName { get; }

	/// <summary>Alpha threshold byte (128 = 0.5 in 99.7% of files). Read only by 15 grass/glass shaders, through
	/// <c>cbMaterialAnimation.alpha_threshold</c> (presumably byte / 255, unverified).</summary>
	public byte AlphaThreshold { get; }

	/// <summary>No-backface-culling byte as stored (0 or 1).</summary>
	public byte NoBackFaceCulling { get; }

	/// <summary>Blend mode byte as stored.</summary>
	public byte BlendModeValue { get; }

	/// <summary>The byte at +0x13 (always 0 in SxSG).</summary>
	public byte Reserved13 { get; }

	public IReadOnlyList<MaterialTexture> Textures { get; }
	public IReadOnlyList<MaterialFloatParameter> FloatParameters { get; }
	public IReadOnlyList<MaterialIntParameter> IntParameters { get; }
	public IReadOnlyList<MaterialBoolParameter> BoolParameters { get; }

	/// <summary>Leaves of the <c>Material/SCAParam</c> node, in file order (empty when the node is absent).</summary>
	public IReadOnlyList<MaterialScaParameter> ScaParameters { get; }

	public bool IsDoubleSided => NoBackFaceCulling != 0;
	public MaterialBlendMode BlendMode => (MaterialBlendMode)BlendModeValue;

	MaterialFile( string name, MirageResource resource, uint version, string shader, string subShader, string texset,
		byte alpha, byte culling, byte blend, byte reserved, List<MaterialTexture> textures, List<MaterialFloatParameter> floats,
		List<MaterialIntParameter> ints, List<MaterialBoolParameter> bools, List<MaterialScaParameter> sca )
	{
		Name = name;
		Resource = resource;
		DataVersion = version;
		ShaderName = shader;
		SubShaderName = subShader;
		TexsetName = texset;
		AlphaThreshold = alpha;
		NoBackFaceCulling = culling;
		BlendModeValue = blend;
		Reserved13 = reserved;
		Textures = textures;
		FloatParameters = floats;
		IntParameters = ints;
		BoolParameters = bools;
		ScaParameters = sca;
	}

	/// <summary>The first float parameter with this name (ordinal, case-sensitive like the shader constants), or null.</summary>
	public MaterialFloatParameter FindFloat( string name )
	{
		foreach ( var p in FloatParameters ) if ( p.Name == name ) return p;
		return null;
	}

	public MaterialBoolParameter FindBool( string name )
	{
		foreach ( var p in BoolParameters ) if ( p.Name == name ) return p;
		return null;
	}

	public MaterialIntParameter FindInt( string name )
	{
		foreach ( var p in IntParameters ) if ( p.Name == name ) return p;
		return null;
	}

	/// <summary>The first value of a float4 parameter, or <paramref name="fallback"/> if the material lacks it.</summary>
	public Vector4 GetFloat4( string name, Vector4 fallback = default )
	{
		var p = FindFloat( name );
		return p != null && p.Values.Length > 0 ? p.Values[0] : fallback;
	}

	public bool TryGetFloat4( string name, out Vector4 value )
	{
		var p = FindFloat( name );
		value = p != null && p.Values.Length > 0 ? p.Values[0] : default;
		return p != null && p.Values.Length > 0;
	}

	public bool GetBool( string name, bool fallback = false )
	{
		var p = FindBool( name );
		return p != null && p.Values.Length > 0 ? p.Values[0] != 0 : fallback;
	}

	/// <summary>An SCA leaf by name (<c>VatVolum</c>, <c>MaxAniso</c>, <c>TrnsPrio</c>, ...), or null.</summary>
	public MaterialScaParameter FindSca( string name )
	{
		foreach ( var p in ScaParameters ) if ( p.Name == name ) return p;
		return null;
	}

	/// <summary><c>TrnsPrio</c>: signed transparent sort priority (-100..10 in SxSG); 0 when absent.</summary>
	public int SortPriority => FindSca( "TrnsPrio" )?.SignedValue ?? 0;

	/// <summary><c>MipBias</c>: float bits in the u32 (-10..0.5 in SxSG); 0 when absent.</summary>
	public float MipBias => FindSca( "MipBias" )?.FloatValue ?? 0f;

	/// <summary><c>MaxAniso</c> (1 or 2 in SxSG); 0 when absent.</summary>
	public int MaxAnisotropy => FindSca( "MaxAniso" )?.SignedValue ?? 0;

	/// <summary><c>TrnsType</c>: 1 = billboard per the wiki (4 files), 2 unknown (1 file); 0 when absent.</summary>
	public int TransparencyType => FindSca( "TrnsType" )?.SignedValue ?? 0;

	/// <summary><c>VatVolum</c> = 1: affected by a VAT volume (129 files).</summary>
	public bool VatVolume => (FindSca( "VatVolum" )?.Value ?? 0) != 0;

	/// <summary>Reads a whole <c>.material</c> file.</summary>
	public static MaterialFile Read( byte[] data, string name = null ) => Read( MirageResource.Read( data ), name );

	/// <summary>Reads a material from an already parsed resource.</summary>
	public static MaterialFile Read( MirageResource resource, string name = null ) => new Parser( resource, null ).Parse( name );

	/// <summary>
	/// Reads a material and checks that the layout accounts for the whole data block: every non-zero byte between the
	/// root struct and the offset table belongs to a parsed structure, and the pointers followed are exactly the
	/// offset table's entries. Used by the corpus scan; normal loads use <see cref="Read(byte[], string)"/>.
	/// </summary>
	public static MaterialFile ReadChecked( byte[] data, string name, out MaterialLayoutCheck check )
	{
		var resource = MirageResource.Read( data );
		var tracker = new LayoutTracker();
		var material = new Parser( resource, tracker ).Parse( name );
		check = tracker.Finish( resource );
		return material;
	}

	public override string ToString() => $"{Name ?? "material"} ({ShaderName}, {Textures.Count} textures, {FloatParameters.Count} floats)";

	sealed class Parser
	{
		readonly MirageResource res;
		readonly BigEndianReader r;
		readonly LayoutTracker tracker;
		readonly int start, end;

		public Parser( MirageResource resource, LayoutTracker tracker )
		{
			res = resource;
			r = resource.Reader();
			this.tracker = tracker;
			start = resource.Start;
			end = resource.Start + resource.Length;
		}

		public MaterialFile Parse( string name )
		{
			if ( res.Kind != MirageKind.SampleChunk )
				throw new InvalidDataException( "material is not a sample-chunk v2 resource" );
			uint version = res.Version;
			if ( version < 1 || version > 3 ) throw new NotSupportedException( $"material data version {version} is not supported" );
			int o = res.DataStart;
			Need( o, RootSize, "root struct" );
			tracker?.Cover( o, RootSize );

			string shader = String( o );
			string subShader = String( o + 4 );
			string texset = null;
			int textureNames = -1, textures = -1;
			if ( version >= 3 )
			{
				textureNames = Pointer( o + 8 );
				textures = Pointer( o + 12 );
			}
			else
			{
				texset = String( o + 8 );
				if ( version == 2 ) textureNames = Pointer( o + 12 );
			}

			byte alpha = r.U8( o + 0x10 ), culling = r.U8( o + 0x11 ), blend = r.U8( o + 0x12 ), reserved = r.U8( o + 0x13 );
			int floatCount = r.U8( o + 0x14 ), intCount = r.U8( o + 0x15 ), boolCount = r.U8( o + 0x16 ), textureCount = r.U8( o + 0x17 );

			var floats = new List<MaterialFloatParameter>( floatCount );
			var ints = new List<MaterialIntParameter>( intCount );
			var bools = new List<MaterialBoolParameter>( boolCount );
			ReadParameters( o + 0x18, floatCount, "float", ( p, values, count ) =>
			{
				var result = new MaterialFloatParameter { Values = new Vector4[count] };
				Need( values, count * 16, "float values" );
				tracker?.Cover( values, count * 16 );
				for ( int i = 0; i < count; i++ ) result.Values[i] = r.Vec4( values + i * 16 );
				floats.Add( result );
				return result;
			} );
			ReadParameters( o + 0x1C, intCount, "int", ( p, values, count ) =>
			{
				var result = new MaterialIntParameter { Values = new int[count * 4] };
				Need( values, count * 16, "int values" );
				tracker?.Cover( values, count * 16 );
				for ( int i = 0; i < count * 4; i++ ) result.Values[i] = r.I32( values + i * 4 );
				ints.Add( result );
				return result;
			} );
			ReadParameters( o + 0x20, boolCount, "bool", ( p, values, count ) =>
			{
				var result = new MaterialBoolParameter { Values = new uint[count] };
				Need( values, count * 4, "bool values" );
				tracker?.Cover( values, count * 4 );
				for ( int i = 0; i < count; i++ ) result.Values[i] = r.U32( values + i * 4 );
				bools.Add( result );
				return result;
			} );

			var list = new List<MaterialTexture>( textureCount );
			var occurrences = new Dictionary<string, int>( StringComparer.Ordinal );
			for ( int i = 0; i < textureCount; i++ )
			{
				var texture = new MaterialTexture { Index = i };
				if ( textureNames >= 0 )
				{
					Need( textureNames + i * 4, 4, "texture name array" );
					tracker?.Cover( textureNames + i * 4, 4 );
					texture.Name = String( textureNames + i * 4 );
				}
				if ( textures >= 0 )
				{
					Need( textures + i * 4, 4, "texture array" );
					tracker?.Cover( textures + i * 4, 4 );
					int t = Pointer( textures + i * 4 );
					if ( t < 0 ) throw new InvalidDataException( $"material texture {i} pointer is null" );
					Need( t, 12, "texture" );
					tracker?.Cover( t, 12 );
					texture.PictureName = String( t );
					texture.TexcoordIndex = r.U8( t + 4 );
					texture.WrapUValue = r.U8( t + 5 );
					texture.WrapVValue = r.U8( t + 6 );
					texture.Reserved7 = r.U8( t + 7 );
					texture.Type = String( t + 8 );
				}
				string type = texture.Type ?? "";
				occurrences.TryGetValue( type, out int n );
				occurrences[type] = n + 1;
				texture.Occurrence = n;
				texture.SlotName = n == 0 ? type : type + n.ToString( System.Globalization.CultureInfo.InvariantCulture );
				list.Add( texture );
			}

			var sca = new List<MaterialScaParameter>();
			var scaNode = res.FindNode( "SCAParam" );
			if ( scaNode != null )
				foreach ( var leaf in scaNode.Children )
					sca.Add( new MaterialScaParameter { Name = leaf.Name, Value = leaf.Value, Node = leaf } );

			return new MaterialFile( name, res, version, shader, subShader, texset, alpha, culling, blend, reserved, list,
				floats, ints, bools, sca );
		}

		void ReadParameters<T>( int field, int count, string kind, Func<int, int, int, T> make ) where T : MaterialParameter
		{
			if ( count == 0 ) return;
			int array = Pointer( field );
			if ( array < 0 ) throw new InvalidDataException( $"material has {count} {kind} parameters but a null array" );
			Need( array, count * 4, $"{kind} parameter array" );
			tracker?.Cover( array, count * 4 );
			for ( int i = 0; i < count; i++ )
			{
				int p = Pointer( array + i * 4 );
				if ( p < 0 ) throw new InvalidDataException( $"material {kind} parameter {i} pointer is null" );
				Need( p, 12, $"{kind} parameter" );
				tracker?.Cover( p, 12 );
				int valueCount = r.U8( p + 2 );
				int values = Pointer( p + 8 );
				if ( values < 0 && valueCount > 0 ) throw new InvalidDataException( $"material {kind} parameter {i} has null values" );
				var parameter = make( p, values, valueCount );
				parameter.Flag = r.U8( p );
				parameter.Reserved1 = r.U8( p + 1 );
				parameter.Reserved3 = r.U8( p + 3 );
				parameter.Name = String( p + 4 );
			}
		}

		/// <summary>An offset field's absolute target, -1 for null; throws if it points outside the resource.</summary>
		int Pointer( int field )
		{
			int target = r.Offset( field );
			if ( target < 0 ) return -1;
			if ( target < start || target >= end )
				throw new InvalidDataException( $"material pointer at 0x{field - res.Origin:X} targets 0x{target - res.Origin:X}, outside the resource" );
			tracker?.Pointer( field );
			return target;
		}

		string String( int field )
		{
			int at = Pointer( field );
			if ( at < 0 ) return null;
			int nul = Array.IndexOf( r.Data, (byte)0, at, end - at );
			if ( nul < 0 ) throw new InvalidDataException( $"material string at 0x{at - res.Origin:X} is not terminated" );
			tracker?.Cover( at, nul + 1 - at );
			return r.CString( at );
		}

		void Need( int at, int size, string what )
		{
			if ( at < start || size < 0 || at + (long)size > end )
				throw new InvalidDataException( $"material {what} at 0x{at - res.Origin:X} (+{size}) is outside the resource" );
		}
	}

	/// <summary>Records the bytes and pointer fields a parse touched (for <see cref="ReadChecked"/>).</summary>
	sealed class LayoutTracker
	{
		readonly List<int> ranges = new();
		readonly HashSet<int> pointers = new();

		public void Cover( int at, int length )
		{
			ranges.Add( at );
			ranges.Add( length );
		}

		public void Pointer( int field ) => pointers.Add( field );

		public MaterialLayoutCheck Finish( MirageResource res )
		{
			// The data block runs from the root struct to the offset table (sample chunk header +0x08).
			int tablePos = res.Start + (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian( res.Data.AsSpan( res.Start + 8, 4 ) );
			int dataEnd = tablePos > res.DataStart && tablePos <= res.Start + res.Length ? tablePos : res.Start + res.Length;
			var covered = new bool[Math.Max( 0, dataEnd - res.DataStart )];
			for ( int i = 0; i < ranges.Count; i += 2 )
				for ( int k = Math.Max( ranges[i], res.DataStart ); k < Math.Min( ranges[i] + ranges[i + 1], dataEnd ); k++ )
					covered[k - res.DataStart] = true;
			var check = new MaterialLayoutCheck { DataBytes = covered.Length };
			for ( int k = 0; k < covered.Length; k++ )
			{
				if ( covered[k] ) continue;
				check.UnparsedBytes++;
				if ( res.Data[res.DataStart + k] != 0 ) check.UnparsedNonZeroBytes++;
			}
			int tableEnd = tablePos + res.OffsetFields.Count * 4;
			for ( int k = tableEnd; k < res.Start + res.Length; k++ )
				if ( res.Data[k] != 0 ) check.TrailingNonZeroBytes++;
			var listed = new HashSet<int>( res.OffsetFields );
			foreach ( int field in listed ) if ( !pointers.Contains( field ) ) check.UnvisitedOffsetFields++;
			foreach ( int field in pointers ) if ( !listed.Contains( field ) ) check.UnlistedPointerFields++;
			return check;
		}
	}
}

/// <summary>Result of <see cref="MaterialFile.ReadChecked"/>: all counts are 0 when the layout is fully understood.</summary>
public sealed class MaterialLayoutCheck
{
	/// <summary>Bytes from the root struct to the offset table.</summary>
	public int DataBytes { get; internal set; }

	/// <summary>Data bytes no parsed structure covers (alignment padding, normally zero bytes).</summary>
	public int UnparsedBytes { get; internal set; }

	/// <summary>Uncovered data bytes that are not zero: content the reader would silently drop.</summary>
	public int UnparsedNonZeroBytes { get; internal set; }

	/// <summary>Non-zero bytes after the offset table.</summary>
	public int TrailingNonZeroBytes { get; internal set; }

	/// <summary>Offset-table entries the parse never followed.</summary>
	public int UnvisitedOffsetFields { get; internal set; }

	/// <summary>Non-null pointer fields the parse followed that the offset table does not list.</summary>
	public int UnlistedPointerFields { get; internal set; }

	public bool IsClean => UnparsedNonZeroBytes == 0 && TrailingNonZeroBytes == 0 && UnvisitedOffsetFields == 0 && UnlistedPointerFields == 0;
}

/// <summary>
/// One texture entry of a material. <see cref="SlotName"/> is the name the pixel shader declares for it: the type plus
/// an occurrence suffix counted in file order (<c>diffuse</c>, <c>diffuse1</c>, <c>normal</c>, <c>normal1</c>...).
/// Sample it with vertex UV set <see cref="TexcoordIndex"/>.
/// </summary>
public sealed class MaterialTexture
{
	/// <summary>Position in the material's texture list.</summary>
	public int Index { get; internal set; }

	/// <summary>Texture name, <c>&lt;material&gt;-NNNN</c> (what .uv-anim tracks name); null in data version 1.</summary>
	public string Name { get; internal set; }

	/// <summary>Picture to load: <c>&lt;PictureName&gt;.dds</c> in the same archive or a parent. Null in versions 1-2.</summary>
	public string PictureName { get; internal set; }

	/// <summary>Texture type string: diffuse, specular, normal, emission, transparency, reflection (also "gloss" once and "" twice).</summary>
	public string Type { get; internal set; }

	/// <summary>Vertex UV set (TEXCOORD index, 0..3) the texture is sampled with.</summary>
	public byte TexcoordIndex { get; internal set; }

	public byte WrapUValue { get; internal set; }
	public byte WrapVValue { get; internal set; }

	/// <summary>The texture struct's byte at +7 (always 0 in SxSG).</summary>
	public byte Reserved7 { get; internal set; }

	/// <summary>How many earlier textures of this material have the same type.</summary>
	public int Occurrence { get; internal set; }

	/// <summary>Shader texture name by the type + occurrence rule.</summary>
	public string SlotName { get; internal set; }

	public TextureWrapMode WrapU => (TextureWrapMode)WrapUValue;
	public TextureWrapMode WrapV => (TextureWrapMode)WrapVValue;

	public override string ToString() => $"{SlotName}={PictureName}@uv{TexcoordIndex}";
}

/// <summary>Common fields of a material parameter record (0x0C bytes: flag, reserved, value count, reserved, name, values).</summary>
public abstract class MaterialParameter
{
	public string Name { get; internal set; }

	/// <summary>Byte +0: 2 for float parameters, 0 for bool parameters (every SxSG file).</summary>
	public byte Flag { get; internal set; }

	/// <summary>Byte +1 (always 0).</summary>
	public byte Reserved1 { get; internal set; }

	/// <summary>Byte +3 (always 0).</summary>
	public byte Reserved3 { get; internal set; }

	public abstract int ValueCount { get; }
}

/// <summary>A float4 parameter. Names map 1:1 onto the shader's <c>cbMaterialImmutable</c> constants (Luminance,
/// FalloffFactor...); the six standard ones (diffuse, ambient, specular, emissive, power_gloss_level,
/// opacity_reflection_refraction_spectype) feed <c>cbMaterialAnimation</c>.</summary>
public sealed class MaterialFloatParameter : MaterialParameter
{
	public Vector4[] Values { get; internal set; }
	public override int ValueCount => Values.Length;
	public Vector4 Value => Values.Length > 0 ? Values[0] : default;
	public override string ToString() => $"{Name}={Value}";
}

/// <summary>An int4 parameter (none in SxSG). <see cref="Values"/> holds 4 ints per value.</summary>
public sealed class MaterialIntParameter : MaterialParameter
{
	public int[] Values { get; internal set; }
	public override int ValueCount => Values.Length / 4;
	public override string ToString() => $"{Name}=[{string.Join( ",", Values )}]";
}

/// <summary>A bool parameter (u32 0/1 per value): <c>enable_multi_tangent_space</c>, <c>enable_max_bone_influences_8</c>.</summary>
public sealed class MaterialBoolParameter : MaterialParameter
{
	public uint[] Values { get; internal set; }
	public override int ValueCount => Values.Length;
	public bool Value => Values.Length > 0 && Values[0] != 0;
	public override string ToString() => $"{Name}={Value}";
}

/// <summary>
/// A <c>Material/SCAParam</c> leaf: 8-character name and a u32. Known: VatVolum (VAT volume), MaxAniso (1/2), TrnsPrio
/// (signed sort priority), UsePrior (1), MipBias (float bits), TrnsType (1 billboard [U]), VertSnap (1).
/// </summary>
public sealed class MaterialScaParameter
{
	public string Name { get; internal set; }
	public uint Value { get; internal set; }

	/// <summary>The leaf node (position, size, flags) for raw access.</summary>
	public MirageNode Node { get; internal set; }

	public int SignedValue => (int)Value;
	public float FloatValue => BitConverter.UInt32BitsToSingle( Value );
	public override string ToString() => $"{Name}={Value}";
}
