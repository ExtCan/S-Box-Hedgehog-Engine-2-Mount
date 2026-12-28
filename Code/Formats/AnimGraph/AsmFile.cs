namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// An animation state machine (<c>.asm</c>, ResAnimator): BINA v2, payload magic <c>FMSA</c> (u32 0x41534D46), version
/// 0x103 in SxSG ("miller") and Frontiers ("rangers"; same layout, <see cref="AsmState.PbaBlendFactor"/> is padding there).
/// Plain x64 structs with natural alignment and 64-bit payload-relative pointers.
/// <para>Header (0x120 bytes): counts and pointers, in this order: clips (48 B each), states (48), blend nodes (16),
/// events (24), transition arrays (8), transitions (12), the null transition (12 B inline at 0x68), flag indices (s16),
/// flags (char*), variables (char*), layers (16), blend masks (16), mask bones (char*), triggers (24), trigger types
/// (char*), colliders (char*), the layer compositing root node (s16 at 0x100), blend spaces (48), child clip indices (s16).</para>
/// <para>How it runs [INF from names, the he2-devtools editor and data]: each layer has a current state. The game
/// requests a state by name: the current state's explicit transition to that target is used, else
/// <see cref="NullTransition"/>. A state also leaves through its events (the game sends an event name) and, when it
/// ends without looping, through its end transition. A state plays one clip or a blend tree whose leaves are clips;
/// variables (set by game code, 0 by default; the file stores only names) drive blend factors, blend spaces and speeds.
/// Layers are composited by the tree under <see cref="BlendTreeRootNode"/> (LAYER leaves). Clip triggers fire effects,
/// sounds and code callbacks at 60 Hz frame times. Times are seconds; positions none (no spatial data here).</para>
/// </summary>
public sealed class AsmFile
{
	/// <summary>"FMSA" read as a little-endian u32.</summary>
	public const uint Magic = 0x41534D46;
	public const int SupportedVersion = 0x103;
	const int HeaderSize = 0x120, ClipSize = 48, StateSize = 48, BlendNodeSize = 16, EventSize = 24, TransitionArraySize = 8,
		TransitionSize = 12, LayerSize = 16, BlendMaskSize = 16, TriggerSize = 24, BlendSpaceSize = 48;

	public int Version { get; private set; }
	public IReadOnlyList<AsmClip> Clips { get; private set; }
	public IReadOnlyList<AsmState> States { get; private set; }
	public IReadOnlyList<AsmBlendNode> BlendNodes { get; private set; }
	public IReadOnlyList<AsmEvent> Events { get; private set; }
	public IReadOnlyList<AsmTransitionArray> TransitionArrays { get; private set; }

	/// <summary>Every explicit transition, grouped per state by <see cref="TransitionArrays"/>.</summary>
	public IReadOnlyList<AsmTransition> Transitions { get; private set; }

	/// <summary>The transition used when the current state has no explicit transition to the requested target.</summary>
	public AsmTransition NullTransition { get; private set; }

	/// <summary>Indices into <see cref="Flags"/>, sliced per state.</summary>
	public IReadOnlyList<short> FlagIndices { get; private set; }

	/// <summary>State tag names (e.g. <c>idle</c>, <c>climb</c>).</summary>
	public IReadOnlyList<string> Flags { get; private set; }

	/// <summary>Variable names (e.g. <c>SPEED</c>, <c>LR</c>, <c>RUN_BLEND</c>). The file stores no default values.</summary>
	public IReadOnlyList<string> Variables { get; private set; }

	public IReadOnlyList<AsmLayer> Layers { get; private set; }
	public IReadOnlyList<AsmBlendMask> BlendMasks { get; private set; }

	/// <summary>Bone names referenced by <see cref="BlendMasks"/>.</summary>
	public IReadOnlyList<string> MaskBones { get; private set; }

	/// <summary>Every clip trigger, sliced per clip.</summary>
	public IReadOnlyList<AsmTrigger> Triggers { get; private set; }

	public IReadOnlyList<string> TriggerTypes { get; private set; }
	public IReadOnlyList<string> Colliders { get; private set; }

	/// <summary>Root of the layer compositing tree (LAYER leaves), or -1 for single-layer files.</summary>
	public int BlendTreeRootNode { get; private set; }

