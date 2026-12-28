namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// A Needle shader list (<c>&lt;shader&gt;.shader-list</c> in NeedleShader.pac, one per material shader): BINA v2
/// little-endian, payload <c>NDSL</c>. Offsets are 64-bit, relative to the BINA data start (normally file 0x40):
/// <code>
/// +0x00 "NDSL"   +0x04 s32 version (2 in SxSG)
/// +0x08 s64 inputsOffset   +0x10 s32 inputCount   +0x14 u32 reserved
/// +0x18 s64 entriesOffset  +0x20 s32 entryCount   +0x24 u32 reserved      (version 2 only)
/// Input (0x10): s64 nameOffset, s32 slot, u32 reserved     e.g. Common_dpn: diffuse:0 specular:0 normal:1
/// Entry (0x10): s64 typeOffset, s64 valueOffset             e.g. VertexShader=Vanish_dpnam, CustomTransform=1
/// </code>
/// An input's slot is the pixel-shader interpolant that carries the texture's UVs, not a vertex UV set: slot 0 =
/// TEXCOORD0.xy, 1 = TEXCOORD1.xy, 2 = TEXCOORD1.zw (measured on every pixel shader). The engine routes the
/// vertex UV set named by the material texture's texcoordIndex into that interpolant, so a port samples each texture
/// with UV[texcoordIndex]. Shaders with no inputs pick UVs in the pixel shader through <c>TexcoordIndex_&lt;tex&gt;</c>.
/// The input names are not authoritative (Ring_dd lists a <c>diffuse1</c> its PS does not have): the PS texture names
/// are (<see cref="NeedleShader"/>).
/// </summary>
public sealed class ShaderList
{
	/// <summary>"NDSL" as a little-endian u32.</summary>
	public const uint Magic = 0x4C53444E;

	public int Version { get; }
	public IReadOnlyList<ShaderListInput> Inputs { get; }

	/// <summary>Key/value entries (version 2): <c>VertexShader</c>, <c>CustomTransform</c>.</summary>
	public IReadOnlyList<ShaderListEntry> Entries { get; }

	/// <summary>Reserved u32 fields of the header (+0x14, +0x24), kept raw.</summary>
	public uint Reserved14 { get; }
	public uint Reserved24 { get; }

	ShaderList( int version, List<ShaderListInput> inputs, List<ShaderListEntry> entries, uint reserved14, uint reserved24 )
	{
		Version = version;
		Inputs = inputs;
		Entries = entries;
		Reserved14 = reserved14;
		Reserved24 = reserved24;
	}

	/// <summary>The value of the first entry of this type, or null.</summary>
	public string Get( string type )
	{
		foreach ( var e in Entries ) if ( e.Type == type ) return e.Value;
		return null;
	}

	/// <summary>The vertex shader to use (<c>&lt;name&gt;.vso</c>), or null for the default <c>common_vs</c> (embedded in the executable).</summary>
	public string VertexShader => Get( "VertexShader" );

	/// <summary><c>CustomTransform=1</c>: the shader has its own vertex transform (grass, trees, VAT, kaleidoscope, impostors).</summary>
	public bool CustomTransform => Get( "CustomTransform" ) == "1";

	/// <summary>The input with this texture name, or null.</summary>
	public ShaderListInput FindInput( string name )
	{
		foreach ( var i in Inputs ) if ( i.Name == name ) return i;
		return null;
	}

	/// <summary>The interpolant a shader-list slot maps to, e.g. "TEXCOORD1.zw"; null if unknown.</summary>
	public static string InterpolantOfSlot( int slot ) => slot switch
	{
		0 => "TEXCOORD0.xy",
		1 => "TEXCOORD1.xy",
		2 => "TEXCOORD1.zw",
		_ => null,
	};

	public static ShaderList Read( byte[] file )
	{
		var bina = BinaFile.Read( file );
		var d = bina.Data;
		int b = bina.DataStart;
		if ( b + 0x18 > d.Length || BitConverter.ToUInt32( d, b ) != Magic ) throw new InvalidDataException( "not a shader list (no NDSL)" );
		int version = BitConverter.ToInt32( d, b + 4 );
		if ( version < 1 || version > 2 ) throw new NotSupportedException( $"shader list version {version} is not supported" );

		long inputsOffset = BitConverter.ToInt64( d, b + 8 );
		int inputCount = BitConverter.ToInt32( d, b + 0x10 );
		uint reserved14 = BitConverter.ToUInt32( d, b + 0x14 );
		// Checked first: a damaged count must not decide how much memory the list reserves
		Check( d, b, inputsOffset, inputCount, "input" );
		var inputs = new List<ShaderListInput>( inputCount );
		for ( int i = 0; i < inputCount; i++ )
		{
			int p = b + (int)inputsOffset + i * 16;
			inputs.Add( new ShaderListInput
			{
				Name = String( d, b, BitConverter.ToInt64( d, p ) ),
				Slot = BitConverter.ToInt32( d, p + 8 ),
				Reserved = BitConverter.ToUInt32( d, p + 12 ),
			} );
		}

		var entries = new List<ShaderListEntry>();
		uint reserved24 = 0;
		if ( version >= 2 )
		{
			if ( b + 0x28 > d.Length ) throw new InvalidDataException( "shader list header is truncated" );
			long entriesOffset = BitConverter.ToInt64( d, b + 0x18 );
			int entryCount = BitConverter.ToInt32( d, b + 0x20 );
			reserved24 = BitConverter.ToUInt32( d, b + 0x24 );
			Check( d, b, entriesOffset, entryCount, "entry" );
			for ( int i = 0; i < entryCount; i++ )
			{
				int p = b + (int)entriesOffset + i * 16;
				entries.Add( new ShaderListEntry
				{
					Type = String( d, b, BitConverter.ToInt64( d, p ) ),
					Value = String( d, b, BitConverter.ToInt64( d, p + 8 ) ),
				} );
			}
		}
		return new ShaderList( version, inputs, entries, reserved14, reserved24 );
	}

	static void Check( byte[] d, int b, long offset, int count, string what )
	{
		if ( count < 0 || count > 4096 || count > 0 && (offset <= 0 || b + offset + count * 16L > d.Length) )
			throw new InvalidDataException( $"shader list {what} table (offset 0x{offset:X}, count {count}) is outside the file" );
	}

	static string String( byte[] d, int b, long offset )
	{
		if ( offset == 0 ) return null;
		if ( offset < 0 || b + offset >= d.Length ) throw new InvalidDataException( $"shader list string offset 0x{offset:X} is outside the file" );
		int at = b + (int)offset;
		int end = Array.IndexOf( d, (byte)0, at );
		if ( end < 0 ) throw new InvalidDataException( "shader list string is not terminated" );
		return System.Text.Encoding.ASCII.GetString( d, at, end - at );
	}
}

/// <summary>A texture input of a shader list: texture name and interpolant slot (0 TEXCOORD0.xy, 1 TEXCOORD1.xy, 2 TEXCOORD1.zw).</summary>
public sealed class ShaderListInput
{
	public string Name { get; internal set; }
	public int Slot { get; internal set; }

	/// <summary>The input record's last u32 (always 0).</summary>
	public uint Reserved { get; internal set; }

	public string Interpolant => ShaderList.InterpolantOfSlot( Slot );
	public override string ToString() => $"{Name}:{Slot}";
}

/// <summary>A key/value entry of a shader list (<c>VertexShader=...</c>, <c>CustomTransform=1</c>).</summary>
public sealed class ShaderListEntry
{
	public string Type { get; internal set; }
	public string Value { get; internal set; }
	public override string ToString() => $"{Type}={Value}";
}
