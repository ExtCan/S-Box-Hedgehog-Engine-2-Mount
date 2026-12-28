namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>ClipData flag bits (byte at clip +0x1C).</summary>
[Flags]
public enum AsmClipFlags : byte
{
	None = 0,
	/// <summary>Play a mirrored copy of the resource (the runtime builds it at load; mirror bone map not in the file).</summary>
	Mirror = 1,
	/// <summary>Play to the end of the animation and ignore <see cref="AsmClip.End"/>.</summary>
	PlayUntilAnimationEnd = 2,
	/// <summary>Do not look the resource up in the resource manager (never set in SxSG).</summary>
	NoAnimationResolution = 4,
}

/// <summary>StateData flag bits (byte at state +0x0A).</summary>
[Flags]
public enum AsmStateFlags : byte
{
	None = 0,
	Loops = 1,
	/// <summary>Meaning unknown (ucsl "UNK1"); 238 SxSG states set it.</summary>
	Unknown1 = 2,
	/// <summary>Simulate the character's .pba (physics bones) in this state.</summary>
	UsePba = 4,
	/// <summary>Use <see cref="AsmState.PbaBlendFactor"/> (SxSG only; Frontiers has no such field).</summary>
	UsePbaBlendFactor = 8,
}

/// <summary>StateData.type (signed byte).</summary>
public enum AsmStateType : sbyte
{
	/// <summary>Placeholder state (index 0 of every SxSG file, named "null"); plays nothing.</summary>
	NullState = -1,
	/// <summary>Plays one clip: <see cref="AsmState.RootIndex"/> is a clip index.</summary>
	Clip = 0,
	/// <summary>Evaluates a blend tree: <see cref="AsmState.RootIndex"/> is a blend node index.</summary>
	BlendTree = 1,
	None = 2,
}

/// <summary>How a transition hands over from the current state to the target state.</summary>
public enum AsmTransitionType : byte
{
	Immediate = 0,
	/// <summary>Cross-fade from a frozen pose of the source state.</summary>
	Frozen = 1,
	/// <summary>Cross-fade while both states keep playing.</summary>
	Smooth = 2,
	/// <summary>Cross-fade with the target's phase matched to the source.</summary>
	Synchronize = 3,
	HoldTo = 4,
	HoldBoth = 5,
	/// <summary>Wait for the source state to finish, then switch.</summary>
	WaitFrom = 6,
	WaitFromHoldTo = 7,
	User0 = 8,
	User1 = 9,
	User2 = 10,
}

public enum AsmEasing : byte
{
	Linear = 0,
	Cubic = 1,
}

/// <summary>BlendNodeData.type.</summary>
public enum AsmBlendNodeType : byte
{
	/// <summary>Blends its children by a factor (a variable, or the fixed target); each child's own target sits on the factor axis.</summary>
	Lerp = 0,
	/// <summary>Adds child 1 (an additive clip) on top of child 0.</summary>
	Additive = 1,
	/// <summary>Leaf: plays clip <see cref="AsmBlendNode.ChildOffset"/>.</summary>
	Clip = 2,
	/// <summary>Child 1 overrides child 0 (on the bones of the child's layer mask).</summary>
	Override = 3,
	/// <summary>Leaf of the layer compositing tree: the current pose of layer <see cref="AsmBlendNode.ChildOffset"/>.</summary>
	Layer = 4,
	Multiply = 5,
	/// <summary>2D blend: barycentric weights over the triangle of blend space <see cref="AsmBlendNode.BlendSpaceIndex"/> containing (x, y).</summary>
	BlendSpace = 6,
	TwoPointLerp = 7,
}

/// <summary>TriggerData.type: a one-frame event or an enter/leave window.</summary>
public enum AsmTriggerTiming : byte
{
	Hit = 0,
	EnterLeave = 1,
}

