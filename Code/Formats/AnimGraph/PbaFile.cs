namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

public enum PbaBodyType : byte
{
	/// <summary>Simulated.</summary>
	Dynamic = 0,
	/// <summary>Keyframed: follows the animated bone (chain anchors such as Shadow's <c>Head</c>).</summary>
	Static = 1,
}

public enum PbaShape : byte
{
	/// <summary>A sphere of <see cref="PbaRigidBody.Radius"/>, or a capsule when <see cref="PbaRigidBody.Height"/> &gt; 0.</summary>
	Sphere = 0,
	/// <summary>A box (<see cref="PbaRigidBody.Radius"/>, <see cref="PbaRigidBody.Height"/>, <see cref="PbaRigidBody.Depth"/> as its sizes [INF]).</summary>
	Box = 1,
}

public enum PbaLimitMode : byte
{
	None = 0,
	/// <summary>Limited to [Low, High].</summary>
	Enabled = 1,
	/// <summary>Not allowed to move (locked) [INF: all linear axes of SxSG joints].</summary>
	Disabled = 2,
}

/// <summary>Limit (20 bytes): +0 u8 mode, +1 bool springEnabled, 2 pad, +4 f32 low, +8 high, +0xC springStiffness, +0x10 springDamping.</summary>
public readonly struct PbaLimit
{
	public PbaLimitMode Mode { get; }
	public bool SpringEnabled { get; }
	/// <summary>Lower limit: radians for angular axes, metres for linear axes.</summary>
	public float Low { get; }
	public float High { get; }
	public float SpringStiffness { get; }
	public float SpringDamping { get; }

	public PbaLimit( PbaLimitMode mode, bool springEnabled, float low, float high, float stiffness, float damping )
	{
		Mode = mode;
		SpringEnabled = springEnabled;
		Low = low;
		High = high;
		SpringStiffness = stiffness;
		SpringDamping = damping;
	}

	public override string ToString() => $"{Mode} [{Low}, {High}]{(SpringEnabled ? $" spring {SpringStiffness}/{SpringDamping}" : "")}";
}

/// <summary>
/// RigidBody (0x50 bytes): +0 boneName*, +8 u8 type, +9 u8 shape, +0xA u8 unknown, +0xB s8 group, +0xC f32 radius,
/// +0x10 height, +0x14 depth, +0x18 mass, +0x1C friction, +0x20 restitution, +0x24 linearDamping, +0x28 angularDamping,
/// +0x30 Vector3 offsetPosition (16-byte slot), +0x40 Quaternion offsetRotation (x, y, z, w).
/// The shape sits in the bone's local space at the offset; a capsule's axis is the local X axis after the offset
/// rotation [INF: Shadow's quills rotate -90 degrees about Z]. Metres, kilograms.
/// </summary>
public sealed class PbaRigidBody
{
	public int Index { get; internal set; }
	public string BoneName { get; internal set; }
	public PbaBodyType Type { get; internal set; }
	public PbaShape Shape { get; internal set; }
	public byte Unknown1 { get; internal set; }
	/// <summary>Collision group (signed byte).</summary>
	public int Group { get; internal set; }
	public float Radius { get; internal set; }
	public float Height { get; internal set; }
	public float Depth { get; internal set; }
	public float Mass { get; internal set; }
	public float Friction { get; internal set; }
	public float Restitution { get; internal set; }
	public float LinearDamping { get; internal set; }
	public float AngularDamping { get; internal set; }
	/// <summary>Shape position in bone space (HE2 metres).</summary>
	public Vector3 OffsetPosition { get; internal set; }
	/// <summary>Shape rotation in bone space.</summary>
	public Quaternion OffsetRotation { get; internal set; }

	public bool IsCapsule => Shape == PbaShape.Sphere && Height > 0;

	public override string ToString() => $"body {Index} {BoneName} {Type} {(IsCapsule ? "capsule" : Shape.ToString())} r={Radius} h={Height}";
}

