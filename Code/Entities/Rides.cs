using System;
using System.Text.Json.Serialization;

namespace HedgehogEngine2;

/// <summary>Puts whoever lands on a rail onto it, and brings back players who fell out of the stage.</summary>
public sealed class StageRails : GameObjectSystem<StageRails>
{
	/// <summary>Half the width of the strip the game stores for its rails (0.75 m).</summary>
	const float Reach = 0.75f * He2Space.Scale;

	readonly List<StagePath> rails = new();

	/// <summary>The rails of the scene that are there right now.</summary>
	public IReadOnlyList<StagePath> Rails => rails;

	internal void Add( StagePath rail ) => rails.Add( rail );
	internal void Remove( StagePath rail ) => rails.Remove( rail );

	/// <summary>How far apart the ends of two rails that make one may be.</summary>
	const float Joint = 0.5f * He2Space.Scale;

	/// <summary>
	/// The rail that goes on where another one ends, if there is one: some are laid out of short pieces, one on each platform.
	/// Gives the place on it and which way it is ridden.
	/// </summary>
	internal StagePath After( StagePath rail, bool forward, out float distance, out float way )
	{
		(distance, way) = (0, 1);
		var end = rail.At( forward ? rail.Length : 0 );
		var ahead = end.Forward * (forward ? 1 : -1);
		var at = end.Position + ahead * Joint;
		StagePath found = null;
		float best = Joint;
		foreach ( var other in rails )
		{
			if ( other == rail || !other.Nearest( at, best, out float along ) ) continue;
			var place = other.At( along );
			float turn = Vector3.Dot( place.Forward, ahead );
			if ( MathF.Abs( turn ) < 0.8f || (turn > 0 ? other.Length - along : along) < Joint ) continue;
			best = place.Position.Distance( at );
			(found, distance, way) = (other, along, MathF.Sign( turn ));
		}
		return found;
	}

	public StageRails( Scene scene ) : base( scene ) => Listen( Stage.StartFixedUpdate, 10, Look, "Stage rails" );

	/// <summary>The stage's own collision marks where a fall is the end; so does its lowest height.</summary>
	void CatchFallen()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( player.IsProxy || !player.Body.IsValid() || player.IsOnGround ) continue;
			var at = player.WorldPosition;
			if ( StageVolume.Hit( Scene, at - player.Body.Velocity * Time.Delta, at, player.BodyRadius, StageVolumeKind.Death, out bool fell ) is not null || fell )
				StageActor.Of( player.GameObject )?.Fall();
		}
	}

	void Look()
	{
		if ( StageInfo.Of( Scene ) is not null ) CatchFallen();
		if ( rails.Count == 0 ) return;
		foreach ( var body in Scene.GetAllComponents<Rigidbody>().ToArray() )
		{
			if ( body.IsProxy || !body.MotionEnabled || body.Velocity.z > 1 || body.GetComponent<StageDebris>().IsValid() ) continue;
			var player = body.GetComponent<PlayerController>();
			if ( player.IsValid() ? player.IsOnGround : body.Sleeping ) continue;
			var feet = player.IsValid() ? body.WorldPosition : body.WorldPosition.WithZ( body.PhysicsBody.GetBounds().Mins.z );
			foreach ( var rail in rails )
			{
				if ( !rail.Nearest( feet, Reach, out float at ) ) continue;
				var place = rail.At( at );
				float along = Vector3.Dot( body.Velocity, place.Forward );
				// Only from above, and not again right after the end.
				if ( Vector3.Dot( feet - place.Position, place.Up ) < -0.25f * He2Space.Scale ) continue;
				if ( !rail.Closed && (along >= 0 ? rail.Length - at : at) < He2Space.Scale ) continue;
				// The game's characters look out for rails by themselves, with their own rules for it.
				if ( StageActor.Of( body.GameObject ) is StageActor { Grinding: false } who )
				{
					who.Ride( rail, at, along == 0 ? 1 : along );
					StageSounds.Play( body.GameObject, "sd_rail_contact", rail.GameObject );
				}
				break;
			}
		}
	}
}

