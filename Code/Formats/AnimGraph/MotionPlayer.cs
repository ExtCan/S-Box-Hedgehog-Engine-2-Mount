namespace HedgehogEngine2.Formats.AnimGraph;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HedgehogEngine2.Formats.Animation;

/// <summary>A clip as a player uses it.</summary>
public sealed class MotionClip
{
	/// <summary>Stands for a clip whose file does not exist. States playing it end at once.</summary>
	public static readonly MotionClip Missing = new();

	public AnimationPxd File { get; init; }

	/// <summary>The clip's track for each bone, when it was made for another skeleton; null when tracks and bones agree.</summary>
	public int[] TrackOfBone { get; init; }

	/// <summary>Eye, visibility and material animations that belong to the clip; the player only hands it on.</summary>
	public object Extras { get; init; }
}

/// <summary>Something that happened while a player moved on.</summary>
public enum MotionEventKind
{
	/// <summary>A state or clip began.</summary>
	Started,
	/// <summary>A state or clip that doesn't loop reached its end.</summary>
	Finished,
	/// <summary>A trigger on the clip's timeline.</summary>
	Hit,
	/// <summary>A trigger's window opened.</summary>
	Enter,
	/// <summary>A trigger's window closed, or its state was left early.</summary>
	Leave,
}

public readonly record struct MotionEvent( MotionEventKind Kind, string State, string Clip, AsmTrigger Trigger );

/// <summary>A skeleton with the tables playing needs.</summary>
public sealed class MotionRig
{
	public SkeletonPxd Skeleton { get; }
	public int BoneCount => Skeleton.BoneCount;

	/// <summary>Bone on the other side of the body, or the bone itself.</summary>
	readonly int[] mirrorOf;
	readonly Quaternion[] mirrorFix;

	public MotionRig( SkeletonPxd skeleton )
	{
		Skeleton = skeleton;
		mirrorOf = new int[BoneCount];
		mirrorFix = new Quaternion[BoneCount];
		var bind = skeleton.ModelBindPose();
		for ( int i = 0; i < BoneCount; i++ )
		{
			int other = skeleton.IndexOf( OtherSide( skeleton.Names[i] ) );
			mirrorOf[i] = other >= 0 ? other : i;
			// Bone axes of the two sides aren't mirror images; this turn makes the mirrored bind pose the bind pose.
			mirrorFix[i] = Quaternion.Conjugate( Reflect( bind[mirrorOf[i]].Rotation ) ) * bind[i].Rotation;
		}
	}

	static string OtherSide( string name ) =>
		string.Join( '_', name.Split( '_' ).Select( s => s switch { "L" => "R", "R" => "L", "l" => "r", "r" => "l", _ => s } ) );

	static Quaternion Reflect( Quaternion q ) => new( q.X, -q.Y, -q.Z, q.W );
	static Vector3 Reflect( Vector3 v ) => new( -v.X, v.Y, v.Z );

	/// <summary>Swaps left and right of a local pose across the character's X axis.</summary>
	public void Mirror( Span<BoneTransform> pose, BoneTransform[] a, BoneTransform[] b )
	{
		var parents = Skeleton.Parents;
		Pose.LocalToModel( parents, pose, a );
		for ( int i = 0; i < BoneCount; i++ )
		{
			var source = a[mirrorOf[i]];
			b[i] = new BoneTransform( Reflect( source.Position ), Reflect( source.Rotation ) * mirrorFix[i], source.Scale );
		}
		for ( int i = 0; i < BoneCount; i++ )
		{
			int p = parents[i];
			if ( p < 0 )
			{
				pose[i] = b[i];
				continue;
			}
			var back = Quaternion.Conjugate( b[p].Rotation );
			pose[i] = new BoneTransform( Vector3.Transform( b[i].Position - b[p].Position, back ), back * b[i].Rotation, pose[mirrorOf[i]].Scale );
		}
	}

	public static BoneTransform MirrorMotion( BoneTransform t ) => new( Reflect( t.Position ), Reflect( t.Rotation ), t.Scale );

	/// <summary>The bones below (and including) the named ones.</summary>
	public bool[] Subtrees( IReadOnlyList<string> bones )
	{
		var mask = new bool[BoneCount];
		foreach ( var name in bones )
			if ( Skeleton.IndexOf( name ) is int i and >= 0 ) mask[i] = true;
		for ( int i = 0; i < BoneCount; i++ )
			if ( Skeleton.Parents[i] is int p and >= 0 && mask[p] ) mask[i] = true;
		return mask;
	}
}

