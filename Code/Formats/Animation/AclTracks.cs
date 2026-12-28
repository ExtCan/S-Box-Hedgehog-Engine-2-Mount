// Decoder for ACL 2.0 "compressed_tracks" (uniformly sampled qvvf transform tracks), ported to C# from the
// Animation Compression Library v2.0.6 (https://github.com/nfrechette/acl): core/impl/compressed_headers.h,
// core/hash.h, decompression/impl/transform_constant_track_cache.h, transform_animated_track_cache.h and
// math/vector4_packing.h, with the float operations of Realtime Math (https://github.com/nfrechette/rtm)
// quat_from_positive_w / vector_mul_add on x64. Only the decode-every-key path is ported (no seeking caches, no SIMD,
// no streaming database). Both libraries are MIT licensed:
//
// Copyright (c) 2017 Nicholas Frechette & Animation Compression Library contributors
// Copyright (c) 2018 Nicholas Frechette (Realtime Math)
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
namespace HedgehogEngine2.Formats.Animation;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;

/// <summary>ACL rotation storage (<c>rotation_format8</c>). SxSG uses only <see cref="QuatDropWVariable"/>.</summary>
public enum AclRotationFormat : byte
{
	QuatFull = 0,
	QuatDropWFull = 2,
	QuatDropWVariable = 3,
}

/// <summary>ACL translation/scale storage (<c>vector_format8</c>). SxSG uses only <see cref="Vector3Variable"/>.</summary>
public enum AclVectorFormat : byte
{
	Vector3Full = 0,
	Vector3Variable = 1,
}

/// <summary>Kind of one rotation, translation or scale sub-track (2 bits each in the packed type words).</summary>
public enum AclSubTrackType : byte
{
	/// <summary>Not stored: identity rotation, zero translation, or the clip's default scale.</summary>
	Default = 0,
	/// <summary>One value for the whole clip, stored as raw floats in the constant data.</summary>
	Constant = 1,
	/// <summary>A value per sample in the segment bit streams.</summary>
	Animated = 2,
}

/// <summary>One segment of an ACL clip: a run of samples sharing bit rates and segment range data.</summary>
public sealed class AclSegment
{
	public int Index { get; init; }
	public int StartSample { get; init; }
	public int SampleCount { get; init; }
	/// <summary>Bits of one sample of every animated sub-track (rotations, then translations, then scales).</summary>
	public int PoseBitSize { get; init; }
	public int RotationBitSize { get; init; }
	public int TranslationBitSize { get; init; }
	/// <summary>Start of the segment data, relative to the transform tracks header (buffer offset 0x20).</summary>
	public int DataOffset { get; init; }
	/// <summary>End of the segment data (formats, aligned range data, aligned bit stream), relative to the same header.</summary>
	public int EndOffset { get; init; }
}

/// <summary>
/// One ACL 2.0 <c>compressed_tracks</c> buffer (version 7, algorithm 0 "uniformly sampled", track type 12 "qvvf"),
/// as HE2 embeds them in <c>.anm.pxd</c> files. All values are little-endian; offsets in the transform header are
/// relative to that header (buffer offset 0x20).
/// <code>
/// 0x00 raw_buffer_header       u32 size (whole buffer), u32 hash = FNV-1a-32 of bytes [8, size)
/// 0x08 tracks_header           u32 tag 0xAC11AC11, u16 version 7, u8 algorithm 0, u8 track type 12,
///                              u32 numTracks, u32 numSamples, f32 sampleRate, u32 miscPacked
///      miscPacked: bit 0 has scale, bit 1 default scale (1 => 1.0, 0 => 0.0), bit 2 scale format, bit 3 translation
///                  format, bits 4-7 rotation format, bit 8 has database (streaming; unsupported), bit 31 metadata
/// 0x20 transform_tracks_header u32 numSegments, numAnimatedVariableSubTracks (rotations padded to 4 + translations +
///                              scales), numAnimated{Rotation,Translation,Scale}SubTracks, numConstant{R,T,S}Samples,
///                              databaseHeaderOffset, segmentHeadersOffset, subTrackTypesOffset, constantDataOffset,
///                              clipRangeDataOffset
/// 0x54 segment start samples   u32[numSegments + 1] (last 0xFFFFFFFF), only when numSegments &gt; 1
///      segment headers         {u32 poseBits, u32 rotationBits, u32 translationBits, u32 segmentDataOffset}
///      sub-track types         2 bits per track, 16 per u32, MSB first (0 default, 1 constant, 2 animated); one run of
///                              ceil(numTracks / 16) words for rotations, translations, then scales
///      constant data           rotations: drop-W formats in SOA groups of 4 (xxxx yyyy zzzz, last group = remainder),
///                              quatf_full as AOS float4; then translations and scales as AOS float3
///      clip range data         rotations: per group of 4 SOA {min x/y/z, extent x/y/z}; translations, scales: AOS
///                              {float3 min, float3 extent}; only for variable formats
///      segment data            u8 bits per component per variable sub-track (0, 3..19 or 32), align 2, segment range
///                              data (multi-segment clips only: rotations 24 B SOA u8 per group of 4, vectors 6 B each),
///                              align 4, big-endian bit stream of samples (sample k at bit k * poseBits)
/// </code>
/// A quantised value v (nbits 3..19) decodes as <c>v / (2^n - 1)</c>, then <c>* segmentExtent + segmentMin</c>
/// (u8 / 255, multi-segment only), then <c>* clipExtent + clipMin</c>; 0 bits = constant within the segment (16-bit
/// fixed point in the segment range bytes, clip range only); 32 bits = raw floats without any range. Rotations
/// rebuild <c>w = sqrt(|1 - x² - y² - z²|)</c>. The arithmetic follows ACL's x64 code (float32, multiply by
/// reciprocal, no fused multiply-add), so key values match ACL bit for bit before normalisation.
/// </summary>
public sealed class AclTransformTracks
{
	public const uint TracksTag = 0xAC11AC11;
	public const ushort SupportedVersion = 7;
	public const byte TrackTypeQvvf = 12;
	const int TransformHeaderOffset = 0x20;
	const int TransformHeaderSize = 0x34;

