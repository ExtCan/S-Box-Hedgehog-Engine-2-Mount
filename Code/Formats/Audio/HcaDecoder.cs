// A managed C# port of clHCA, the CRI HCA decoder in vgmstream (src/coding/libs/clhca.c), used under the ISC licence:
//
// Copyright (c) 2008-2025 Adam Gashlin, Fastelbja, Ronny Elfert, bnnm,
//                         Christopher Snowhill, NicknineTheEagle, bxaimc,
//                         Thealexbarney, CyberBotX, EdnessP, et al
//
// Portions Copyright (c) 2004-2008, Marko Kreen
// Portions Copyright 2001-2007  jagarl / Kazunori Ueno <jagarl@creator.club.ne.jp>
// Portions Copyright (c) 1998, Justin Frankel/Nullsoft Inc.
// Portions Copyright (C) 2006 Nullsoft, Inc.
// Portions Copyright (c) 2005-2007 Paul Hsieh
// Portions Copyright (C) 2000-2004 Leshade Entis, Entis-soft.
// Portions Public Domain originating with Sun Microsystems
//
// Permission to use, copy, modify, and distribute this software for any
// purpose with or without fee is hereby granted, provided that the above
// copyright notice and this permission notice appear in all copies.
//
// THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
// WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
// MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
// ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
// WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
// ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
// OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
//
// The decode steps are clHCA's; the API around them (properties, Decode, HcaAudio, HcaPcmReader) is new.
namespace HedgehogEngine2.Formats;

using System;
using System.Buffers.Binary;
using System.IO;
using static HedgehogEngine2.Formats.HcaTables;

/// <summary>
/// CRI HCA decoder (every HCA feature of clHCA: v1.x "dec" and v2/v3 "comp" headers, ATH curve, ciphers 1 and 56 with the
/// AWB subkey, intensity stereo, mid/side stereo, v2.0/v3.0 high-frequency reconstruction, ambisonic configs).
/// <para>
/// Stream layout (big-endian): a header of chunks (<c>HCA\0</c> version + header size, <c>fmt\0</c> channels / rate /
/// frame count / encoder delay and padding, <c>comp</c> or <c>dec\0</c> band layout, optional <c>vbr\0 ath\0 loop ciph
/// rva\0 comm pad\0</c>; chunk ids may have bit 7 set when encrypted) ending in a CRC16, then fixed-size frames of 1024
/// samples per channel, each starting with sync 0xFFFF and ending in a CRC16.
/// </para>
/// <para>
/// Samples: <c>SampleCount = FrameCount * 1024 - EncoderDelay - EncoderPadding</c>. Loops (sample frames, end exclusive):
/// <c>LoopStartSample = LoopStartFrame * 1024 - EncoderDelay + LoopStartDelay</c>,
/// <c>LoopEndSample = LoopEndFrame * 1024 - EncoderDelay + (1024 - LoopEndPadding)</c>.
/// </para>
/// <para>
/// Use <see cref="Decode"/> for a whole stream, or construct one and call <see cref="DecodeFrame"/> frame by frame.
/// One instance holds per-stream state (overlap buffers, noise generator) and is not thread-safe; decode different
/// streams on different instances.
/// </para>
/// </summary>
public sealed class HcaDecoder
{
	public const int SamplesPerFrame = 1024;

	public int Version { get; }
	public int HeaderSize { get; }
	public int Channels { get; }
	public int SampleRate { get; }
	public int FrameCount { get; }
	public int EncoderDelay { get; }
	public int EncoderPadding { get; }
	public int FrameSize { get; }
	public int MinResolution { get; }
	public int MaxResolution { get; }
	public int TrackCount { get; }
	public int ChannelConfig { get; }
	public int StereoType { get; }
	public int TotalBandCount { get; }
	public int BaseBandCount { get; }
	public int StereoBandCount { get; }
	public int BandsPerHfrGroup { get; }
	public int MsStereo { get; }
	public int HfrGroupCount { get; }
	public int AthType { get; }

	/// <summary>0 none, 1 fixed table, 56 keyed table (needs the game's key).</summary>
	public int CipherType { get; }

	public bool Loops { get; }
	public int LoopStartFrame { get; }
	public int LoopEndFrame { get; }
	public int LoopStartDelay { get; }
	public int LoopEndPadding { get; }

	/// <summary>Volume from the optional <c>rva</c> chunk (1 when absent; never present in Shadow Generations).</summary>
	public float RvaVolume { get; } = 1;
	public string Comment { get; } = "";

	/// <summary>Playable samples a channel: the frames minus the encoder's delay and padding.</summary>
	public int SampleCount => FrameCount * SamplesPerFrame - EncoderDelay - EncoderPadding;
	public int LoopStartSample => LoopStartFrame * SamplesPerFrame - EncoderDelay + LoopStartDelay;
	public int LoopEndSample => LoopEndFrame * SamplesPerFrame - EncoderDelay + (SamplesPerFrame - LoopEndPadding);

	/// <summary>Bytes the header and every frame take: what a container must hold for a complete stream.</summary>
	public long StreamSize => HeaderSize + (long)FrameCount * FrameSize;

	enum ChannelType { Discrete, StereoPrimary, StereoSecondary }

