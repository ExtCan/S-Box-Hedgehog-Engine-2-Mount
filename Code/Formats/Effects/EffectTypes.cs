namespace HedgehogEngine2.Formats.Effects;

using System.Numerics;

// The values a .cemt file holds, by the part of the effect they describe. Names ending in a number or starting with
// "Unknown" are fields whose use isn't settled; they are read and kept, and nothing is drawn from them.

public enum EmissionShape { Point, Sphere, Disc, Cylinder, Line, Torus, Cube, Mesh, Fixed }
public enum EmissionMode { Time, Distance }
public enum EmitterDeath { WaitForParticles, Fade, FadeOrWait, Immediate }
public enum EffectBlend { Mix, Add, Multiply, Subtract }
public enum FieldType : byte { Gravity, Speed, Magnet, Newton, Vortex, Spin, Spin2, Random, Tail, Fluctuation, Noise }

/// <summary>What one particle of an effect is drawn as.</summary>
public enum ParticleType : byte { None, Unknown1, Plane, Billboard, Quad, StripeOfParticles, Stripe, PointLight, Unknown8 }

/// <summary>A value with a random spread; how the spread applies depends on the field.</summary>
public readonly record struct Jittered( float Value, float Jitter );

/// <summary>Three jittered components and what they share: with both of a pair's bits set, those axes use one random number.</summary>
public readonly record struct Jittered3( Jittered X, Jittered Y, Jittered Z, int Flags )
{
	public Vector3 Value => new( X.Value, Y.Value, Z.Value );
}

/// <summary>Where the emitter is, when it emits, how it ends and what its particles start with.</summary>
public sealed class EffectEmitter
{
	public Vector3 Position;
	/// <summary>Euler angles in radians, x then y then z.</summary>
	public Vector3 Rotation;
	public Vector3 Scale;
	public int TransformType;
	public EffectCurve PositionCurve, RotationCurve, ScaleCurve;

	public EmissionShape Shape;
	/// <summary>Half extents of the shape; angles in degrees for a line.</summary>
	public Vector3 Extent;
	/// <summary>Inner size as a share of the outer one; the length for a line.</summary>
	public float Spread;
	public float StartAngle, EndAngle;
	public bool RadialDistribution, ConsistentAngle, Subdivide;
	public int Subdivisions;
	public EffectCurve ExtentCurve, SpreadCurve, StartAngleCurve, EndAngleCurve;

	public EmissionMode Mode;
	/// <summary>Seconds between emissions, or metres in distance mode.</summary>
	public Jittered Interval;
	public Jittered Count;
	public int AttenuationMode;
	public float MinDistance, MaxDistance, DistanceAttenuation;
	/// <summary>Seconds of emission; negative goes on for ever.</summary>
	public float Duration;
	public float StartDelay;
	public float FadeSpeed;
	public EffectCurve CountCurve;

	public EmitterDeath Death;
	public float KillDelay;

	// Speeds, in units per frame of 1/60 second
	public float Direction1Velocity, Direction2Velocity, RandomVelocity, LocalSpreadVelocity, LocalSpread, WorldSpreadVelocity, WorldSpread;
	/// <summary>1 when <see cref="WorldSpreadDirection"/> holds Euler angles.</summary>
	public int WorldSpreadDirectionType;
	public Vector3 WorldSpreadDirection;
	public float InitialVelocityJitter, VelocityJitter;
	public EffectCurve Direction1VelocityCurve, Direction2VelocityCurve, LocalSpreadVelocityCurve, LocalSpreadCurve,
		WorldSpreadVelocityCurve, WorldSpreadCurve, WorldSpreadDirectionCurve;

	public EffectBlend Blend;
	public int DepthMode;
	public int CullMode;
	/// <summary>How particles follow the emitter: 1 scale, 2 rotation, 4 position (by the ratio), 8 turn about the emitter, 16 all of it.</summary>
	public int FollowFlags;
	public float FollowRatio;
	/// <summary>The same for effects started by this emitter's particles.</summary>
	public int ChildFollowFlags;
	public float ChildFollowRatio;
	public uint Flags;
	public float SoftDistance, SoftOffset;
	public float NearFadeStart, NearFadeEnd, FarFadeStart, FarFadeEnd, AngleFadeStart, AngleFadeEnd, Fade6End, Fade6Start;
	public uint Gap6b;
	public int Unknown6c;
	public float Lighting0, Lighting1, Lighting2;
	public uint RandomSeed;
	public int RenderLayer;
	public int Unknown6b2, Unknown6b3, Unknown6b4;
	public int SoftMode;
	public int BillboardType;
	public bool AngleFade;
	public int Gap6b2;
	public int AlphaReference;
	public int PivotFlags, PivotMode;
	public Vector3 PivotPosition, PivotScale;
	public uint Gap6aa2;

	// How textures and colours combine (see the shader)
	public int ColorOperation, ColorSource, Gap6aa1a, AlphaOperation, AlphaSource;
	public int MergeColor, ColorSource2, AlphaSource2, MergeAlpha, ColorOperation2, AlphaOperation2;
}