/// <summary>
/// TransitionData (12 bytes: u8 type, u8 easing, s16 target state, f32 time, s16 time variable, 2 pad). Used for the
/// explicit transitions of a state, for events, for a state's end transition and for the file's null transition.
/// </summary>
public readonly struct AsmTransition
{
	public AsmTransitionType Type { get; }
	public AsmEasing Easing { get; }
	/// <summary>Index of the target state; -1 = none.</summary>
	public int TargetStateIndex { get; }
	/// <summary>Blend duration in seconds.</summary>
	public float Time { get; }
	/// <summary>Variable that overrides <see cref="Time"/>, or -1 (never used in SxSG).</summary>
	public int TimeVariableIndex { get; }

	public AsmTransition( AsmTransitionType type, AsmEasing easing, int target, float time, int timeVariable )
	{
		Type = type;
		Easing = easing;
		TargetStateIndex = target;
		Time = time;
		TimeVariableIndex = timeVariable;
	}

	public bool HasTarget => TargetStateIndex >= 0;

	public override string ToString() => $"{Type} {Easing} -> {TargetStateIndex} {Time}s";
}

/// <summary>TransitionArrayData (8 bytes): <c>transitions[Offset .. Offset + Size)</c>.</summary>
public readonly struct AsmTransitionArray
{
	public int Size { get; }
	public int Offset { get; }

	public AsmTransitionArray( int size, int offset )
	{
		Size = size;
		Offset = offset;
	}
}

/// <summary>
/// ClipData (48 bytes): one animation resource with playback settings and the triggers on its timeline. A CLIP state
/// plays a clip directly; blend trees reach clips through CLIP nodes and blend spaces.
/// Layout: +0 name*, +8 resourceName*, +0x10 f32 start, +0x14 f32 end, +0x18 f32 speed, +0x1C u8 flags, +0x1D bool loops,
/// +0x20 u16 triggerCount, +0x22 s16 triggerOffset, +0x24 s16 blendMaskIndex, +0x26 u16 childClipIndexCount,
/// +0x28 s16 childClipIndexOffset.
/// </summary>
public sealed class AsmClip
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }

	/// <summary>The animation: an <c>.anm.pxd</c> name without extension, e.g. <c>chr_shadow@dash_loop</c>.</summary>
	public string ResourceName { get; internal set; }

	/// <summary>First frame played (frames; 0 = from the start). 45 SxSG clips cut a sub-range of their resource.</summary>
	public float Start { get; internal set; }

	/// <summary>Last frame played, -1 = to the end. Ignored when <see cref="AsmClipFlags.PlayUntilAnimationEnd"/> is set.</summary>
	public float End { get; internal set; }

	/// <summary>Playback rate multiplier (1 for 3,448 of 3,468 SxSG clips).</summary>
	public float Speed { get; internal set; }

	public AsmClipFlags Flags { get; internal set; }
	public bool Loops { get; internal set; }

	public int TriggerCount { get; internal set; }
	public int TriggerOffset { get; internal set; }

	/// <summary>Blend mask applied to this clip, or -1.</summary>
	public int BlendMaskIndex { get; internal set; }

	public int ChildClipIndexCount { get; internal set; }
	public int ChildClipIndexOffset { get; internal set; }

	/// <summary><c>triggers[TriggerOffset .. +TriggerCount)</c>, in file order.</summary>
	public IReadOnlyList<AsmTrigger> Triggers { get; internal set; }

	/// <summary>Clip indices from <c>childClipIndices[ChildClipIndexOffset .. +Count)</c> (empty in SxSG).</summary>
	public IReadOnlyList<short> ChildClips { get; internal set; }

	public bool Mirror => (Flags & AsmClipFlags.Mirror) != 0;
	public bool PlayUntilAnimationEnd => (Flags & AsmClipFlags.PlayUntilAnimationEnd) != 0;

	public override string ToString() => $"clip {Index} {Name} ({ResourceName})";
}

/// <summary>
/// TriggerData (24 bytes): a timed event on a clip's timeline. <see cref="TriggerType"/> names the event family and
/// <see cref="Name"/> carries its payload; <see cref="AnimTriggers"/> decodes the <c>__EFFEXT</c> and <c>__SOUND</c>
/// payloads. Layout: +0 u8 type (HIT / ENTER_LEAVE), 3 pad, +4 f32 frame ("unknown2" in ucsl), +8 f32 duration
/// ("unknown3"), +0xC u16 triggerTypeIndex, +0xE s16 colliderIndex, +0x10 name*.
/// <para>Frames are on a fixed 60 Hz timeline whatever the clip's sample rate [V: 30 fps clips such as
/// <c>drift_l_loop</c> (41 samples, 1.333 s) place effect pairs every 5 frames up to frame 80 = 1.333 s at 60 Hz].</para>
/// </summary>
public sealed class AsmTrigger
{
	public const float FramesPerSecond = 60f;