	sealed class Channel
	{
		public ChannelType Type;
		public int CodedCount;
		public readonly byte[] Intensity = new byte[8];
		public readonly byte[] Scalefactors = new byte[128];
		public readonly byte[] Resolution = new byte[128];
		public readonly byte[] Noises = new byte[128];
		public int NoiseCount, ValidCount;
		public readonly float[] Gain = new float[128];
		public readonly float[][] Spectra = [new float[128], new float[128], new float[128], new float[128], new float[128], new float[128], new float[128], new float[128]];
		public readonly float[] Temp = new float[128];
		public readonly float[] Previous = new float[128];
		public readonly float[][] Wave = [new float[128], new float[128], new float[128], new float[128], new float[128], new float[128], new float[128], new float[128]];
	}

	readonly byte[] athCurve = new byte[128];
	readonly byte[] cipher = new byte[256];
	readonly Channel[] channels;
	readonly byte[] frame;
	uint random = 1;

	static int U16( ReadOnlySpan<byte> d, int at ) => BinaryPrimitives.ReadUInt16BigEndian( d[at..] );
	static uint U32( ReadOnlySpan<byte> d, int at ) => BinaryPrimitives.ReadUInt32BigEndian( d[at..] );
	static uint Tag( ReadOnlySpan<byte> d, int at ) => at + 4 <= d.Length ? U32( d, at ) & 0x7F7F7F7F : 0;

	/// <summary>True if the bytes start with an HCA signature (masked or not).</summary>
	public static bool IsHca( ReadOnlySpan<byte> data ) => data.Length >= 8 && Tag( data, 0 ) == 0x48434100;

	/// <summary>CRC-16 (polynomial 0x8005) as HCA uses it: a header or frame including its stored CRC sums to 0.</summary>
	public static ushort Crc16( ReadOnlySpan<byte> data )
	{
		int sum = 0;
		foreach ( byte b in data ) sum = ((sum << 8) & 0xFFFF) ^ CrcTable[(sum >> 8) ^ b];
		return (ushort)sum;
	}

	/// <summary>The key a type-56 cipher really uses, once an AWB's subkey has scrambled the game's key (vgmstream hca_decoder.c).</summary>
	public static ulong MixKey( ulong keycode, ushort subkey ) =>
		subkey == 0 ? keycode : keycode * (((ulong)subkey << 16) | (ushort)(~subkey + 2));