/// <summary>
/// Plays the states of an <c>.asm</c> state machine, or single clips, and blends them into one pose: the transitions, layers,
/// masks, blend trees, speeds and timelines are the file's. Has no engine types and touches nothing outside itself, so many
/// players can run in parallel.
/// </summary>
public sealed class MotionPlayer
{
	readonly AsmFile asm;
	readonly MotionRig rig;
	readonly Func<string, MotionClip> clips;
	readonly Layer[] layers;
	readonly bool[][] masks;
	readonly float[] variables;
	readonly bool[] variableSet;
	readonly Stack<BoneTransform[]> pool = new();
	readonly BoneTransform[] scratchA, scratchB;
	int Bones => rig.BoneCount;

	/// <summary>What happened in the last <see cref="Update"/>, in order. The caller empties it.</summary>
	public List<MotionEvent> Events { get; } = new();

	public AsmFile Machine => asm;
	public MotionRig Rig => rig;

	/// <summary>How far the character itself moved during the last update, in its own space.</summary>
	public BoneTransform RootMotion { get; private set; } = BoneTransform.Identity;

	/// <summary>Speed of everything.</summary>
	public float Speed { get; set; } = 1;

	/// <param name="rig">The skeleton to pose.</param>
	/// <param name="asm">The state machine, or null to play only clips.</param>
	/// <param name="clips">Finds a clip by the name of its file without extension. Null means it is still loading.</param>
	public MotionPlayer( MotionRig rig, AsmFile asm, Func<string, MotionClip> clips )
	{
		this.rig = rig;
		this.asm = asm;
		this.clips = clips;
		int count = Math.Max( 1, asm?.Layers.Count ?? 1 );
		layers = new Layer[count];
		for ( int i = 0; i < count; i++ ) layers[i] = new Layer();
		masks = asm?.BlendMasks.Select( m => rig.Subtrees( m.Bones ) ).ToArray() ?? [];
		variables = new float[asm?.Variables.Count ?? 0];
		variableSet = new bool[variables.Length];
		if ( asm != null )
			// Nothing plays at speed zero until the game says how fast.
			foreach ( var state in asm.States )
				if ( state.SpeedVariableIndex >= 0 && !variableSet[state.SpeedVariableIndex] ) variables[state.SpeedVariableIndex] = 1;
		scratchA = new BoneTransform[Bones + 1];
		scratchB = new BoneTransform[Bones + 1];
	}

	public int LayerCount => layers.Length;

	/// <summary>One state or clip on its way.</summary>
	sealed class Playing
	{
		public string Name;
		public AsmState State;  // null for a bare clip and for silence
		public string ClipName; // for a bare clip
		public bool Loops;
		public float Speed = 1;
		public double Cycle, Previous = -1; // cycles played
		public float Length;
		public bool Finished, Frozen, Held, Ended;
		public float FadeTime, FadeAge;
		public AsmEasing Easing;
		public Dictionary<int, Voice> Voices = new();
		public HashSet<AsmTrigger> Open;

		public bool Silent => ClipName == null && (State == null || State.Type is AsmStateType.NullState or AsmStateType.None);
		public float Weight
		{
			get
			{
				if ( FadeAge >= FadeTime ) return 1;
				float t = FadeAge / FadeTime;
				return Easing == AsmEasing.Cubic ? t * t * (3 - 2 * t) : t;
			}
		}
	}

	/// <summary>One clip of a playing state.</summary>
	sealed class Voice
	{
		public MotionClip Clip;
		public AsmClip Settings;
		public AnimationSampler Sampler;
		public float Start, Span, Speed = 1;
		public float Length => Span / Speed;
		public double SampledTo = double.NaN;
		public BoneTransform[] Tracks;
	}

	sealed class Layer
	{
		/// <summary>Oldest first; the last one is current, the others fade under it.</summary>
		public readonly List<Playing> Stack = new();
		public Playing Current => Stack.Count > 0 ? Stack[^1] : null;

		public Playing Next; // waiting for its clips, or for the current one to finish
		public AsmTransition How;
		public bool Synchronize;
	}

	// ---------------------------------------------------------------- asking for things

	/// <summary>
	/// Goes to a state of the machine with the transition its file gives. False when there is no such state.
	/// <paramref name="seconds"/> starts it part-way (for joining something already going on), <paramref name="fade"/>
	/// overrides the file's blend time.
	/// </summary>
	public bool SetState( string name, float seconds = 0, float fade = -1 )
	{
		int index = asm?.StateIndex( name ) ?? -1;
		if ( index < 0 ) return false;
		var state = asm.States[index];
		var layer = layers[LayerOf( state )];
		int from = layer.Current?.State?.Index ?? 0;
		var how = asm.FindTransition( from, index );
		if ( fade >= 0 ) how = new AsmTransition( AsmTransitionType.Smooth, AsmEasing.Linear, index, fade, -1 );
		Queue( layer, Of( state, seconds ), how );
		return true;
	}