/// <summary>
/// Constraint (0xD0 bytes): a 6-DOF joint between two rigid bodies. +0 boneName*, +8 bool
/// disableCollisionsBetweenLinkedBodies, +9 s8 unknown, +0xA u16 overrideSolverIterationCount, +0xC s16 parentRigidBodyIndex,
/// +0xE s16 childRigidBodyIndex, +0x10 s16 skeletonParentBoneIndex, 2 pad, +0x14 Limit angular[3] (x, y, z),
/// +0x50 Limit linear[3], 4 pad, +0x90 Vector3 offsetPositionA (16-byte slot), +0xA0 Quaternion offsetRotationA,
/// +0xB0 Vector3 offsetPositionB, +0xC0 Quaternion offsetRotationB. Frame A is in the parent body's space, frame B in
/// the child's [INF].
/// </summary>
public sealed class PbaConstraint
{
	public int Index { get; internal set; }
	/// <summary>Bone the joint drives (the child body's bone in SxSG).</summary>
	public string BoneName { get; internal set; }
	public bool DisableCollisionsBetweenLinkedBodies { get; internal set; }
	public int Unknown1 { get; internal set; }
	/// <summary>Solver iterations override (0 = default).</summary>
	public int SolverIterations { get; internal set; }
	/// <summary>
	/// Body the joint hangs from, or -1 when the chain's first body hangs from an animated bone (the skeleton parent of
	/// <see cref="BoneName"/>, e.g. chr_big <c>Rod1</c> from <c>Rod</c>) [V: 13 joints; otherwise the parent body's bone is
	/// always the skeleton parent of <see cref="BoneName"/>].
	/// </summary>
	public int ParentBodyIndex { get; internal set; }
	/// <summary>The joint's own body; its bone is <see cref="BoneName"/>.</summary>
	public int ChildBodyIndex { get; internal set; }
	/// <summary>
	/// Skeleton index of the skeleton parent of <see cref="BoneName"/> (the anchor bone when <see cref="ParentBodyIndex"/>
	/// is -1). Resolve by name instead: in bos_metaloverload.pba 20 of 21 values are stale indices of an older skeleton
	/// (36 to 39 below the shipped bones) [V].
	/// </summary>
	public int SkeletonParentBoneIndex { get; internal set; }
	/// <summary>Rotation limits about x, y, z (radians).</summary>
	public IReadOnlyList<PbaLimit> AngularLimits { get; internal set; }
	/// <summary>Translation limits along x, y, z (metres).</summary>
	public IReadOnlyList<PbaLimit> LinearLimits { get; internal set; }
	public Vector3 OffsetPositionA { get; internal set; }
	public Quaternion OffsetRotationA { get; internal set; }
	public Vector3 OffsetPositionB { get; internal set; }
	public Quaternion OffsetRotationB { get; internal set; }

	public override string ToString() => $"joint {Index} {BoneName} {ParentBodyIndex}->{ChildBodyIndex}";
}

/// <summary>Soft body node (0x20 bytes): +0 boneName*, +8 f32 mass, +0xC s16 rigidBodyIndex, +0xE bool pinned, +0x10 s16 siblings[6] (+X, -X, +Y, -Y, +Z, -Z).</summary>
public sealed class PbaSoftBodyNode
{
	public string BoneName { get; internal set; }
	public float Mass { get; internal set; }
	public int RigidBodyIndex { get; internal set; }
	public bool IsPinned { get; internal set; }
	/// <summary>Neighbour node indices: +X, -X, +Y, -Y, +Z, -Z (-1 = none).</summary>
	public IReadOnlyList<short> Siblings { get; internal set; }
}

/// <summary>Soft body link (12 bytes): s16 vertices[2], f32 restLength, f32 stiffness.</summary>
public readonly struct PbaSoftBodyLink
{
	public int VertexA { get; }
	public int VertexB { get; }
	public float RestLength { get; }
	public float Stiffness { get; }

	public PbaSoftBodyLink( int a, int b, float restLength, float stiffness )
	{
		VertexA = a;
		VertexB = b;
		RestLength = restLength;
		Stiffness = stiffness;
	}
}

/// <summary>
/// SoftBody (0x50 bytes): +0 name*, +8 f32 margin, dampingCoeff, dragCoeff, liftCoeff, dynamicFrictionCoeff,
/// poseMatchingCoeff, rigidContactsHardness, kineticContactsHardness, softContactsHardness, anchorsHardness,
/// +0x30 u8 positionSolverIterationCount, +0x31 s8 unknown, +0x32 s8 group, +0x34 u32 nodeCount, +0x38 u32 linkCount,
/// +0x40 Node*, +0x48 Link*. Layout from ucsl; no SxSG file has soft bodies, so it is unverified on data.
/// </summary>
public sealed class PbaSoftBody
{
	public string Name { get; internal set; }
	public float Margin { get; internal set; }
	public float DampingCoefficient { get; internal set; }
	public float DragCoefficient { get; internal set; }
	public float LiftCoefficient { get; internal set; }
	public float DynamicFrictionCoefficient { get; internal set; }
	public float PoseMatchingCoefficient { get; internal set; }
	public float RigidContactsHardness { get; internal set; }
	public float KineticContactsHardness { get; internal set; }
	public float SoftContactsHardness { get; internal set; }
	public float AnchorsHardness { get; internal set; }
	public int PositionSolverIterations { get; internal set; }
	public int Unknown0 { get; internal set; }
	public int Group { get; internal set; }
	public IReadOnlyList<PbaSoftBodyNode> Nodes { get; internal set; }
	public IReadOnlyList<PbaSoftBodyLink> Links { get; internal set; }
}

