namespace HedgehogEngine2.Formats.Materials;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// A D3D shader blob (<c>DXBC</c>, little-endian), as embedded in each variant of a Needle shader: "DXBC", 16-byte
/// checksum, u32 1, u32 total size, u32 chunk count, u32 chunk offsets[]; each chunk is {fourCC, u32 size, payload}.
/// Only reflection is read (RDEF, ISGN/OSGN/PCSG, and the constant-buffer operands of SHEX/SHDR); the code is never run.
/// </summary>
public sealed class DxbcContainer
{
	public byte[] Data { get; }
	public int Start { get; }
	public int Length { get; }
	public IReadOnlyList<DxbcChunk> Chunks { get; }

	DxbcContainer( byte[] data, int start, int length, List<DxbcChunk> chunks )
	{
		Data = data;
		Start = start;
		Length = length;
		Chunks = chunks;
	}

	public static bool IsDxbc( byte[] data, int start ) =>
		start >= 0 && start + 4 <= data.Length && data[start] == 'D' && data[start + 1] == 'X' && data[start + 2] == 'B' && data[start + 3] == 'C';

	public static DxbcContainer Read( byte[] data, int start, int length )
	{
		if ( length < 32 || start < 0 || start + (long)length > data.Length || !IsDxbc( data, start ) )
			throw new InvalidDataException( "not a DXBC blob" );
		int count = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + 28, 4 ) );
		if ( count < 0 || count > 64 || 32 + count * 4 > length ) throw new InvalidDataException( $"DXBC chunk count {count} is invalid" );
		var chunks = new List<DxbcChunk>( count );
		for ( int i = 0; i < count; i++ )
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + 32 + i * 4, 4 ) );
			if ( offset < 0 || offset + 8L > length ) throw new InvalidDataException( $"DXBC chunk {i} offset 0x{offset:X} is outside the blob" );
			int size = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + offset + 4, 4 ) );
			if ( size < 0 || offset + 8L + size > length ) throw new InvalidDataException( $"DXBC chunk {i} is truncated" );
			chunks.Add( new DxbcChunk( Encoding.ASCII.GetString( data, start + offset, 4 ), start + offset + 8, size ) );
		}
		return new DxbcContainer( data, start, length, chunks );
	}

	/// <summary>The first chunk with this fourCC, or null.</summary>
	public DxbcChunk Find( string fourCC )
	{
		foreach ( var c in Chunks ) if ( c.FourCC == fourCC ) return c;
		return null;
	}

	/// <summary>The RDEF reflection, or null if the blob has none.</summary>
	public DxbcReflection ReadReflection()
	{
		var chunk = Find( "RDEF" );
		return chunk == null ? null : DxbcReflection.Read( Data, chunk.Start, chunk.Size );
	}

	/// <summary>A signature chunk (ISGN, OSGN or PCSG), or null if absent.</summary>
	public IReadOnlyList<DxbcSignatureElement> ReadSignature( string fourCC )
	{
		var chunk = Find( fourCC );
		return chunk == null ? null : DxbcSignatureElement.ReadChunk( Data, chunk.Start, chunk.Size );
	}

	/// <summary>Scans the program (SHEX or SHDR) for constant-buffer reads, or returns null if there is no program.</summary>
	public DxbcConstantReads ScanConstantReads()
	{
		var chunk = Find( "SHEX" ) ?? Find( "SHDR" );
		return chunk == null ? null : DxbcConstantReads.Scan( Data, chunk.Start, chunk.Size );
	}
}

/// <summary>One DXBC chunk: fourCC and the absolute payload range in <see cref="DxbcContainer.Data"/>.</summary>
public sealed class DxbcChunk
{
	public string FourCC { get; }
	public int Start { get; }
	public int Size { get; }

	public DxbcChunk( string fourCC, int start, int size )
	{
		FourCC = fourCC;
		Start = start;
		Size = size;
	}

	public override string ToString() => $"{FourCC} @0x{Start:X} ({Size} bytes)";
}