	/// <summary>Plays one clip on a layer, outside the state machine.</summary>
	public void PlayClip( string clipName, bool loop, float fade, float speed = 1, float seconds = 0, int layer = 0 )
	{
		var next = new Playing { Name = clipName, ClipName = clipName, Loops = loop, Speed = speed, Cycle = -seconds };
		Queue( layers[Math.Clamp( layer, 0, layers.Length - 1 )], next, new AsmTransition( AsmTransitionType.Smooth, AsmEasing.Linear, -1, fade, -1 ) );
	}

	/// <summary>Fades a layer out.</summary>
	public void StopLayer( int layer, float fade )
	{
		if ( layer < 0 || layer >= layers.Length ) return;
		Queue( layers[layer], new Playing { Name = "" }, new AsmTransition( AsmTransitionType.Smooth, AsmEasing.Linear, -1, fade, -1 ) );
	}

	/// <summary>Sends an event to the current states; true when one of them reacts to it.</summary>
	public bool Send( string eventName )
	{
		bool any = false;
		foreach ( var layer in layers )
		{
			if ( layer.Current?.State is not { } state ) continue;
			foreach ( var e in state.Events )
			{
				if ( !string.Equals( e.Name, eventName, StringComparison.OrdinalIgnoreCase ) || !e.Transition.HasTarget ) continue;
				Go( layer, e.Transition );
				any = true;
				break;
			}
		}
		return any;
	}

	public void SetVariable( string name, float value )
	{
		if ( asm?.VariableIndex( name ) is not (int i and >= 0) ) return;
		variables[i] = value;
		variableSet[i] = true;
	}

	public float GetVariable( string name ) => asm?.VariableIndex( name ) is int i and >= 0 ? variables[i] : 0;

	/// <summary>Name of the state or clip a layer plays or is about to play, "" for none.</summary>
	public string StateOf( int layer = 0 ) => layer < layers.Length ? (layers[layer].Next ?? layers[layer].Current)?.Name ?? "" : "";

	/// <summary>What a layer plays right now, without what is still loading.</summary>
	public string PlayingOf( int layer = 0 ) => layer < layers.Length ? layers[layer].Current?.Name ?? "" : "";

	/// <summary>True when the layer's state came to its end and nothing follows.</summary>
	public bool IsFinished( int layer = 0 ) => layer >= layers.Length || layers[layer].Next == null && (layers[layer].Current?.Finished ?? true);

	/// <summary>Cycles played by the layer's current state: 0.5 is half-way through, above 1 it has looped.</summary>
	public float Progress( int layer = 0 ) => layer < layers.Length && layers[layer].Current is { } p ? (float)p.Cycle : 0;

	/// <summary>Seconds one pass of the layer's current state takes at its present speed.</summary>
	public float LengthOf( int layer = 0 ) => layer < layers.Length ? layers[layer].Current?.Length ?? 0 : 0;

	/// <summary>Whether the current state of a layer carries a tag of the game (idle, run, climb...).</summary>
	public bool HasFlag( string flag, int layer = 0 ) => layer < layers.Length && layers[layer].Current?.State is { } s && s.FlagNames.Contains( flag );

	/// <summary>Whether a window of this trigger type is open (<c>Recoil</c>, <c>STATE_ACTION</c>...), on any layer.</summary>
	public bool IsOpen( string triggerType ) => layers.Any( l => l.Current?.Open?.Any( t => t.TriggerType == triggerType ) ?? false );

	/// <summary>Weight of the physical bones in the current state (see <see cref="AsmState.PbaBlendFactor"/>).</summary>
	public float PhysicsWeight => layers[0].Current?.State is { } s ? s.UsePba ? s.UsePbaBlendFactor ? s.PbaBlendFactor : 1 : 0 : 1;

	/// <summary>The clip with the most say on a layer and where it stands in seconds, for the animations beside it.</summary>
	public (MotionClip Clip, float Seconds, bool Loops) Lead( int layer = 0 )
	{
		var p = layers[layer].Current;
		if ( p == null || p.Silent ) return default;
		var voice = LeadVoice( p );
		if ( voice?.Sampler == null ) return default;
		return (voice.Clip, voice.Start + (float)Fraction( p.Cycle, p.Loops ) * voice.Span, p.Loops);
	}

	int LayerOf( AsmState state ) => Math.Clamp( state.DefaultLayerIndex, 0, layers.Length - 1 );

	/// <summary>Cycle carries the seconds to start at, negated, until the length is known.</summary>
	static Playing Of( AsmState state, float seconds ) => new()
	{
		Name = state.Name, State = state, Speed = state.Speed, Loops = state.Loops, Cycle = -seconds,
	};

	void Queue( Layer layer, Playing next, AsmTransition how )
	{
		layer.Next = next;
		layer.How = how;
		layer.Synchronize = how.Type == AsmTransitionType.Synchronize;
	}