	public IReadOnlyList<AsmBlendSpace> BlendSpaces { get; private set; }

	/// <summary>Clip indices sliced per clip by <see cref="AsmClip.ChildClips"/> (empty in SxSG).</summary>
	public IReadOnlyList<short> ChildClipIndices { get; private set; }

	Dictionary<string, int> stateByName, clipByName, variableByName;

	AsmFile() { }

	/// <summary>
	/// Parses an .asm file. <paramref name="check"/> (tests) collects layout evidence. Throws
	/// <see cref="InvalidDataException"/> for malformed data and <see cref="NotSupportedException"/> for other versions.
	/// </summary>
	public static AsmFile Read( byte[] data, BinaLayoutCheck check = null )
	{
		var bina = BinaFile.Read( data );
		var s = new BinaStructs( bina, check );
		int h = s.Start;
		if ( s.StructEnd - h < HeaderSize ) throw new InvalidDataException( "ASM header is truncated" );
		uint magic = s.U32( h );
		if ( magic != Magic ) throw new InvalidDataException( $"not an ASM file (magic 0x{magic:X8})" );
		int version = s.I32( h + 4 );
		if ( version != SupportedVersion ) throw new NotSupportedException( $"ASM version 0x{version:X} is not supported" );

		var asm = new AsmFile { Version = version };
		var flags = s.Strings( h + 0x88, s.I32( h + 0x80 ), "flags" );
		var variables = s.Strings( h + 0x98, s.I32( h + 0x90 ), "variables" );
		var maskBones = s.Strings( h + 0xC8, s.I32( h + 0xC0 ), "mask bones" );
		var triggerTypes = s.Strings( h + 0xE8, s.I32( h + 0xE0 ), "trigger types" );
		var colliders = s.Strings( h + 0xF8, s.I32( h + 0xF0 ), "colliders" );
		var flagIndices = s.Int16s( h + 0x78, s.I32( h + 0x74 ), "flag indices" );
		var childClipIndices = s.Int16s( h + 0x118, s.I32( h + 0x110 ), "child clip indices" );
		asm.Flags = flags;
		asm.Variables = variables;
		asm.MaskBones = maskBones;
		asm.TriggerTypes = triggerTypes;
		asm.Colliders = colliders;
		asm.FlagIndices = flagIndices;
		asm.ChildClipIndices = childClipIndices;
		asm.NullTransition = ReadTransition( s, h + 0x68 );
		asm.BlendTreeRootNode = s.I16( h + 0x100 );

		// Transitions and their per-state arrays.
		int count = s.I32( h + 0x58 );
		int at = s.Array( h + 0x60, count, TransitionSize, "transitions" );
		var transitions = new AsmTransition[count];
		for ( int i = 0; i < count; i++ ) transitions[i] = ReadTransition( s, at + i * TransitionSize );
		asm.Transitions = transitions;

		count = s.I32( h + 0x48 );
		at = s.Array( h + 0x50, count, TransitionArraySize, "transition arrays" );
		var transitionArrays = new AsmTransitionArray[count];
		for ( int i = 0; i < count; i++ )
			transitionArrays[i] = new AsmTransitionArray( s.I32( at + i * TransitionArraySize ), s.I32( at + i * TransitionArraySize + 4 ) );
		asm.TransitionArrays = transitionArrays;

		// Events.
		count = s.I32( h + 0x38 );
		at = s.Array( h + 0x40, count, EventSize, "events" );
		var events = new AsmEvent[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * EventSize;
			events[i] = new AsmEvent { Index = i, Name = s.String( o ), Transition = ReadTransition( s, o + 8 ) };
		}
		asm.Events = events;

		// Triggers (payloads decoded once here).
		count = s.I32( h + 0xD0 );
		at = s.Array( h + 0xD8, count, TriggerSize, "triggers" );
		var triggers = new AsmTrigger[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * TriggerSize;
			var trigger = new AsmTrigger
			{
				Index = i,
				Timing = (AsmTriggerTiming)s.U8( o ),
				Frame = s.F32( o + 4 ),
				Duration = s.F32( o + 8 ),
				TriggerTypeIndex = s.U16( o + 0xC ),
				ColliderIndex = s.I16( o + 0xE ),
				Name = s.String( o + 0x10 ),
			};
			trigger.TriggerType = Lookup( triggerTypes, trigger.TriggerTypeIndex, "trigger type" );
			trigger.Collider = trigger.ColliderIndex < 0 ? null : Lookup( colliders, trigger.ColliderIndex, "collider" );
			AnimTriggers.Decode( trigger );
			triggers[i] = trigger;
		}
		asm.Triggers = triggers;

		// Clips.
		count = s.I32( h + 0x08 );
		at = s.Array( h + 0x10, count, ClipSize, "clips" );
		var clips = new AsmClip[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * ClipSize;
			var clip = new AsmClip
			{
				Index = i,
				Name = s.String( o ),
				ResourceName = s.String( o + 8 ),
				Start = s.F32( o + 0x10 ),
				End = s.F32( o + 0x14 ),
				Speed = s.F32( o + 0x18 ),
				Flags = (AsmClipFlags)s.U8( o + 0x1C ),
				Loops = s.Bool( o + 0x1D ),
				TriggerCount = s.U16( o + 0x20 ),
				TriggerOffset = s.I16( o + 0x22 ),
				BlendMaskIndex = s.I16( o + 0x24 ),
				ChildClipIndexCount = s.U16( o + 0x26 ),
				ChildClipIndexOffset = s.I16( o + 0x28 ),
			};
			clip.Triggers = BinaStructs.Slice( triggers, clip.TriggerOffset, clip.TriggerCount, $"clip {i} triggers" );
			clip.ChildClips = BinaStructs.Slice( childClipIndices, clip.ChildClipIndexOffset, clip.ChildClipIndexCount, $"clip {i} child clips" );
			clips[i] = clip;
		}
		asm.Clips = clips;

		// States.
		count = s.I32( h + 0x18 );
		at = s.Array( h + 0x20, count, StateSize, "states" );
		var states = new AsmState[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * StateSize;
			var state = new AsmState
			{
				Index = i,
				Name = s.String( o ),
				Type = (AsmStateType)s.I8( o + 8 ),
				TransitImmediately = s.Bool( o + 9 ),
				Flags = (AsmStateFlags)s.U8( o + 0xA ),
				DefaultLayerIndex = s.I8( o + 0xB ),
				RootIndex = s.I16( o + 0xC ),
				MaxCycles = s.I16( o + 0xE ),
				Speed = s.F32( o + 0x10 ),
				SpeedVariableIndex = s.I16( o + 0x14 ),
				EventCount = s.U16( o + 0x16 ),
				EventOffset = s.I16( o + 0x18 ),
				TransitionArrayIndex = s.I16( o + 0x1A ),
				EndTransition = ReadTransition( s, o + 0x1C ),
				FlagIndexCount = s.U16( o + 0x28 ),
				FlagIndexOffset = s.I16( o + 0x2A ),
				PbaBlendFactor = s.F32( o + 0x2C ),
			};
			state.Events = BinaStructs.Slice( events, state.EventOffset, state.EventCount, $"state {i} events" );
			if ( state.TransitionArrayIndex < 0 )
				state.Transitions = Array.Empty<AsmTransition>();
			else
			{
				if ( state.TransitionArrayIndex >= transitionArrays.Length )
					throw new InvalidDataException( $"state {i}: transition array {state.TransitionArrayIndex} of {transitionArrays.Length}" );
				var range = transitionArrays[state.TransitionArrayIndex];
				state.Transitions = BinaStructs.Slice( transitions, range.Offset, range.Size, $"state {i} transitions" );
			}
			var flagSlice = BinaStructs.Slice( flagIndices, state.FlagIndexOffset, state.FlagIndexCount, $"state {i} flags" );
			var names = new string[flagSlice.Count];
			for ( int k = 0; k < names.Length; k++ ) names[k] = Lookup( flags, flagSlice[k], $"state {i} flag" );
			state.FlagNames = names;
			states[i] = state;
		}
		asm.States = states;

		// Blend nodes.
		count = s.I32( h + 0x28 );
		at = s.Array( h + 0x30, count, BlendNodeSize, "blend nodes" );
		var nodes = new AsmBlendNode[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * BlendNodeSize;
			nodes[i] = new AsmBlendNode
			{
				Index = i,
				Type = (AsmBlendNodeType)s.U8( o ),
				BlendSpaceIndex = s.I16( o + 2 ),
				FactorVariableIndex = s.I16( o + 4 ),
				FactorTarget = s.F32( o + 8 ),
				ChildCount = s.U16( o + 0xC ),
				ChildOffset = s.I16( o + 0xE ),
			};
		}
		asm.BlendNodes = nodes;

		// Layers, masks.
		count = s.I32( h + 0xB0 );
		at = s.Array( h + 0xB8, count, BlendMaskSize, "blend masks" );
		var masks = new AsmBlendMask[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * BlendMaskSize;
			var mask = new AsmBlendMask { Index = i, Name = s.String( o ), BoneCount = s.U16( o + 8 ), BoneOffset = s.I16( o + 0xA ) };
			mask.Bones = BinaStructs.Slice( maskBones, mask.BoneOffset, mask.BoneCount, $"mask {i} bones" );
			masks[i] = mask;
		}
		asm.BlendMasks = masks;

		count = s.I32( h + 0xA0 );
		at = s.Array( h + 0xA8, count, LayerSize, "layers" );
		var layers = new AsmLayer[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * LayerSize;
			layers[i] = new AsmLayer { Index = i, Name = s.String( o ), LayerId = s.U16( o + 8 ), BlendMaskIndex = s.I16( o + 0xA ) };
		}
		asm.Layers = layers;

		// Blend spaces.
		count = s.I32( h + 0x104 );
		at = s.Array( h + 0x108, count, BlendSpaceSize, "blend spaces" );
		var spaces = new AsmBlendSpace[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = at + i * BlendSpaceSize;
			int pointCount = s.U16( o + 0x14 ), triangleCount = s.U16( o + 0x16 );
			var space = new AsmBlendSpace
			{
				Index = i,
				XVariableIndex = s.I16( o ),
				YVariableIndex = s.I16( o + 2 ),
				XMin = s.F32( o + 4 ),
				XMax = s.F32( o + 8 ),
				YMin = s.F32( o + 0xC ),
				YMax = s.F32( o + 0x10 ),
			};
			int p = s.Array( o + 0x18, pointCount, 8, $"blend space {i} points" );
			var points = new Vector2[pointCount];
			for ( int k = 0; k < pointCount; k++ ) points[k] = s.Vec2( p + 8 * k );
			space.Points = points;
			space.ClipIndices = s.Int16s( o + 0x20, pointCount, $"blend space {i} clips" );
			p = s.Array( o + 0x28, triangleCount, 8, $"blend space {i} triangles" );
			var triangles = new AsmBlendTriangle[triangleCount];
			for ( int k = 0; k < triangleCount; k++ )
				triangles[k] = new AsmBlendTriangle( s.I16( p + 8 * k ), s.I16( p + 8 * k + 2 ), s.I16( p + 8 * k + 4 ), s.I16( p + 8 * k + 6 ) );
			space.Triangles = triangles;
			spaces[i] = space;
		}
		asm.BlendSpaces = spaces;

		s.Complete();
		asm.BuildLookups();
		return asm;
	}