/// <summary>
/// RDEF chunk: resource bindings and constant buffer layouts with each variable's offset, size and "used" flag (set by
/// the compiler when the program reads it). Header: u32 cbCount, cbOffset, bindCount, bindOffset, u8 minor, u8 major,
/// u16 program type, u32 flags, u32 creator offset. Binding (32 B): name, type (0 cbuffer, 1 tbuffer, 2 texture,
/// 3 sampler, ...), return type, dimension, samples, bind point, bind count, flags. Buffer (24 B): name, variable
/// count, variable offset, size, flags, type. Variable (40 B in SM5, 24 B before): name, offset, size, flags (2 = used),
/// type offset, default offset, ... Type: u16 class, type, rows, columns, elements, members.
/// </summary>
public sealed class DxbcReflection
{
	public int MajorVersion { get; private set; }
	public int MinorVersion { get; private set; }
	public int ProgramType { get; private set; }
	public uint Flags { get; private set; }
	public string Creator { get; private set; }
	public IReadOnlyList<DxbcBinding> Bindings { get; private set; }
	public IReadOnlyList<DxbcConstantBuffer> ConstantBuffers { get; private set; }

	public DxbcConstantBuffer FindBuffer( string name )
	{
		foreach ( var cb in ConstantBuffers ) if ( cb.Name == name ) return cb;
		return null;
	}

	/// <summary>The constant buffer bound at register b<paramref name="slot"/>, or null.</summary>
	public DxbcConstantBuffer BufferAtSlot( int slot )
	{
		foreach ( var b in Bindings )
			if ( b.Type == 0 && b.BindPoint == slot ) return FindBuffer( b.Name );
		return null;
	}

	public static DxbcReflection Read( byte[] d, int start, int size )
	{
		if ( size < 28 ) throw new InvalidDataException( "RDEF chunk is too small" );
		var rdef = new DxbcReflection();
		int cbCount = I32( d, start ), cbOffset = I32( d, start + 4 ), bindCount = I32( d, start + 8 ), bindOffset = I32( d, start + 12 );
		rdef.MinorVersion = d[start + 16];
		rdef.MajorVersion = d[start + 17];
		rdef.ProgramType = BinaryPrimitives.ReadUInt16LittleEndian( d.AsSpan( start + 18, 2 ) );
		rdef.Flags = (uint)I32( d, start + 20 );
		rdef.Creator = String( d, start, size, I32( d, start + 24 ) );
		if ( cbCount < 0 || bindCount < 0 || cbOffset + cbCount * 24L > size || bindOffset + bindCount * 32L > size )
			throw new InvalidDataException( "RDEF tables are outside the chunk" );

		var bindings = new List<DxbcBinding>( bindCount );
		for ( int i = 0; i < bindCount; i++ )
		{
			int p = start + bindOffset + i * 32;
			bindings.Add( new DxbcBinding
			{
				Name = String( d, start, size, I32( d, p ) ),
				Type = I32( d, p + 4 ),
				ReturnType = I32( d, p + 8 ),
				Dimension = I32( d, p + 12 ),
				SampleCount = I32( d, p + 16 ),
				BindPoint = I32( d, p + 20 ),
				BindCount = I32( d, p + 24 ),
				Flags = (uint)I32( d, p + 28 ),
			} );
		}

		int varSize = rdef.MajorVersion >= 5 ? 40 : 24;
		var buffers = new List<DxbcConstantBuffer>( cbCount );
		for ( int i = 0; i < cbCount; i++ )
		{
			int p = start + cbOffset + i * 24;
			int varCount = I32( d, p + 4 ), varOffset = I32( d, p + 8 );
			if ( varCount < 0 || varOffset + (long)varCount * varSize > size ) throw new InvalidDataException( "RDEF variables are outside the chunk" );
			var cb = new DxbcConstantBuffer
			{
				Name = String( d, start, size, I32( d, p ) ),
				Size = I32( d, p + 12 ),
				Flags = (uint)I32( d, p + 16 ),
				Type = I32( d, p + 20 ),
			};
			var variables = new List<DxbcVariable>( varCount );
			for ( int k = 0; k < varCount; k++ )
			{
				int v = start + varOffset + k * varSize;
				var variable = new DxbcVariable
				{
					Name = String( d, start, size, I32( d, v ) ),
					Offset = I32( d, v + 4 ),
					Size = I32( d, v + 8 ),
					Flags = (uint)I32( d, v + 12 ),
				};
				int type = I32( d, v + 16 );
				if ( type > 0 && type + 12 <= size )
				{
					int t = start + type;
					variable.Class = U16( d, t );
					variable.VariableType = U16( d, t + 2 );
					variable.Rows = U16( d, t + 4 );
					variable.Columns = U16( d, t + 6 );
					variable.Elements = U16( d, t + 8 );
					variable.Members = U16( d, t + 10 );
				}
				int defaults = I32( d, v + 20 );
				if ( defaults > 0 && variable.Size >= 0 && defaults + (long)variable.Size <= size )
				{
					variable.DefaultValue = new float[variable.Size / 4];
					for ( int f = 0; f < variable.DefaultValue.Length; f++ )
						variable.DefaultValue[f] = BinaryPrimitives.ReadSingleLittleEndian( d.AsSpan( start + defaults + f * 4, 4 ) );
				}
				variables.Add( variable );
			}
			cb.Variables = variables;
			foreach ( var b in bindings )
				if ( b.Type == 0 && b.Name == cb.Name ) { cb.BindPoint = b.BindPoint; break; }
			buffers.Add( cb );
		}
		rdef.Bindings = bindings;
		rdef.ConstantBuffers = buffers;
		return rdef;
	}