/// <summary>One kind of particle: every effect file describes exactly one.</summary>
public sealed class EffectParticle
{
	public Jittered3 Rotation;
	/// <summary>Turned to a random side when a particle spins both ways.</summary>
	public Jittered3 SignedRotation;
	/// <summary>Quarter turns to pick from at random, per axis: bits for -90, 90, 180 and 0 degrees.</summary>
	public byte[] QuarterTurns;
	/// <summary>Radians per frame.</summary>
	public Jittered3 AngularVelocity;
	public Jittered3 Size;
	public Jittered3 Scale;
	/// <summary>Colours of the first texture stage and of the second.</summary>
	public EffectColors[] Colors;
	/// <summary>Seconds; negative never ends.</summary>
	public Jittered Lifetime;
	public EffectCurve RotationCurve, ScaleCurve, SizeCurve;
	public EffectCurve[] ExtraCurves;
	public float DistanceScaleMin, DistanceScaleMax, DistanceScaleMultiplier;

	public bool HasModel;
	public int ModelSetting;
	public string ModelGap, ModelName, SkeletonName, NodeAnimationName;

	public ParticleType Type;
	public int TypeMode;
	/// <summary>24 bytes whose meaning depends on <see cref="Type"/>.</summary>
	public byte[] TypeParameters;
	public float DepthOffset;

	/// <summary>The four texture slots; <see cref="EffectTexture.Used"/> tells which count.</summary>
	public EffectTexture[] Textures;
	public int TextureCount;
	/// <summary>Up to 16 effects each particle starts; empty names left out.</summary>
	public EffectChild[] Children;
	public EffectField[] Fields;
	public uint Flags;
	public EffectCurve UvCurve;
	public int CurveCount;

	public uint GpuFlags;
	public string VectorFieldName;
	public Vector3 VectorFieldSize;
	public Vector3[] AngleRanges;
	public Vector3 UnknownVector2, VectorFieldParameters, UnknownVector1, DepthCollision;
	public EffectUserParameter[] UserParameters;
	public int EmitterCurveCount;
	public uint Unknown7e;
	public ulong GpuElementTexture, GpuOtherTexture;

	public uint LodFlags;
	/// <summary>Effects that replace this one by distance, or null.</summary>
	public EffectLod[] Lods;
	public int LodSettings;
	/// <summary>Set when a ray cast picks the replacement by what it hits.</summary>
	public EffectRaycast Raycast;
}

/// <summary>Two colours with brightness and opacity, their curves, and lists to pick random values from.</summary>
public sealed class EffectColors
{
	public Jittered[] Color1, Color2;
	public Jittered Alpha1, Alpha2, Luminance1, Luminance2;
	public EffectCurve ColorCurve1, LuminanceCurve1, AlphaCurve1, ColorCurve2, LuminanceCurve2, AlphaCurve2;
	/// <summary>Random choices: red, green, blue of colour 1, of colour 2, then luminance 1, 2 and alpha 1, 2. Empty when unused.</summary>
	public Jittered[][] Choices;
	/// <summary>Exponent of the texture's opacity is one over this.</summary>
	public float AlphaGamma;
	public EffectCurve AlphaGammaCurve;
}

public sealed class EffectTexture
{
	public string Name;
	/// <summary>What the texture is for: 0 colour, 1 second stage, 4, 8 and 512 distortion, 128 refraction, 256 normals.</summary>
	public uint Role;
	public uint Flags;
	public int StartFrame, Columns, Rows, PatternType, FirstFrame, LastFrame, FrameTime, PatternRepeat;
	public int AddressU, AddressV;
	public int ScrollFlags, ScrollRandomFlags, Unknown9;
	public EffectCurve PatternCurve;
	/// <summary>The two layers a texture is read with.</summary>
	public EffectUvLayer[] Layers;
	/// <summary>Distortion strength for a distortion texture.</summary>
	public Vector2 Strength;
	public long Unknown22;

	public bool Used => Name.Length > 0;
}

public sealed class EffectUvLayer
{
	/// <summary>Texture widths per frame.</summary>
	public Vector2 Scroll;
	public Vector2 ScrollStart;
	public Vector2 Scale;
	public float Rotation;
	public Vector2 Translation;
	public int Gap;
	public EffectCurve ScaleCurve, RotationCurve, TranslationCurve;
}

/// <summary>An effect every particle starts at its own place.</summary>
public sealed class EffectChild
{
	public int Slot;
	public int Flags;
	public int ColorMode;
	public int Unknown00;
	/// <summary>How much of the parent's value the child takes over, 0..1.</summary>
	public float Velocity, Size, Alpha, Color, Luminance;
	public EffectCurve EnableCurve;
	public string Name;
}

/// <summary>A force. <see cref="Values"/> and <see cref="Bytes"/> hold the 32 bytes of settings, read by type.</summary>
public sealed class EffectField
{
	public bool Enabled;
	public FieldType Type;
	public int Origin;
	public int Mode;
	public float[] Values;
	public byte[] Bytes;
	public EffectCurve[] Curves;

	public Vector3 Vector( int at ) => new( Values[at], Values[at + 1], Values[at + 2] );
}

public sealed class EffectUserParameter
{
	public string Name;
	public int Type;
	public byte[] Value;
}

public sealed class EffectLod
{
	public string Name;
	/// <summary>Distance threshold, or the ray cast's surface flags.</summary>
	public float Threshold;
	public uint RaycastFlags;
}

public sealed class EffectRaycast
{
	public float Lifetime;
	public Vector3 From, To;
	public EffectCurve FromCurve, ToCurve;
	public int RotationMode, OffsetRotationMode;
	public Vector3 Rotation, Offset;
	public EffectCurve RotationCurve, OffsetCurve;
	public uint FilterMask, Flags;
}