	/// <summary>
	/// Parses and validates the header (<paramref name="data"/> needs at least <see cref="HeaderSize"/> bytes) and builds
	/// the cipher table. <paramref name="keycode"/> and <paramref name="subkey"/> only matter for cipher 56.
	/// </summary>
	public HcaDecoder( ReadOnlySpan<byte> data, ulong keycode = 0, ushort subkey = 0 )
	{
		if ( !IsHca( data ) ) throw new InvalidDataException( "Not an HCA stream." );
		Version = U16( data, 4 );
		HeaderSize = U16( data, 6 );
		if ( Version is not (0x0101 or 0x0102 or 0x0103 or 0x0200 or 0x0300) ) throw new InvalidDataException( $"Unknown HCA version {Version:X4}." );
		if ( data.Length < HeaderSize ) throw new InvalidDataException( "HCA header cut short." );
		if ( Crc16( data[..HeaderSize] ) != 0 ) throw new InvalidDataException( "HCA header checksum mismatch." );

		int at = 8, size = HeaderSize - 8;
		if ( size >= 0x10 && Tag( data, at ) == 0x666D7400 ) // "fmt\0"
		{
			Channels = data[at + 4];
			SampleRate = data[at + 5] << 16 | data[at + 6] << 8 | data[at + 7];
			FrameCount = (int)U32( data, at + 8 );
			EncoderDelay = U16( data, at + 12 );
			EncoderPadding = U16( data, at + 14 );
			at += 0x10; size -= 0x10;
		}
		else throw new InvalidDataException( "HCA without fmt chunk." );

		if ( size >= 0x10 && Tag( data, at ) == 0x636F6D70 ) // "comp"
		{
			FrameSize = U16( data, at + 4 );
			MinResolution = data[at + 6];
			MaxResolution = data[at + 7];
			TrackCount = data[at + 8];
			ChannelConfig = data[at + 9];
			TotalBandCount = data[at + 10];
			BaseBandCount = data[at + 11];
			StereoBandCount = data[at + 12];
			BandsPerHfrGroup = data[at + 13];
			MsStereo = data[at + 14];
			at += 0x10; size -= 0x10;
		}
		else if ( size >= 0x0C && Tag( data, at ) == 0x64656300 ) // "dec\0" (v1.x)
		{
			FrameSize = U16( data, at + 4 );
			MinResolution = data[at + 6];
			MaxResolution = data[at + 7];
			TotalBandCount = data[at + 8] + 1;
			BaseBandCount = data[at + 9] + 1;
			TrackCount = data[at + 10] >> 4;
			ChannelConfig = data[at + 10] & 15;
			StereoType = data[at + 11];
			if ( StereoType == 0 ) BaseBandCount = TotalBandCount;
			StereoBandCount = TotalBandCount - BaseBandCount;
			at += 0x0C; size -= 0x0C;
		}
		else throw new InvalidDataException( "HCA without comp/dec chunk." );

		if ( size >= 0x08 && Tag( data, at ) == 0x76627200 ) { at += 8; size -= 8; } // "vbr\0", v1.x only, never seen
		if ( size >= 0x06 && Tag( data, at ) == 0x61746800 ) { AthType = U16( data, at + 4 ); at += 6; size -= 6; } // "ath\0"
		else AthType = Version < 0x0200 ? 1 : 0;
		if ( size >= 0x10 && Tag( data, at ) == 0x6C6F6F70 ) // "loop"
		{
			Loops = true;
			LoopStartFrame = (int)U32( data, at + 4 );
			LoopEndFrame = (int)U32( data, at + 8 );
			LoopStartDelay = U16( data, at + 12 );
			LoopEndPadding = U16( data, at + 14 );
			if ( LoopStartFrame < 0 || LoopStartFrame > LoopEndFrame || LoopEndFrame >= FrameCount ) throw new InvalidDataException( "Bad HCA loop." );
			at += 0x10; size -= 0x10;
		}
		if ( size >= 0x06 && Tag( data, at ) == 0x63697068 ) { CipherType = U16( data, at + 4 ); at += 6; size -= 6; } // "ciph"
		if ( size >= 0x08 && Tag( data, at ) == 0x72766100 ) { RvaVolume = BitConverter.UInt32BitsToSingle( U32( data, at + 4 ) ); at += 8; size -= 8; } // "rva\0"
		if ( size >= 0x05 && Tag( data, at ) == 0x636F6D6D ) // "comm"
		{
			int n = data[at + 4];
			if ( n > size ) throw new InvalidDataException( "Bad HCA comment." );
			Comment = System.Text.Encoding.Latin1.GetString( data.Slice( at + 5, n ) ).TrimEnd( '\0' );
		}

		if ( Channels is < 1 or > 16 || FrameCount <= 0 || SampleRate is < 1 or > 0x7FFFFF ) throw new InvalidDataException( "Bad HCA fmt." );
		if ( FrameSize is < 8 or > 0xFFFF ) throw new InvalidDataException( "Bad HCA frame size (VBR isn't supported)." );
		if ( Version <= 0x0200 ? MinResolution != 1 || MaxResolution != 15 : MinResolution > MaxResolution || MaxResolution > 15 )
			throw new InvalidDataException( "Bad HCA resolution." );
		if ( TrackCount == 0 ) TrackCount = 1;
		if ( TrackCount > Channels ) throw new InvalidDataException( "Bad HCA track count." );
		if ( TotalBandCount is 0 or > 128 || BaseBandCount + StereoBandCount > TotalBandCount || BaseBandCount + StereoBandCount == 0
			|| StereoBandCount > BaseBandCount || BandsPerHfrGroup > 128 )
			throw new InvalidDataException( "Bad HCA band counts." );
		int rest = TotalBandCount - BaseBandCount - StereoBandCount;
		HfrGroupCount = BandsPerHfrGroup > 0 ? (rest + BandsPerHfrGroup - 1) / BandsPerHfrGroup : 0;

		var types = ChannelTypes( Channels, TrackCount, ChannelConfig, StereoBandCount );
		channels = new Channel[Channels];
		for ( int c = 0; c < Channels; c++ )
			channels[c] = new Channel { Type = types[c], CodedCount = BaseBandCount + (types[c] == ChannelType.StereoSecondary ? 0 : StereoBandCount) };

		if ( AthType == 1 )
		{
			uint acc = 0;
			for ( int i = 0; i < 128; i++ )
			{
				acc += (uint)SampleRate;
				uint index = acc >> 13;
				if ( index >= 654 ) { athCurve.AsSpan( i ).Fill( 0xFF ); break; }
				athCurve[i] = AthBaseCurve[index];
			}
		}
		else if ( AthType != 0 ) throw new InvalidDataException( "Bad HCA ATH type." );

		CipherTable( CipherType, MixKey( keycode, subkey ) ).CopyTo( cipher, 0 );
		frame = new byte[FrameSize + 4]; // +4: the bit reader looks at 32-bit windows
	}

	static ChannelType[] ChannelTypes( int channels, int tracks, int config, int stereoBands )
	{
		var types = new ChannelType[channels];
		int per = channels / tracks;
		if ( stereoBands <= 0 || per <= 1 ) return types;
		const ChannelType P = ChannelType.StereoPrimary, S = ChannelType.StereoSecondary, D = ChannelType.Discrete;
		ChannelType[] layout = per switch
		{
			2 => [P, S],
			3 => [P, S, D],
			4 => config == 0 ? [P, S, P, S] : [P, S, D, D],
			5 => config <= 2 ? [P, S, D, P, S] : [P, S, D, D, D],
			6 => [P, S, D, D, P, S],
			7 => [P, S, D, D, P, S, D],
			8 => [P, S, D, D, P, S, P, S],
			_ => new ChannelType[per],
		};
		for ( int t = 0; t < tracks; t++ ) layout.CopyTo( types, t * per );
		return types;
	}