	internal static int I32( byte[] d, int at ) => BinaryPrimitives.ReadInt32LittleEndian( d.AsSpan( at, 4 ) );
	static int U16( byte[] d, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( d.AsSpan( at, 2 ) );

	/// <summary>A NUL-terminated string at a chunk-relative offset.</summary>
	internal static string String( byte[] d, int start, int size, int offset )
	{
		if ( offset <= 0 || offset >= size ) return null;
		int end = Array.IndexOf( d, (byte)0, start + offset, size - offset );
		if ( end < 0 ) end = start + size;
		return Encoding.ASCII.GetString( d, start + offset, end - start - offset );
	}
}

/// <summary>An RDEF resource binding (constant buffer, texture, sampler, structured buffer...).</summary>
public sealed class DxbcBinding
{
	public string Name { get; internal set; }

	/// <summary>D3D_SHADER_INPUT_TYPE: 0 cbuffer, 1 tbuffer, 2 texture, 3 sampler, 4 UAV typed, 5 structured, ...</summary>
	public int Type { get; internal set; }
	public int ReturnType { get; internal set; }

	/// <summary>D3D_SRV_DIMENSION (2D = 4, 3D = 8, cube = 9...).</summary>
	public int Dimension { get; internal set; }
	public int SampleCount { get; internal set; }
	public int BindPoint { get; internal set; }
	public int BindCount { get; internal set; }
	public uint Flags { get; internal set; }
	public override string ToString() => $"{Name} type={Type} bind={BindPoint}";
}

/// <summary>An RDEF constant buffer layout.</summary>
public sealed class DxbcConstantBuffer
{
	public string Name { get; internal set; }
	public int Size { get; internal set; }
	public uint Flags { get; internal set; }

	/// <summary>D3D_CBUFFER_TYPE: 0 cbuffer, 1 tbuffer, 2 interface pointers, 3 resource bind info (structured buffer element).</summary>
	public int Type { get; internal set; }

	/// <summary>The b# register from the bindings, or -1.</summary>
	public int BindPoint { get; internal set; } = -1;
	public IReadOnlyList<DxbcVariable> Variables { get; internal set; }

	public DxbcVariable Find( string name )
	{
		foreach ( var v in Variables ) if ( v.Name == name ) return v;
		return null;
	}

	/// <summary>The variable whose bytes include <paramref name="offset"/>, or null.</summary>
	public DxbcVariable At( int offset )
	{
		foreach ( var v in Variables )
			if ( offset >= v.Offset && offset < v.Offset + Math.Max( v.Size, 4 ) ) return v;
		return null;
	}