	void Go( Layer from, AsmTransition transition )
	{
		var state = asm.States[transition.TargetStateIndex];
		Queue( layers[LayerOf( state )], Of( state, 0 ), transition );
		// A state of another layer going back to "null" means its own layer falls silent.
		if ( state.Type == AsmStateType.NullState && from != layers[LayerOf( state )] )
		{
			layers[LayerOf( state )].Next = null;
			Queue( from, Of( state, 0 ), transition );
		}
	}

	// ---------------------------------------------------------------- moving on

	/// <summary>Moves everything on by <paramref name="seconds"/>.</summary>
	public void Update( float seconds )
	{
		foreach ( var layer in layers )
		{
			Begin( layer );
			for ( int i = 0; i < layer.Stack.Count; i++ )
			{
				var p = layer.Stack[i];
				bool current = i == layer.Stack.Count - 1;
				p.FadeAge += seconds;
				if ( p.Held && p.Weight >= 1 ) p.Held = false;
				Advance( p, p.Frozen || p.Held ? 0 : seconds, current );
			}
			// What is under a full-strength state can't be seen any more.
			int top = layer.Stack.FindLastIndex( p => p.Weight >= 1 );
			if ( top > 0 ) layer.Stack.RemoveRange( 0, top );

			var now = layer.Current;
			if ( now?.State is { } state && !now.Ended && layer.Next == null && now.State.EndTransition.HasTarget && (now.Finished || now.Loops && now.Cycle >= 1) )
			{
				now.Ended = true;
				Go( layer, state.EndTransition );
				Begin( layer );
			}
		}
	}

	/// <summary>Starts what is waiting, if it can start.</summary>
	void Begin( Layer layer )
	{
		var next = layer.Next;
		if ( next == null || !Prepare( next ) ) return;
		var from = layer.Current;
		var type = layer.How.Type;
		if ( type is AsmTransitionType.WaitFrom or AsmTransitionType.WaitFromHoldTo && from is { Silent: false, Finished: false } && !(from.Loops && from.Cycle >= 1) ) return;

		layer.Next = null;
		next.Length = Length( next );
		if ( next.Cycle < 0 ) next.Cycle = next.Length > 0 ? -next.Cycle / next.Length : 0;
		if ( !next.Loops && next.Cycle > 1 ) next.Cycle = 1;
		if ( layer.Synchronize && from is { Silent: false } ) next.Cycle = Fraction( from.Cycle, from.Loops );
		next.Previous = next.Cycle > 0 ? next.Cycle : -1e-6;

		next.FadeTime = from == null || type is AsmTransitionType.Immediate or AsmTransitionType.WaitFrom ? 0 : TimeOf( layer.How );
		next.Easing = layer.How.Easing;
		if ( from != null )
		{
			if ( type is AsmTransitionType.Frozen or AsmTransitionType.HoldBoth ) from.Frozen = true;
			if ( type is AsmTransitionType.HoldTo or AsmTransitionType.HoldBoth or AsmTransitionType.WaitFromHoldTo ) next.Held = next.FadeTime > 0;
			if ( from.Open != null ) foreach ( var t in from.Open ) Events.Add( new MotionEvent( MotionEventKind.Leave, from.Name, null, t ) );
			from.Open = null;
		}
		// Something may keep switching faster than its fades end.
		if ( layer.Stack.Count >= 6 ) layer.Stack.RemoveAt( 0 );
		layer.Stack.Add( next );
		if ( !next.Silent ) Events.Add( new MotionEvent( MotionEventKind.Started, next.Name, null, null ) );
	}

	float TimeOf( AsmTransition t ) => t.TimeVariableIndex >= 0 && variableSet[t.TimeVariableIndex] ? variables[t.TimeVariableIndex] : t.Time;

	/// <summary>Finds the clips of a state. False while one of them is still loading.</summary>
	bool Prepare( Playing p )
	{
		if ( p.Silent ) return true;
		bool ready = true;
		if ( p.ClipName != null ) ready = AddVoice( p, -1, null, p.ClipName );
		else foreach ( int c in asm.StateClips( p.State ) ) ready &= AddVoice( p, c, asm.Clips[c], asm.Clips[c].ResourceName );
		return ready;
	}

	bool AddVoice( Playing p, int key, AsmClip settings, string name )
	{
		if ( p.Voices.ContainsKey( key ) ) return true;
		var clip = clips( name );
		if ( clip == null ) return false;
		var voice = new Voice { Clip = clip, Settings = settings };
		if ( clip.File is { } file )
		{
			voice.Sampler = new AnimationSampler( file );
			voice.Span = file.Duration;
			if ( clip.TrackOfBone != null ) voice.Tracks = new BoneTransform[file.TrackCount];
			if ( settings != null )
			{
				// Ranges count the clip's own frames.
				float rate = Math.Max( file.SampleRate, 1 );
				float end = settings.PlayUntilAnimationEnd || settings.End < 0 ? file.Duration : Math.Min( settings.End / rate, file.Duration );
				voice.Start = Math.Clamp( settings.Start / rate, 0, end );
				voice.Span = end - voice.Start;
				voice.Speed = settings.Speed > 0 ? settings.Speed : 1;
			}
		}
		p.Voices[key] = voice;
		return true;
	}

