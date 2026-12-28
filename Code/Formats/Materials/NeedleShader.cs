namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// A Needle shader (<c>.pso</c> pixel, <c>.vso</c> vertex, <c>.cso</c> compute; NeedleShader.pac). Every variant is a
/// complete D3D11 shader; the feature bitmask picks one through the permutation table.
/// <code>
/// "HHNEEDLE" u32 BE size (bytes after this field) char[] buildPath (NUL, padded to 4)
/// "HNSHV002" u32 BE size (bytes after this field) char[] unknown (always "", padded to 4)
/// big-endian from here:
/// s32 featureCount; { s32 unknown, char[] name (padded to 4) }[featureCount]
/// s32 permutation[1 &lt;&lt; featureCount]       feature bitmask (bit i = feature i on) -> variant index
/// s32 variantCount; Variant[variantCount]
/// Variant: s32 size (from this field), s32 codeLength, DXBC[codeLength] (padded to 4),
///          s32 signatureLength, input-signature DXBC (padded to 4), Globals
/// Globals: s32 size (from this field), then lists { s32 type, s32 listSize (from this field), entries }:
///          3 texture / 9 UAV { s32 resourceType, s32 register, name } ; 4 sampler { s32 unknown, s32 register, name }
///          5 cbuffer { s32 unknown, s32 size, s32 register, name }
///          6 / 7 / 8 cb bool / int / float { s32 unknown, s32 buffer register, s32 offset, s32 size, name }
///          (names NUL-terminated, padded to 4)
/// </code>
/// Texture names carry the suffix <c>_NedSmpignorenametexture</c>; samplers are <c>&lt;texture&gt;_sampler</c>.
/// Reading is cheap: variants are located but their globals and DXBC are only decoded on request.
/// </summary>
public sealed class NeedleShader
{
	/// <summary>Suffix the Needle compiler appends to texture resource names.</summary>
	public const string TextureSuffix = "_NedSmpignorenametexture";

	public byte[] Data { get; }
	public string BuildPath { get; }

	/// <summary>The HHNEEDLE / HNSHV002 size fields (BE; bytes after the field).</summary>
	public uint NeedleSize { get; }
	public uint ShaderSize { get; }

	/// <summary>The string after HNSHV002 (always empty in SxSG).</summary>
	public string Unknown { get; }
	public IReadOnlyList<NeedleShaderFeature> Features { get; }

	/// <summary>Feature bitmask -> variant index; 1 &lt;&lt; Features.Count entries.</summary>
	public IReadOnlyList<int> Permutations { get; }
	public IReadOnlyList<NeedleShaderVariant> Variants { get; }

	NeedleShader( byte[] data, string buildPath, uint needleSize, uint shaderSize, string unknown,
		List<NeedleShaderFeature> features, int[] permutations, List<NeedleShaderVariant> variants )
	{
		Data = data;
		BuildPath = buildPath;
		NeedleSize = needleSize;
		ShaderSize = shaderSize;
		Unknown = unknown;
		Features = features;
		Permutations = permutations;
		Variants = variants;
	}

	public static bool IsNeedleShader( byte[] data ) =>
		data.Length >= 16 && Encoding.ASCII.GetString( data, 0, 8 ) == "HHNEEDLE";

	/// <summary>Index of a feature by name, or -1.</summary>
	public int FeatureIndex( string name )
	{
		for ( int i = 0; i < Features.Count; i++ ) if ( Features[i].Name == name ) return i;
		return -1;
	}

	/// <summary>The variant used when exactly the named features are on (unknown names are ignored).</summary>
	public int VariantIndex( params string[] enabledFeatures )
	{
		int mask = 0;
		foreach ( var name in enabledFeatures )
		{
			int i = FeatureIndex( name );
			if ( i >= 0 ) mask |= 1 << i;
		}
		return mask < Permutations.Count ? Permutations[mask] : -1;
	}