/// <summary>A handle on a wire that pulls whoever grabs it up.</summary>
[Title( "Pulley" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "vertical_align_top" )]
public sealed class UpReelGimmick : StageGimmick, IHomingTarget, IHandhold
{
	[Property, JsonIgnore, ClientEditable, Title( "Pulls Up At (m/s)" ), Range( 1, 150 ), Step( 1 )]
	public float Winding { get => P.Number( "upSpeedMax" ); set => Change( "upSpeedMax", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Throw at the Top (m/s)" ), Range( 0, 100 ), Step( 1 )]
	public float Power { get => P.Number( "firstSpeed" ); set => Change( "firstSpeed", value ); }
	/// <summary>How long the player can't steer after it.</summary>
	[Property, JsonIgnore, ClientEditable, Title( "Control Lock (s)" ), Range( 0, 5 ), Step( 0.05f )]
	public float ControlLock { get => P.Number( "outOfControl" ); set => Change( "outOfControl", value ); }
	[Property, JsonIgnore, ClientEditable, Title( "Works Once" )]
	public bool Once { get => P.Flag( "isOneTimeUp" ); set => Change( "isOneTimeUp", value ); }

	IStageActor rider;
	/// <summary>From the end of the wire down to the hands.</summary>
	const float Held = ObjectLooks.HandleHeight * M;
	const float Steep = 70 * MathF.PI / 180;

	/// <summary>Hangs in the air instead of from the edge of a roof.</summary>
	bool InAir => Source?.Class == "UpReelRadi";
	/// <summary>From the winch down to the end of the wire: for those in the air more than what is wound up.</summary>
	float Wire => hanging + Spare;
	float Spare => InAir ? ObjectLooks.AirWire * M : 0;

	float length, hanging, speed, rest;
	bool used, off;
	/// <summary>Who was carried up last. He falls back along the wire, right onto the handle, and has to step aside before it takes him again.</summary>
	IStageActor before;
	CuePlayback winding;

	internal override bool Busy => rider is not null || hanging < length;

	/// <summary>The bar of the handle.</summary>
	Vector3 Hands => GameObject.Children.FirstOrDefault( c => c.Name == "Handle" ) is { } handle ? handle.WorldPosition : WorldPosition - Direction( 0, 1, 0 ) * (Wire + Held);

	Vector3 IHomingTarget.HomingPoint => Hands;
	bool IHomingTarget.CanBeTargeted => Active && !off && rider is null && hanging >= length * 0.9f && !(used && P.Flag( "isOneTimeUp" ));
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	protected override void Begin()
	{
		off = P.Flag( "eventDriven" );
		hanging = length = P.Number( "length" ) * M;
		HangUp();
		// At a new start the parts are back where they were, but not the middle of the trigger.
		PlaceHandle();
	}

	/// <summary>
	/// Put down by a player it stands on the ground like everything else, with its handle deep in the earth. It goes up until
	/// the handle hangs where hands can reach it.
	/// </summary>
	void HangUp()
	{
		if ( IsProxy || !GameObject.Tags.Has( "removable" ) ) return;
		var up = Direction( 0, 1, 0 );
		var ground = Scene.Trace.Ray( WorldPosition + up * M / 2, WorldPosition - up * (Wire + Held) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris" ).Run();
		if ( ground.Hit ) WorldPosition = ground.HitPosition + up * (Wire + Held + 1.4f * M);
	}

	public override void Signal( StageSignal signal ) => off = signal != StageSignal.On;

	protected override void Touched( IStageActor who )
	{
		if ( off || rider is not null || who == before || used && P.Flag( "isOneTimeUp" ) || hanging < length * 0.9f ) return;
		(rider, before, speed, used) = (who, who, 0, true);
		facing = (who as PlayableCharacter)?.Facing ?? who.Velocity;
		// Winds without end until it is let go.
		winding?.Stop();
		winding = StageSounds.Loop( GameObject, "obj_upreel" );
	}

	/// <summary>Which way whoever hangs on it looked when they took hold.</summary>
	Vector3 facing;

	Transform IHandhold.Grip
	{
		get
		{
			var level = facing.WithZ( 0 );
			return new( Hands, level.IsNearZeroLength ? WorldRotation : Rotation.LookAt( level ) );
		}
	}

	/// <summary>Out of reach of the handle, however high it hangs.</summary>
	bool Aside( IStageActor who ) => (who.GameObject.WorldPosition - Hands).WithZ( 0 ).Length > (P.Number( "radius", 0.8f ) + 0.5f) * M;

	protected override void OnDisabled()
	{
		base.OnDisabled();
		winding?.Stop();
		winding = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( rider is null && before is not null && (!before.GameObject.IsValid() || Aside( before )) ) before = null;
		if ( rider is null && hanging >= length ) return;
		if ( rider is not null && ((IHandhold)this).HasLost( rider ) ) LetGo();
		if ( rider is not null )
		{
			float top = P.Number( "upSpeedMax" ) * M;
			speed = MathF.Min( top, speed + 2 * top * Time.Delta );
			hanging = MathF.Max( 0, hanging - speed * Time.Delta );
			PlaceHandle();
			((IHandhold)this).Carry( rider, Direction( 0, 1, 0 ) * speed, "PULLEY_UP_START" );
			if ( hanging <= 0 )
			{
				// The game's numbers: from the edge of the roof, 70 degrees up and onto it. The ones that hang in the air throw straight up.
				rider.Launch( new StageLaunch
				{
					Velocity = (InAir ? Direction( 0, 1, 0 ) : Direction( 0, MathF.Sin( Steep ), MathF.Cos( Steep ) )) * P.Number( "firstSpeed" ) * M,
					From = WorldPosition + (InAir ? Direction( 0, -1.6f, 0 ) : Direction( 0, 0, -ObjectLooks.WireBehind )) * M,
					NoControl = P.Number( "outOfControl" ),
				} );
				LetGo();
				Fire();
			}
		}
		else if ( (rest -= Time.Delta) <= 0 )
		{
			// It drops: every sixtieth of a second 10 m/s faster.
			speed += 600 * M * Time.Delta;
			hanging = MathF.Min( length, hanging + speed * Time.Delta );
		}
		PlaceHandle();
	}

	/// <summary>Empty again it stays where it is for a moment.</summary>
	void LetGo()
	{
		rider = null;
		(speed, rest) = (0, 0.5f);
		winding?.Stop();
		winding = null;
	}

	void PlaceHandle()
	{
		foreach ( var part in GameObject.Children )
			if ( part.Name == "Handle" ) part.LocalPosition = part.LocalPosition.WithZ( -Wire - Held );
			else if ( part.Name == "Wire" )
			{
				part.LocalPosition = part.LocalPosition.WithZ( -Wire );
				part.LocalScale = new Vector3( 1, 1, MathF.Max( Wire / (length + Spare), 0.01f ) );
			}
		if ( GetComponent<SphereCollider>() is { } grip ) grip.Center = grip.Center.WithZ( -Wire - Held );
	}
}

/// <summary>A handle that runs down a wire with whoever grabs it.</summary>
[Title( "Zip Line" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "swap_calls" )]
public sealed class PulleyGimmick : StageGimmick, IHomingTarget, IHandhold
{
	StagePath wire;
	IStageActor rider;
	float at, speed, backAt;
	CuePlayback rolling;

	internal override bool Busy => rider is not null || at > P.Number( "startPosition1D" ) * M;

	/// <summary>From the wheel on the wire down to the bar the hands belong on, metres, measured on its model.</summary>
	internal const float Bar = 1.17f;
	Vector3 Hands => WorldPosition - WorldRotation.Up * Bar * M;

	Vector3 IHomingTarget.HomingPoint => Hands;
	bool IHomingTarget.CanBeTargeted => Active && rider is null && wire.IsValid() && Time.Now >= backAt;
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	Transform IHandhold.Grip => new( Hands, WorldRotation );

	protected override void Begin()
	{
		wire = StagePath.Find( Scene, P.Text( "pathName" ) );
		at = P.Number( "startPosition1D" ) * M;
		Place();
	}

	/// <summary>It lets go this many metres before the end of the wire.</summary>
	float End => MathF.Max( wire.Length - P.Number( "endPosition1D" ) * M, M );

	void Place()
	{
		if ( !wire.IsValid() ) return;
		var place = wire.At( at );
		WorldPosition = place.Position;
		WorldRotation = Rotation.LookAt( place.Forward.WithZ( 0 ), Vector3.Up );
	}

	protected override void Touched( IStageActor who )
	{
		if ( rider is not null || !wire.IsValid() || Time.Now < backAt ) return;
		(rider, speed) = (who, MathF.Max( P.Number( "minSpeed" ) * M, who.Velocity.WithZ( 0 ).Length ));
		rolling?.Stop();
		rolling = StageSounds.Loop( GameObject, "obj_slide_wheel" );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		rolling?.Stop();
		rolling = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( !wire.IsValid() ) return;
		if ( rider is null )
		{
			if ( at <= P.Number( "startPosition1D" ) * M || Time.Now < backAt ) return;
			at = MathF.Max( P.Number( "startPosition1D" ) * M, at - P.Number( "returnSpeed" ) * M * Time.Delta );
			Place();
			return;
		}
		// Runs faster downhill.
		speed = (speed - wire.At( at ).Forward.z * Rules.Gravity * Time.Delta).Clamp( P.Number( "minSpeed" ) * M, MathF.Max( P.Number( "minSpeed" ), P.Number( "maxSpeed" ) ) * M );
		at = MathF.Min( End, at + speed * Time.Delta );
		Place();
		bool lost = ((IHandhold)this).HasLost( rider ), over = lost || at >= End || rider.WantsJump && P.Flag( "isJumpCancel" );
		if ( !lost )
		{
			var velocity = wire.At( at ).Forward * speed;
			if ( over ) rider.Launch( new StageLaunch { Velocity = velocity + Vector3.Up * Rules.JumpSpeed, NoControl = 0.1f } );
			else ((IHandhold)this).Carry( rider, velocity, "PULLEY_START" );
		}
		if ( !over ) return;
		rider = null;
		rolling?.Stop();
		rolling = null;
		Sound( "obj_slide_wheel_end" );
		backAt = Time.Now + P.Number( "waitToReturnSec" );
		Fire();
	}
}

/// <summary>A pole to swing on: jumping in the right half of the swing throws far, in the wrong one only a little.</summary>
[Title( "Horizontal Bar" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "remove" )]
public sealed class PoleGimmick : StageGimmick, IHomingTarget
{
	/// <summary>Seconds of one turn around the pole. Where the game has this number is not known; this is an estimate.</summary>
	const float TurnTime = 0.8f;

	/// <summary>How far below the pole the middle of the body turns, metres; an estimate as well.</summary>
	const float Arm = 0.8f;

	IStageActor rider;
	float since, side, freeAt;
	CuePlayback spin;

	internal override bool Busy => rider is not null;

	Vector3 IHomingTarget.HomingPoint => WorldPosition;
	bool IHomingTarget.CanBeTargeted => Active && rider is null && P.Flag( "isHorming" );
	HomingBounce IHomingTarget.Bounce => HomingBounce.None;

	protected override void Touched( IStageActor who )
	{
		if ( rider is not null || Time.Now < freeAt || who.Riding ) return;
		(rider, since) = (who, Time.Now);
		side = Vector3.Dot( who.Velocity, Direction( 0, 0, 1 ) ) < 0 ? -1 : 1;
		spin?.Stop();
		spin = StageSounds.Loop( GameObject, "sd_polespin" );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		Quiet();
	}

	void Quiet()
	{
		spin?.Stop();
		spin = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( rider is null ) return;
		if ( !rider.GameObject.IsValid() )
		{
			rider = null;
			Quiet();
			return;
		}
		// Sonic Frontiers has one sound for each turn, Shadow Generations one that goes on.
		if ( spin is { IsValid: false } ) spin = StageSounds.Loop( GameObject, "sd_polespin" );
		float turn = (Time.Now - since) / TurnTime;
		bool person = rider.GameObject.GetComponent<PlayerController>().IsValid();
		// Things without hands go round once and fly on.
		if ( person ? rider.WantsJump : turn >= 1 )
		{
			// Forward and up is where the swing comes from below: the first quarter of a turn, and the one before it.
			bool good = !person || turn % 1 is < 0.35f or > 0.85f;
			var shot = P.Vector( good ? "successShotVelocity" : "failShotVelocity", good ? new( 0, 5, 5 ) : new( 0, 0, 5 ) );
			rider.Launch( new StageLaunch { Velocity = Direction( shot.X, shot.Y, shot.Z * side ) * M, NoControl = P.Number( "outOfControlTime" ) } );
			(rider, freeAt) = (null, Time.Now + 0.5f);
			Quiet();
			Sound( "sd_polespin_jump" );
			Fire();
			return;
		}
		float angle = turn * MathF.Tau;
		var middle = Direction( 0, -MathF.Cos( angle ), MathF.Sin( angle ) * side ) * Arm * M;
		rider.Launch( new StageLaunch { From = WorldPosition + middle - Vector3.Up * Arm * M, NoControl = 0.1f, KeepTime = 0.1f } );
	}
}

/// <summary>
/// A springy pole that sticks out of a wall. It throws whoever comes down on it back up, the harder the nearer to its tip,
/// and leaves them their speed along the ground.
/// </summary>
[Title( "Spring Pole" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "remove" )]
public sealed class SpringPoleGimmick : StageGimmick
{
	// From the game's code: the pole is 2.5 m long, and its two speeds are what is added to 30 m/s at the wall and at the tip.
	const float Reach = 2.5f, Usual = 30;

	[Property, JsonIgnore, ClientEditable, Title( "Power at the Wall (m/s)" ), Range( 1, 100 ), Step( 1 )]
	public float WallPower { get => P.Number( "speedMin" ) + Usual; set => Change( "speedMin", value - Usual ); }
	[Property, JsonIgnore, ClientEditable, Title( "Power at the Tip (m/s)" ), Range( 1, 100 ), Step( 1 )]
	public float TipPower { get => P.Number( "speedMax" ) + Usual; set => Change( "speedMax", value - Usual ); }

	protected override void Touched( IStageActor who )
	{
		if ( who.Velocity.z > 1 || who.Riding ) return;
		var ahead = Direction( 0, 0, -1 );
		var at = who.GameObject.WorldPosition;
		float wall = at.Distance( WorldPosition ), tip = at.Distance( WorldPosition + ahead * Reach * M ), part = wall / MathF.Max( wall + tip, 1 );
		float speed = MathX.Lerp( P.Number( "speedMin" ), P.Number( "speedMax" ), part ) + Usual;
		var level = who.Velocity.WithZ( 0 );
		// Nothing of the speed that would carry them off the tip.
		if ( Vector3.Dot( level, ahead ) is > 0 and var off ) level -= ahead * off;
		who.Launch( new StageLaunch { Velocity = level + Vector3.Up * speed * M } );
		StageSounds.Animate( GameObject, part >= 0.8f ? "L" : part >= 0.6f ? "M" : "S" );
		Sound( "obj_springpole" );
		Fire();
	}
}