	static AsmTransition ReadTransition( BinaStructs s, int o ) =>
		new( (AsmTransitionType)s.U8( o ), (AsmEasing)s.U8( o + 1 ), s.I16( o + 2 ), s.F32( o + 4 ), s.I16( o + 8 ) );

	static string Lookup( string[] names, int index, string what )
	{
		if ( index < 0 || index >= names.Length ) throw new InvalidDataException( $"{what} index {index} is outside the {names.Length} names" );
		return names[index];
	}

	void BuildLookups()
	{
		stateByName = new Dictionary<string, int>( States.Count, StringComparer.Ordinal );
		for ( int i = 0; i < States.Count; i++ ) if ( States[i].Name != null ) stateByName.TryAdd( States[i].Name, i );
		clipByName = new Dictionary<string, int>( Clips.Count, StringComparer.Ordinal );
		for ( int i = 0; i < Clips.Count; i++ ) if ( Clips[i].Name != null ) clipByName.TryAdd( Clips[i].Name, i );
		variableByName = new Dictionary<string, int>( Variables.Count, StringComparer.Ordinal );
		for ( int i = 0; i < Variables.Count; i++ ) if ( Variables[i] != null ) variableByName.TryAdd( Variables[i], i );
	}

	/// <summary>Index of the first state with this name (case-sensitive), or -1.</summary>
	public int StateIndex( string name ) => name != null && stateByName.TryGetValue( name, out int i ) ? i : -1;