	public int Index { get; internal set; }
	public AsmTriggerTiming Timing { get; internal set; }

	/// <summary>Frame (60 Hz) at which the trigger fires or its window opens.</summary>
	public float Frame { get; internal set; }

	/// <summary>
	/// Length in frames (60 Hz) of an <see cref="AsmTriggerTiming.EnterLeave"/> window; 0 for HIT triggers [V: 0 on all
	/// 5,167 HIT triggers]. A length, not an end frame [INF: 116 of the 157 ENTER_LEAVE triggers have it below
	/// <see cref="Frame"/> (biolizard <c>foot_l</c> @22 length 4); chr_shadow <c>brake_cliff</c> enters <c>Recoil</c> @11
	/// for 19 frames and fires <c>STATE_ACTION END</c> @30 = 11 + 19].
	/// </summary>
	public float Duration { get; internal set; }

	public int TriggerTypeIndex { get; internal set; }

	/// <summary>Event family, e.g. <c>__EFFEXT</c>, <c>__SOUND</c>, <c>FOOT</c>, <c>DWING</c>, <c>STATE_ACTION</c>.</summary>
	public string TriggerType { get; internal set; }

	public int ColliderIndex { get; internal set; }

	/// <summary>Collider name (e.g. <c>dwing</c>), or null.</summary>
	public string Collider { get; internal set; }

	/// <summary>Payload, e.g. <c>o:7:0</c> (effect), <c>o:0:sd_walk_dirt</c> (sound), <c>RIGHT</c> (foot).</summary>
	public string Name { get; internal set; }

	/// <summary><see cref="AnimTriggerKind.Effect"/> or <see cref="AnimTriggerKind.Sound"/> when the payload parsed, else Other.</summary>
	public AnimTriggerKind Kind { get; internal set; }

	/// <summary>Decoded <c>__EFFEXT</c> payload, or null.</summary>
	public EffectTrigger Effect { get; internal set; }

	/// <summary>Decoded <c>__SOUND</c> payload, or null.</summary>
	public SoundTrigger Sound { get; internal set; }

	public float Seconds => Frame / FramesPerSecond;
	public float DurationSeconds => Duration / FramesPerSecond;

	/// <summary>Frame at which an ENTER_LEAVE window closes: <see cref="Frame"/> + <see cref="Duration"/>.</summary>
	public float EndFrame => Frame + Duration;

	public override string ToString() => $"{TriggerType} {Name} @{Frame}";
}

/// <summary>EventData (24 bytes): a named event a state reacts to (the game sends the name) and the transition it takes.</summary>
public sealed class AsmEvent
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }
	public AsmTransition Transition { get; internal set; }

	public override string ToString() => $"event {Name} {Transition}";
}

