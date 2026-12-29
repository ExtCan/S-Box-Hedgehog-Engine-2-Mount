using System;
using System.Collections;
using HedgehogEngine2.Formats.AnimGraph;
using Sandbox.Npcs;

namespace HedgehogEngine2;

/// <summary>
/// What a character does while it stands about, talks and is bothered. The names are states of its machine, or clips where
/// there is no such state; lists take the beginnings of names. As it is here it fits everyone who lives in White Space.
/// </summary>
sealed record CharacterManner
{
	/// <summary>Passes the time with these.</summary>
	public string[] Acts { get; init; } = ["idle_act"];

	/// <summary>Talks or listens like this: how it begins, what goes on, how it ends.</summary>
	public (string Start, string Loop, string End) Speech { get; init; } = ("talk_start", "talk_loop", "talk_end");

	/// <summary>Single gestures that go with a line.</summary>
	public string[] Gestures { get; init; } = ["talk_act", "talk_hear", "talk_oneshot", "ev_"];

	/// <summary>Someone ran into it or hurt it.</summary>
	public string Flinch { get; init; } = "act_clash";

	/// <summary>A clip with a speaking mouth, for who has a voice but no state that moves the lips to it.</summary>
	public string Mouth { get; init; } = "";

	/// <summary>A thing rather than somebody: it turns to nobody.</summary>
	public bool Still { get; init; }
}

/// <summary>
/// Everyone in the game who is no enemy. Stands about, now and then does something, follows whoever comes near with the eyes
/// and then with the body, is annoyed when run into, and talks when used. How far, how often and in which order is the game's
/// (White Space); those the game never lets anyone talk to do what they have clips for.
/// </summary>
[Title( "Friendly Character" ), Category( "Hedgehog Engine 2" ), Icon( "emoji_people" )]
public sealed class FriendlyCharacter : HedgehogNpc, Component.IPressable
{
	/// <summary>Metres from the game's code: looks at someone, can be talked to, notices being run into.</summary>
	const float LookReach = 5, TalkReach = 4, ClashReach = 2.5f;

	/// <summary>Seconds between two idle acts: the values of every placement.</summary>
	const float ActFrom = 30, ActTo = 60;

	/// <summary>Metres per second from which someone runs into it: a player of the sandbox walks at 7 and runs at 12.</summary>
	const float ClashSpeed = 9;

	/// <summary>Degrees the head alone follows someone before the body turns after it.</summary>
	const float HeadOnly = 50;

	/// <summary>Seconds one motion takes to become the next where the state machine names no way between them.</summary>
	const float Blend = 0.25f;

	/// <summary>Who has no clip for turning walks round: metres per second, as fast as the feet go in "walk_loop", and degrees per second.</summary>
	const float WalkSpeed = 0.8f, WalkTurn = 130;

	public override string Faction => Factions.Citizen;

	[Sync] GameObject Watched { get; set; }
	[Sync] bool Talking { get; set; }
	string Idle => Info.Idle;
	CharacterManner Manner => Info.Manner;

	List<string> acts, gestures, faces;
	TimeUntil nextAct, nextBlink, nextClash, nextLook;
	TimeSince aside;
	GameObject partner;