	/// <summary>Index of the first clip with this name (case-sensitive), or -1.</summary>
	public int ClipIndex( string name ) => name != null && clipByName.TryGetValue( name, out int i ) ? i : -1;

	/// <summary>Index of a variable, or -1.</summary>
	public int VariableIndex( string name ) => name != null && variableByName.TryGetValue( name, out int i ) ? i : -1;

	public AsmState FindState( string name ) => StateIndex( name ) is int i and >= 0 ? States[i] : null;
	public AsmClip FindClip( string name ) => ClipIndex( name ) is int i and >= 0 ? Clips[i] : null;

	/// <summary>Variable name for an index, or null for -1 / out of range.</summary>
	public string VariableName( int index ) => index >= 0 && index < Variables.Count ? Variables[index] : null;

	/// <summary>
	/// The transition taken when the game requests <paramref name="toState"/> while in <paramref name="fromState"/>:
	/// the first explicit transition of the source state with that target, else <see cref="NullTransition"/> retargeted
	/// to <paramref name="toState"/>.
	/// </summary>
	public AsmTransition FindTransition( int fromState, int toState )
	{
		if ( fromState >= 0 && fromState < States.Count )
		{
			foreach ( var t in States[fromState].Transitions )
				if ( t.TargetStateIndex == toState ) return t;
		}
		var n = NullTransition;
		return new AsmTransition( n.Type, n.Easing, toState, n.Time, n.TimeVariableIndex );
	}