/// <summary>
/// StateData (48 bytes): +0 name*, +8 s8 type, +9 bool transitImmediately, +0xA u8 flags, +0xB s8 defaultLayerIndex,
/// +0xC s16 rootBlendNodeOrClipIndex, +0xE s16 maxCycles, +0x10 f32 speed, +0x14 s16 speedVariableIndex,
/// +0x16 u16 eventCount, +0x18 s16 eventOffset, +0x1A s16 transitionArrayIndex, +0x1C TransitionData stateEndTransition,
/// +0x28 u16 flagIndexCount, +0x2A s16 flagIndexOffset, +0x2C f32 pbaBlendFactor (SxSG; padding in Frontiers).
/// </summary>
public sealed class AsmState
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }
	public AsmStateType Type { get; internal set; }
	public bool TransitImmediately { get; internal set; }
	public AsmStateFlags Flags { get; internal set; }

	/// <summary>Layer the state plays on (index into <see cref="AsmFile.Layers"/>; 0 = <c>main</c> in characters).</summary>
	public int DefaultLayerIndex { get; internal set; }

	/// <summary>Clip index for CLIP states, blend node index for BLEND_TREE states, -1 for the null state.</summary>
	public int RootIndex { get; internal set; }

	/// <summary>Loop count ("maxCycles"): 0 = unlimited, 1 = play once.</summary>
	public int MaxCycles { get; internal set; }

	/// <summary>Playback rate; multiplied by the speed variable's value when one is bound [INF].</summary>
	public float Speed { get; internal set; }

	/// <summary>Variable scaling the playback rate (e.g. <c>RUN_SPEED</c>), or -1.</summary>
	public int SpeedVariableIndex { get; internal set; }

	public int EventCount { get; internal set; }
	public int EventOffset { get; internal set; }

	/// <summary>Index into <see cref="AsmFile.TransitionArrays"/>, or -1 when the state has no explicit transitions.</summary>
	public int TransitionArrayIndex { get; internal set; }

	/// <summary>Taken when a non-looping state finishes (target -1 = stay).</summary>
	public AsmTransition EndTransition { get; internal set; }

	public int FlagIndexCount { get; internal set; }
	public int FlagIndexOffset { get; internal set; }

	/// <summary>Weight of the physics bones against the animated pose [INF] (SxSG only; read when <see cref="AsmStateFlags.UsePbaBlendFactor"/>).</summary>
	public float PbaBlendFactor { get; internal set; }

	/// <summary>The events this state reacts to: <c>events[EventOffset .. +EventCount)</c>.</summary>
	public IReadOnlyList<AsmEvent> Events { get; internal set; }

	/// <summary>Explicit transitions from this state, each naming its target. Requests for other targets use <see cref="AsmFile.NullTransition"/>.</summary>
	public IReadOnlyList<AsmTransition> Transitions { get; internal set; }

	/// <summary>Tags the game queries (<c>flags[flagIndices[FlagIndexOffset .. +FlagIndexCount)]</c>), e.g. <c>idle</c>, <c>run</c>.</summary>
	public IReadOnlyList<string> FlagNames { get; internal set; }

	public bool Loops => (Flags & AsmStateFlags.Loops) != 0;
	public bool UsePba => (Flags & AsmStateFlags.UsePba) != 0;
	public bool UsePbaBlendFactor => (Flags & AsmStateFlags.UsePbaBlendFactor) != 0;

	/// <summary>The clip a CLIP state plays, or -1.</summary>
	public int ClipIndex => Type == AsmStateType.Clip ? RootIndex : -1;

	/// <summary>The root of a BLEND_TREE state's tree, or -1.</summary>
	public int BlendNodeIndex => Type == AsmStateType.BlendTree ? RootIndex : -1;

	public override string ToString() => $"state {Index} {Name} {Type} root={RootIndex}";
}

/// <summary>
/// BlendNodeData (16 bytes): +0 u8 type, 1 pad, +2 s16 blendSpaceIndex, +4 s16 blendFactorVariableIndex, 2 pad,
/// +8 f32 blendFactorTarget, +0xC u16 childNodeArraySize, +0xE s16 childNodeArrayOffset.
/// Children are the consecutive nodes <c>blendNodes[ChildOffset .. +ChildCount)</c>, except for CLIP nodes
/// (<see cref="ChildOffset"/> is a clip index) and LAYER nodes (it is a layer index); both have no children.
/// </summary>
public sealed class AsmBlendNode
{
	public int Index { get; internal set; }
	public AsmBlendNodeType Type { get; internal set; }

	/// <summary>Blend space of a BLEND_SPACE node, else -1.</summary>
	public int BlendSpaceIndex { get; internal set; }

	/// <summary>Variable driving the blend factor, or -1 (then <see cref="FactorTarget"/> is a fixed factor).</summary>
	public int FactorVariableIndex { get; internal set; }

	/// <summary>Position of this node on its parent's factor axis (LERP children), or the fixed factor when no variable is bound.</summary>
	public float FactorTarget { get; internal set; }

	public int ChildCount { get; internal set; }
	public int ChildOffset { get; internal set; }

	/// <summary>Clip played by a CLIP node, else -1.</summary>
	public int ClipIndex => Type == AsmBlendNodeType.Clip ? ChildOffset : -1;

	/// <summary>Layer composited by a LAYER node, else -1.</summary>
	public int LayerIndex => Type == AsmBlendNodeType.Layer ? ChildOffset : -1;

	/// <summary>Whether <see cref="ChildOffset"/> addresses child blend nodes (all types except CLIP and LAYER).</summary>
	public bool HasChildNodes => Type != AsmBlendNodeType.Clip && Type != AsmBlendNodeType.Layer;

	public override string ToString() => $"node {Index} {Type} children={ChildCount}@{ChildOffset}";
}