	public override string ToString() => $"{Name} ({Size} bytes, {Variables.Count} variables)";
}

/// <summary>An RDEF constant buffer variable.</summary>
public sealed class DxbcVariable
{
	public string Name { get; internal set; }
	public int Offset { get; internal set; }
	public int Size { get; internal set; }

	/// <summary>D3D_SHADER_VARIABLE_FLAGS: 2 = used by the program.</summary>
	public uint Flags { get; internal set; }

	/// <summary>D3D_SHADER_VARIABLE_CLASS (0 scalar, 1 vector, 2 matrix rows, 3 matrix columns, 5 struct...).</summary>
	public int Class { get; internal set; }

	/// <summary>D3D_SHADER_VARIABLE_TYPE (1 bool, 2 int, 3 float...).</summary>
	public int VariableType { get; internal set; }
	public int Rows { get; internal set; }
	public int Columns { get; internal set; }
	public int Elements { get; internal set; }
	public int Members { get; internal set; }

	/// <summary>Default value (size / 4 floats) when the RDEF stores one, else null.</summary>
	public float[] DefaultValue { get; internal set; }

	public bool IsUsed => (Flags & 2) != 0;
	public override string ToString() => $"{Name} @{Offset} ({Size} bytes){(IsUsed ? " used" : "")}";
}

/// <summary>
/// One element of an ISGN/OSGN/PCSG signature chunk (u32 count, u32 8, then 24-byte elements: name offset, semantic
/// index, system value, component type, register, u8 mask, u8 read/write mask, 2 reserved bytes).
/// </summary>
public sealed class DxbcSignatureElement
{
	public string SemanticName { get; internal set; }
	public int SemanticIndex { get; internal set; }
	public int SystemValue { get; internal set; }
	public int ComponentType { get; internal set; }
	public int Register { get; internal set; }

	/// <summary>Components the element has (bit 0 = x).</summary>
	public byte Mask { get; internal set; }

	/// <summary>Inputs: components the program reads. Outputs: components it never writes.</summary>
	public byte ReadWriteMask { get; internal set; }

	public override string ToString() => $"{SemanticName}{SemanticIndex} v{Register} mask={Mask:X} rw={ReadWriteMask:X}";

	internal static List<DxbcSignatureElement> ReadChunk( byte[] d, int start, int size )
	{
		if ( size < 8 ) throw new InvalidDataException( "signature chunk is too small" );
		int count = DxbcReflection.I32( d, start );
		if ( count < 0 || 8 + count * 24L > size ) throw new InvalidDataException( "signature elements are outside the chunk" );
		var list = new List<DxbcSignatureElement>( count );
		for ( int i = 0; i < count; i++ )
		{
			int p = start + 8 + i * 24;
			list.Add( new DxbcSignatureElement
			{
				SemanticName = DxbcReflection.String( d, start, size, DxbcReflection.I32( d, p ) ),
				SemanticIndex = DxbcReflection.I32( d, p + 4 ),
				SystemValue = DxbcReflection.I32( d, p + 8 ),
				ComponentType = DxbcReflection.I32( d, p + 12 ),
				Register = DxbcReflection.I32( d, p + 16 ),
				Mask = d[p + 20],
				ReadWriteMask = d[p + 21],
			} );
		}
		return list;
	}
}

/// <summary>One constant-buffer register element a program reads: register b<see cref="Buffer"/>, 16-byte element
/// <see cref="Element"/>, the components read (bit 0 = x ... bit 3 = w), and whether any read indexes it dynamically
/// (cbN[r + Element]: the true element is then only known at run time).</summary>
public readonly struct DxbcConstantRead
{
	public readonly int Buffer;
	public readonly int Element;
	public readonly byte Mask;
	public readonly bool Relative;

	public DxbcConstantRead( int buffer, int element, byte mask, bool relative )
	{
		Buffer = buffer;
		Element = element;
		Mask = mask;
		Relative = relative;
	}

	public override string ToString() => $"cb{Buffer}[{(Relative ? "r+" : "")}{Element}].{DxbcConstantReads.MaskText( Mask )}";
}

/// <summary>
/// Which constant-buffer components a shader program reads, found by decoding the SM4/SM5 token stream (SHEX/SHDR):
/// declarations and custom data are skipped; for every other instruction each <c>cb#[n]</c> source operand is
/// recorded with the components it selects. A swizzled source of a component-wise instruction reads only the
/// swizzle lanes the destination mask writes; dp2/dp3/dp4 read the first 2/3/4 lanes; anything else reads every lane
/// of its swizzle (conservative). Relative indices (<c>cb1[r0.x + 2]</c>) are recorded at their immediate base.
/// </summary>
public sealed class DxbcConstantReads
{
	/// <summary>Reads merged per (buffer register, element), sorted.</summary>
	public IReadOnlyList<DxbcConstantRead> Reads { get; }