	public static NeedleShader Read( byte[] data )
	{
		if ( !IsNeedleShader( data ) ) throw new InvalidDataException( "not a Needle shader (no HHNEEDLE)" );
		int p = 8;
		uint needleSize = U32( data, p );
		p = String( data, p + 4, out string buildPath );
		if ( p + 12 > data.Length || Encoding.ASCII.GetString( data, p, 8 ) != "HNSHV002" )
			throw new InvalidDataException( "Needle shader has no HNSHV002 block" );
		uint shaderSize = U32( data, p + 8 );
		p = String( data, p + 12, out string unknown );

		int featureCount = I32( data, ref p );
		if ( featureCount < 0 || featureCount > 20 ) throw new InvalidDataException( $"Needle shader feature count {featureCount} is invalid" );
		var features = new List<NeedleShaderFeature>( featureCount );
		for ( int i = 0; i < featureCount; i++ )
		{
			int unknownValue = I32( data, ref p );
			p = String( data, p, out string name );
			features.Add( new NeedleShaderFeature { Index = i, Unknown = unknownValue, Name = name } );
		}
		var permutations = new int[1 << featureCount];
		for ( int i = 0; i < permutations.Length; i++ ) permutations[i] = I32( data, ref p );

		int variantCount = I32( data, ref p );
		if ( variantCount < 0 || variantCount > 1 << 16 ) throw new InvalidDataException( $"Needle shader variant count {variantCount} is invalid" );
		var variants = new List<NeedleShaderVariant>( variantCount );
		for ( int i = 0; i < variantCount; i++ )
		{
			int start = p;
			int size = I32( data, ref p );
			int codeLength = I32( data, ref p );
			Need( data, p, codeLength, "variant code" );
			int code = p;
			p = Align( p + codeLength );
			int signatureLength = I32( data, ref p );
			Need( data, p, signatureLength, "variant signature" );
			int signature = p;
			p = Align( p + signatureLength );
			int globals = p;
			int globalsSize = I32( data, ref p );
			Need( data, globals, globalsSize, "variant globals" );
			p = globals + globalsSize;
			if ( size != 0 )
			{
				Need( data, start, size, "variant" );
				p = start + size;
			}
			variants.Add( new NeedleShaderVariant( data, i, start, size, code, codeLength, signature, signatureLength, globals, globalsSize ) );
		}
		foreach ( int v in permutations )
			if ( v < 0 || v >= variantCount ) throw new InvalidDataException( $"Needle shader permutation points at variant {v} of {variantCount}" );
		return new NeedleShader( data, buildPath, needleSize, shaderSize, unknown, features, permutations, variants );
	}

	static uint U32( byte[] d, int at )
	{
		if ( at + 4 > d.Length ) throw new InvalidDataException( "Needle shader is truncated" );
		return BinaryPrimitives.ReadUInt32BigEndian( d.AsSpan( at, 4 ) );
	}

	internal static int I32( byte[] d, ref int p )
	{
		int v = (int)U32( d, p );
		p += 4;
		return v;
	}

	internal static int Align( int p ) => (p + 3) & ~3;

	/// <summary>Reads a NUL-terminated string at <paramref name="p"/>; returns the position after it, padded to 4.</summary>
	internal static int String( byte[] d, int p, out string value )
	{
		int end = p < d.Length ? Array.IndexOf( d, (byte)0, p ) : -1;
		if ( end < 0 ) throw new InvalidDataException( "Needle shader string is not terminated" );
		value = Encoding.ASCII.GetString( d, p, end - p );
		return Align( end + 1 );
	}

	static void Need( byte[] d, int at, int size, string what )
	{
		if ( at < 0 || size < 0 || at + (long)size > d.Length ) throw new InvalidDataException( $"Needle shader {what} is outside the file" );
	}
}

/// <summary>A variant switch of a Needle shader (e.g. <c>enable_deferred_rendering</c>, <c>is_use_tex_srt_anim</c>).</summary>
public sealed class NeedleShaderFeature
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }

	/// <summary>The s32 before the name (always 0 in SxSG).</summary>
	public int Unknown { get; internal set; }
	public override string ToString() => Name;
}

