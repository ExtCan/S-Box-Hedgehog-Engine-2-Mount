namespace HedgehogEngine2.Formats.Effects;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// A particle effect of Hedgehog Engine 2 (.cemt, version 0x120000, or 0x100000 in Sonic Frontiers). A file is one fixed block
/// describing one emitter and its one kind of particle, followed by the curves it uses and by named parameters. Pointers are
/// offsets from the start of the file, 0 for none. Bigger effects are trees: a particle starts other files by name.
/// </summary>
public sealed class EffectFile
{
	const int FixedSize = 0x3670, OlderFixedSize = 0x3648;
	const uint SupportedVersion = 0x120000, OlderVersion = 0x100000;
	const int Emitter = 0x90, Particle = 0x278, ColorSize = 0xA98, TextureSize = 0x130, ChildSize = 0xA8, FieldSize = 0x24;

	public string Name;
	public uint Version;
	public EffectEmitter EmitterParameters;
	public EffectParticle ParticleParameters;
	/// <summary>Every curve of the file, by its offset.</summary>
	public IReadOnlyCollection<EffectCurve> Curves => _curves.Values;

	readonly Dictionary<int, EffectCurve> _curves = new();
	DataReader _data;
	int _poolEnd;
	/// <summary>How far what pointers lead to has moved.</summary>
	int _moved;

	public static EffectFile Read( byte[] bytes )
	{
		if ( bytes.Length < OlderFixedSize || bytes[0] != 'C' || bytes[1] != 'M' || bytes[2] != 'T' )
			throw new InvalidDataException( "not a .cemt effect" );

		var file = new EffectFile { _data = new DataReader( bytes ) };
		file.Version = file._data.U32( 4 );
		if ( file.Version == OlderVersion )
		{
			file._data = new DataReader( WithNewerFields( bytes ) );
			file._moved = FixedSize - OlderFixedSize;
		}
		file.ReadAll();
		file._data = null;
		return file;
	}

	/// <summary>
	/// The older version lacks the field at 0x20C, the extra curves at 0x1858 and 8 bytes at 0x2D88. Empty ones in their places put
	/// everything else where the newer version has it.
	/// </summary>
	static byte[] WithNewerFields( byte[] older )
	{
		var bytes = new byte[older.Length + FixedSize - OlderFixedSize];
		Array.Copy( older, bytes, 0x20C );
		Array.Copy( older, 0x20C, bytes, 0x210, 0x68 ); // 4 bytes of padding follow
		Array.Copy( older, 0x278, bytes, 0x278, 0x15E0 );
		Array.Copy( older, 0x1858, bytes, 0x1878, 0x1510 );
		Array.Copy( older, 0x2D68, bytes, 0x2D90, older.Length - 0x2D68 );
		return bytes;
	}

	void ReadAll()
	{
		var d = _data;
		if ( Version is not (SupportedVersion or OlderVersion) ) throw new NotSupportedException( $"effect version 0x{Version:X}" );
		Name = d.FixedString( 8, 128 );
		if ( d.U32( 0x8C ) != 1 ) throw new InvalidDataException( $"{d.U32( 0x8C )} emitters in one effect" );
		long end = FixedSize + (long)d.U32( 0x88 );
		if ( end > d.Length ) throw new InvalidDataException( "curves run past the end of the effect" );
		_poolEnd = (int)end;

		EmitterParameters = ReadEmitter();
		ParticleParameters = ReadParticle();
	}