/// <summary>
/// A physical skeleton (<c>.pba</c>, ResPhysicalSkeleton): BINA v2, payload magic <c>PBA </c>, version 1. Header
/// (0x38): +0 magic, +4 u32 version, +8 skeletonName*, +0x10 u32 rigidBodyCount, +0x14 u32 constraintCount,
/// +0x18 RigidBody*, +0x20 Constraint*, +0x28 u32 softBodyCount, +0x30 SoftBody*.
/// <para>All 7 SxSG files are secondary-motion chains (Shadow's quills, Doom Morph tentacles, Doom Wing segments,
/// Metal Overlord, Big, Terios, Movie Shadow), not death ragdolls: STATIC bodies follow the animation, DYNAMIC bodies
/// hang off them through the constraints. Spaces: bone-local, HE2 axes (Y-up), metres; angles in radians.</para>
/// </summary>
public sealed class PbaFile
{
	/// <summary>"PBA " read as a little-endian u32.</summary>
	public const uint Magic = 0x20414250;
	public const uint SupportedVersion = 1;
	const int HeaderSize = 0x38, BodySize = 0x50, ConstraintSize = 0xD0, LimitSize = 0x14, SoftBodySize = 0x50,
		NodeSize = 0x20, LinkSize = 0x0C;

	public uint Version { get; private set; }
	/// <summary>The skeleton (<c>.skl.pxd</c> name without extension) whose bones the bodies follow.</summary>
	public string SkeletonName { get; private set; }
	public IReadOnlyList<PbaRigidBody> RigidBodies { get; private set; }
	public IReadOnlyList<PbaConstraint> Constraints { get; private set; }
	public IReadOnlyList<PbaSoftBody> SoftBodies { get; private set; }

	PbaFile() { }