	/// <summary>
	/// The byte substitution that decrypts frames of cipher <paramref name="type"/> (0 none, 1 fixed, 56 keyed; a type-56
	/// stream with key 0 is unencrypted). <paramref name="keycode"/> is the key after <see cref="MixKey"/>.
	/// </summary>
	public static byte[] CipherTable( int type, ulong keycode )
	{
		var cipher = new byte[256];
		for ( int i = 0; i < 256; i++ ) cipher[i] = (byte)i;
		if ( type == 0 || (type == 56 && keycode == 0) ) return cipher;
		if ( type == 1 )
		{
			int v = 0;
			for ( int i = 1; i < 255; i++ )
			{
				v = (v * 13 + 11) & 0xFF;
				if ( v is 0 or 0xFF ) v = (v * 13 + 11) & 0xFF;
				cipher[i] = (byte)v;
			}
			return cipher;
		}
		if ( type != 56 ) throw new InvalidDataException( $"Unknown HCA cipher {type}." );

		static void Nibbles( Span<byte> r, byte key )
		{
			int mul = ((key & 1) << 3) | 5, add = (key & 0xE) | 1;
			key >>= 4;
			for ( int i = 0; i < 16; i++ ) { key = (byte)((key * mul + add) & 0xF); r[i] = key; }
		}
		if ( keycode != 0 ) keycode--;
		var kc = new byte[7];
		for ( int r = 0; r < 7; r++ ) { kc[r] = (byte)keycode; keycode >>= 8; }
		byte[] seed =
		[
			kc[1], (byte)(kc[1] ^ kc[6]), (byte)(kc[2] ^ kc[3]), kc[2], (byte)(kc[2] ^ kc[1]), (byte)(kc[3] ^ kc[4]), kc[3], (byte)(kc[3] ^ kc[2]),
			(byte)(kc[4] ^ kc[5]), kc[4], (byte)(kc[4] ^ kc[3]), (byte)(kc[5] ^ kc[6]), kc[5], (byte)(kc[5] ^ kc[4]), (byte)(kc[6] ^ kc[1]), kc[6],
		];
		var rowNibbles = new byte[16];
		var colNibbles = new byte[16];
		var table = new byte[256];
		Nibbles( rowNibbles, kc[0] );
		for ( int r = 0; r < 16; r++ )
		{
			Nibbles( colNibbles, seed[r] );
			for ( int c = 0; c < 16; c++ ) table[r * 16 + c] = (byte)(rowNibbles[r] << 4 | colNibbles[c]);
		}
		for ( int i = 0, x = 0, pos = 1; i < 256; i++ )
		{
			x = (x + 17) & 0xFF;
			if ( table[x] is not (0 or 0xFF) ) cipher[pos++] = table[x];
		}
		cipher[0] = 0;
		cipher[255] = 0xFF;
		return cipher;
	}

	/// <summary>clHCA's bit reader: most significant bit first; a read running past the frame gives 0.</summary>
	struct Bits( byte[] data, int sizeInBytes )
	{
		readonly int size = sizeInBytes * 8;
		public int Bit;

		public readonly int Peek( int count )
		{
			if ( count <= 0 || Bit > size || count > size - Bit ) return 0;
			int at = Bit >> 3;
			uint window = (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);
			return (int)((window << (Bit & 7)) >> (32 - count));
		}

		public int Read( int count ) { int v = Peek( count ); Bit += count; return v; }
	}

	/// <summary>Back to the state before the first frame (overlap buffers and noise generator), e.g. before a seek.</summary>
	public void Reset()
	{
		random = 1;
		foreach ( var ch in channels ) Array.Clear( ch.Previous );
	}

	/// <summary>
	/// A copy of the state carried from frame to frame (noise generator, IMDCT overlap). Restoring it later and decoding
	/// the same next frame gives exactly the same samples, e.g. when a loop jumps back.
	/// </summary>
	public HcaDecoderState SaveState()
	{
		var previous = new float[channels.Length][];
		for ( int c = 0; c < channels.Length; c++ )
		{
			previous[c] = new float[channels[c].Previous.Length];
			Array.Copy( channels[c].Previous, previous[c], previous[c].Length );
		}
		return new HcaDecoderState( random, previous );
	}

	/// <summary>Puts back a state from <see cref="SaveState"/> of this decoder; the next frame decoded continues from there.</summary>
	public void RestoreState( HcaDecoderState state )
	{
		random = state.Random;
		for ( int c = 0; c < channels.Length; c++ ) state.Previous[c].CopyTo( channels[c].Previous, 0 );
	}