/// <summary>One compiled variant: positions of its DXBC, input signature and Needle globals in <see cref="Data"/>.</summary>
public sealed class NeedleShaderVariant
{
	public byte[] Data { get; }
	public int Index { get; }
	public int Start { get; }
	public int Size { get; }
	public int CodeStart { get; }
	public int CodeLength { get; }
	public int SignatureStart { get; }
	public int SignatureLength { get; }
	public int GlobalsStart { get; }
	public int GlobalsSize { get; }

	internal NeedleShaderVariant( byte[] data, int index, int start, int size, int code, int codeLength, int signature,
		int signatureLength, int globals, int globalsSize )
	{
		Data = data;
		Index = index;
		Start = start;
		Size = size;
		CodeStart = code;
		CodeLength = codeLength;
		SignatureStart = signature;
		SignatureLength = signatureLength;
		GlobalsStart = globals;
		GlobalsSize = globalsSize;
	}

	public ReadOnlySpan<byte> Code => Data.AsSpan( CodeStart, CodeLength );

	/// <summary>The variant's DXBC blob (chunk table only; chunks are decoded on request).</summary>
	public DxbcContainer ReadDxbc() => DxbcContainer.Read( Data, CodeStart, CodeLength );

	/// <summary>The separate input-signature blob (a DXBC with an ISGN chunk), or null when empty.</summary>
	public DxbcContainer ReadSignatureBlob() =>
		SignatureLength >= 32 && DxbcContainer.IsDxbc( Data, SignatureStart ) ? DxbcContainer.Read( Data, SignatureStart, SignatureLength ) : null;

	/// <summary>Decodes the Needle global variable table (a new object per call).</summary>
	public NeedleGlobals ReadGlobals() => NeedleGlobals.Read( Data, GlobalsStart, GlobalsSize );

	public override string ToString() => $"variant {Index} ({CodeLength} bytes of DXBC)";
}

/// <summary>The engine-side binding table of one variant: textures, samplers, constant buffers and their fields.</summary>
public sealed class NeedleGlobals
{
	public IReadOnlyList<NeedleResource> Textures { get; private set; }
	public IReadOnlyList<NeedleSampler> Samplers { get; private set; }
	public IReadOnlyList<NeedleConstantBuffer> ConstantBuffers { get; private set; }

	/// <summary>cb bool / int / float fields (types 6, 7, 8), in file order.</summary>
	public IReadOnlyList<NeedleConstant> Constants { get; private set; }
	public IReadOnlyList<NeedleResource> Uavs { get; private set; }

	/// <summary>Lists of a type this reader does not know (skipped by their size; none in SxSG).</summary>
	public int UnknownLists { get; private set; }