	static double Fraction( double cycle, bool loops ) => loops ? cycle - Math.Floor( cycle ) : Math.Clamp( cycle, 0, 1 );

	void Advance( Playing p, float seconds, bool current )
	{
		if ( p.Silent ) return;
		p.Length = Length( p );
		float speed = p.Speed * Speed;
		if ( p.State is { SpeedVariableIndex: >= 0 } s ) speed *= variables[s.SpeedVariableIndex];
		double before = p.Previous;
		if ( !p.Finished )
		{
			if ( p.Length > 1e-4f ) p.Cycle += seconds * speed / p.Length;
			else if ( !p.Loops ) p.Cycle = 1;
			if ( p.Cycle < 0 ) p.Cycle = p.Loops ? p.Cycle - Math.Floor( p.Cycle ) : 0;
		}
		double end = p.State is { MaxCycles: > 1 } m ? m.MaxCycles : 1;
		bool finished = !p.Loops && p.Cycle >= end;
		if ( finished ) p.Cycle = end;
		if ( current ) Fire( p, before, p.Cycle );
		p.Previous = p.Cycle;
		if ( finished && !p.Finished )
		{
			p.Finished = true;
			if ( current ) Events.Add( new MotionEvent( MotionEventKind.Finished, p.Name, null, null ) );
		}
	}

	/// <summary>Reports the triggers passed between two moments.</summary>
	void Fire( Playing p, double from, double to )
	{
		var voice = LeadVoice( p );
		if ( voice?.Settings is not { TriggerCount: > 0 } clip || voice.Span <= 0 ) return;
		void Pass( double at, double length, AsmTrigger t )
		{
			// A window lasting over the end of a pass closes in the next one.
			for ( double n = Math.Floor( Math.Max( 0, from ) ) - 1; n <= to; n++ )
			{
				double open = n + at, close = open + length;
				if ( !p.Loops && n != 0 || n < 0 && length <= 0 ) continue;
				if ( open > from && open <= to )
				{
					Events.Add( new MotionEvent( t.Timing == AsmTriggerTiming.Hit ? MotionEventKind.Hit : MotionEventKind.Enter, p.Name, clip.Name, t ) );
					if ( t.Timing == AsmTriggerTiming.EnterLeave ) (p.Open ??= new()).Add( t );
				}
				if ( t.Timing == AsmTriggerTiming.EnterLeave && close > from && close <= to && (p.Open?.Remove( t ) ?? false) )
					Events.Add( new MotionEvent( MotionEventKind.Leave, p.Name, clip.Name, t ) );
			}
		}
		foreach ( var t in clip.Triggers )
		{
			double at = (t.Seconds - voice.Start) / voice.Span;
			// A few triggers lie just past the end of their clip; the game's clips would never reach them.
			if ( at > 1 && voice.Clip.File.Duration <= voice.Start + voice.Span + 1e-3f ) at = 1;
			if ( at < 0 || at > 1 ) continue;
			// The end of a loop is its beginning.
			if ( p.Loops && at >= 1 ) at = 0.9999;
			Pass( at, t.DurationSeconds / voice.Span, t );
		}
	}

	// ---------------------------------------------------------------- blend trees

	/// <summary>The clip with the highest weight.</summary>
	Voice LeadVoice( Playing p )
	{
		if ( p.ClipName != null ) return p.Voices.GetValueOrDefault( -1 );
		if ( p.State.Type == AsmStateType.Clip ) return p.Voices.GetValueOrDefault( p.State.ClipIndex );
		var node = asm.BlendNodes[p.State.BlendNodeIndex];
		while ( true )
		{
			switch ( node.Type )
			{
				case AsmBlendNodeType.Clip:
					return p.Voices.GetValueOrDefault( node.ClipIndex );
				case AsmBlendNodeType.Lerp or AsmBlendNodeType.TwoPointLerp when node.ChildCount > 0:
					Neighbours( node, out int a, out int b, out float t );
					node = asm.BlendNodes[t < 0.5f ? a : b];
					break;
				case AsmBlendNodeType.BlendSpace:
					Corners( asm.BlendSpaces[node.BlendSpaceIndex], out var corner, out var weight );
					int best = weight.X >= weight.Y && weight.X >= weight.Z ? corner.A : weight.Y >= weight.Z ? corner.B : corner.C;
					return p.Voices.GetValueOrDefault( asm.BlendSpaces[node.BlendSpaceIndex].ClipIndices[best] );
				default:
					if ( node.ChildCount == 0 || !node.HasChildNodes ) return null;
					node = asm.BlendNodes[node.ChildOffset];
					break;
			}
		}
	}