	EffectEmitter ReadEmitter()
	{
		var d = _data;
		return new EffectEmitter
		{
			Position = d.Vec3( 0x90 ), Rotation = d.Vec3( 0x9C ), Scale = d.Vec3( 0xA8 ), TransformType = d.I32( 0xB4 ),
			PositionCurve = Curve( 0xB8 ), RotationCurve = Curve( 0xC0 ), ScaleCurve = Curve( 0xC8 ),

			Shape = (EmissionShape)d.I32( 0xD0 ), Extent = d.Vec3( 0xD4 ), Spread = d.F32( 0xE0 ),
			StartAngle = d.F32( 0xE4 ), EndAngle = d.F32( 0xE8 ),
			RadialDistribution = d.U8( 0xEC ) != 0, ConsistentAngle = d.U8( 0xED ) != 0, Subdivide = d.U8( 0xEE ) != 0, Subdivisions = d.U8( 0xEF ),
			ExtentCurve = Curve( 0xF0 ), SpreadCurve = Curve( 0xF8 ), StartAngleCurve = Curve( 0x100 ), EndAngleCurve = Curve( 0x108 ),

			Mode = (EmissionMode)d.I32( 0x110 ), Interval = Jitter( 0x114 ), Count = Jitter( 0x11C ), AttenuationMode = d.U8( 0x124 ),
			MinDistance = d.F32( 0x128 ), MaxDistance = d.F32( 0x12C ), DistanceAttenuation = d.F32( 0x130 ),
			Duration = d.F32( 0x134 ), StartDelay = d.F32( 0x138 ), FadeSpeed = d.F32( 0x13C ), CountCurve = Curve( 0x140 ),
			Death = (EmitterDeath)d.I32( 0x148 ), KillDelay = d.F32( 0x14C ),

			Direction1Velocity = d.F32( 0x150 ), Direction2Velocity = d.F32( 0x154 ), RandomVelocity = d.F32( 0x158 ),
			LocalSpreadVelocity = d.F32( 0x15C ), LocalSpread = d.F32( 0x160 ), WorldSpreadVelocity = d.F32( 0x164 ), WorldSpread = d.F32( 0x168 ),
			WorldSpreadDirectionType = d.I32( 0x16C ), WorldSpreadDirection = d.Vec3( 0x170 ),
			InitialVelocityJitter = d.F32( 0x17C ), VelocityJitter = d.F32( 0x180 ),
			Direction1VelocityCurve = Curve( 0x188 ), Direction2VelocityCurve = Curve( 0x190 ),
			LocalSpreadVelocityCurve = Curve( 0x198 ), LocalSpreadCurve = Curve( 0x1A0 ),
			WorldSpreadVelocityCurve = Curve( 0x1A8 ), WorldSpreadCurve = Curve( 0x1B0 ), WorldSpreadDirectionCurve = Curve( 0x1B8 ),

			Blend = (EffectBlend)d.I32( 0x1C0 ), DepthMode = d.I32( 0x1C4 ), CullMode = d.I32( 0x1C8 ),
			FollowFlags = d.I32( 0x1CC ), FollowRatio = d.F32( 0x1D0 ), ChildFollowFlags = d.I32( 0x1D4 ), ChildFollowRatio = d.F32( 0x1D8 ),
			Flags = d.U32( 0x1DC ), SoftDistance = d.F32( 0x1E0 ), SoftOffset = d.F32( 0x1E4 ),
			NearFadeStart = d.F32( 0x1E8 ), NearFadeEnd = d.F32( 0x1EC ), FarFadeStart = d.F32( 0x1F0 ), FarFadeEnd = d.F32( 0x1F4 ),
			AngleFadeStart = d.F32( 0x1F8 ), AngleFadeEnd = d.F32( 0x1FC ), Fade6End = d.F32( 0x200 ), Fade6Start = d.F32( 0x204 ),
			Gap6b = d.U32( 0x208 ), Unknown6c = d.U8( 0x20C ),
			Lighting0 = d.F32( 0x210 ), Lighting1 = d.F32( 0x214 ), Lighting2 = d.F32( 0x218 ), RandomSeed = d.U32( 0x21C ),
			RenderLayer = d.I8( 0x220 ), Unknown6b2 = d.U8( 0x221 ), Unknown6b3 = d.U8( 0x222 ), Unknown6b4 = d.U8( 0x223 ),
			SoftMode = d.U8( 0x224 ), BillboardType = d.U8( 0x225 ), AngleFade = d.U8( 0x226 ) != 0, Gap6b2 = d.I8( 0x227 ), AlphaReference = d.U8( 0x228 ),
			PivotFlags = d.U8( 0x22C ), PivotMode = d.U8( 0x22D ), PivotPosition = d.Vec3( 0x230 ), PivotScale = d.Vec3( 0x23C ), Gap6aa2 = d.U32( 0x248 ),

			ColorOperation = d.I32( 0x24C ), ColorSource = d.I32( 0x250 ), Gap6aa1a = d.I32( 0x254 ), AlphaOperation = d.I32( 0x258 ), AlphaSource = d.I32( 0x25C ),
			MergeColor = d.I32( 0x260 ), ColorOperation2 = d.I32( 0x264 ), ColorSource2 = d.I32( 0x268 ), MergeAlpha = d.I32( 0x26C ),
			AlphaOperation2 = d.I32( 0x270 ), AlphaSource2 = d.I32( 0x274 ),
		};
	}