	/// <summary>Program type from the version token (0 pixel, 1 vertex, 2 geometry, 3 hull, 4 domain, 5 compute).</summary>
	public int ProgramType { get; }
	public int InstructionCount { get; }

	/// <summary>Constant-buffer operands with a dynamic (register) index.</summary>
	public int RelativeOperands { get; }

	DxbcConstantReads( List<DxbcConstantRead> reads, int programType, int instructions, int relative )
	{
		Reads = reads;
		ProgramType = programType;
		InstructionCount = instructions;
		RelativeOperands = relative;
	}

	/// <summary>Components read from b<paramref name="buffer"/>[<paramref name="element"/>] (bit 0 = x), 0 if none.</summary>
	public byte Mask( int buffer, int element )
	{
		foreach ( var r in Reads ) if ( r.Buffer == buffer && r.Element == element ) return r.Mask;
		return 0;
	}

	/// <summary>"xyz"-style text for a component mask.</summary>
	public static string MaskText( int mask )
	{
		var sb = new StringBuilder( 4 );
		if ( (mask & 1) != 0 ) sb.Append( 'x' );
		if ( (mask & 2) != 0 ) sb.Append( 'y' );
		if ( (mask & 4) != 0 ) sb.Append( 'z' );
		if ( (mask & 8) != 0 ) sb.Append( 'w' );
		return sb.ToString();
	}

	const int OperandTypeImmediate32 = 4, OperandTypeImmediate64 = 5, OperandTypeConstantBuffer = 8, OperandTypeNull = 13;

	public static DxbcConstantReads Scan( byte[] d, int start, int size )
	{
		var scanner = new Scanner( d, start, size );
		scanner.Run();
		var reads = new List<DxbcConstantRead>( scanner.Merged.Count );
		foreach ( var kv in scanner.Merged )
			reads.Add( new DxbcConstantRead( (int)(kv.Key >> 32), (int)(kv.Key & 0xFFFFFFFF), (byte)(kv.Value & 0xF), (kv.Value & 0x10) != 0 ) );
		reads.Sort( ( a, b ) => a.Buffer != b.Buffer ? a.Buffer.CompareTo( b.Buffer ) : a.Element.CompareTo( b.Element ) );
		return new DxbcConstantReads( reads, scanner.ProgramType, scanner.Instructions, scanner.RelativeCount );
	}

	/// <summary>Declarations (skipped): D3D10 0x58-0x6A, D3D11 0x8F-0xA2 and dcl_gs_instance_count 0xCE.</summary>
	static bool IsDeclaration( int op ) => op >= 0x58 && op <= 0x6A || op >= 0x8F && op <= 0xA2 || op == 0xCE;

