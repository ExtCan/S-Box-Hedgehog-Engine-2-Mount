using System;
using System.Collections;
using Sandbox.Npcs;

namespace HedgehogEngine2;

/// <summary>
/// Everyone in the game who is no enemy. Stands about, now and then does something, turns to whoever comes near and follows
/// them with the eyes, is annoyed when run into, and talks when used. How far, how often and in which order is the game's
/// (White Space); those the game never lets anyone talk to do what they have clips for.
/// </summary>
[Title( "Hedgehog Character" ), Category( "Hedgehog Engine 2" ), Icon( "emoji_people" )]
public sealed class FriendlyCharacter : HedgehogNpc, Component.IPressable
{
	/// <summary>Metres from the game's code: looks at someone, can be talked to, notices being run into.</summary>
	const float LookReach = 5, TalkReach = 4, ClashReach = 2.5f;

	/// <summary>Seconds between two idle acts: the values of every placement.</summary>
	const float ActFrom = 30, ActTo = 60;

	/// <summary>Metres per second from which someone doesn't just walk past.</summary>
	const float ClashSpeed = 6;

	public override string Faction => Factions.Citizen;

	[Sync] GameObject Watched { get; set; }
	[Sync] bool Talking { get; set; }
	string Idle => Info.Idle;

	List<string> acts, words, faces;
	TimeUntil nextAct, nextBlink, nextClash, nextLook;
	GameObject partner;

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

	/// <summary>States that start with one of these.</summary>
	List<string> StatesLike( params string[] starts ) =>
		Motion.Player?.Machine is { } machine ? [.. machine.States.Select( s => s.Name ).Where( s => starts.Any( t => s.StartsWith( t, StringComparison.OrdinalIgnoreCase ) || s.Contains( "@" + t, StringComparison.OrdinalIgnoreCase ) ) )] : [];