	/// <summary>
	/// Decodes one frame (<see cref="FrameSize"/> bytes) into 1024 interleaved float samples a channel, nominally in
	/// [-1, 1]. Frames must be fed in order (the IMDCT overlaps neighbours). Throws on a sync/checksum/unpack error; a
	/// wrong key shows up as unpack errors.
	/// </summary>
	public void DecodeFrame( ReadOnlySpan<byte> data, Span<float> output )
	{
		data[..FrameSize].CopyTo( frame );
		if ( frame[0] != 0xFF || frame[1] != 0xFF ) throw new InvalidDataException( "HCA frame out of sync." );
		if ( Crc16( frame.AsSpan( 0, FrameSize ) ) != 0 ) throw new InvalidDataException( "HCA frame checksum mismatch." );
		if ( CipherType != 0 )
			for ( int i = 0; i < FrameSize; i++ ) frame[i] = cipher[frame[i]];

		var bits = new Bits( frame, FrameSize ) { Bit = 16 };
		uint noiseLevel = (uint)bits.Read( 9 ) << 8;
		noiseLevel -= (uint)bits.Read( 7 );
		foreach ( var ch in channels )
		{
			UnpackScalefactors( ch, ref bits );
			UnpackIntensity( ch, ref bits );
			CalculateResolution( ch, noiseLevel );
			for ( int i = 0; i < ch.CodedCount; i++ )
				ch.Gain[i] = ScalingTable[ch.Scalefactors[i]] * RangeTable[ch.Resolution[i]];
		}
		for ( int sub = 0; sub < 8; sub++ )
			foreach ( var ch in channels ) Dequantize( ch, ref bits, ch.Spectra[sub] );

		int hfrChannels = (ChannelConfig & 0x80) != 0 ? 1 : Channels; // ambisonics (v3.02+)
		for ( int sub = 0; sub < 8; sub++ )
		{
			for ( int c = 0; c < hfrChannels; c++ )
			{
				ReconstructNoise( channels[c], channels[c].Spectra[sub] );
				ReconstructHighFrequency( channels[c], channels[c].Spectra[sub] );
			}
			if ( StereoBandCount > 0 )
				for ( int c = 0; c < Channels - 1; c++ )
					if ( channels[c].Type == ChannelType.StereoPrimary )
						JointStereo( channels[c], channels[c + 1], sub );
			foreach ( var ch in channels ) Imdct( ch, sub );
		}

		for ( int sub = 0, o = 0; sub < 8; sub++ )
			for ( int i = 0; i < 128; i++ )
				for ( int c = 0; c < Channels; c++ )
					output[o++] = channels[c].Wave[sub][i];
	}

	void UnpackScalefactors( Channel ch, ref Bits bits )
	{
		int cs = ch.CodedCount;
		int deltaBits = bits.Read( 3 );
		int hs = ch.Type == ChannelType.StereoSecondary || HfrGroupCount == 0 || Version <= 0x0200 ? 0 : HfrGroupCount;
		int count = cs + hs;
		var sf = ch.Scalefactors;
		if ( deltaBits >= 6 )
		{
			for ( int i = 0; i < count; i++ ) sf[i] = (byte)bits.Read( 6 );
		}
		else if ( deltaBits > 0 )
		{
			int expected = (1 << deltaBits) - 1, value = bits.Read( 6 );
			sf[0] = (byte)value;
			for ( int i = 1; i < count; i++ )
			{
				int delta = bits.Read( deltaBits );
				if ( delta == expected ) value = bits.Read( 6 );
				else
				{
					value += delta - (expected >> 1);
					if ( value is < 0 or >= 64 ) throw new InvalidDataException( "HCA scalefactor out of range (wrong key?)." );
				}
				sf[i] = (byte)value;
			}
		}
		else
		{
			Array.Clear( sf );
		}
		for ( int i = hs; i > 0; i-- ) sf[127 - hs + i] = sf[cs - 1 + i]; // v3.0 HFR scales live at the end
	}

	void UnpackIntensity( Channel ch, ref Bits bits )
	{
		if ( ch.Type == ChannelType.StereoSecondary )
		{
			int value = bits.Peek( 4 );
			if ( Version <= 0x0200 )
			{
				ch.Intensity[0] = (byte)value;
				if ( value < 15 )
				{
					bits.Bit += 4;
					for ( int i = 1; i < 8; i++ ) ch.Intensity[i] = (byte)bits.Read( 4 );
				}
			}
			else if ( value < 15 )
			{
				bits.Bit += 4;
				int deltaBits = bits.Read( 2 );
				ch.Intensity[0] = (byte)value;
				if ( deltaBits == 3 )
				{
					for ( int i = 1; i < 8; i++ ) ch.Intensity[i] = (byte)bits.Read( 4 );
				}
				else
				{
					int max = (2 << deltaBits) - 1, width = deltaBits + 1;
					for ( int i = 1; i < 8; i++ )
					{
						int delta = bits.Read( width );
						if ( delta == max ) value = bits.Read( 4 );
						else
						{
							value = (value - (max >> 1) + delta) & 0xFF;
							if ( value > 15 ) throw new InvalidDataException( "HCA intensity out of range (wrong key?)." );
						}
						ch.Intensity[i] = (byte)value;
					}
				}
			}
			else
			{
				bits.Bit += 4;
				ch.Intensity.AsSpan().Fill( 7 );
			}
		}
		else if ( Version <= 0x0200 )
		{
			for ( int i = 0; i < HfrGroupCount; i++ ) ch.Scalefactors[128 - HfrGroupCount + i] = (byte)bits.Read( 6 );
		}
	}