	/// <summary>Where it walks in this frame, units per second.</summary>
	Vector3 walk;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Motion.IsValid() ) Motion.Posing += TurnHead;
		nextAct = Game.Random.Float( ActFrom, ActTo );
	}

	protected override void OnDestroy()
	{
		if ( Motion.IsValid() ) Motion.Posing -= TurnHead;
		voice?.Stop();
		base.OnDestroy();
	}

	protected override void Think()
	{
		walk = Vector3.Zero;
		LookForSomeone();
		if ( Motion.IsValid() && Motion.Ready )
		{
			if ( acts is null ) Learn();
			Blink();
			Lips();
			LookAside();
		}
		base.Think();
		// It falls when the ground under it goes away, whatever it is doing.
		if ( Mover is not null && !Carried ) Mover.Move( walk );
	}

	/// <summary>In somebody's grip it just hangs, and begins anew when it is let go.</summary>
	protected override void OnCarryStarted( GameObject carrier )
	{
		base.OnCarryStarted( carrier );
		EndTalk();
		Routine.Start( null );
		if ( Motion.IsValid() && Motion.Ready ) Go( Idle );
	}

	/// <summary>The nearest player, and whether they are running into it.</summary>
	void LookForSomeone()
	{
		if ( !nextLook ) return;
		nextLook = 0.1f;
		GameObject best = null;
		float nearest = LookReach * M + Size.x;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			float distance = player.WorldPosition.Distance( WorldPosition );
			if ( distance >= nearest ) continue;
			(nearest, best) = (distance, player.GameObject);
		}
		Watched = best;
		if ( !best.IsValid() ) return;
		var speed = GetVelocity( best );
		var towards = (WorldPosition - best.WorldPosition).WithZ( 0 );
		// Slow ones have to touch it, fast ones only come close.
		float reach = Size.x + MathX.Lerp( 0.7f, ClashReach, Math.Clamp( speed.Length / M / 25, 0, 1 ) ) * M;
		if ( nextClash && speed.WithZ( 0 ).Length > ClashSpeed * M && towards.Length < reach && Vector3.Dot( speed, towards ) > 0 )
		{
			nextClash = 3;
			Clash();
		}
	}

	// ---------------------------------------------------------------- moving

	/// <summary>The states whose names begin like this, with or without a character's name before it, or the clip of just this name.</summary>
	List<string> Called( params string[] starts )
	{
		var states = Motion.Player.Machine?.States.Select( s => s.Name ).ToList() ?? [];
		return [.. starts.SelectMany( t => states.Where( s => s.StartsWith( t, StringComparison.OrdinalIgnoreCase ) || s.Contains( "@" + t, StringComparison.OrdinalIgnoreCase ) )
			.DefaultIfEmpty( Motion.HasClip( t ) ? t : null ) ).Where( n => n is not null )];
	}

	/// <summary>What there is to choose from.</summary>
	void Learn()
	{
		acts = Called( Manner.Acts );
		gestures = Called( Manner.Gestures );
		gestures.RemoveAll( g => g.EndsWith( "_loop" ) || g.EndsWith( "_end" ) );
		faces = Called( "face_" );
		// Those of Sonic Frontiers have each gesture once more for the upper body alone.
		acts.RemoveAll( a => a.EndsWith( "_upper" ) || a.EndsWith( "_loop" ) || a.EndsWith( "_end" ) );
		gestures.RemoveAll( g => g.EndsWith( "_upper" ) );
	}

	bool Can( string name ) => !string.IsNullOrEmpty( name ) && (Has( name ) || Motion.HasClip( name ));

	/// <summary>
	/// Goes over to a state or clip. The machine lists the ways between its states; where it lists none, one pose would jump to
	/// the next, so those get a short blend. So do ways that wait for a loop to come round when that would take long: hands
	/// would go on talking for seconds after the voice.
	/// </summary>
	void Go( string name, bool again = false, float blend = Blend )
	{
		if ( !again && Motion.State == name ) return;
		var machine = Motion.Player.Machine;
		if ( machine?.FindState( name ) is { } state )
		{
			int from = machine.StateIndex( Motion.Player.PlayingOf() );
			bool listed = machine.HasExplicitTransition( from, state.Index );
			if ( listed && machine.FindTransition( from, state.Index ).Type is AsmTransitionType.WaitFrom or AsmTransitionType.WaitFromHoldTo ) listed = Left() < 0.5f;
			Motion.SetState( name, again, listed ? -1 : blend );
		}
		else if ( Motion.HasClip( name ) ) Motion.Play( name, name.Contains( "loop" ), blend, restart: again );
	}

	/// <summary>Seconds until what plays has come to its end or round once more.</summary>
	float Left() => (1 - Motion.Progress % 1) * Motion.Player.LengthOf();

	/// <summary>Does something once, also when it could go on for ever, and waits for its end.</summary>
	IEnumerator Once( string name, float blend = Blend )
	{
		if ( !Can( name ) ) yield break;
		Go( name, true, blend );
		yield return null;
		// The limit is for what never begins.
		for ( float t = 0; t < 20 && Motion.State == name && !Motion.Finished && !(Motion.Player.PlayingOf() == name && Motion.Progress >= 1); t += Time.Delta ) yield return null;
	}

	/// <summary>
	/// One gesture. Some come in three parts, of which the first leads into the second by itself. The second would drop into
	/// standing from there: the third has to be asked for in time.
	/// </summary>
	IEnumerator Gesture( string name )
	{
		yield return Once( name );
		if ( !name.EndsWith( "_start" ) ) yield break;
		string loop = name[..^5] + "loop";
		while ( Motion.State == loop && (Motion.Player.PlayingOf() != loop || Left() > 0.15f) ) yield return null;
		yield return Once( name[..^5] + "end" );
	}

	protected override IEnumerator Live()
	{
		aside = 0;
		while ( true )
		{
			if ( partner.IsValid() ) yield return Talk();
			Go( Idle );
			if ( !Watched.IsValid() || MathF.Abs( Off( Watched ) ) < HeadOnly ) aside = 0;
			if ( aside > 0.4f && !Manner.Still ) yield return TurnRound( Watched );
			else if ( nextAct && acts.Count > 0 && !Watched.IsValid() )
			{
				nextAct = Game.Random.Float( ActFrom, ActTo );
				yield return Once( Game.Random.FromList( acts ) );
			}
			else yield return null;
		}
	}

	bool Turning => Motion.State is "turn" or "walk_loop" or "turn90_l" or "turn90_r" or "turn180" or "turn180_l" or "turn180_r";

	/// <summary>Degrees it would have to turn to face someone, to its left when above zero.</summary>
	float Off( GameObject who ) => TurnTo( who.WorldPosition - WorldPosition, 0 );

	IEnumerator TurnRound( GameObject to )
	{
		float off = Off( to );
		if ( Has( "turn" ) )
		{
			// Half a turn to the right at -1 and to the left at +1; the clips for less lie between.
			Motion.Set( "Turn_LR", Math.Clamp( off / 180, -1, 1 ) );
			// The clips begin at rest and looking straight ahead; from anything else it takes a moment to get there.
			Motion.SetState( "turn", true, Motion.State == Idle && MathF.Abs( look ) < 0.15f ? -1 : Blend );
			yield return null;
			float turned = 0;
			for ( float t = 0; t < 8 && Motion.State == "turn" && !Motion.Finished; t += Time.Delta )
			{
				// The clip tells how far the feet have carried it round.
				float step = Motion.RootMotion.Rotation.Yaw();
				WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() + step );
				turned += step;
				yield return null;
			}
			// Cubot's clips turn him in the hips instead: he faces the new way, but what he stands on doesn't, until now.
			if ( Motion.Finished && MathF.Abs( turned ) < 5 && MathF.Abs( off ) > 10 )
			{
				WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() + off );
				Network.ClearInterpolation();
				Motion.SetState( Idle, false, 0 );
			}
			yield break;
		}

		// Those of Sonic Frontiers have a clip for a quarter and one for half a turn: as much of it as is needed.
		string side = off > 0 ? "_l" : "_r";
		var clip = MathF.Abs( off ) < 135 && Has( "turn90" + side ) ? "turn90" + side : Has( "turn180" + side ) ? "turn180" + side : "turn180";
		if ( Has( clip ) )
		{
			float part = off / (clip.StartsWith( "turn90" ) ? 90 : 180);
			Motion.SetState( clip, true, Blend );
			yield return null;
			for ( float t = 0; t < 8 && Motion.State == clip && !Motion.Finished; t += Time.Delta )
			{
				WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() + MathF.Abs( Motion.RootMotion.Rotation.Yaw() ) * part );
				yield return null;
			}
			yield break;
		}
		if ( !Motion.HasClip( "walk_loop" ) )
		{
			// No clip for it at all: it just turns.
			for ( float t = 0; t < 3 && to.IsValid() && MathF.Abs( TurnTo( to.WorldPosition - WorldPosition, WalkTurn ) ) > 4; t += Time.Delta ) yield return null;
			yield break;
		}

		float pace = 0;
		Motion.Play( "walk_loop", true, 0.2f );
		for ( float t = 0; t < 3 && to.IsValid() && MathF.Abs( Off( to ) ) > 4; t += Time.Delta )
		{
			// Not before the feet move.
			if ( Motion.Player.PlayingOf() == "walk_loop" ) pace = MathF.Min( 1, pace + Time.Delta * 5 );
			var (left, right, yaw) = (Motion.Bone( "Foot_L" ).Position, Motion.Bone( "Foot_R" ).Position, WorldRotation.Yaw());
			TurnTo( to.WorldPosition - WorldPosition, WalkTurn * pace );
			// Round the foot it stands on, which is the lower one, or that would slide.
			var foot = left.z < right.z ? left : right;
			var round = foot + Rotation.FromYaw( WorldRotation.Yaw() - yaw ) * (WorldPosition - foot) - WorldPosition;
			walk = WorldRotation.Forward * WalkSpeed * M * pace + round.WithZ( 0 ) / MathF.Max( Time.Delta, 0.001f );
			yield return null;
		}
	}

	void Clash()
	{
		EndTalk();
		Routine.Start( Annoyed() );
	}

	IEnumerator Annoyed()
	{
		Face( "anger", "surprise" );
		if ( Can( Manner.Flinch ) ) yield return Once( Manner.Flinch, 0.1f );
		else yield return Wait( 1 );
		Face( "normal" );
	}

	// ---------------------------------------------------------------- the face

	void Face( params string[] kinds )
	{
		var fitting = faces.Where( f => kinds.Any( f.Contains ) ).ToList();
		if ( fitting.Count > 0 ) Motion.SetState( Game.Random.FromList( fitting ), true );
	}

	/// <summary>The eyes close for a moment. The layer is let go again, or it would hold the lids against everything else.</summary>
	void Blink()
	{
		if ( Motion.Player.Machine?.FindState( "blink" ) is not { } blink ) return;
		int layer = blink.DefaultLayerIndex;
		if ( Motion.StateOf( layer ) == "blink" )
		{
			if ( Motion.Player.IsFinished( layer ) ) Motion.Stop( layer, 0 );
		}
		else if ( nextBlink )
		{
			nextBlink = Game.Random.Float( 2, 6 );
			Motion.SetState( "blink" );
		}
	}

	/// <summary>The lips move for as long as the voice is heard.</summary>
	void Lips()
	{
		bool heard = voice is { IsValid: true, Started: true };
		if ( Motion.Player.Machine?.FindState( "lipsync" ) is not { } lips )
		{
			var wanted = heard ? Manner.Mouth : "";
			if ( Motion.Mouth != wanted ) Motion.Mouth = wanted;
			return;
		}
		int layer = lips.DefaultLayerIndex;
		bool moves = Motion.StateOf( layer ) == "lipsync";
		if ( heard && !moves ) Motion.SetState( "lipsync" );
		else if ( moves && !heard ) Motion.Stop( layer );
	}

	// ---------------------------------------------------------------- talking

	static readonly Dictionary<string, List<string>> lines = new();
	internal static void Clear() => lines.Clear();
	int spoken;
	CuePlayback voice;

	/// <summary>
	/// The character's lines in the sound files, by the letters at their end. Which line belongs to which moment of the story
	/// is only in the program, so they come in the order of their numbers.
	/// </summary>
	List<string> Lines()
	{
		if ( Info.Voice is null ) return [];
		if ( lines.TryGetValue( Info.Voice, out var known ) ) return known;
		known = [];
		var (from, most, step) = Info.VoiceNumbers;
		for ( int n = from; n <= most; n += step )
		{
			var cue = string.Format( Info.Voice, n );
			if ( He2Audio.Find( Mount, cue ).Cue is not null ) known.Add( cue );
		}
		return lines[Info.Voice] = known;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !Dying && !Talking && CanTalk && e.Source.IsValid() && e.Source.WorldPosition.Distance( WorldPosition ) < TalkReach * M + Size.x;
	bool CanTalk => Motion.IsValid() && Motion.Ready && (Info.Voice is not null || Can( Manner.Speech.Loop ));

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => CanTalk && !Talking ? new IPressable.Tooltip( "Listen", "chat", DisplayName ) : null;

	bool IPressable.Press( IPressable.Event e )
	{
		AskToTalk( e.Source.GameObject.Root );
		return true;
	}

	[Rpc.Host]
	void AskToTalk( GameObject who )
	{
		if ( Talking || Dying || !who.IsValid() ) return;
		partner = who;
		Talking = true;
		// A turn is finished first, since it is for whoever asks as a rule. Everything else can wait.
		if ( !Turning ) Routine.Start( Live() );
	}

	/// <summary>
	/// Two lines each time. The first is talked in the ordinary way, the second comes with a gesture, if there are any; where
	/// a line is longer than its gesture, the rest is talked. Who has no voice listens and answers with a gesture.
	/// </summary>
	IEnumerator Talk()
	{
		var said = Lines();
		var (start, loop, end) = Manner.Speech;
		bool going = false;
		if ( MathF.Abs( Off( partner ) ) > 20 && !Manner.Still ) yield return TurnRound( partner );

		for ( int i = 0; i < 2 && partner.IsValid() && partner.WorldPosition.Distance( WorldPosition ) < (TalkReach + 2) * M; i++ )
		{
			bool gestured = gestures.Count > 0 && (i > 0 || !Can( loop ));
			if ( gestured && going )
			{
				// Gestures begin where the talking ends.
				yield return Once( end );
				going = false;
			}
			Face( "smile", "normal" );
			if ( said.Count > 0 )
			{
				Speak( said[spoken++ % said.Count] );
				// The first sound of a voice has to be read.
				for ( float t = 0; t < 1.5f && voice is { IsValid: true, Started: false }; t += Time.Delta ) yield return null;
			}
			if ( gestured )
			{
				yield return Gesture( Game.Random.FromList( gestures ) );
				Go( Idle );
			}
			// Without a voice, or where nobody hears it, a line takes as long as a short one.
			float least = said.Count > 0 && !Application.IsHeadless ? 0 : gestured ? 0.5f : 2.5f;
			if ( !going && Can( loop ) && (Speaks || !gestured) )
			{
				if ( Can( start ) ) yield return Once( start );
				Go( loop );
				going = true;
			}
			for ( float t = 0; t < 20 && (Speaks || t < least); t += Time.Delta ) yield return null;
			yield return Wait( 0.3f );
		}
		if ( going ) yield return Once( end );
		Face( "normal" );
		EndTalk();
	}

	bool Speaks => voice is { IsValid: true };

	void EndTalk()
	{
		Hush();
		Talking = false;
		partner = null;
	}

	[Rpc.Broadcast]
	void Speak( string cue )
	{
		voice?.Stop();
		voice = Application.IsHeadless || Mount is null ? null : He2Audio.PlayOn( Mount, cue, GameObject, Vector3.Up * Size.z * 1.6f );
	}

	[Rpc.Broadcast]
	void Hush() { voice?.Stop(); voice = null; }

	// ---------------------------------------------------------------- the head

	/// <summary>How far head and neck are turned off the clip, degrees.</summary>
	Vector2 turned;
	(int Bone, float Part, int[] Under)[] spine;

	/// <summary>Where the head points in the clip and where it should: to the left and down, degrees. Straight ahead is zero.</summary>
	Vector2 faced, wanted;

	/// <summary>The way ahead as the head bone sees it.</summary>
	Vector3 front;

	/// <summary>The eyes it looks at, and whether its own clip leaves looking to us: found on the main thread, since <see cref="TurnHead"/> runs on any.</summary>
	Vector3? gaze;
	bool free;

	/// <summary>-1 to 1: how far the idle loop has it look to its right or left. White Space's characters have clips for that.</summary>
	float look;

	protected override void OnPreRender()
	{
		base.OnPreRender();
		gaze = null;
		if ( Dying || !Watched.IsValid() || !Motion.IsValid() ) return;
		gaze = Watched.GetComponent<PlayerController>() is { } player ? player.WorldPosition + Vector3.Up * player.BodyHeight * 0.9f : Watched.WorldPosition;
		free = Motion.State == Idle || Turning;
	}

	void LookAside()
	{
		if ( Motion.Player.Machine?.VariableIndex( "Idle_Loop_LR" ) is not >= 0 ) return;
		// Everyone's clips reach differently far, so it goes on until the head points there.
		if ( Motion.State == Idle && gaze is not null ) look = Math.Clamp( look + Math.Clamp( (wanted.x - faced.x) * 0.05f, -2.5f, 2.5f ) * Time.Delta, -1, 1 );
		else look = look.Approach( 0, Time.Delta * 2 );
		Motion.Set( "Idle_Loop_LR", look );
	}

	void TurnHead( HedgehogAnimator motion, Transform[] pose )
	{
		spine ??= Spine( motion.Renderer.Model );
		if ( spine.Length == 0 ) return;
		var head = pose[spine[^1].Bone];
		if ( front == default ) front = motion.Renderer.Model.GetBoneTransform( spine[^1].Bone ).Rotation.Inverse * Vector3.Forward;
		faced = Way( head.Rotation * front );
		wanted = Vector2.Zero;
		var wish = Vector2.Zero;
		// Behind it: straight on until the body has turned.
		if ( gaze is { } eyes && Way( motion.Renderer.WorldTransform.PointToLocal( eyes ) - head.Position ) is { x: > -110 and < 110 } way )
		{
			wanted = new Vector2( Math.Clamp( way.x, -65, 65 ), Math.Clamp( way.y, -35, 30 ) );
			// While it only stands it looks exactly there. A gesture goes on moving the head on top of that.
			wish = free ? wanted - faced : wanted;
		}
		turned = Vector2.Lerp( turned, wish, MathF.Min( 1, Time.Delta * 5 ) );
		if ( turned.Length < 0.2f ) return;
		foreach ( var (bone, part, under) in spine )
		{
			var pivot = pose[bone].Position;
			var by = Rotation.From( turned.y * part, turned.x * part, 0 );
			foreach ( int b in under ) pose[b] = new Transform( pivot + by * (pose[b].Position - pivot), by * pose[b].Rotation, pose[b].Scale );
		}
	}

	static Vector2 Way( Vector3 direction )
	{
		var angles = Rotation.LookAt( direction ).Angles();
		return new Vector2( angles.yaw, angles.pitch );
	}

	static (int, float, int[])[] Spine( Model model )
	{
		var all = model.Bones.AllBones;
		int[] Under( string name ) => [.. all.Where( b => { for ( var up = b; up is not null; up = up.Parent ) if ( up.Name == name ) return true; return false; } ).Select( b => b.Index )];
		return [.. new[] { ("Neck", 0.35f), ("Head", 0.65f) }.Where( n => model.Bones.HasBone( n.Item1 ) ).Select( n => (model.Bones.GetBone( n.Item1 ).Index, n.Item2, Under( n.Item1 )) )];
	}

	// ---------------------------------------------------------------- being hurt

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		if ( e.AcceptedDamage <= 0 || Health < 1 || Dying ) return;
		if ( !nextClash ) return;
		nextClash = 1.5f;
		Clash();
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		Hush();
		base.OnDeath( e );
	}
}