	EffectParticle ReadParticle()
	{
		var d = _data;
		uint lodFlags = d.U32( 0x2DB8 );
		bool byRay = (lodFlags & 2) != 0;
		return new EffectParticle
		{
			Rotation = Jitter3( 0x278 ), SignedRotation = Jitter3( 0x294 ), QuarterTurns = d.Bytes( 0x2B0, 3 ), AngularVelocity = Jitter3( 0x2B4 ),
			Size = Jitter3( 0x2D0 ), Scale = Jitter3( 0x2EC ), Colors = new[] { ReadColors( 0x308 ), ReadColors( 0x308 + ColorSize ) },
			Lifetime = Jitter( 0x1838 ), RotationCurve = Curve( 0x1840 ), ScaleCurve = Curve( 0x1848 ), SizeCurve = Curve( 0x1850 ),
			ExtraCurves = new[] { Curve( 0x1858 ), Curve( 0x1860 ), Curve( 0x1868 ), Curve( 0x1870 ) },
			DistanceScaleMin = d.F32( 0x1878 ), DistanceScaleMax = d.F32( 0x187C ), DistanceScaleMultiplier = d.F32( 0x1880 ),
			HasModel = d.U8( 0x1884 ) != 0, ModelSetting = d.U8( 0x1885 ), ModelGap = d.FixedString( 0x1886, 128 ), ModelName = d.FixedString( 0x1906, 128 ),
			SkeletonName = d.FixedString( 0x1986, 128 ), NodeAnimationName = d.FixedString( 0x1A06, 128 ),
			Type = (ParticleType)d.U8( 0x1A86 ), TypeMode = d.U8( 0x1A87 ), TypeParameters = d.Bytes( 0x1A88, 24 ), DepthOffset = d.F32( 0x1AA0 ),
			Textures = Enumerable.Range( 0, 4 ).Select( i => ReadTexture( 0x1AA8 + i * TextureSize ) ).ToArray(), TextureCount = d.I32( 0x1F68 ),
			Children = Enumerable.Range( 0, 16 ).Select( i => ReadChild( i, 0x1F70 + i * ChildSize ) ).Where( c => c.Name.Length > 0 ).ToArray(),
			Fields = Enumerable.Range( 0, 8 ).Select( i => ReadField( 0x29F0 + i * FieldSize, 0x2B10 + i * 40 ) ).ToArray(),
			Flags = d.U32( 0x2C50 ), UvCurve = Curve( 0x2C58 ), CurveCount = d.I32( 0x2C60 ),
			GpuFlags = d.U32( 0x2C98 ), VectorFieldName = d.FixedString( 0x2C9C, 128 ), VectorFieldSize = d.Vec3( 0x2D1C ),
			AngleRanges = Enumerable.Range( 0, 4 ).Select( i => d.Vec3( 0x2D28 + i * 12 ) ).ToArray(),
			UnknownVector2 = d.Vec3( 0x2D58 ), VectorFieldParameters = d.Vec3( 0x2D64 ), UnknownVector1 = d.Vec3( 0x2D70 ), DepthCollision = d.Vec3( 0x2D7C ),
			UserParameters = ReadUserParameters( d.I32( 0x2D90 ), Pointer( 0x2D98 ) ), EmitterCurveCount = d.I32( 0x2DA0 ), Unknown7e = d.U32( 0x2DA4 ),
			GpuElementTexture = d.U64( 0x2DA8 ), GpuOtherTexture = d.U64( 0x2DB0 ), LodFlags = lodFlags,
			Raycast = byRay ? ReadRaycast( 0x2DC0 ) : null, LodSettings = byRay ? 0 : d.U8( 0x2DC1 ),
			Lods = byRay ? ReadLods( 0x2E30, d.U8( 0x2E28 ), true ) : ReadLods( 0x2DC4, d.U8( 0x2DC0 ), false ),
		};
	}