	/// <summary>Instructions whose sources are read per destination component (ALU ops), so the destination mask
	/// selects the live swizzle lanes. Others (sampling, loads, dot products, flow control) are handled separately.</summary>
	static bool IsComponentWise( int op ) => op switch
	{
		0x00 or 0x01 or 0x0B or 0x0C or 0x0E => true,                        // add, and, deriv_rtx, deriv_rty, div
		>= 0x18 and <= 0x1E => true,                                          // eq, exp, frc, ftoi, ftou, ge, iadd
		>= 0x20 and <= 0x2B => true,                                          // ieq .. itof
		0x2F or 0x31 or 0x32 or 0x33 or 0x34 or 0x36 or 0x37 or 0x38 or 0x39 => true, // log, lt, mad, min, max, mov, movc, mul, ne
		0x3B or 0x3C => true,                                                 // not, or
		>= 0x40 and <= 0x44 => true,                                          // round_ne/ni/pi/z, rsq
		0x4B or 0x4D or 0x4E or 0x4F or 0x50 or 0x51 or 0x52 or 0x53 or 0x54 or 0x55 or 0x56 or 0x57 => true, // sqrt, sincos, udiv .. xor
		>= 0x7A and <= 0x7D => true,                                          // deriv_*_coarse / fine
		>= 0x81 and <= 0x8E => true,                                          // rcp, f32tof16, f16tof32, uaddc, usubb, countbits, firstbit_*, ubfe, ibfe, bfi, bfrev, swapc
		_ => false,
	};

	/// <summary>Number of destination operands: 2 for sincos, udiv, umul, imul, uaddc, usubb, swapc; 0 for flow
	/// control and stores to UAVs; 1 otherwise.</summary>
	static int DestinationCount( int op ) => op switch
	{
		0x4D or 0x4E or 0x51 or 0x26 or 0x84 or 0x85 or 0x8E => 2,
		0x03 or 0x05 or 0x06 or 0x08 or 0x0D or 0x1F or 0x3F or 0x4C => 0,   // breakc, callc, case, continuec, discard, if, retc, switch
		0x04 or 0x2C => 0,                                                    // call, label
		_ => 1,
	};

	/// <summary>dp2/dp3/dp4 read the first 2/3/4 swizzle lanes of each source.</summary>
	static int DotLanes( int op ) => op switch { 0x0F => 2, 0x10 => 3, 0x11 => 4, _ => 0 };

	struct Operand
	{
		public int Type;
		public int Components;   // operand token bits 0-1: 0, 1, 4 or N components
		public int SelectionMode; // 0 mask, 1 swizzle, 2 select one
		public int Selection;    // mask bits, swizzle byte or selected component
		public int Index0, Index1;
		public bool Relative1;
	}

	sealed class Scanner
	{
		readonly byte[] d;
		readonly int start, count;
		public readonly Dictionary<long, int> Merged = new();
		public int ProgramType, Instructions, RelativeCount;
		readonly Operand[] operands = new Operand[16];

		public Scanner( byte[] data, int start, int size )
		{
			d = data;
			this.start = start;
			count = size / 4;
		}

		uint T( int i )
		{
			if ( i >= count ) throw new InvalidDataException( "shader program ends inside an instruction" );
			return BinaryPrimitives.ReadUInt32LittleEndian( d.AsSpan( start + i * 4, 4 ) );
		}

		public void Run()
		{
			if ( count < 2 ) throw new InvalidDataException( "shader program is too small" );
			ProgramType = (int)(T( 0 ) >> 16);
			int end = Math.Min( count, (int)T( 1 ) );
			int pos = 2;
			while ( pos < end )
			{
				uint token = T( pos );
				int op = (int)(token & 0x7FF);
				int length = op == 0x35 ? (int)T( pos + 1 ) : (int)((token >> 24) & 0x7F); // customdata carries its length
				if ( length <= 0 || pos + length > end ) throw new InvalidDataException( $"bad instruction length {length} at token {pos}" );
				if ( op != 0x35 && !IsDeclaration( op ) && op != 0x78 ) // 0x78 interface call: index literal, no constant reads
					Instruction( op, pos, pos + length );
				pos += length;
			}
		}