	protected override void Think()
	{
		LookForSomeone();
		if ( nextBlink && Motion.IsValid() && Motion.Ready )
		{
			nextBlink = Game.Random.Float( 2, 6 );
			if ( Has( "blink" ) ) Motion.SetState( "blink", true );
		}
		base.Think();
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

	void Clash()
	{
		EndTalk();
		Routine.Start( Annoyed() );
	}

	IEnumerator Annoyed()
	{
		Face( "anger", "surprise" );
		if ( Has( "act_clash" ) ) yield return PlayOut( "act_clash", 6 );
		else yield return Wait( 1 );
		Face( "normal" );
	}

	protected override IEnumerator Live()
	{
		if ( acts is null )
		{
			acts = StatesLike( Info.IdleActs );
			words = StatesLike( "talk_act", "talk_hear01", "ev_act", "ev_happy", "ev_ok", "ev_no", "ev_sad", "ev_surprise", "ev_yes" );
			words.RemoveAll( w => w.EndsWith( "_end" ) || w.EndsWith( "_loop" ) || w.Contains( "_start" ) );
			faces = StatesLike( "face_" );
		}
		while ( true )
		{
			Rest();
			if ( Watched.IsValid() )
			{
				float off = TurnTo( Watched.WorldPosition - WorldPosition, 0 );
				if ( MathF.Abs( off ) > 50 ) yield return TurnRound( off );
			}
			if ( nextAct && acts.Count > 0 && !Watched.IsValid() )
			{
				nextAct = Game.Random.Float( ActFrom, ActTo );
				yield return PlayOut( Game.Random.FromList( acts ), 15 );
				continue;
			}
			Settle();
			yield return null;
		}
	}

	void Rest()
	{
		if ( Has( Idle ) ) Show( Idle );
		else if ( Motion.State != Idle && Motion.ClipNames.Any( c => c.EndsWith( Idle ) ) ) Motion.Play( Idle );
	}

	/// <summary>Falls when the ground under it goes away.</summary>
	void Settle() => Mover.Move( 0 );

	/// <summary>The clip turns the body, so the object follows at the speed it does that.</summary>
	IEnumerator TurnRound( float off )
	{
		if ( Has( "turn" ) )
		{
			// -1 is a half turn to one side, +1 to the other; five clips lie between.
			Motion.Set( "Turn_LR", Math.Clamp( -off / 180, -1, 1 ) );
			Motion.SetState( "turn", true );
			yield return null;
		}
		float speed = MathF.Max( MathF.Abs( off ) / 0.8f, 90 );
		for ( float t = 0; t < 1.5f && Watched.IsValid() && MathF.Abs( TurnTo( Watched.WorldPosition - WorldPosition, speed ) ) > 2; t += Time.Delta ) yield return null;
		Motion.SetState( Idle, false, 0.3f );
	}

	void Face( params string[] kinds )
	{
		var fitting = faces?.Where( f => kinds.Any( f.Contains ) ).ToList();
		if ( fitting is { Count: > 0 } ) Motion.SetState( Game.Random.FromList( fitting ), true );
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
	bool CanTalk => Info.Voice is not null || Has( "talk_oneshot" ) || Has( "talk_loop" );

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => CanTalk && !Talking ? new IPressable.Tooltip( "Talk", "chat", DisplayName ) : null;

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
		Routine.Start( Talk() );
	}

	IEnumerator Talk()
	{
		var said = Lines();
		float off = TurnTo( partner.WorldPosition - WorldPosition, 0 );
		if ( MathF.Abs( off ) > 20 ) { Watched = partner; yield return TurnRound( off ); }
		yield return PlayOut( "talk_start", 3 );
		Show( Has( "talk_loop" ) ? "talk_loop" : Idle );

		// Two lines each time, with a gesture and a face for every one.
		for ( int i = 0; i < 2 && partner.IsValid(); i++ )
		{
			if ( partner.WorldPosition.Distance( WorldPosition ) > (TalkReach + 2) * M ) break;
			Face( "smile", "surprise", "sad", "normal", "anger" );
			var gesture = words.Count > 0 && Game.Random.Float( 1 ) < 0.7f ? Game.Random.FromList( words ) : Has( "talk_oneshot" ) ? "talk_oneshot" : null;
			gesture = gesture is not null && !Has( gesture ) ? null : gesture;
			if ( gesture is null && !Has( "talk_loop" ) ) gesture = words.FirstOrDefault() ?? StatesLike( "talk_oneshot" ).FirstOrDefault();
			if ( gesture is not null ) Motion.SetState( gesture, true );
			if ( Has( "lipsync" ) ) Motion.SetState( "lipsync", true );
			float seconds = 2.5f;
			if ( said.Count > 0 ) Speak( said[spoken++ % said.Count] );
			for ( float t = 0; t < 20 && (t < 1 || voice is { IsValid: true } || said.Count == 0 && t < seconds || Application.IsHeadless && t < seconds); t += Time.Delta )
			{
				if ( gesture is not null && Motion.Finished ) { Show( Has( "talk_loop" ) ? "talk_loop" : Idle ); gesture = null; }
				yield return null;
			}
			Motion.Stop( LipLayer );
			yield return Wait( 0.3f );
		}
		Face( "normal" );
		yield return PlayOut( "talk_end", 3 );
		EndTalk();
	}

	int LipLayer => Motion.Player?.Machine?.FindState( "lipsync" )?.DefaultLayerIndex ?? 4;

	void EndTalk()
	{
		Hush();
		if ( Talking && Has( "lipsync" ) ) Motion.Stop( LipLayer );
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

	/// <summary>Where to look in the space of the model, worked out on the main thread: <see cref="TurnHead"/> runs on any.</summary>
	Vector3? gaze;

	protected override void OnPreRender()
	{
		base.OnPreRender();
		gaze = null;
		if ( Dying || !Watched.IsValid() || !Motion.IsValid() ) return;
		var eyes = Watched.GetComponent<PlayerController>() is { } player ? player.WorldPosition + Vector3.Up * player.BodyHeight * 0.9f : Watched.WorldPosition;
		gaze = Motion.WorldTransform.PointToLocal( eyes );
	}

	void TurnHead( HedgehogAnimator motion, Transform[] pose )
	{
		if ( Info.Skeleton != "" ) KeepShape( motion.Renderer.Model, pose );
		spine ??= Spine( motion.Renderer.Model );
		if ( spine.Length == 0 ) return;
		var wish = Vector2.Zero;
		if ( gaze is { } at )
		{
			var way = Rotation.LookAt( at - pose[spine[^1].Bone].Position ).Angles();
			// Behind it: straight on until the body has turned.
			if ( MathF.Abs( way.yaw ) < 110 ) wish = new Vector2( Math.Clamp( way.yaw, -65, 65 ), Math.Clamp( way.pitch, -35, 30 ) );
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

	/// <summary>Motions of someone else bring their arms and legs along too: only the turns are wanted, on bones of its own length.</summary>
	void KeepShape( Model model, Transform[] pose )
	{
		own ??= [.. model.Bones.AllBones.OrderBy( b => b.Index ).Select( b => (b.Parent?.Index ?? -1, b.Parent is null ? Vector3.Zero : model.GetBoneTransform( b.Parent.Index ).PointToLocal( model.GetBoneTransform( b.Index ).Position ), b.Parent?.Parent?.Parent is not null) )];
		for ( int i = 0; i < pose.Length && i < own.Length; i++ )
			if ( own[i].Keep && own[i].Parent < i ) pose[i] = pose[i].WithPosition( pose[own[i].Parent].PointToWorld( own[i].Place ) );
	}
	(int Parent, Vector3 Place, bool Keep)[] own;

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