	static readonly float[] InverseMax = BuildInverseMax();

	readonly byte[] data;

	/// <summary>Absolute position of the buffer in the byte array it was read from.</summary>
	public int Start { get; }
	public int Size { get; }
	public uint Hash { get; }
	public ushort Version { get; }
	public byte Algorithm { get; }
	public byte TrackType { get; }
	public int TrackCount { get; }
	public int SampleCount { get; }
	public float SampleRate { get; }
	public uint MiscPacked { get; }

	public bool HasScale => (MiscPacked & 1) != 0;
	public float DefaultScale => ((MiscPacked >> 1) & 1) != 0 ? 1.0f : 0.0f;
	public AclVectorFormat ScaleFormat => (AclVectorFormat)((MiscPacked >> 2) & 1);
	public AclVectorFormat TranslationFormat => (AclVectorFormat)((MiscPacked >> 3) & 1);
	public AclRotationFormat RotationFormat => (AclRotationFormat)((MiscPacked >> 4) & 15);
	public bool HasDatabase => ((MiscPacked >> 8) & 1) != 0;
	public bool HasMetadata => (MiscPacked >> 31) != 0;

	/// <summary>(SampleCount - 1) / SampleRate, as ACL defines a clip's duration.</summary>
	public float Duration => SampleCount > 1 && SampleRate > 0 ? (SampleCount - 1) / SampleRate : 0;

	public int SegmentCount { get; }
	public int AnimatedVariableSubTrackCount { get; }
	public int AnimatedRotationCount { get; }
	public int AnimatedTranslationCount { get; }
	public int AnimatedScaleCount { get; }
	public int ConstantRotationCount { get; }
	public int ConstantTranslationCount { get; }
	public int ConstantScaleCount { get; }

	public AclSegment[] Segments { get; }
	public AclSubTrackType[] RotationTypes { get; }
	public AclSubTrackType[] TranslationTypes { get; }
	/// <summary>All <see cref="AclSubTrackType.Default"/> when the clip has no scale.</summary>
	public AclSubTrackType[] ScaleTypes { get; }

	/// <summary>True if every segment's data starts where the previous one ends (ACL writes them back to back).</summary>
	public bool SegmentsContiguous { get; }

	readonly int constantDataOffset, clipRangeOffset; // relative to the transform header

	bool RotationsVariable => RotationFormat == AclRotationFormat.QuatDropWVariable;
	bool TranslationsVariable => TranslationFormat == AclVectorFormat.Vector3Variable;
	bool ScalesVariable => HasScale && ScaleFormat == AclVectorFormat.Vector3Variable;
	int RotationsPadded => RotationsVariable ? (AnimatedRotationCount + 3) & ~3 : 0;