		void Instruction( int op, int pos, int end )
		{
			Instructions++;
			int p = pos + 1;
			bool extended = (T( pos ) & 0x80000000) != 0;
			while ( extended && p < end ) extended = (T( p++ ) & 0x80000000) != 0;

			int n = 0;
			while ( p < end )
			{
				if ( n == operands.Length ) throw new InvalidDataException( "instruction has too many operands" );
				operands[n++] = ReadOperand( ref p, end );
			}

			int destinations = Math.Min( DestinationCount( op ), n );
			int destinationMask = 0;
			for ( int i = 0; i < destinations; i++ )
			{
				var o = operands[i];
				if ( o.Type == OperandTypeNull ) continue;
				destinationMask |= o.Components == 2 && o.SelectionMode == 0 ? o.Selection : o.Components == 1 ? 1 : 0xF;
			}
			bool componentWise = IsComponentWise( op ) && destinationMask != 0;
			int dotLanes = DotLanes( op );

			for ( int i = destinations; i < n; i++ )
			{
				var o = operands[i];
				if ( o.Type != OperandTypeConstantBuffer ) continue;
				Record( o.Index0, o.Index1, Lanes( o, componentWise ? destinationMask : 0, dotLanes ), o.Relative1 );
			}
		}

		static int Lanes( Operand o, int destinationMask, int dotLanes )
		{
			if ( o.Components == 1 ) return 1;
			if ( o.Components != 2 ) return 0xF;
			switch ( o.SelectionMode )
			{
				case 0: return o.Selection != 0 ? o.Selection : 0xF;
				case 2: return 1 << o.Selection;
				default:
				{
					int lanes = 0;
					for ( int k = 0; k < 4; k++ )
					{
						bool live = dotLanes > 0 ? k < dotLanes : destinationMask == 0 || (destinationMask & (1 << k)) != 0;
						if ( live ) lanes |= 1 << ((o.Selection >> (2 * k)) & 3);
					}
					return lanes;
				}
			}
		}

		void Record( int buffer, int element, int mask, bool relative )
		{
			if ( relative ) RelativeCount++;
			long key = (long)buffer << 32 | (uint)element;
			Merged.TryGetValue( key, out int value );
			Merged[key] = value | mask | (relative ? 0x10 : 0);
		}

		Operand ReadOperand( ref int p, int end )
		{
			uint t = T( p++ );
			var o = new Operand
			{
				Components = (int)(t & 3),
				SelectionMode = (int)((t >> 2) & 3),
				Type = (int)((t >> 12) & 0xFF),
			};
			o.Selection = o.SelectionMode switch
			{
				0 => (int)((t >> 4) & 0xF),
				1 => (int)((t >> 4) & 0xFF),
				_ => (int)((t >> 4) & 3),
			};
			int dimensions = (int)((t >> 20) & 3);
			bool extended = (t & 0x80000000) != 0;
			while ( extended ) extended = (T( p++ ) & 0x80000000) != 0; // modifiers, min precision

			if ( o.Type == OperandTypeImmediate32 ) p += o.Components == 1 ? 1 : o.Components == 2 ? 4 : 0;
			else if ( o.Type == OperandTypeImmediate64 ) p += o.Components == 1 ? 2 : o.Components == 2 ? 8 : 0;

			for ( int k = 0; k < dimensions; k++ )
			{
				int representation = (int)((t >> (22 + 3 * k)) & 7);
				int value = 0;
				bool relative = false;
				switch ( representation )
				{
					case 0: value = (int)T( p++ ); break;                       // immediate32
					case 1: value = (int)T( p + 1 ); p += 2; break;            // immediate64
					case 2: relative = true; break;                              // relative
					case 3: value = (int)T( p++ ); relative = true; break;      // immediate32 + relative
					case 4: value = (int)T( p + 1 ); p += 2; relative = true; break;
					default: throw new InvalidDataException( $"unknown operand index representation {representation}" );
				}
				if ( relative )
				{
					// The index register is itself a source operand (it may even be a constant).
					var inner = ReadOperand( ref p, end );
					if ( inner.Type == OperandTypeConstantBuffer ) Record( inner.Index0, inner.Index1, Lanes( inner, 0, 0 ), inner.Relative1 );
				}
				if ( k == 0 ) o.Index0 = value;
				else if ( k == 1 ) { o.Index1 = value; o.Relative1 = relative; }
			}
			if ( p > end ) throw new InvalidDataException( "operand runs past its instruction" );
			return o;
		}
	}
}