	/// <summary>Parses a .pba file. <paramref name="check"/> (tests) collects layout evidence.</summary>
	public static PbaFile Read( byte[] data, BinaLayoutCheck check = null )
	{
		var bina = BinaFile.Read( data );
		var s = new BinaStructs( bina, check );
		int h = s.Start;
		if ( s.StructEnd - h < HeaderSize ) throw new InvalidDataException( "PBA header is truncated" );
		uint magic = s.U32( h );
		if ( magic != Magic ) throw new InvalidDataException( $"not a PBA file (magic 0x{magic:X8})" );
		uint version = s.U32( h + 4 );
		if ( version != SupportedVersion ) throw new NotSupportedException( $"PBA version {version} is not supported" );

		var pba = new PbaFile { Version = version, SkeletonName = s.String( h + 8 ) };

		uint count = s.U32( h + 0x10 );
		int at = s.Array( h + 0x18, count, BodySize, "rigid bodies" );
		var bodies = new PbaRigidBody[count];
		for ( int i = 0; i < bodies.Length; i++ )
		{
			int o = at + i * BodySize;
			bodies[i] = new PbaRigidBody
			{
				Index = i,
				BoneName = s.String( o ),
				Type = (PbaBodyType)s.U8( o + 8 ),
				Shape = (PbaShape)s.U8( o + 9 ),
				Unknown1 = s.U8( o + 0xA ),
				Group = s.I8( o + 0xB ),
				Radius = s.F32( o + 0xC ),
				Height = s.F32( o + 0x10 ),
				Depth = s.F32( o + 0x14 ),
				Mass = s.F32( o + 0x18 ),
				Friction = s.F32( o + 0x1C ),
				Restitution = s.F32( o + 0x20 ),
				LinearDamping = s.F32( o + 0x24 ),
				AngularDamping = s.F32( o + 0x28 ),
				OffsetPosition = s.Vec3( o + 0x30 ),
				OffsetRotation = s.Quat( o + 0x40 ),
			};
		}
		pba.RigidBodies = bodies;

		count = s.U32( h + 0x14 );
		at = s.Array( h + 0x20, count, ConstraintSize, "constraints" );
		var constraints = new PbaConstraint[count];
		for ( int i = 0; i < constraints.Length; i++ )
		{
			int o = at + i * ConstraintSize;
			var angular = new PbaLimit[3];
			var linear = new PbaLimit[3];
			for ( int k = 0; k < 3; k++ )
			{
				angular[k] = ReadLimit( s, o + 0x14 + k * LimitSize );
				linear[k] = ReadLimit( s, o + 0x50 + k * LimitSize );
			}
			constraints[i] = new PbaConstraint
			{
				Index = i,
				BoneName = s.String( o ),
				DisableCollisionsBetweenLinkedBodies = s.Bool( o + 8 ),
				Unknown1 = s.I8( o + 9 ),
				SolverIterations = s.U16( o + 0xA ),
				ParentBodyIndex = s.I16( o + 0xC ),
				ChildBodyIndex = s.I16( o + 0xE ),
				SkeletonParentBoneIndex = s.I16( o + 0x10 ),
				AngularLimits = angular,
				LinearLimits = linear,
				OffsetPositionA = s.Vec3( o + 0x90 ),
				OffsetRotationA = s.Quat( o + 0xA0 ),
				OffsetPositionB = s.Vec3( o + 0xB0 ),
				OffsetRotationB = s.Quat( o + 0xC0 ),
			};
		}
		pba.Constraints = constraints;

		count = s.U32( h + 0x28 );
		at = s.Array( h + 0x30, count, SoftBodySize, "soft bodies" );
		var softBodies = new PbaSoftBody[count];
		for ( int i = 0; i < softBodies.Length; i++ )
		{
			int o = at + i * SoftBodySize;
			var body = new PbaSoftBody
			{
				Name = s.String( o ),
				Margin = s.F32( o + 0x08 ),
				DampingCoefficient = s.F32( o + 0x0C ),
				DragCoefficient = s.F32( o + 0x10 ),
				LiftCoefficient = s.F32( o + 0x14 ),
				DynamicFrictionCoefficient = s.F32( o + 0x18 ),
				PoseMatchingCoefficient = s.F32( o + 0x1C ),
				RigidContactsHardness = s.F32( o + 0x20 ),
				KineticContactsHardness = s.F32( o + 0x24 ),
				SoftContactsHardness = s.F32( o + 0x28 ),
				AnchorsHardness = s.F32( o + 0x2C ),
				PositionSolverIterations = s.U8( o + 0x30 ),
				Unknown0 = s.I8( o + 0x31 ),
				Group = s.I8( o + 0x32 ),
			};
			uint nodeCount = s.U32( o + 0x34 ), linkCount = s.U32( o + 0x38 );
			int p = s.Array( o + 0x40, nodeCount, NodeSize, $"soft body {i} nodes" );
			var nodes = new PbaSoftBodyNode[nodeCount];
			for ( int k = 0; k < nodes.Length; k++ )
			{
				int q = p + k * NodeSize;
				var siblings = new short[6];
				for ( int j = 0; j < 6; j++ ) siblings[j] = s.I16( q + 0x10 + 2 * j );
				nodes[k] = new PbaSoftBodyNode
				{
					BoneName = s.String( q ),
					Mass = s.F32( q + 8 ),
					RigidBodyIndex = s.I16( q + 0xC ),
					IsPinned = s.Bool( q + 0xE ),
					Siblings = siblings,
				};
			}
			body.Nodes = nodes;
			p = s.Array( o + 0x48, linkCount, LinkSize, $"soft body {i} links" );
			var links = new PbaSoftBodyLink[linkCount];
			for ( int k = 0; k < links.Length; k++ )
			{
				int q = p + k * LinkSize;
				links[k] = new PbaSoftBodyLink( s.I16( q ), s.I16( q + 2 ), s.F32( q + 4 ), s.F32( q + 8 ) );
			}
			body.Links = links;
			softBodies[i] = body;
		}
		pba.SoftBodies = softBodies;

		s.Complete();
		return pba;
	}

	static PbaLimit ReadLimit( BinaStructs s, int o ) =>
		new( (PbaLimitMode)s.U8( o ), s.Bool( o + 1 ), s.F32( o + 4 ), s.F32( o + 8 ), s.F32( o + 0xC ), s.F32( o + 0x10 ) );
}