	/// <summary>True if <paramref name="offset"/> starts something that looks like a compressed_tracks buffer.</summary>
	public static bool IsAclBuffer( byte[] data, int offset ) =>
		offset >= 0 && offset + 0x20 <= data.Length && BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( offset + 8, 4 ) ) == TracksTag;

	/// <summary>
	/// Parses and validates the headers of the buffer at <paramref name="offset"/> (its size is the first u32). Checks
	/// the version, format, counts, segment table and, per segment, that the bit rates add up to the stored animated bit
	/// sizes and that the data fits; throws <see cref="InvalidDataException"/> or <see cref="NotSupportedException"/>.
	/// The hash is checked separately by <see cref="VerifyHash"/>. The object keeps a reference to
	/// <paramref name="data"/> for <see cref="Decode()"/>.
	/// </summary>
	public static AclTransformTracks Read( byte[] data, int offset ) => new( data, offset );

	AclTransformTracks( byte[] data, int offset )
	{
		this.data = data;
		Start = offset;
		if ( offset < 0 || offset + 0x20 + TransformHeaderSize > data.Length )
			throw new InvalidDataException( $"ACL buffer at 0x{offset:X} is outside the file" );
		long size = U32( offset );
		if ( size < 0x20 + TransformHeaderSize || offset + size > data.Length )
			throw new InvalidDataException( $"ACL buffer at 0x{offset:X} has a bad size {size}" );
		Size = (int)size;
		Hash = U32( offset + 4 );
		if ( U32( offset + 8 ) != TracksTag ) throw new InvalidDataException( $"ACL buffer at 0x{offset:X} has no compressed_tracks tag" );
		Version = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( offset + 12, 2 ) );
		Algorithm = data[offset + 14];
		TrackType = data[offset + 15];
		if ( Version != SupportedVersion ) throw new NotSupportedException( $"ACL version {Version} is not supported (only 7 = ACL 2.0)" );
		if ( Algorithm != 0 ) throw new NotSupportedException( $"ACL algorithm {Algorithm} is not supported (only uniformly sampled)" );
		if ( TrackType != TrackTypeQvvf ) throw new NotSupportedException( $"ACL track type {TrackType} is not supported (only qvvf transforms)" );
		TrackCount = Count( offset + 16, "track count" );
		SampleCount = Count( offset + 20, "sample count" );
		SampleRate = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( offset + 24, 4 ) );
		MiscPacked = U32( offset + 28 );
		if ( HasDatabase ) throw new NotSupportedException( "ACL clips split into a streaming database are not supported" );
		var rotationFormat = RotationFormat;
		if ( rotationFormat != AclRotationFormat.QuatFull && rotationFormat != AclRotationFormat.QuatDropWFull && rotationFormat != AclRotationFormat.QuatDropWVariable )
			throw new InvalidDataException( $"ACL rotation format {(int)rotationFormat} is unknown" );
		if ( TrackCount == 0 || SampleCount == 0 ) throw new InvalidDataException( "ACL buffer has no tracks or no samples" );
		if ( !(SampleRate > 0) || float.IsInfinity( SampleRate ) ) throw new InvalidDataException( $"ACL sample rate {SampleRate} is invalid" );

		int th = offset + TransformHeaderOffset;
		SegmentCount = Count( th, "segment count" );
		AnimatedVariableSubTrackCount = Count( th + 4, "variable sub-track count" );
		AnimatedRotationCount = Count( th + 8, "animated rotation count" );
		AnimatedTranslationCount = Count( th + 12, "animated translation count" );
		AnimatedScaleCount = Count( th + 16, "animated scale count" );
		ConstantRotationCount = Count( th + 20, "constant rotation count" );
		ConstantTranslationCount = Count( th + 24, "constant translation count" );
		ConstantScaleCount = Count( th + 28, "constant scale count" );
		int segmentHeaders = HeaderOffset( th + 36 );
		int subTrackTypes = HeaderOffset( th + 40 );
		constantDataOffset = HeaderOffset( th + 44 );
		clipRangeOffset = HeaderOffset( th + 48 );
		if ( SegmentCount == 0 || SegmentCount > SampleCount ) throw new InvalidDataException( $"ACL segment count {SegmentCount} is invalid for {SampleCount} samples" );

		int expectedVariable = RotationsPadded + (TranslationsVariable ? AnimatedTranslationCount : 0) + (ScalesVariable ? AnimatedScaleCount : 0);
		if ( AnimatedVariableSubTrackCount != expectedVariable )
			throw new InvalidDataException( $"ACL variable sub-track count {AnimatedVariableSubTrackCount} != {expectedVariable} (padded rotations + translations + scales)" );

		// Sub-track types: 2 bits per track, MSB first, 16 tracks per u32.
		int words = (TrackCount + 15) / 16;
		int typeRuns = HasScale ? 3 : 2;
		Need( th + subTrackTypes, (long)words * typeRuns * 4, "sub-track types" );
		RotationTypes = UnpackTypes( th + subTrackTypes, words );
		TranslationTypes = UnpackTypes( th + subTrackTypes + words * 4, words );
		ScaleTypes = HasScale ? UnpackTypes( th + subTrackTypes + words * 8, words ) : new AclSubTrackType[TrackCount];
		CheckTypeCounts( RotationTypes, ConstantRotationCount, AnimatedRotationCount, "rotation" );
		CheckTypeCounts( TranslationTypes, ConstantTranslationCount, AnimatedTranslationCount, "translation" );
		if ( HasScale ) CheckTypeCounts( ScaleTypes, ConstantScaleCount, AnimatedScaleCount, "scale" );
		else if ( ConstantScaleCount != 0 || AnimatedScaleCount != 0 ) throw new InvalidDataException( "ACL clip without scale has scale sub-tracks" );

		long constantSize = (long)ConstantRotationCount * (rotationFormat == AclRotationFormat.QuatFull ? 16 : 12) +
			(long)ConstantTranslationCount * 12 + (long)ConstantScaleCount * 12;
		Need( th + constantDataOffset, constantSize, "constant data" );
		long clipRangeSize = (RotationsVariable ? 24L * AnimatedRotationCount : 0) + (TranslationsVariable ? 24L * AnimatedTranslationCount : 0) +
			(ScalesVariable ? 24L * AnimatedScaleCount : 0);
		Need( th + clipRangeOffset, clipRangeSize, "clip range data" );

		// Segment start samples and headers.
		var starts = new int[SegmentCount + 1];
		if ( SegmentCount > 1 )
		{
			Need( th + TransformHeaderSize, (SegmentCount + 1) * 4L, "segment start indices" );
			for ( int s = 0; s <= SegmentCount; s++ ) starts[s] = (int)Math.Min( U32( th + TransformHeaderSize + 4 * s ), int.MaxValue );
			if ( U32( th + TransformHeaderSize + 4 * SegmentCount ) != 0xFFFFFFFF ) throw new InvalidDataException( "ACL segment start list is not terminated" );
		}
		starts[SegmentCount] = SampleCount;
		Need( th + segmentHeaders, SegmentCount * 16L, "segment headers" );

		bool multi = SegmentCount > 1;
		int bufferEnd = Size - TransformHeaderOffset; // relative to the transform header
		var segments = new AclSegment[SegmentCount];
		bool contiguous = true;
		for ( int s = 0; s < SegmentCount; s++ )
		{
			if ( starts[s] < 0 || starts[s] >= starts[s + 1] || (s == 0 && starts[0] != 0) )
				throw new InvalidDataException( $"ACL segment {s} has bad start samples {starts[s]}..{starts[s + 1]}" );
			int h = th + segmentHeaders + 16 * s;
			int count = starts[s + 1] - starts[s];
			int poseBits = Count( h, "pose bit size" ), rotationBits = Count( h + 4, "rotation bit size" ), translationBits = Count( h + 8, "translation bit size" );
			int dataOffset = HeaderOffset( h + 12 );
			long streamBits = (long)count * poseBits;
			if ( streamBits > int.MaxValue ) throw new InvalidDataException( $"ACL segment {s} has {streamBits} bits of samples" );
			long end = Align( (long)dataOffset + AnimatedVariableSubTrackCount, 2 ) + (multi ? 6L * AnimatedVariableSubTrackCount : 0);
			end = Align( end, 4 ) + (streamBits + 7) / 8;
			if ( end > bufferEnd ) throw new InvalidDataException( $"ACL segment {s} data ends at 0x{end:X}, past the buffer (0x{bufferEnd:X})" );
			segments[s] = new AclSegment
			{
				Index = s, StartSample = starts[s], SampleCount = count, PoseBitSize = poseBits, RotationBitSize = rotationBits,
				TranslationBitSize = translationBits, DataOffset = dataOffset, EndOffset = (int)end,
			};
			if ( s > 0 && segments[s - 1].EndOffset != dataOffset ) contiguous = false;
			CheckSegmentBits( segments[s], th + dataOffset, multi );
		}
		Segments = segments;
		SegmentsContiguous = contiguous;
	}

	/// <summary>Validates the per-segment bit rates and that they add up to the stored rotation/translation/pose bit sizes.</summary>
	void CheckSegmentBits( AclSegment segment, int formats, bool multi )
	{
		int nr = AnimatedRotationCount, nt = AnimatedTranslationCount, ns = AnimatedScaleCount;
		long rotationBits, translationBits, scaleBits;
		switch ( RotationFormat )
		{
			case AclRotationFormat.QuatFull: rotationBits = 128L * nr; break;
			case AclRotationFormat.QuatDropWFull: rotationBits = 96L * nr; break;
			default: rotationBits = SumBits( formats, nr, multi, segment.Index ); break;
		}
		int translationFormats = formats + RotationsPadded;
		translationBits = TranslationsVariable ? SumBits( translationFormats, nt, multi, segment.Index ) : 96L * nt;
		int scaleFormats = translationFormats + (TranslationsVariable ? nt : 0);
		scaleBits = !HasScale ? 0 : ScalesVariable ? SumBits( scaleFormats, ns, multi, segment.Index ) : 96L * ns;
		if ( rotationBits != segment.RotationBitSize || translationBits != segment.TranslationBitSize ||
			rotationBits + translationBits + scaleBits != segment.PoseBitSize )
			throw new InvalidDataException( $"ACL segment {segment.Index} bit sizes {segment.RotationBitSize}/{segment.TranslationBitSize}/{segment.PoseBitSize} " +
				$"do not match its bit rates ({rotationBits}/{translationBits}/{rotationBits + translationBits + scaleBits})" );
	}

	long SumBits( int formats, int count, bool multi, int segment )
	{
		long bits = 0;
		for ( int i = 0; i < count; i++ )
		{
			int n = data[formats + i];
			if ( n == 32 ) bits += 96;
			else if ( n == 0 ? !multi : n < 3 || n > 19 )
				throw new InvalidDataException( $"ACL segment {segment} sub-track {i} has an invalid bit rate {n}" );
			else bits += 3 * n;
		}
		return bits;
	}

	/// <summary>FNV-1a-32 of bytes [8, size), which ACL stores in the buffer header.</summary>
	public uint ComputeHash()
	{
		uint hash = 2166136261;
		int end = Start + Size;
		for ( int i = Start + 8; i < end; i++ ) hash = (hash ^ data[i]) * 16777619;
		return hash;
	}

	/// <summary>True if <see cref="ComputeHash"/> equals the stored hash (ACL's <c>is_valid(true)</c>).</summary>
	public bool VerifyHash() => ComputeHash() == Hash;

	/// <summary>
	/// Adds, for every segment and every animated variable sub-track, one count at index "bits per component" (0..32)
	/// of <paramref name="histogram"/> (length 33 or more).
	/// </summary>
	public void CountBitRates( long[] histogram )
	{
		int th = Start + TransformHeaderOffset;
		foreach ( var segment in Segments )
		{
			int formats = th + segment.DataOffset;
			if ( RotationsVariable )
				for ( int i = 0; i < AnimatedRotationCount; i++ ) histogram[data[formats + i]]++;
			int translations = formats + RotationsPadded;
			if ( TranslationsVariable )
				for ( int i = 0; i < AnimatedTranslationCount; i++ ) histogram[data[translations + i]]++;
			int scales = translations + (TranslationsVariable ? AnimatedTranslationCount : 0);
			if ( ScalesVariable )
				for ( int i = 0; i < AnimatedScaleCount; i++ ) histogram[data[scales + i]]++;
		}
	}

	/// <summary>Decodes every sample: a new array of <c>SampleCount * TrackCount</c> local transforms, sample-major.</summary>
	public BoneTransform[] Decode()
	{
		var output = new BoneTransform[(long)SampleCount * TrackCount];
		Decode( output, 0 );
		return output;
	}

	/// <summary>
	/// Decodes every sample into <paramref name="output"/> at <paramref name="offset"/>: sample s, track t goes to
	/// <c>offset + s * TrackCount + t</c>. Thread-safe: each call uses its own reader.
	/// </summary>
	public void Decode( BoneTransform[] output, int offset )
	{
		if ( offset < 0 || output.Length - (long)offset < (long)SampleCount * TrackCount )
			throw new ArgumentException( "ACL output array is too small" );
		var reader = new SampleReader( this );
		for ( int s = 0; s < SampleCount; s++ ) reader.Read( s, output.AsSpan( offset + s * TrackCount, TrackCount ) );
	}

	/// <summary>What decoding needs that is the same for the whole clip.</summary>
	sealed class ClipTables
	{
		public BoneTransform[] Constants;
		public int[] RotationTracks, TranslationTracks, ScaleTracks;
		public SubTrack[] Rotations, Translations, Scales;
	}

	ClipTables tables;

	/// <summary>Built by the first reader. Two threads may both build it; they build the same thing.</summary>
	ClipTables Tables => tables ??= BuildTables();

	ClipTables BuildTables()
	{
		var t = new ClipTables
		{
			Constants = ConstantPose(),
			RotationTracks = TracksOf( RotationTypes, AnimatedRotationCount ),
			TranslationTracks = TracksOf( TranslationTypes, AnimatedTranslationCount ),
			ScaleTracks = HasScale ? TracksOf( ScaleTypes, AnimatedScaleCount ) : Array.Empty<int>(),
		};
		int nr = t.RotationTracks.Length, nt = t.TranslationTracks.Length;
		t.Rotations = new SubTrack[nr];
		t.Translations = new SubTrack[nt];
		t.Scales = new SubTrack[t.ScaleTracks.Length];

		// Clip range data: rotations SOA per group of 4, then translations and scales AOS.
		int clipRotations = Start + TransformHeaderOffset + clipRangeOffset;
		if ( RotationsVariable )
		{
			for ( int j = 0; j < nr; j++ )
			{
				int group = j >> 2, lane = j & 3, groupSize = Math.Min( 4, nr - 4 * group );
				int p = clipRotations + 96 * group + 4 * lane;
				t.Rotations[j].ClipMin = new Vector3( F32( p ), F32( p + 4 * groupSize ), F32( p + 8 * groupSize ) );
				t.Rotations[j].ClipExtent = new Vector3( F32( p + 12 * groupSize ), F32( p + 16 * groupSize ), F32( p + 20 * groupSize ) );
			}
		}
		int clipTranslations = clipRotations + (RotationsVariable ? 24 * nr : 0);
		if ( TranslationsVariable ) ReadClipRanges( t.Translations, clipTranslations );
		int clipScales = clipTranslations + (TranslationsVariable ? 24 * nt : 0);
		if ( ScalesVariable ) ReadClipRanges( t.Scales, clipScales );
		return t;
	}

	/// <summary>
	/// Decodes single samples in any order straight from the compressed data, so a playing clip needs no decoded copy.
	/// Keeps the tables of the segment it read last. One reader belongs to one thread at a time.
	/// </summary>
	public sealed class SampleReader
	{
		readonly AclTransformTracks acl;
		readonly ClipTables clip;
		readonly SubTrack[] rotations, translations, scales;
		readonly bool rotationsVariable, translationsVariable, scalesVariable, multi;
		readonly int limit;
		int segmentIndex = -1, stream;

		public SampleReader( AclTransformTracks acl )
		{
			this.acl = acl;
			clip = acl.Tables;
			rotations = clip.Rotations.AsSpan().ToArray();
			translations = clip.Translations.AsSpan().ToArray();
			scales = clip.Scales.AsSpan().ToArray();
			rotationsVariable = acl.RotationsVariable;
			translationsVariable = acl.TranslationsVariable;
			scalesVariable = acl.ScalesVariable;
			multi = acl.SegmentCount > 1;
			limit = acl.Start + acl.Size;
		}

		/// <summary>
		/// All tracks of one sample. Default sub-tracks get identity / zero / the default scale; animated rotations are
		/// normalised after the W reconstruction (ACL returns exact keys unnormalised; quantisation can push |q| to ~1.04).
		/// </summary>
		public void Read( int sample, Span<BoneTransform> output )
		{
			if ( (uint)sample >= (uint)acl.SampleCount ) throw new ArgumentOutOfRangeException( nameof( sample ) );
			Enter( sample );
			var segment = acl.Segments[segmentIndex];
			clip.Constants.AsSpan().CopyTo( output );
			int bit = (sample - segment.StartSample) * segment.PoseBitSize;

			for ( int j = 0; j < rotations.Length; j++ )
			{
				Vector3 v;
				float w;
				if ( rotationsVariable )
				{
					v = rotations[j].Sample( acl, stream, limit, ref bit, multi );
					w = PositiveW( v.X, v.Y, v.Z );
				}
				else
				{
					v = acl.RawVector( stream, limit, ref bit );
					if ( acl.RotationFormat == AclRotationFormat.QuatFull )
					{
						w = acl.RawFloat( stream, limit, bit );
						bit += 32;
					}
					else w = PositiveW( v.X, v.Y, v.Z );
				}
				output[clip.RotationTracks[j]].Rotation = NormalizeKey( v.X, v.Y, v.Z, w );
			}

			for ( int j = 0; j < translations.Length; j++ )
				output[clip.TranslationTracks[j]].Position = translationsVariable
					? translations[j].Sample( acl, stream, limit, ref bit, multi )
					: acl.RawVector( stream, limit, ref bit );

			for ( int j = 0; j < scales.Length; j++ )
				output[clip.ScaleTracks[j]].Scale = scalesVariable
					? scales[j].Sample( acl, stream, limit, ref bit, multi )
					: acl.RawVector( stream, limit, ref bit );
		}

		/// <summary>Reads the bit rates and ranges of the segment holding a sample, unless they are here already.</summary>
		void Enter( int sample )
		{
			var segments = acl.Segments;
			if ( segmentIndex >= 0 && sample >= segments[segmentIndex].StartSample && sample < segments[segmentIndex].StartSample + segments[segmentIndex].SampleCount ) return;

			int next = segmentIndex + 1;
			if ( segmentIndex < 0 || next >= segments.Length || sample < segments[next].StartSample || sample >= segments[next].StartSample + segments[next].SampleCount )
			{
				int lo = 0, hi = segments.Length - 1;
				while ( lo < hi )
				{
					int mid = (lo + hi + 1) >> 1;
					if ( segments[mid].StartSample <= sample ) lo = mid;
					else hi = mid - 1;
				}
				next = lo;
			}
			segmentIndex = next;

			int nt = translations.Length;
			var data = acl.data;
			int formats = acl.Start + TransformHeaderOffset + segments[next].DataOffset;
			int range = acl.Start + (int)Align( formats + acl.AnimatedVariableSubTrackCount - acl.Start, 2 );
			stream = acl.Start + (int)Align( range + (multi ? 6 * acl.AnimatedVariableSubTrackCount : 0) - acl.Start, 4 );

			if ( rotationsVariable )
			{
				for ( int j = 0; j < rotations.Length; j++ )
				{
					int bits = data[formats + j];
					rotations[j].Bits = bits;
					if ( !multi || bits == 32 ) continue;
					int r = range + 24 * (j >> 2) + (j & 3); // SOA: min.xxxx min.yyyy min.zzzz extent.xxxx extent.yyyy extent.zzzz
					if ( bits == 0 )
					{
						// Constant in this segment: 16-bit fixed point spread over the lane's six range bytes.
						rotations[j].Constant = new Vector3( (float)(data[r] << 8 | data[r + 4]) * InverseU16,
							(float)(data[r + 8] << 8 | data[r + 12]) * InverseU16, (float)(data[r + 16] << 8 | data[r + 20]) * InverseU16 );
					}
					else
					{
						rotations[j].SegmentMin = new Vector3( data[r] * InverseU8, data[r + 4] * InverseU8, data[r + 8] * InverseU8 );
						rotations[j].SegmentExtent = new Vector3( data[r + 12] * InverseU8, data[r + 16] * InverseU8, data[r + 20] * InverseU8 );
					}
				}
			}
			int translationFormats = formats + acl.RotationsPadded;
			int translationRange = range + 6 * acl.RotationsPadded;
			if ( translationsVariable ) acl.ReadSegmentRanges( translations, translationFormats, translationRange, multi );
			int scaleFormats = translationFormats + (translationsVariable ? nt : 0);
			int scaleRange = translationRange + (translationsVariable ? 6 * nt : 0);
			if ( scalesVariable ) acl.ReadSegmentRanges( scales, scaleFormats, scaleRange, multi );
		}
	}

	/// <summary>Decode state of one animated sub-track: clip range (per clip) and bit rate / segment range (per segment).</summary>
	struct SubTrack
	{
		public int Bits;
		public Vector3 ClipMin, ClipExtent;
		public Vector3 SegmentMin, SegmentExtent;
		/// <summary>Bit rate 0: the segment's constant value in [0, 1], before the clip range.</summary>
		public Vector3 Constant;

		/// <summary>One sample of a variable-rate sub-track (unpack, segment range, clip range), advancing <paramref name="bit"/>.</summary>
		public Vector3 Sample( AclTransformTracks tracks, int stream, int limit, ref int bit, bool multi )
		{
			float x, y, z;
			if ( Bits == 32 )
			{
				// Raw floats: no range reduction at all.
				var raw = new Vector3( tracks.RawFloat( stream, limit, bit ), tracks.RawFloat( stream, limit, bit + 32 ), tracks.RawFloat( stream, limit, bit + 64 ) );
				bit += 96;
				return raw;
			}
			if ( Bits == 0 )
			{
				x = Constant.X;
				y = Constant.Y;
				z = Constant.Z;
			}
			else
			{
				float inverse = InverseMax[Bits];
				x = (float)(int)tracks.ReadBits( stream, limit, bit, Bits ) * inverse;
				y = (float)(int)tracks.ReadBits( stream, limit, bit + Bits, Bits ) * inverse;
				z = (float)(int)tracks.ReadBits( stream, limit, bit + 2 * Bits, Bits ) * inverse;
				bit += 3 * Bits;
				if ( multi )
				{
					x = x * SegmentExtent.X + SegmentMin.X;
					y = y * SegmentExtent.Y + SegmentMin.Y;
					z = z * SegmentExtent.Z + SegmentMin.Z;
				}
			}
			return new Vector3( x * ClipExtent.X + ClipMin.X, y * ClipExtent.Y + ClipMin.Y, z * ClipExtent.Z + ClipMin.Z );
		}
	}

	void ReadClipRanges( SubTrack[] subTracks, int at )
	{
		for ( int k = 0; k < subTracks.Length; k++ )
		{
			int p = at + 24 * k;
			subTracks[k].ClipMin = new Vector3( F32( p ), F32( p + 4 ), F32( p + 8 ) );
			subTracks[k].ClipExtent = new Vector3( F32( p + 12 ), F32( p + 16 ), F32( p + 20 ) );
		}
	}

	void ReadSegmentRanges( SubTrack[] subTracks, int formats, int range, bool multi )
	{
		for ( int k = 0; k < subTracks.Length; k++ )
		{
			int bits = data[formats + k];
			subTracks[k].Bits = bits;
			if ( !multi || bits == 32 ) continue;
			int r = range + 6 * k;
			if ( bits == 0 )
			{
				// Constant in this segment: three little-endian u16 (ACL unpack_vector3_u48).
				subTracks[k].Constant = new Vector3( (float)U16( r ) * InverseU16, (float)U16( r + 2 ) * InverseU16, (float)U16( r + 4 ) * InverseU16 );
			}
			else
			{
				subTracks[k].SegmentMin = new Vector3( data[r] * InverseU8, data[r + 1] * InverseU8, data[r + 2] * InverseU8 );
				subTracks[k].SegmentExtent = new Vector3( data[r + 3] * InverseU8, data[r + 4] * InverseU8, data[r + 5] * InverseU8 );
			}
		}
	}

	/// <summary>Per-track values of every non-animated sub-track (constants and defaults); animated ones hold defaults.</summary>
	BoneTransform[] ConstantPose()
	{
		int th = Start + TransformHeaderOffset;
		int p = th + constantDataOffset;
		var rotations = new Quaternion[ConstantRotationCount];
		if ( RotationFormat == AclRotationFormat.QuatFull )
		{
			for ( int i = 0; i < rotations.Length; i++, p += 16 )
				rotations[i] = new Quaternion( F32( p ), F32( p + 4 ), F32( p + 8 ), F32( p + 12 ) );
		}
		else
		{
			// Drop-W formats: SOA groups of four, the last group sized to the remainder.
			for ( int first = 0; first < rotations.Length; first += 4 )
			{
				int group = Math.Min( 4, rotations.Length - first );
				for ( int lane = 0; lane < group; lane++ )
				{
					float x = F32( p + 4 * lane ), y = F32( p + 4 * (group + lane) ), z = F32( p + 4 * (2 * group + lane) );
					rotations[first + lane] = new Quaternion( x, y, z, PositiveW( x, y, z ) );
				}
				p += 12 * group;
			}
		}
		int translations = p;
		int scales = translations + 12 * ConstantTranslationCount;

		float defaultScale = DefaultScale;
		var pose = new BoneTransform[TrackCount];
		int nextRotation = 0, nextTranslation = 0, nextScale = 0;
		for ( int t = 0; t < pose.Length; t++ )
		{
			var rotation = Quaternion.Identity;
			if ( RotationTypes[t] == AclSubTrackType.Constant ) rotation = rotations[nextRotation++];
			var translation = Vector3.Zero;
			if ( TranslationTypes[t] == AclSubTrackType.Constant )
			{
				int p3 = translations + 12 * nextTranslation++;
				translation = new Vector3( F32( p3 ), F32( p3 + 4 ), F32( p3 + 8 ) );
			}
			var scale = new Vector3( defaultScale );
			if ( HasScale && ScaleTypes[t] == AclSubTrackType.Constant )
			{
				int p3 = scales + 12 * nextScale++;
				scale = new Vector3( F32( p3 ), F32( p3 + 4 ), F32( p3 + 8 ) );
			}
			pose[t] = new BoneTransform( translation, rotation, scale );
		}
		return pose;
	}

	/// <summary>w from x, y, z for a unit quaternion with w &gt;= 0, in RTM's operation order; |w²| absorbs rounding.</summary>
	static float PositiveW( float x, float y, float z ) => MathF.Sqrt( MathF.Abs( ((1.0f - x * x) - y * y) - z * z ) );

	/// <summary>
	/// A decoded key divided by its length, computed in double precision and rounded once (ACL itself returns exact
	/// keys unnormalised; quantisation can push |q| to ~1.04).
	/// </summary>
	static Quaternion NormalizeKey( float x, float y, float z, float w )
	{
		double length = Math.Sqrt( (double)x * x + (double)y * y + (double)z * z + (double)w * w );
		if ( !(length > 0) ) return Quaternion.Identity;
		return new Quaternion( (float)(x / length), (float)(y / length), (float)(z / length), (float)(w / length) );
	}

	// ACL normalisation constants (float32 reciprocals, multiplied rather than divided).
	const float InverseU8 = 1.0f / 255.0f;
	const float InverseU16 = 1.0f / 65535.0f;

	static float[] BuildInverseMax()
	{
		var table = new float[20];
		for ( int n = 1; n < table.Length; n++ ) table[n] = 1.0f / (float)((1 << n) - 1);
		table[0] = 1.0f;
		return table;
	}

	/// <summary>
	/// <paramref name="bits"/> (3..19) bits at bit offset <paramref name="bit"/> of the big-endian stream starting at
	/// <paramref name="stream"/>, like ACL's <c>unpack_vector3_uXX_unsafe</c> (a byte-swapped u32 load, shift, mask). Bytes at
	/// or past <paramref name="limit"/> read as zero (ACL over-reads into padding; those bits are always masked off).
	/// </summary>
	uint ReadBits( int stream, int limit, int bit, int bits )
	{
		uint window = U32BigEndian( stream + (bit >> 3), limit );
		return (window >> (32 - bits - (bit & 7))) & ((1u << bits) - 1);
	}

	/// <summary>A raw float32 at any bit offset (ACL's <c>unpack_vector3_96_unsafe</c>: u64 load, shift left, keep the top 32 bits).</summary>
	float RawFloat( int stream, int limit, int bit )
	{
		ulong window = U64BigEndian( stream + (bit >> 3), limit );
		return BitConverter.Int32BitsToSingle( (int)(uint)((window << (bit & 7)) >> 32) );
	}

	Vector3 RawVector( int stream, int limit, ref int bit )
	{
		var v = new Vector3( RawFloat( stream, limit, bit ), RawFloat( stream, limit, bit + 32 ), RawFloat( stream, limit, bit + 64 ) );
		bit += 96;
		return v;
	}

	uint U32BigEndian( int at, int limit )
	{
		if ( at + 4 <= limit ) return BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( at, 4 ) );
		uint v = 0;
		for ( int i = 0; i < 4; i++ ) v = (v << 8) | (at + i < limit ? data[at + i] : 0u);
		return v;
	}

	ulong U64BigEndian( int at, int limit )
	{
		if ( at + 8 <= limit ) return BinaryPrimitives.ReadUInt64BigEndian( data.AsSpan( at, 8 ) );
		ulong v = 0;
		for ( int i = 0; i < 8; i++ ) v = (v << 8) | (at + i < limit ? data[at + i] : 0ul);
		return v;
	}

	static int[] TracksOf( AclSubTrackType[] types, int expected )
	{
		var tracks = new int[expected];
		int n = 0;
		for ( int t = 0; t < types.Length; t++ )
			if ( types[t] == AclSubTrackType.Animated ) tracks[n++] = t;
		return tracks;
	}

	AclSubTrackType[] UnpackTypes( int at, int words )
	{
		var types = new AclSubTrackType[TrackCount];
		for ( int t = 0; t < types.Length; t++ )
		{
			uint word = U32( at + 4 * (t >> 4) );
			types[t] = (AclSubTrackType)((word >> ((15 - (t & 15)) * 2)) & 3);
		}
		return types;
	}

	static void CheckTypeCounts( AclSubTrackType[] types, int constants, int animated, string kind )
	{
		int c = 0, a = 0;
		foreach ( var type in types )
		{
			if ( type == AclSubTrackType.Constant ) c++;
			else if ( type == AclSubTrackType.Animated ) a++;
			else if ( type != AclSubTrackType.Default ) throw new InvalidDataException( $"ACL {kind} sub-track type {(int)type} is invalid" );
		}
		if ( c != constants || a != animated )
			throw new InvalidDataException( $"ACL {kind} sub-track types ({c} constant, {a} animated) do not match the header ({constants}, {animated})" );
	}

	void Need( long at, long size, string what )
	{
		if ( at < Start || size < 0 || at + size > Start + (long)Size )
			throw new InvalidDataException( $"ACL {what} (0x{at - Start:X}, {size} bytes) is outside the {Size}-byte buffer" );
	}

	int Count( int at, string what )
	{
		uint value = U32( at );
		if ( value > int.MaxValue / 8 ) throw new InvalidDataException( $"ACL {what} {value} is out of range" );
		return (int)value;
	}

	int HeaderOffset( int at )
	{
		uint value = U32( at );
		if ( value >= (uint)Size ) throw new InvalidDataException( $"ACL header offset 0x{value:X} is outside the {Size}-byte buffer" );
		return (int)value;
	}

	static long Align( long value, int alignment ) => (value + alignment - 1) / alignment * alignment;

	uint U32( int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at, 4 ) );
	ushort U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at, 2 ) );
	float F32( int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( at, 4 ) );
}