	void CalculateResolution( Channel ch, uint noiseLevel )
	{
		int noise = 0, valid = 0;
		for ( int i = 0; i < ch.CodedCount; i++ )
		{
			int resolution = 0, sf = ch.Scalefactors[i];
			if ( sf > 0 )
			{
				int position = athCurve[i] + (int)((noiseLevel + (uint)i) >> 8) + 1 - ((5 * sf) >> 1);
				resolution = position < 0 ? 15 : position <= 65 ? InvertTable[position] : 0;
				resolution = Math.Clamp( resolution, MinResolution, MaxResolution );
				if ( resolution < 1 ) ch.Noises[noise++] = (byte)i;
				else ch.Noises[127 - valid++] = (byte)i;
			}
			ch.Resolution[i] = (byte)resolution;
		}
		Array.Clear( ch.Resolution, ch.CodedCount, 128 - ch.CodedCount );
		ch.NoiseCount = noise;
		ch.ValidCount = valid;
	}

	static void Dequantize( Channel ch, ref Bits bits, float[] spectra )
	{
		for ( int i = 0; i < ch.CodedCount; i++ )
		{
			int resolution = ch.Resolution[i], width = MaxBitTable[resolution], code = bits.Read( width );
			float value;
			if ( resolution > 7 )
			{
				int signed = (1 - ((code & 1) << 1)) * (code >> 1); // sign in the lowest bit
				if ( signed == 0 ) bits.Bit--; // zero has no sign bit
				value = signed;
			}
			else
			{
				int index = (resolution << 4) + code;
				bits.Bit += ReadBitTable[index] - width;
				value = ReadValTable[index];
			}
			spectra[i] = ch.Gain[i] * value;
		}
		Array.Clear( spectra, ch.CodedCount, 128 - ch.CodedCount );
	}

	void ReconstructNoise( Channel ch, float[] spectra )
	{
		if ( MinResolution > 0 || ch.ValidCount == 0 || ch.NoiseCount == 0 ) return;
		if ( MsStereo != 0 && ch.Type != ChannelType.StereoPrimary ) return;
		for ( int i = 0; i < ch.NoiseCount; i++ )
		{
			random = 0x343FD * random + 0x269EC3;
			int index = 128 - ch.ValidCount + (int)(((random >> 16) & 0x7FFF) * (uint)ch.ValidCount >> 15);
			int target = ch.Noises[i], source = ch.Noises[index];
			int scale = Math.Max( ch.Scalefactors[target] - ch.Scalefactors[source] + 62, 0 );
			spectra[target] = ScaleConversionTable[scale] * spectra[source];
		}
	}

	void ReconstructHighFrequency( Channel ch, float[] spectra )
	{
		if ( BandsPerHfrGroup == 0 || ch.Type == ChannelType.StereoSecondary ) return;
		int high = StereoBandCount + BaseBandCount, low = high - 1, scales = 128 - HfrGroupCount;
		int limit = Version <= 0x0200 ? HfrGroupCount : HfrGroupCount >> 1;
		for ( int group = 0; group < HfrGroupCount; group++ )
		{
			int step = group < limit ? -1 : 1;
			for ( int i = 0; i < BandsPerHfrGroup; i++ )
			{
				if ( high >= TotalBandCount || low < 0 ) break;
				int scale = Math.Max( ch.Scalefactors[scales + group] - ch.Scalefactors[low] + 63, 0 );
				spectra[high++] = ScaleConversionTable[scale] * spectra[low];
				low += step;
			}
		}
		spectra[high - 1] = 0;
	}

	void JointStereo( Channel left, Channel right, int sub )
	{
		float[] l = left.Spectra[sub], r = right.Spectra[sub];
		float ratioL = IntensityRatioTable[right.Intensity[sub]], ratioR = 2.0f - ratioL;
		for ( int band = BaseBandCount; band < TotalBandCount; band++ )
		{
			float v = l[band];
			l[band] = v * ratioL;
			r[band] = v * ratioR;
		}
		if ( MsStereo == 0 ) return;
		const float half = 0.707106769084930419921875f;
		for ( int band = 0; band < BaseBandCount; band++ )
		{
			float a = l[band], b = r[band];
			l[band] = (a + b) * half;
			r[band] = (a - b) * half;
		}
	}

	static void Imdct( Channel ch, int sub )
	{
		float[] from = ch.Spectra[sub], to = ch.Temp;
		for ( int stage = 0, count1 = 1, count2 = 64; stage < 7; stage++, count1 <<= 1, count2 >>= 1 )
		{
			int s = 0, d1 = 0, d2 = count2;
			for ( int j = 0; j < count1; j++, d1 += count2, d2 += count2 )
				for ( int k = 0; k < count2; k++ )
				{
					float a = from[s++], b = from[s++];
					to[d1++] = a + b;
					to[d2++] = a - b;
				}
			(from, to) = (to, from);
		}
		for ( int stage = 0, count1 = 64, count2 = 1; stage < 7; stage++, count1 >>= 1, count2 <<= 1 )
		{
			int t = stage * 64, s1 = 0, s2 = count2, d1 = 0, d2 = count2 * 2 - 1;
			for ( int j = 0; j < count1; j++, s1 += count2, s2 += count2, d1 += count2, d2 += count2 * 3 )
				for ( int k = 0; k < count2; k++, t++ )
				{
					float a = from[s1++], b = from[s2++], sin = SinTable[t], cos = CosTable[t];
					to[d1++] = a * sin - b * cos;
					to[d2--] = a * cos + b * sin;
				}
			(from, to) = (to, from);
		}
		// 14 passes leave the result back in the spectra buffer.
		float[] dct = from, prev = ch.Previous, wave = ch.Wave[sub];
		for ( int i = 0; i < 64; i++ )
		{
			wave[i] = Window[i] * dct[i + 64] + prev[i];
			wave[i + 64] = Window[i + 64] * dct[127 - i] - prev[i + 64];
			prev[i] = Window[127 - i] * dct[63 - i];
			prev[i + 64] = Window[63 - i] * dct[i];
		}
	}