	/// <summary>
	/// Seconds one pass takes. Clips blended together keep in step, so walking and running plant their feet at the same time;
	/// the pass then lasts the weighted mean of their lengths.
	/// </summary>
	float Length( Playing p )
	{
		if ( p.Silent ) return 0;
		if ( p.ClipName != null ) return p.Voices[-1].Length;
		return p.State.Type == AsmStateType.Clip ? p.Voices[p.State.ClipIndex].Length : LengthOfNode( p, p.State.BlendNodeIndex );
	}

	float LengthOfNode( Playing p, int index )
	{
		var node = asm.BlendNodes[index];
		switch ( node.Type )
		{
			case AsmBlendNodeType.Clip:
				return p.Voices[node.ClipIndex].Length;
			case AsmBlendNodeType.Lerp or AsmBlendNodeType.TwoPointLerp when node.ChildCount > 0:
				Neighbours( node, out int a, out int b, out float t );
				float la = LengthOfNode( p, a );
				return a == b ? la : la + (LengthOfNode( p, b ) - la) * t;
			case AsmBlendNodeType.BlendSpace:
				var space = asm.BlendSpaces[node.BlendSpaceIndex];
				Corners( space, out var c, out var w );
				return p.Voices[space.ClipIndices[c.A]].Length * w.X + p.Voices[space.ClipIndices[c.B]].Length * w.Y + p.Voices[space.ClipIndices[c.C]].Length * w.Z;
			default:
				return node.HasChildNodes && node.ChildCount > 0 ? LengthOfNode( p, node.ChildOffset ) : 0;
		}
	}

	/// <summary>The two children of a LERP node around its factor.</summary>
	void Neighbours( AsmBlendNode node, out int a, out int b, out float t )
	{
		float factor = node.FactorVariableIndex >= 0 ? variables[node.FactorVariableIndex] : node.FactorTarget;
		a = b = node.ChildOffset;
		t = 0;
		for ( int i = 0; i < node.ChildCount; i++ )
		{
			int child = node.ChildOffset + i;
			float at = asm.BlendNodes[child].FactorTarget;
			if ( at <= factor || i == 0 ) a = b = child;
			else
			{
				b = child;
				float low = asm.BlendNodes[a].FactorTarget;
				t = at > low ? Math.Clamp( (factor - low) / (at - low), 0, 1 ) : 0;
				return;
			}
		}
	}