	internal static NeedleGlobals Read( byte[] d, int start, int size )
	{
		var textures = new List<NeedleResource>();
		var samplers = new List<NeedleSampler>();
		var buffers = new List<NeedleConstantBuffer>();
		var constants = new List<NeedleConstant>();
		var uavs = new List<NeedleResource>();
		int unknown = 0;
		int end = start + size;
		int p = start + 4;
		while ( p + 4 < end )
		{
			int type = NeedleShader.I32( d, ref p );
			int listStart = p;
			int listSize = NeedleShader.I32( d, ref p );
			int listEnd = listStart + listSize;
			if ( listSize < 4 || listEnd > end ) throw new InvalidDataException( $"Needle globals list of type {type} is outside the table" );
			while ( p < listEnd )
			{
				switch ( type )
				{
					case 3:
					case 9:
					{
						var r = new NeedleResource { ResourceType = NeedleShader.I32( d, ref p ), Register = NeedleShader.I32( d, ref p ) };
						p = NeedleShader.String( d, p, out string name );
						r.Name = name;
						(type == 3 ? textures : uavs).Add( r );
						break;
					}
					case 4:
					{
						var s = new NeedleSampler { Unknown = NeedleShader.I32( d, ref p ), Register = NeedleShader.I32( d, ref p ) };
						p = NeedleShader.String( d, p, out string name );
						s.Name = name;
						samplers.Add( s );
						break;
					}
					case 5:
					{
						var b = new NeedleConstantBuffer { Unknown = NeedleShader.I32( d, ref p ), Size = NeedleShader.I32( d, ref p ), Register = NeedleShader.I32( d, ref p ) };
						p = NeedleShader.String( d, p, out string name );
						b.Name = name;
						buffers.Add( b );
						break;
					}
					case 6:
					case 7:
					case 8:
					{
						var c = new NeedleConstant
						{
							Kind = type == 6 ? NeedleConstantKind.Bool : type == 7 ? NeedleConstantKind.Int : NeedleConstantKind.Float,
							Unknown = NeedleShader.I32( d, ref p ),
							BufferRegister = NeedleShader.I32( d, ref p ),
							Offset = NeedleShader.I32( d, ref p ),
							Size = NeedleShader.I32( d, ref p ),
						};
						p = NeedleShader.String( d, p, out string name );
						c.Name = name;
						constants.Add( c );
						break;
					}
					default:
						unknown++;
						p = listEnd;
						break;
				}
			}
			p = listEnd;
		}
		return new NeedleGlobals { Textures = textures, Samplers = samplers, ConstantBuffers = buffers, Constants = constants, Uavs = uavs, UnknownLists = unknown };
	}
}

/// <summary>A texture or UAV binding: resource type (0 Buffer, 1 Tex1D, 2 Tex1DArray, 3 Tex2D, 4 Tex2DArray, 5 Tex2DMS,
/// 6 Tex2DMSArray, 7 Tex3D, 8 TexCube, 9 TexCubeArray, 10 structured buffer), register and name.</summary>
public sealed class NeedleResource
{
	public int ResourceType { get; internal set; }
	public int Register { get; internal set; }
	public string Name { get; internal set; }

	/// <summary>The name without <see cref="NeedleShader.TextureSuffix"/>.</summary>
	public string ShortName => Name != null && Name.EndsWith( NeedleShader.TextureSuffix, StringComparison.Ordinal ) ? Name[..^NeedleShader.TextureSuffix.Length] : Name;

	public string ResourceTypeName => ResourceType switch
	{
		0 => "Buffer", 1 => "Tex1D", 2 => "Tex1DArray", 3 => "Tex2D", 4 => "Tex2DArray", 5 => "Tex2DMS", 6 => "Tex2DMSArray",
		7 => "Tex3D", 8 => "TexCube", 9 => "TexCubeArray", 10 => "BufferEx", _ => ResourceType.ToString(),
	};

	public override string ToString() => $"{Name} t{Register} {ResourceTypeName}";
}

public sealed class NeedleSampler
{
	public int Unknown { get; internal set; }
	public int Register { get; internal set; }
	public string Name { get; internal set; }
	public override string ToString() => $"{Name} s{Register}";
}

public sealed class NeedleConstantBuffer
{
	public int Unknown { get; internal set; }
	public int Size { get; internal set; }
	public int Register { get; internal set; }
	public string Name { get; internal set; }
	public override string ToString() => $"{Name} b{Register} ({Size} bytes)";
}

public enum NeedleConstantKind
{
	Bool,
	Int,
	Float,
}

/// <summary>A constant buffer field as the engine binds it: kind, buffer register, byte offset and size.</summary>
public sealed class NeedleConstant
{
	public NeedleConstantKind Kind { get; internal set; }
	public int Unknown { get; internal set; }
	public int BufferRegister { get; internal set; }
	public int Offset { get; internal set; }
	public int Size { get; internal set; }
	public string Name { get; internal set; }
	public override string ToString() => $"{Kind} {Name} b{BufferRegister}+{Offset} ({Size})";
}