	/// <summary>True if <see cref="FindTransition"/> would find an explicit transition.</summary>
	public bool HasExplicitTransition( int fromState, int toState )
	{
		if ( fromState < 0 || fromState >= States.Count ) return false;
		foreach ( var t in States[fromState].Transitions )
			if ( t.TargetStateIndex == toState ) return true;
		return false;
	}

	/// <summary>Child blend node indices of a node (empty for CLIP and LAYER nodes).</summary>
	public IEnumerable<int> ChildNodes( AsmBlendNode node )
	{
		if ( !node.HasChildNodes || node.ChildCount == 0 || node.ChildOffset < 0 ) yield break;
		for ( int k = 0; k < node.ChildCount; k++ ) yield return node.ChildOffset + k;
	}

	/// <summary>
	/// Every clip index a state can play, in depth-first tree order, each once: its clip (CLIP state) or the clips under
	/// its blend tree (CLIP nodes and blend-space points). Empty for the null state.
	/// </summary>
	public List<int> StateClips( AsmState state )
	{
		var result = new List<int>();
		if ( state.Type == AsmStateType.Clip )
		{
			if ( state.RootIndex >= 0 && state.RootIndex < Clips.Count ) result.Add( state.RootIndex );
		}
		else if ( state.Type == AsmStateType.BlendTree )
			CollectClips( state.RootIndex, result, new HashSet<int>() );
		return result;
	}

	/// <summary>Clip indices under a blend node (depth-first, each once). Cycles and bad indices are skipped.</summary>
	public List<int> NodeClips( int node )
	{
		var result = new List<int>();
		CollectClips( node, result, new HashSet<int>() );
		return result;
	}

	void CollectClips( int index, List<int> result, HashSet<int> seen )
	{
		if ( index < 0 || index >= BlendNodes.Count || !seen.Add( index ) ) return;
		var node = BlendNodes[index];
		if ( node.Type == AsmBlendNodeType.Clip )
		{
			if ( node.ClipIndex >= 0 && node.ClipIndex < Clips.Count && !result.Contains( node.ClipIndex ) ) result.Add( node.ClipIndex );
			return;
		}
		if ( node.Type == AsmBlendNodeType.BlendSpace && node.BlendSpaceIndex >= 0 && node.BlendSpaceIndex < BlendSpaces.Count )
		{
			foreach ( int clip in BlendSpaces[node.BlendSpaceIndex].ClipIndices )
				if ( clip >= 0 && clip < Clips.Count && !result.Contains( clip ) ) result.Add( clip );
		}
		foreach ( int child in ChildNodes( node ) ) CollectClips( child, result, seen );
	}
}