	/// <summary>The triangle of a blend space around the current point, or the nearest one, and the weights of its corners.</summary>
	void Corners( AsmBlendSpace space, out AsmBlendTriangle corner, out Vector3 weight )
	{
		float x = space.XVariableIndex >= 0 ? variables[space.XVariableIndex] : 0, y = space.YVariableIndex >= 0 ? variables[space.YVariableIndex] : 0;
		var point = new Vector2( Math.Clamp( x, space.XMin, space.XMax ), Math.Clamp( y, space.YMin, space.YMax ) );
		corner = default;
		weight = Vector3.UnitX;
		float best = float.MaxValue;
		foreach ( var t in space.Triangles )
		{
			Vector2 a = space.Points[t.A], b = space.Points[t.B], c = space.Points[t.C];
			float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
			if ( MathF.Abs( area ) < 1e-9f ) continue;
			float wb = ((point.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (point.Y - a.Y)) / area;
			float wc = ((b.X - a.X) * (point.Y - a.Y) - (point.X - a.X) * (b.Y - a.Y)) / area;
			var w = Vector3.Max( new Vector3( 1 - wb - wc, wb, wc ), Vector3.Zero );
			w /= w.X + w.Y + w.Z;
			float off = Vector2.DistanceSquared( a * w.X + b * w.Y + c * w.Z, point );
			if ( off >= best ) continue;
			(best, corner, weight) = (off, t, w);
			if ( off < 1e-10f ) return;
		}
	}

	// ---------------------------------------------------------------- posing

	BoneTransform[] Rent() => pool.Count > 0 ? pool.Pop() : new BoneTransform[Bones + 1];

	/// <summary>
	/// The pose after the last update: each bone relative to its parent. False when nothing plays yet, and the pose is the bind
	/// pose then.
	/// </summary>
	public bool Evaluate( Span<BoneTransform> local )
	{
		// The character's own movement travels as one more bone behind the others and so blends like them.
		var pose = Rent();
		Rest( pose, false );
		bool any = false;
		if ( asm is { BlendTreeRootNode: >= 0 } && layers.Length > 1 ) any = Compose( asm.BlendTreeRootNode, pose ).Any;
		else
			for ( int i = 0; i < layers.Length; i++ )
			{
				var over = Rent();
				float weight = PoseLayer( layers[i], over, IsAdditive( i ) );
				any |= weight > 0;
				Apply( pose, over, i, weight );
				pool.Push( over );
			}
		pose.AsSpan( 0, Bones ).CopyTo( local );
		RootMotion = pose[Bones];
		pool.Push( pose );
		return any;
	}

	bool IsAdditive( int layer ) => asm != null && layer < asm.Layers.Count && asm.Layers[layer].Blend == AsmLayerBlend.Additive;

	void Rest( BoneTransform[] pose, bool additive )
	{
		if ( additive ) Array.Fill( pose, BoneTransform.Identity );
		else rig.Skeleton.BindPose.AsSpan().CopyTo( pose );
		pose[Bones] = BoneTransform.Identity;
	}

	/// <summary>Evaluates a node of the tree that puts the layers together. The pose already holds the bind pose.</summary>
	(bool Any, int Layer, float Weight) Compose( int index, BoneTransform[] pose )
	{
		var node = asm.BlendNodes[index];
		if ( node.Type == AsmBlendNodeType.Layer )
		{
			float weight = PoseLayer( layers[node.LayerIndex], pose, IsAdditive( node.LayerIndex ) );
			return (weight > 0, node.LayerIndex, weight);
		}
		if ( !node.HasChildNodes || node.ChildCount == 0 ) return default;
		var result = Compose( node.ChildOffset, pose );
		for ( int i = 1; i < node.ChildCount; i++ )
		{
			var over = Rent();
			Rest( over, false );
			var top = Compose( node.ChildOffset + i, over );
			result.Any |= top.Any;
			if ( top.Any ) Apply( pose, over, top.Layer, top.Weight );
			pool.Push( over );
		}
		return result;
	}

	/// <summary>Puts a layer on top of a pose, on the bones of its mask.</summary>
	void Apply( BoneTransform[] pose, BoneTransform[] over, int layer, float weight )
	{
		if ( weight <= 0 ) return;
		int maskIndex = asm != null && layer < asm.Layers.Count ? asm.Layers[layer].BlendMaskIndex : -1;
		var mask = maskIndex >= 0 ? masks[maskIndex] : null;
		bool additive = IsAdditive( layer );
		for ( int i = 0; i < Bones; i++ )
		{
			if ( mask != null && !mask[i] ) continue;
			pose[i] = additive ? Add( pose[i], over[i], weight ) : weight >= 1 ? over[i] : Pose.Lerp( pose[i], over[i], weight );
		}
		if ( layer == 0 ) pose[Bones] = over[Bones];
	}

	/// <summary>A delta clip on top of a pose: turned and moved in the bone's own space, scales multiplied (ACL's additive0).</summary>
	static BoneTransform Add( BoneTransform pose, BoneTransform delta, float weight )
	{
		if ( weight < 1 ) delta = Pose.Lerp( BoneTransform.Identity, delta, weight );
		return new BoneTransform( pose.Position + delta.Position, Pose.Normalize( pose.Rotation * delta.Rotation ), pose.Scale * delta.Scale );
	}

	/// <summary>Blends what a layer plays; returns how strongly the layer shows.</summary>
	float PoseLayer( Layer layer, BoneTransform[] pose, bool additive )
	{
		float strength = 0;
		foreach ( var p in layer.Stack )
		{
			float weight = p.Weight;
			if ( p.Silent )
			{
				strength *= 1 - weight;
				continue;
			}
			if ( strength <= 0 )
			{
				PosePlaying( p, pose, additive );
				strength = weight;
				continue;
			}
			var over = Rent();
			PosePlaying( p, over, additive );
			for ( int i = 0; i <= Bones; i++ ) pose[i] = Pose.Lerp( pose[i], over[i], weight );
			pool.Push( over );
			strength += (1 - strength) * weight;
		}
		return strength;
	}

	void PosePlaying( Playing p, BoneTransform[] pose, bool additive )
	{
		if ( p.ClipName != null ) PoseVoice( p, p.Voices[-1], pose );
		else if ( p.State.Type == AsmStateType.Clip ) PoseVoice( p, p.Voices[p.State.ClipIndex], pose );
		else PoseNode( p, p.State.BlendNodeIndex, pose );
	}

	void PoseNode( Playing p, int index, BoneTransform[] pose )
	{
		var node = asm.BlendNodes[index];
		switch ( node.Type )
		{
			case AsmBlendNodeType.Clip:
				PoseVoice( p, p.Voices[node.ClipIndex], pose );
				return;
			case AsmBlendNodeType.Lerp or AsmBlendNodeType.TwoPointLerp when node.ChildCount > 0:
				Neighbours( node, out int a, out int b, out float t );
				if ( t < 1 ) PoseNode( p, a, pose );
				else PoseNode( p, b, pose );
				if ( a == b || t <= 0 || t >= 1 ) return;
				var other = Rent();
				PoseNode( p, b, other );
				for ( int i = 0; i <= Bones; i++ ) pose[i] = Pose.Lerp( pose[i], other[i], t );
				pool.Push( other );
				return;
			case AsmBlendNodeType.BlendSpace:
				var space = asm.BlendSpaces[node.BlendSpaceIndex];
				Corners( space, out var c, out var w );
				float sum = 0;
				Mix( c.A, w.X );
				Mix( c.B, w.Y );
				Mix( c.C, w.Z );
				void Mix( int corner, float weight )
				{
					if ( weight < 1e-4f ) return;
					sum += weight;
					var voice = p.Voices[space.ClipIndices[corner]];
					if ( sum == weight )
					{
						PoseVoice( p, voice, pose );
						return;
					}
					var third = Rent();
					PoseVoice( p, voice, third );
					for ( int i = 0; i <= Bones; i++ ) pose[i] = Pose.Lerp( pose[i], third[i], weight / sum );
					pool.Push( third );
				}
				return;
			default:
				if ( !node.HasChildNodes || node.ChildCount == 0 )
				{
					Rest( pose, false );
					return;
				}
				PoseNode( p, node.ChildOffset, pose );
				for ( int k = 1; k < node.ChildCount; k++ )
				{
					var over = Rent();
					PoseNode( p, node.ChildOffset + k, over );
					for ( int i = 0; i < Bones; i++ ) pose[i] = node.Type == AsmBlendNodeType.Additive ? Add( pose[i], over[i], 1 ) : over[i];
					pool.Push( over );
				}
				return;
		}
	}

	void PoseVoice( Playing p, Voice voice, BoneTransform[] pose )
	{
		var file = voice.Clip.File;
		if ( file == null )
		{
			Rest( pose, false );
			return;
		}
		float at = (float)Fraction( p.Cycle, p.Loops );
		float seconds = voice.Start + at * voice.Span;
		if ( voice.Clip.TrackOfBone is { } tracks )
		{
			voice.Sampler.Sample( seconds, voice.Tracks );
			Rest( pose, file.IsAdditive );
			for ( int i = 0; i < tracks.Length; i++ )
				if ( tracks[i] >= 0 ) pose[i] = voice.Tracks[tracks[i]];
		}
		else voice.Sampler.Sample( seconds, pose.AsSpan( 0, Bones ) );
		if ( voice.Settings is { BlendMaskIndex: >= 0 } masked && !file.IsAdditive )
		{
			var mask = masks[masked.BlendMaskIndex];
			for ( int i = 0; i < Bones; i++ )
				if ( !mask[i] ) pose[i] = rig.Skeleton.BindPose[i];
		}

		pose[Bones] = file.HasRootMotion ? Travelled( p, voice ) : BoneTransform.Identity;
		if ( voice.Settings?.Mirror ?? false )
		{
			rig.Mirror( pose.AsSpan( 0, Bones ), scratchA, scratchB );
			pose[Bones] = MotionRig.MirrorMotion( pose[Bones] );
		}
	}

	/// <summary>Root motion since the voice was last posed, over the end of a loop if need be.</summary>
	static BoneTransform Travelled( Playing p, Voice voice )
	{
		double from = double.IsNaN( voice.SampledTo ) ? p.Cycle : voice.SampledTo;
		voice.SampledTo = p.Cycle;
		if ( from == p.Cycle ) return BoneTransform.Identity;
		var a = voice.Sampler.SampleRoot( voice.Start + (float)Fraction( from, p.Loops ) * voice.Span );
		var b = voice.Sampler.SampleRoot( voice.Start + (float)Fraction( p.Cycle, p.Loops ) * voice.Span );
		if ( p.Loops && Math.Floor( p.Cycle ) > Math.Floor( from ) )
			return Then( Between( a, voice.Sampler.SampleRoot( voice.Start + voice.Span ) ), Between( voice.Sampler.SampleRoot( voice.Start ), b ) );
		return Between( a, b );
	}

	static BoneTransform Between( BoneTransform a, BoneTransform b )
	{
		var back = Quaternion.Conjugate( a.Rotation );
		return new BoneTransform( Vector3.Transform( b.Position - a.Position, back ), back * b.Rotation, Vector3.One );
	}

	static BoneTransform Then( BoneTransform a, BoneTransform b ) =>
		new( a.Position + Vector3.Transform( b.Position, a.Rotation ), a.Rotation * b.Rotation, Vector3.One );
}
