namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>Emitter.flags bits (TransType occupies bits 7-8, see <see cref="EffdbEmitter.TransType"/>).</summary>
[Flags]
public enum EffdbEmitterFlags : uint
{
	None = 0,
	/// <summary>The effect follows the bone after it starts (else it is placed once).</summary>
	AttachToBone = 1 << 0,
	/// <summary>Do not inherit the bone's scale.</summary>
	DisableBoneScale = 1 << 1,
	TransTypeMask = 3 << 7,
	UsePosition = 1 << 9,
	UseRotation = 1 << 10,
	UseScale = 1 << 11,
}

/// <summary>Emitter TransType (flags bits 7-8): how the bone transform is applied.</summary>
public enum EffdbTransType : byte
{
	Node = 0,
	NodeAndFrame = 1,
	NodePosition = 2,
}

/// <summary>
/// Emitter (0x50 bytes): +0 u32 flags, +4 u32 attachTimeInFrames, +8 emitterName* (the <c>.cemt</c> effect),
/// +0x10 boneName*, +0x20 Vector3 position (16-byte slot), +0x30 Quaternion rotation (x, y, z, w), +0x40 Vector3 scale
/// (16-byte slot). Offsets are in the bone's space (HE2 axes, metres) and apply per the Use* flags.
/// </summary>
public sealed class EffdbEmitter
{
	public int Index { get; internal set; }
	/// <summary>Raw flags word; see <see cref="EffdbEmitterFlags"/>.</summary>
	public uint Flags { get; internal set; }
	/// <summary>"attachTimeInFrames": frame count field of the emitter (meaning not verified).</summary>
	public uint AttachFrames { get; internal set; }
	/// <summary>The effect resource: a <c>.cemt</c> name without extension, e.g. <c>ef_ft_walk_ge01</c>.</summary>
	public string EffectName { get; internal set; }
	/// <summary>Skeleton bone the effect is placed on (e.g. <c>Toe_R</c>), or null.</summary>
	public string BoneName { get; internal set; }
	public Vector3 Position { get; internal set; }
	public Quaternion Rotation { get; internal set; }
	public Vector3 Scale { get; internal set; }

	public bool AttachToBone => (Flags & (uint)EffdbEmitterFlags.AttachToBone) != 0;
	public bool DisableBoneScale => (Flags & (uint)EffdbEmitterFlags.DisableBoneScale) != 0;
	public EffdbTransType TransType => (EffdbTransType)((Flags >> 7) & 3);
	public bool UsePosition => (Flags & (uint)EffdbEmitterFlags.UsePosition) != 0;
	public bool UseRotation => (Flags & (uint)EffdbEmitterFlags.UseRotation) != 0;
	public bool UseScale => (Flags & (uint)EffdbEmitterFlags.UseScale) != 0;

	/// <summary>Flag bits outside the documented ones: 0 in SxSG, set on 14 emitters of Sonic Frontiers. Neither game reads them.</summary>
	public uint UnknownFlags => Flags & ~(uint)(EffdbEmitterFlags.AttachToBone | EffdbEmitterFlags.DisableBoneScale |
		EffdbEmitterFlags.TransTypeMask | EffdbEmitterFlags.UsePosition | EffdbEmitterFlags.UseRotation | EffdbEmitterFlags.UseScale);

	public override string ToString() => $"emitter {Index} {EffectName} @{BoneName}";
}

/// <summary>
/// EmitterSet (0x28 bytes): +0 clipName*, +8 u32 emitterCount, +0x10 Emitter*, +0x18 u32 soundNameCount,
/// +0x20 char** soundNames. A set named like an .asm clip serves that clip's <c>__EFFEXT</c> triggers (by emitter index);
/// sets named <c>trg_&lt;character&gt;@...</c> are fired by game code (effect_database.rfl).
/// </summary>
public sealed class EffdbEmitterSet
{
	public int Index { get; internal set; }
	/// <summary>The asm clip name (not the animation resource name) or a code trigger name.</summary>
	public string ClipName { get; internal set; }
	public IReadOnlyList<EffdbEmitter> Emitters { get; internal set; }
	/// <summary>Sound cue names of the clip (a preload list: equal to or a superset of the clip's <c>__SOUND</c> cues [V counts]).</summary>
	public IReadOnlyList<string> SoundNames { get; internal set; }