/// <summary>A blend space triangle: three point indices plus the unused fourth short.</summary>
public readonly struct AsmBlendTriangle
{
	public int A { get; }
	public int B { get; }
	public int C { get; }
	public int Unused { get; }

	public AsmBlendTriangle( int a, int b, int c, int unused )
	{
		A = a;
		B = b;
		C = c;
		Unused = unused;
	}
}

/// <summary>
/// BlendSpaceData (48 bytes): +0 s16 xVariableIndex, +2 s16 yVariableIndex, +4 f32 xMin, xMax, yMin, yMax,
/// +0x14 u16 nodeCount, +0x16 u16 triangleCount, +0x18 Vector2* points, +0x20 s16* clipIndices, +0x28 triangle*
/// (s16 x 4). Point i plays clip <c>ClipIndices[i]</c>, which is also child i (a CLIP node) of the BLEND_SPACE node
/// [V: all 50 SxSG blend spaces].
/// </summary>
public sealed class AsmBlendSpace
{
	public int Index { get; internal set; }
	public int XVariableIndex { get; internal set; }
	public int YVariableIndex { get; internal set; }
	public float XMin { get; internal set; }
	public float XMax { get; internal set; }
	public float YMin { get; internal set; }
	public float YMax { get; internal set; }

	/// <summary>Sample positions in (x, y) variable space.</summary>
	public IReadOnlyList<Vector2> Points { get; internal set; }

	/// <summary>Clip index of each point.</summary>
	public IReadOnlyList<short> ClipIndices { get; internal set; }

	/// <summary>Triangulation of the points (indices into <see cref="Points"/>).</summary>
	public IReadOnlyList<AsmBlendTriangle> Triangles { get; internal set; }
}

/// <summary>How a layer is composited over the layers before it (the meaning of <see cref="AsmLayer.LayerId"/>) [INF].</summary>
public enum AsmLayerBlend
{
	/// <summary>0: the base layer (<c>main</c>), and the few layers no state and no compositing node uses.</summary>
	Base = 0,
	/// <summary>1: replaces the pose on its mask's bones (composited by an OVERRIDE node).</summary>
	Override = 1,
	/// <summary>2: adds its (additive) clips on top (composited by an ADDITIVE node).</summary>
	Additive = 2,
}

/// <summary>
/// LayerData (16 bytes, the last 4 are padding the writer leaves out at the end of the struct area): +0 name*,
/// +8 u16 layerId, +0xA s16 blendMaskIndex. A state plays on <see cref="AsmState.DefaultLayerIndex"/>; when the file
/// has several layers, <see cref="AsmFile.BlendTreeRootNode"/> composites them with OVERRIDE / ADDITIVE nodes over
/// LAYER leaves.
/// </summary>
public sealed class AsmLayer
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }

	/// <summary>
	/// Raw <c>layerId</c>. Not an identifier: it is the compositing kind <see cref="Blend"/> [INF: in all 62 SxSG files
	/// with several layers, every layer with id 1 is the right operand of an OVERRIDE node and every layer with id 2 of an
	/// ADDITIVE node; base and unused layers have 0 (bos_biolizard: main 0, roearm_l 1, roearm_r 1, core 2, neck 1)].
	/// </summary>
	public int LayerId { get; internal set; }

	/// <summary><see cref="LayerId"/> as a compositing kind [INF].</summary>
	public AsmLayerBlend Blend => (AsmLayerBlend)LayerId;

	/// <summary>Mask limiting the layer to part of the skeleton, or -1 (all bones).</summary>
	public int BlendMaskIndex { get; internal set; }

	public override string ToString() => $"layer {Index} {Name}";
}

/// <summary>
/// BlendMaskData (16 bytes): +0 name*, +8 u16 maskBoneCount, +0xA s16 maskBoneOffset into the mask bone names. A
/// listed bone covers its whole subtree [INF: chr_shadow <c>HIPS</c> = [<c>Spine</c>] drives the upper body].
/// </summary>
public sealed class AsmBlendMask
{
	public int Index { get; internal set; }
	public string Name { get; internal set; }
	public int BoneCount { get; internal set; }
	public int BoneOffset { get; internal set; }

	/// <summary>Root bones of the mask (skeleton bone names).</summary>
	public IReadOnlyList<string> Bones { get; internal set; }

	public override string ToString() => $"mask {Index} {Name} [{string.Join( ", ", Bones )}]";
}