	/// <summary>
	/// Decodes a whole stream to interleaved 16-bit PCM, trimmed of the encoder delay and padding. Float to s16 is
	/// <c>(int)(f * 32768)</c> clamped to [-32768, 32767], exactly as clHCA's ReadSamples16. With
	/// <paramref name="stopAtLoopEnd"/> a looping stream ends at its loop end (CRI never plays the tail after it); frames
	/// past it are not decoded. A stream cut short decodes its missing frames as silence (see <see cref="HcaAudio.MissingFrames"/>).
	/// </summary>
	public static HcaAudio Decode( byte[] data, ulong keycode = 0, ushort subkey = 0, bool stopAtLoopEnd = false )
	{
		var hca = new HcaDecoder( data, keycode, subkey );
		int total = Math.Max( hca.SampleCount, 0 ), nch = hca.Channels;
		if ( stopAtLoopEnd && hca.Loops ) total = Math.Clamp( hca.LoopEndSample, 0, total );
		var output = new short[(long)total * nch];
		var block = new float[SamplesPerFrame * nch];
		int lastFrame = Math.Min( hca.FrameCount, (total + hca.EncoderDelay + SamplesPerFrame - 1) / SamplesPerFrame );
		int missing = 0;
		for ( int f = 0; f < lastFrame; f++ )
		{
			int at = hca.HeaderSize + f * hca.FrameSize;
			if ( at + hca.FrameSize > data.Length ) { missing = lastFrame - f; break; } // cut short: the rest stays silent
			hca.DecodeFrame( data.AsSpan( at, hca.FrameSize ), block );
			int first = f * SamplesPerFrame - hca.EncoderDelay;
			for ( int i = 0; i < SamplesPerFrame; i++ )
			{
				int sample = first + i;
				if ( sample < 0 || sample >= total ) continue;
				for ( int c = 0; c < nch; c++ )
				{
					int v = (int)(block[i * nch + c] * 32768.0f); // truncates toward zero, like clHCA_ReadSamples16
					output[sample * nch + c] = (short)Math.Clamp( v, short.MinValue, short.MaxValue );
				}
			}
		}
		int loopStart = hca.Loops ? Math.Clamp( hca.LoopStartSample, 0, total ) : -1;
		int loopEnd = hca.Loops ? Math.Clamp( hca.LoopEndSample, 0, total ) : -1;
		return new HcaAudio( output, nch, hca.SampleRate, hca.Loops, loopStart, loopEnd, missing );
	}
}

/// <summary>A decoded HCA stream: interleaved 16-bit PCM plus the facts a player needs.</summary>
public sealed class HcaAudio
{
	/// <summary>Interleaved samples (channel order as stored; 5.1 is FL FR C LFE SL SR).</summary>
	public short[] Samples { get; }
	public int Channels { get; }
	public int SampleRate { get; }

	/// <summary>Sample frames (samples a channel).</summary>
	public int SampleCount => Samples.Length / Channels;

	/// <summary>True if the stream has a loop chunk.</summary>
	public bool Loops { get; }

	/// <summary>Loop start in sample frames, or -1.</summary>
	public int LoopStart { get; }

	/// <summary>Loop end in sample frames (exclusive), or -1. Playback should loop [LoopStart, LoopEnd) and never play past it.</summary>
	public int LoopEnd { get; }

	/// <summary>Frames the container was too short for; they decode as silence. 0 for every Shadow Generations stream.</summary>
	public int MissingFrames { get; }

	public double Duration => (double)SampleCount / SampleRate;

	public HcaAudio( short[] samples, int channels, int sampleRate, bool loops, int loopStart, int loopEnd, int missingFrames = 0 )
	{
		Samples = samples;
		Channels = channels;
		SampleRate = sampleRate;
		Loops = loops;
		LoopStart = loopStart;
		LoopEnd = loopEnd;
		MissingFrames = missingFrames;
	}

	/// <summary>Little-endian PCM16 bytes of frames [<paramref name="firstFrame"/>, +<paramref name="frameCount"/>) (all by default), as SoundFile.FromPcm wants them.</summary>
	public byte[] ToPcm16Bytes( int firstFrame = 0, int frameCount = -1 )
	{
		if ( frameCount < 0 ) frameCount = SampleCount - firstFrame;
		if ( firstFrame < 0 || frameCount < 0 || firstFrame + frameCount > SampleCount )
			throw new ArgumentOutOfRangeException( nameof( frameCount ), $"frames [{firstFrame}, +{frameCount}) outside 0..{SampleCount}" );
		var bytes = new byte[(long)frameCount * Channels * 2];
		int at = firstFrame * Channels;
		for ( int i = 0, o = 0; i < frameCount * Channels; i++, o += 2 )
			BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( o ), Samples[at + i] );
		return bytes;
	}
}