	EffectColors ReadColors( int at )
	{
		var d = _data;
		const int Sets = 0x80;
		var counts = Enumerable.Range( 0, 6 ).Select( i => (int)d.U8( at + Sets + 0xA00 + i ) ).ToArray();
		if ( counts.Any( c => c > 32 ) ) throw new InvalidDataException( "more than 32 random colours" );
		int[] countOf = { counts[0], counts[0], counts[0], counts[1], counts[1], counts[1], counts[2], counts[3], counts[4], counts[5] };

		return new EffectColors
		{
			Color1 = Jitters( at, 3 ), Alpha1 = Jitter( at + 0x18 ), Color2 = Jitters( at + 0x20, 3 ), Alpha2 = Jitter( at + 0x38 ),
			Luminance1 = Jitter( at + 0x40 ), Luminance2 = Jitter( at + 0x48 ),
			ColorCurve1 = Curve( at + 0x50 ), LuminanceCurve1 = Curve( at + 0x58 ), AlphaCurve1 = Curve( at + 0x60 ),
			ColorCurve2 = Curve( at + 0x68 ), LuminanceCurve2 = Curve( at + 0x70 ), AlphaCurve2 = Curve( at + 0x78 ),
			Choices = countOf.Select( ( count, i ) => Jitters( at + Sets + i * 0x100, count ) ).ToArray(),
			AlphaGamma = d.F32( at + 0xA88 ), AlphaGammaCurve = Curve( at + 0xA90 ),
		};
	}

	EffectTexture ReadTexture( int at )
	{
		var d = _data;
		return new EffectTexture
		{
			Name = d.FixedString( at, 128 ), Role = d.U32( at + 0x80 ), Flags = d.U32( at + 0x84 ),
			StartFrame = d.U8( at + 0x88 ), Columns = d.U8( at + 0x89 ), Rows = d.U8( at + 0x8A ), PatternType = d.U8( at + 0x8B ),
			FirstFrame = d.U8( at + 0x8C ), LastFrame = d.U8( at + 0x8D ), FrameTime = d.U8( at + 0x8E ), PatternRepeat = d.U8( at + 0x8F ),
			AddressU = d.U8( at + 0x90 ), AddressV = d.U8( at + 0x91 ), ScrollFlags = d.U8( at + 0x92 ), ScrollRandomFlags = d.U8( at + 0x93 ), Unknown9 = d.U8( at + 0x94 ),
			PatternCurve = Curve( at + 0x98 ),
			Layers = new[] { ReadUvLayer( at + 0xA0, at + 0xC0 ), ReadUvLayer( at + 0xB0, at + 0xF0 ) },
			Strength = d.Vec2( at + 0x120 ), Unknown22 = d.I64( at + 0x128 ),
		};
	}

	EffectUvLayer ReadUvLayer( int scroll, int at ) => new()
	{
		Scroll = _data.Vec2( scroll ), ScrollStart = _data.Vec2( scroll + 8 ), Scale = _data.Vec2( at ), Rotation = _data.F32( at + 8 ),
		Translation = _data.Vec2( at + 12 ), Gap = _data.I32( at + 20 ),
		ScaleCurve = Curve( at + 0x18 ), RotationCurve = Curve( at + 0x20 ), TranslationCurve = Curve( at + 0x28 ),
	};

	EffectChild ReadChild( int slot, int at ) => new()
	{
		Slot = slot, Flags = _data.U8( at ), ColorMode = _data.I8( at + 1 ), Unknown00 = _data.U8( at + 2 ),
		Velocity = _data.F32( at + 4 ), Size = _data.F32( at + 8 ), Alpha = _data.F32( at + 12 ), Color = _data.F32( at + 16 ), Luminance = _data.F32( at + 20 ),
		EnableCurve = Curve( at + 0x18 ), Name = _data.FixedString( at + 0x20, 128 ),
	};

	EffectField ReadField( int at, int curves ) => new()
	{
		Enabled = _data.U8( at ) != 0, Type = (FieldType)_data.U8( at + 1 ), Origin = _data.U8( at + 2 ), Mode = _data.I8( at + 3 ),
		Values = Enumerable.Range( 0, 8 ).Select( i => _data.F32( at + 4 + i * 4 ) ).ToArray(), Bytes = _data.Bytes( at + 4, 32 ),
		Curves = Enumerable.Range( 0, 5 ).Select( i => Curve( curves + i * 8 ) ).ToArray(),
	};

	EffectLod[] ReadLods( int at, int count, bool byRay )
	{
		if ( count > 16 ) throw new InvalidDataException( $"{count} replacements of one effect" );
		var lods = new EffectLod[count];
		for ( int i = 0; i < count; i++, at += 0x84 )
			lods[i] = new EffectLod { Name = _data.FixedString( at, 128 ), Threshold = byRay ? 0 : _data.F32( at + 128 ), RaycastFlags = byRay ? _data.U32( at + 128 ) : 0 };
		return lods;
	}

