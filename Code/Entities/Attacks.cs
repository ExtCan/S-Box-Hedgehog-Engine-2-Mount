using System;

namespace HedgehogEngine2;

/// <summary>Something a stage object threw: flies on, hurts whoever it meets, and is gone at the end of its life.</summary>
[Title( "Stage Shot" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "rocket_launch" )]
public sealed class StageShot : Component, Component.ITriggerListener, IFromGame
{
	/// <summary>The game of the object that threw it.</summary>
	[Property] public string Game { get; set; }

	/// <summary>Units per second; it gets faster by <see cref="Acceleration"/> up to <see cref="Fastest"/>.</summary>
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float Acceleration { get; set; }
	[Property] public float Fastest { get; set; }

	/// <summary>Pull on it, units per second squared, and the part of its speed it keeps when it bounces; none: it bursts.</summary>
	[Property] public float Pull { get; set; }
	[Property] public float Bounce { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Life { get; set; } = 5;

	/// <summary>Effect and sound of its end against something solid.</summary>
	[Property] public string EndEffect { get; set; }
	[Property] public string EndCue { get; set; }

	/// <summary>What it is part of, which it doesn't hit.</summary>
	[Property] public GameObject From { get; set; }

	TimeSince age;
	CuePlayback sound;

	/// <summary>Makes one with a copy of a hidden part of the object that throws it.</summary>
	public static StageShot Make( GameObject from, GameObject look, Transform at, string cue )
	{
		var go = look.IsValid() ? look.Clone( at.WithScale( look.WorldScale ) ) : new GameObject();
		go.Name = "Shot";
		go.Parent = null;
		go.WorldTransform = look.IsValid() ? at.WithScale( look.WorldScale ) : at;
		go.Flags |= GameObjectFlags.NotSaved;
		go.Enabled = true;
		go.Tags.Add( "debris" );
		var shot = go.AddComponent<StageShot>();
		(shot.From, shot.Game) = (from, StageInfo.GameOf( from )?.Ident);
		shot.sound = StageSounds.Loop( go, cue );
		return shot;
	}

	protected override void OnEnabled() => age = 0;
	protected override void OnDisabled() => sound?.Stop();

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( other.IsTrigger || From.IsValid() && other.GameObject.IsDescendant( From ) ) return;
		StageActor.Of( other.GameObject )?.Damage( GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( age > Life )
		{
			GameObject.Destroy();
			return;
		}
		float speed = Velocity.Length;
		if ( Acceleration > 0 && speed < Fastest ) Velocity = Velocity.Normal * MathF.Min( Fastest, speed + Acceleration * Time.Delta );
		Velocity += Vector3.Down * Pull * Time.Delta;
		var to = WorldPosition + Velocity * Time.Delta;
		var ground = Scene.Trace.Sphere( MathF.Max( Radius, 1 ), WorldPosition, to ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( From ).WithoutTags( "trigger", "debris", "player" ).Run();
		if ( ground.Hit && !ground.StartedSolid )
		{
			if ( Pull <= 0 )
			{
				StageSounds.Effect( GameObject, EndEffect );
				StageSounds.Play( GameObject, EndCue );
				GameObject.Destroy();
				return;
			}
			to = ground.EndPosition + ground.Normal;
			// Rolls on along the ground and keeps some of what it had towards it.
			float into = Vector3.Dot( Velocity, ground.Normal );
			if ( into < 0 ) Velocity -= ground.Normal * into * (1 + (-into > 2 * He2Space.Scale ? Bounce : 0));
		}
		WorldPosition = to;
		if ( Pull <= 0 || Velocity.WithZ( 0 ).IsNearZeroLength ) return;
		var axis = Vector3.Cross( Vector3.Up, Velocity.Normal ).Normal;
		WorldRotation = Rotation.FromAxis( axis, Velocity.Length / MathF.Max( Radius, 1 ) * Time.Delta * 180 / MathF.PI ) * WorldRotation;
	}
}

/// <summary>Launchers of the space colony that shoot a missile straight ahead again and again.</summary>
[Title( "Missile Launcher" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "rocket" )]
public sealed class MissileGimmick : StageGimmick
{
	bool off;
	float nextAt;

	string Set => Source?.Class == "BigBattery" ? "big_missile_" : "small_missile_";

	protected override void Begin()
	{
		// Those another object calls wait for it.
		off = Source?.Called == true;
		nextAt = Time.Now + P.Number( Set + "wait_time_ready" );
	}

	public override void Signal( StageSignal signal )
	{
		bool was = off;
		off = signal != StageSignal.On;
		if ( was && !off ) nextAt = Time.Now + P.Number( Set + "wait_time_ready" );
	}

	/// <summary>Plays an effect on a node of a thing's model, if it has that node.</summary>
	bool OnNode( GameObject go, string node, string effect )
	{
		var shown = go.Components.GetAll<ModelRenderer>( FindMode.EnabledInSelfAndDescendants ).FirstOrDefault( r => r.Model?.Bones.HasBone( node ) == true );
		if ( shown is null ) return false;
		if ( shown is SkinnedModelRenderer posed ) He2Effects.PlayOnBone( posed, node, Mount, null, effect );
		// Nothing moves in it: the node is where the model has it.
		else He2Effects.PlayOn( shown.GameObject, Mount, null, effect, shown.Model.GetBoneTransform( shown.Model.Bones.GetBone( node ).Index ) );
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( off || Time.Now < nextAt ) return;
		nextAt = Time.Now + MathF.Max( P.Number( Set + "wait_time_shot" ), 0.1f );
		bool big = Set[0] == 'b';
		float across = P.Number( Set + "diameter" ), length = P.Number( Set + "height" );
		var offset = P.Vector( Set + "launch_position_offset" );
		var way = Direction( 0, 0, 1 );
		var at = new Transform( WorldPosition + Direction( offset.X, offset.Y, offset.Z ) * M, WorldRotation );
		var shot = StageShot.Make( GameObject, GameObject.Children.FirstOrDefault( c => c.Name == "Shot" ), at, big ? "obj_z01_bigbattery_missile" : null );
		shot.Velocity = way * P.Number( Set + "speed" ) * M;
		(shot.Acceleration, shot.Fastest, shot.Life) = (P.Number( Set + "acceleration" ) * M, P.Number( Set + "speed_max" ) * M, P.Number( Set + "life_time", 5 ));
		shot.Radius = 0.2f * M;
		(shot.EndEffect, shot.EndCue) = big ? ("ef_ob_arkturret_explosion01", "obj_z01_bigbattery_missile_explosion") : (null, null);
		var box = shot.AddComponent<BoxCollider>();
		(box.Scale, box.IsTrigger) = (new Vector3( length, P.Is( "small_missile_collision_size_type", "Diameter_x_Width" ) ? P.Number( "small_missile_width" ) : across, across ) * M, true);
		StageSounds.Animate( shot.GameObject, "roll", loop: true );
		if ( !Application.IsHeadless && Mount is { } mount )
		{
			// Fire and wind belong to a node at its tail
			var (fire, tail) = big ? ("ef_ob_arkturret_missile01", "Eff_Jet") : ("ef_ob_screwmissile01_jet01", "Eff_jet");
			if ( !OnNode( shot.GameObject, tail, fire ) )
			{
				// The big one's model has no such node: its fire goes to the end of it.
				var end = new GameObject( shot.GameObject, true, tail );
				if ( shot.GetComponentInChildren<ModelRenderer>( true )?.Model is { } shape ) end.LocalPosition = Vector3.Forward * shape.Bounds.Mins.x;
				He2Effects.PlayOn( end, mount, null, fire );
			}
			if ( !big ) Effect( "ef_ob_screwmissile01_launch01" );
			else if ( !OnNode( GameObject, "pipe", "ef_ob_arkturret_shot01" ) ) Effect( "ef_ob_arkturret_shot01" );
		}
		// The designers can mute them where many shoot at once.
		if ( big || !P.Has( "small_missile_se_flags[0]" ) || P.Flag( "small_missile_se_flags[0]" ) ) Sound( big ? "obj_z01_bigbattery_shot" : "obj_z01_smallbattery_shot" );
	}
}

/// <summary>Holes in the walls of Chaos Island that send boulders rolling.</summary>
[Title( "Rolling Rocks" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "landslide" )]
public sealed class RocksGimmick : StageGimmick
{
	bool off;
	int thrown;
	float nextAt;
	bool warned;

	protected override void Begin()
	{
		off = Source?.Called == true;
		nextAt = Time.Now + P.Number( "setWaitTime" ) + P.Number( "premonitionWaitTime" );
	}

	public override void Signal( StageSignal signal )
	{
		off = signal != StageSignal.On;
		nextAt = Time.Now + P.Number( "setWaitTime" ) + P.Number( "premonitionWaitTime" );
	}

	protected override void OnFixedUpdate()
	{
		int most = P.Whole( "shotNum", -1 );
		if ( off || most > 0 && thrown >= most ) return;
		if ( !warned && Time.Now > nextAt - P.Number( "premonitionWaitTime" ) )
		{
			warned = true;
			Sound( "obj_z05_rollingrock_reload" );
		}
		if ( Time.Now < nextAt ) return;
		(warned, thrown) = (false, thrown + 1);
		nextAt = Time.Now + P.Number( "shotWaitTime" ) + P.Number( "setWaitTime" ) + P.Number( "premonitionWaitTime" );

		// Theta turns the throw round the vertical, phi tilts it.
		float theta = P.Number( "shotAngleTheta" ) * MathF.PI / 180, phi = P.Number( "shotAnglePhi" ) * MathF.PI / 180, size = P.Number( "size", 2 );
		var way = Direction( MathF.Sin( theta ) * MathF.Cos( phi ), -MathF.Sin( phi ), MathF.Cos( theta ) * MathF.Cos( phi ) );
		var shot = StageShot.Make( GameObject, GameObject.Children.FirstOrDefault( c => c.Name == "Shot" ), new Transform( WorldPosition ), "obj_z05_rollingrock_move" );
		shot.Velocity = way * P.Number( "shotSpeed" ) * M;
		(shot.Pull, shot.Bounce, shot.Radius, shot.Life) = (P.Number( "simulationParam.gravity", 9.8f ) * M, P.Number( "simulationParam.restitution" ), size / 2 * M, P.Number( "life", 5 ));
		var ball = shot.AddComponent<SphereCollider>();
		(ball.Radius, ball.IsTrigger) = (size / 2 * M, true);
		Effect( "ef_ob_rollingrock_launchsmoke01" );
		Sound( "obj_z05_rollingrock_shot" );
	}
}

/// <summary>Whirlwinds of fire that burn whoever touches them and pull at everyone near.</summary>
[Title( "Tornado" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "tornado" )]
public sealed class TornadoGimmick : StageGimmick
{
	HedgehogEffect whirl;
	CuePlayback roar;
	bool over;

	protected override void OnDisabled()
	{
		base.OnDisabled();
		Quiet();
	}

	void Quiet()
	{
		if ( whirl.IsValid() ) whirl.Stop();
		roar?.Stop();
		(whirl, roar) = (null, null);
	}

	public override void Signal( StageSignal signal )
	{
		over = signal != StageSignal.On;
		if ( over ) Quiet();
	}

	protected override void OnFixedUpdate()
	{
		if ( over ) return;
		if ( !Application.IsHeadless && !whirl.IsValid() && Mount is { } mount )
		{
			whirl = He2Effects.PlayOn( GameObject, mount, null, P.Is( "visualType", "VISUAL_B" ) ? "ef_en_dcore_windtornado01_start01_loop" : "ef_en_dcore_firetornado01_start01_loop" );
			roar ??= StageSounds.Loop( GameObject, "enm_dmacho_tornard_loop" );
		}
		foreach ( var who in Inside.ToArray() )
		{
			who.Damage( GameObject );
			StageSounds.Effect( who.GameObject, "ef_pl_damage01", from: GameObject );
		}
	}
}

/// <summary>The damage of a ring of light: a tube of which only a part of the round is deadly.</summary>
[Title( "Damage Tube" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "trip_origin" )]
public sealed class DamageTubeGimmick : StageGimmick
{
	protected override void OnFixedUpdate()
	{
		if ( !Inside.Any() ) return;
		float outer = P.Number( "width" ) / 2, inner = outer - P.Number( "thickness" ), half = P.Number( "deg", 360 ) / 2;
		foreach ( var who in Inside.ToArray() )
		{
			// The tube lies along the object's forward; the deadly part is around its up.
			var at = WorldTransform.PointToLocal( who.GameObject.WorldPosition ) / M;
			float away = MathF.Sqrt( at.y * at.y + at.z * at.z ), angle = MathF.Abs( MathF.Atan2( at.y, at.z ) ) * 180 / MathF.PI;
			// Half a metre for the body.
			if ( away < inner - 0.5f || away > outer + 0.5f || angle > half ) continue;
			who.Damage( GameObject );
		}
	}
}

/// <summary>Ground that burns after the helicopter shot at it, or from the start.</summary>
[Title( "Burning Ground" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "local_fire_department" )]
public sealed class FlamesGimmick : StageGimmick
{
	bool burns;
	HedgehogEffect fire;
	CuePlayback crackle;

	protected override void Begin() => burns = P.Flag( "flamingFromTheStart" );
	public override void Signal( StageSignal signal ) => burns = signal == StageSignal.On;

	protected override void OnDisabled()
	{
		base.OnDisabled();
		Quiet();
	}

	void Quiet()
	{
		if ( fire.IsValid() ) fire.Stop();
		crackle?.Stop();
		(fire, crackle) = (null, null);
	}

	protected override void OnFixedUpdate()
	{
		if ( !burns )
		{
			if ( fire is not null ) Quiet();
			return;
		}
		if ( !Application.IsHeadless && !fire.IsValid() && Mount is { } mount )
		{
			fire = He2Effects.PlayOn( GameObject, mount, null, P.Is( "flameSize", "SIZE_B" ) ? "ef_en_gunhelicoptersmall_groundfire02" : "ef_en_gunhelicoptersmall_groundfire01" );
			crackle ??= StageSounds.Loop( GameObject, "obj_z20_fire" );
		}
		foreach ( var who in Inside.ToArray() ) who.Damage( GameObject );
	}
}

/// <summary>
/// A shell of the great battle over Sunset Heights: follows its path, and where it strikes, the picture shakes, things
/// break and other objects are told.
/// </summary>
[Title( "Artillery Shell" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "crisis_alert" )]
public sealed class ShellGimmick : StageGimmick
{
	StagePath path;
	float at = -1;
	bool spent;

	internal override bool Busy => at >= 0;

	protected override void Begin() => path = StagePath.Find( Scene, P.Text( "pathid" ) );

	public override void Signal( StageSignal signal )
	{
		if ( signal == StageSignal.On && at < 0 && !(spent && P.Flag( "once" )) ) (at, spent) = (0, true);
	}

	protected override void OnFixedUpdate()
	{
		if ( at < 0 ) return;
		at += P.Number( "speed" ) * M * Time.Delta;
		if ( path.IsValid() && at < path.Length ) return;
		at = -1;
		var place = path.IsValid() ? path.At( path.Length ).Position : WorldPosition;
		Fire();
		foreach ( var id in P.Ids( "gismoTargets" ) )
			if ( StageEvents.Get( Scene ).Find( id )?.GetComponent<BreakableGimmick>( true ) is { } target ) target.Break( place );
		if ( P.Is( "camraShakeType", "PARAM_NAME" ) ) StageCameras.Shake( Scene, P.Text( "parameterName" ), place );
	}
}