	public override string ToString() => $"set {Index} {ClipName} ({Emitters.Count} emitters, {SoundNames.Count} sounds)";
}

/// <summary>
/// A particle location database (<c>.effdb</c>, ResParticleLocation): BINA v2, payload magic <c>FENA</c>
/// (u32 0x414E4546), version 0x100. Header (0x18): +0 magic, +4 u32 version, +8 u32 emitterSetCount, +0x10 EmitterSet*.
/// One file per character/object, beside its .asm; it says which effects each clip plays, on which bone and with
/// which offset.
/// </summary>
public sealed class EffdbFile
{
	/// <summary>"FENA" read as a little-endian u32.</summary>
	public const uint Magic = 0x414E4546;
	public const uint SupportedVersion = 0x100;
	const int HeaderSize = 0x18, SetSize = 0x28, EmitterSize = 0x50;

	public uint Version { get; private set; }
	public IReadOnlyList<EffdbEmitterSet> EmitterSets { get; private set; }

	Dictionary<string, EffdbEmitterSet> setByName;

	EffdbFile() { }

	/// <summary>Parses an .effdb file. <paramref name="check"/> (tests) collects layout evidence.</summary>
	public static EffdbFile Read( byte[] data, BinaLayoutCheck check = null )
	{
		var bina = BinaFile.Read( data );
		var s = new BinaStructs( bina, check );
		int h = s.Start;
		if ( s.StructEnd - h < HeaderSize ) throw new InvalidDataException( "effdb header is truncated" );
		uint magic = s.U32( h );
		if ( magic != Magic ) throw new InvalidDataException( $"not an effdb file (magic 0x{magic:X8})" );
		uint version = s.U32( h + 4 );
		if ( version != SupportedVersion ) throw new NotSupportedException( $"effdb version 0x{version:X} is not supported" );

		var file = new EffdbFile { Version = version };
		uint count = s.U32( h + 8 );
		int at = s.Array( h + 0x10, count, SetSize, "emitter sets" );
		var sets = new EffdbEmitterSet[count];
		for ( int i = 0; i < sets.Length; i++ )
		{
			int o = at + i * SetSize;
			var set = new EffdbEmitterSet { Index = i, ClipName = s.String( o ) };
			uint emitterCount = s.U32( o + 8 );
			int p = s.Array( o + 0x10, emitterCount, EmitterSize, $"set {i} emitters" );
			var emitters = new EffdbEmitter[emitterCount];
			for ( int k = 0; k < emitters.Length; k++ )
			{
				int e = p + k * EmitterSize;
				emitters[k] = new EffdbEmitter
				{
					Index = k,
					Flags = s.U32( e ),
					AttachFrames = s.U32( e + 4 ),
					EffectName = s.String( e + 8 ),
					BoneName = s.String( e + 0x10 ),
					Position = s.Vec3( e + 0x20 ),
					Rotation = s.Quat( e + 0x30 ),
					Scale = s.Vec3( e + 0x40 ),
				};
			}
			set.Emitters = emitters;
			set.SoundNames = s.Strings( o + 0x20, s.U32( o + 0x18 ), $"set {i} sound names" );
			sets[i] = set;
		}
		file.EmitterSets = sets;
		s.Complete();

		file.setByName = new Dictionary<string, EffdbEmitterSet>( sets.Length, StringComparer.Ordinal );
		foreach ( var set in sets ) if ( set.ClipName != null ) file.setByName.TryAdd( set.ClipName, set );
		return file;
	}

	/// <summary>The first emitter set with this name (an asm clip name or a code trigger name), or null.</summary>
	public EffdbEmitterSet FindSet( string clipName ) =>
		clipName != null && setByName.TryGetValue( clipName, out var set ) ? set : null;

	/// <summary>Emitter <paramref name="emitterIndex"/> of the set named <paramref name="clipName"/>, or null.</summary>
	public EffdbEmitter FindEmitter( string clipName, int emitterIndex )
	{
		var set = FindSet( clipName );
		return set != null && emitterIndex >= 0 && emitterIndex < set.Emitters.Count ? set.Emitters[emitterIndex] : null;
	}
}