	EffectRaycast ReadRaycast( int at ) => new()
	{
		Lifetime = _data.F32( at ), From = _data.Vec3( at + 4 ), To = _data.Vec3( at + 0x10 ), FromCurve = Curve( at + 0x20 ), ToCurve = Curve( at + 0x28 ),
		RotationMode = _data.U8( at + 0x30 ), OffsetRotationMode = _data.U8( at + 0x31 ), Rotation = _data.Vec3( at + 0x34 ), Offset = _data.Vec3( at + 0x40 ),
		RotationCurve = Curve( at + 0x50 ), OffsetCurve = Curve( at + 0x58 ), FilterMask = _data.U32( at + 0x60 ), Flags = _data.U32( at + 0x64 ),
	};

	EffectUserParameter[] ReadUserParameters( int count, int at )
	{
		if ( count == 0 ) return Array.Empty<EffectUserParameter>();
		if ( count < 0 || at == 0 || at + 24L * count > _data.Length ) throw new InvalidDataException( "broken parameter list in an effect" );

		var list = new EffectUserParameter[count];
		for ( int i = 0; i < count; i++, at += 24 )
		{
			int size = _data.I32( at + 12 ), value = Pointer( at + 16 );
			if ( size < 0 || value + (long)size > _data.Length ) throw new InvalidDataException( "broken parameter value in an effect" );
			list[i] = new EffectUserParameter
			{
				Name = _data.CString( Pointer( at ) ), Type = _data.I32( at + 8 ),
				Value = value == 0 ? Array.Empty<byte>() : _data.Bytes( value, size ),
			};
		}
		return list;
	}

	Jittered Jitter( int at ) => new( _data.F32( at ), _data.F32( at + 4 ) );
	Jittered[] Jitters( int at, int count ) => Enumerable.Range( 0, count ).Select( i => Jitter( at + i * 8 ) ).ToArray();
	Jittered3 Jitter3( int at ) => new( Jitter( at ), Jitter( at + 8 ), Jitter( at + 16 ), _data.I32( at + 24 ) );

	int Pointer( int at )
	{
		ulong value = _data.U64( at );
		if ( value != 0 ) value += (ulong)_moved;
		if ( value >= (ulong)_data.Length ) throw new InvalidDataException( $"pointer 0x{value:X} outside the effect" );
		return (int)value;
	}

	EffectCurve Curve( int pointer )
	{
		int at = Pointer( pointer );
		if ( at == 0 ) return null;
		if ( _curves.TryGetValue( at, out var known ) ) return known;
		if ( at < FixedSize || at + 0x30 > _poolEnd ) throw new InvalidDataException( $"curve 0x{at:X} outside the curve block" );

		var d = _data;
		int count = d.U16( at + 10 );
		if ( count > 4 ) throw new InvalidDataException( $"curve with {count} tracks" );
		var curve = new EffectCurve
		{
			UseEmitterTime = d.U8( at ) != 0, Unknown1 = d.I8( at + 1 ), LoopType = d.U8( at + 2 ), FitToLifetime = d.U8( at + 3 ) != 0,
			LoopCount = d.I32( at + 4 ), FrameCount = d.I16( at + 8 ), Tracks = new CurveTrack[count],
		};
		for ( int i = 0; i < count; i++ ) curve.Tracks[i] = ReadTrack( Pointer( at + 0x10 + i * 8 ) );
		return _curves[at] = curve;
	}

	CurveTrack ReadTrack( int at )
	{
		var d = _data;
		int count = at < FixedSize || at + 4 > _poolEnd ? -1 : d.I16( at + 2 );
		// One effect of Sonic Frontiers is cut off in the middle of its last track: the keys before that are good
		int whole = (_poolEnd - at - 4) / 20;
		if ( count > whole && whole > 0 ) count = whole;
		if ( count < 0 || at + 4 + 20L * count > _poolEnd ) throw new InvalidDataException( $"curve track 0x{at:X} outside the curve block" );

		var keys = new CurveKey[count];
		for ( int i = 0; i < count; i++ )
		{
			int k = at + 4 + i * 20;
			keys[i] = new CurveKey( d.U16( k ), (CurveInterpolation)d.U16( k + 2 ), d.F32( k + 4 ), d.F32( k + 8 ), d.F32( k + 12 ), d.F32( k + 16 ) );
		}
		return new CurveTrack { Index = d.U8( at ), RandomFlag = d.U8( at + 1 ), Keys = keys };
	}
}