/// <summary>Decoder state between two frames (see <see cref="HcaDecoder.SaveState"/>).</summary>
public sealed class HcaDecoderState
{
	internal readonly uint Random;
	internal readonly float[][] Previous;
	internal HcaDecoderState( uint random, float[][] previous ) { Random = random; Previous = previous; }
}

/// <summary>
/// Incremental HCA decoding to interleaved 16-bit PCM, for streaming long waves (BGM, up to 10.5 M sample frames in
/// SxSG) without decoding them whole. Reading from the start without seeking returns exactly the samples of
/// <see cref="HcaDecoder.Decode"/>, and so does jumping back to <see cref="LoopStart"/> once the reader has passed it
/// (the decoder state is saved there). Other seeks backwards, or forwards by more than <see cref="ExactSkipFrames"/>
/// frames, restart the decoder one frame before the target to prime the overlap; the noise-filled bands then differ
/// from a continuous decode (same spectrum, different noise; vgmstream's HCA seeks do the same). One reader per voice;
/// not thread-safe.
/// </summary>
public sealed class HcaPcmReader : IPcmReader
{
	/// <summary>Forward seeks up to this many frames decode every frame in between, staying bit-exact.</summary>
	public const int ExactSkipFrames = 32;

	readonly byte[] data;
	readonly HcaDecoder hca;
	readonly float[] block;
	readonly short[] frame;
	int frameIndex = -1, nextFrame;
	readonly int loopFrame = -1;
	HcaDecoderState loopState;

	public HcaDecoder Header => hca;
	public int Channels => hca.Channels;
	public int SampleRate => hca.SampleRate;

	/// <summary>Sample frames in the stream (including any tail after a loop end).</summary>
	public int SampleCount { get; }

	public bool Loops => hca.Loops;
	public int LoopStart => hca.Loops ? Math.Clamp( hca.LoopStartSample, 0, SampleCount ) : -1;
	public int LoopEnd => hca.Loops ? Math.Clamp( hca.LoopEndSample, 0, SampleCount ) : -1;

	/// <summary>Next sample frame <see cref="Read"/> returns.</summary>
	public int Position { get; private set; }

	public HcaPcmReader( byte[] data, ulong keycode = 0, ushort subkey = 0 )
	{
		this.data = data;
		hca = new HcaDecoder( data, keycode, subkey );
		SampleCount = Math.Max( hca.SampleCount, 0 );
		block = new float[HcaDecoder.SamplesPerFrame * hca.Channels];
		frame = new short[HcaDecoder.SamplesPerFrame * hca.Channels];
		if ( hca.Loops ) loopFrame = (LoopStart + hca.EncoderDelay) / HcaDecoder.SamplesPerFrame;
	}

	/// <summary>Moves the read position (sample frames, clamped to the stream); decoding catches up on the next read.</summary>
	public void Seek( int sampleFrame ) => Position = Math.Clamp( sampleFrame, 0, SampleCount );

	/// <summary>
	/// Fills <paramref name="output"/> with up to <c>output.Length / Channels</c> sample frames, stopping at
	/// <paramref name="end"/> (sample frames, exclusive; -1 = the stream's end; pass <see cref="LoopEnd"/> to stop there).
	/// Returns the sample frames written; 0 at the end.
	/// </summary>
	public int Read( Span<short> output, int end = -1 )
	{
		int nch = hca.Channels;
		int stop = end < 0 ? SampleCount : Math.Min( end, SampleCount );
		int want = output.Length / nch, done = 0;
		while ( done < want && Position < stop )
		{
			int raw = Position + hca.EncoderDelay;
			int f = raw / HcaDecoder.SamplesPerFrame, offset = raw % HcaDecoder.SamplesPerFrame;
			if ( f != frameIndex ) Load( f );
			int n = Math.Min( Math.Min( HcaDecoder.SamplesPerFrame - offset, want - done ), stop - Position );
			frame.AsSpan( offset * nch, n * nch ).CopyTo( output.Slice( done * nch ) );
			done += n;
			Position += n;
		}
		return done;
	}

	void Load( int f )
	{
		if ( f < nextFrame || f > nextFrame + ExactSkipFrames )
		{
			if ( f == loopFrame && loopState != null )
			{
				// Back to the loop start: resume from the state saved the first time through.
				hca.RestoreState( loopState );
				nextFrame = f;
			}
			else
			{
				// Restart one frame early: that frame primes the overlap buffers and is thrown away.
				hca.Reset();
				nextFrame = Math.Max( 0, f - 1 );
			}
		}
		while ( nextFrame <= f )
		{
			if ( nextFrame == loopFrame && loopState == null ) loopState = hca.SaveState();
			int at = hca.HeaderSize + nextFrame * hca.FrameSize;
			bool present = nextFrame < hca.FrameCount && at + hca.FrameSize <= data.Length;
			if ( present ) hca.DecodeFrame( data.AsSpan( at, hca.FrameSize ), block );
			if ( nextFrame == f )
			{
				if ( !present ) Array.Clear( frame );
				else
				{
					for ( int i = 0; i < block.Length; i++ )
						frame[i] = (short)Math.Clamp( (int)(block[i] * 32768.0f), short.MinValue, short.MaxValue );
				}
			}
			nextFrame++;
		}
		frameIndex = f;
	}
}
