using System;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

/// <summary>
/// Quills, tentacles and wing tips that swing after the body: the game's <c>.pba</c> files give each of them a mass, springs back
/// to the pose and how far they may bend. Every part is a weight on a sprung hinge at the start of its bone, driven by how the
/// bone is thrown about; that is all of a full simulation that shows on parts this stiff.
/// </summary>
sealed class LooseParts
{
	struct Part
	{
		public int Bone;
		public Vector3 Centre;          // in the bone's space, metres
		public float Mass, Inertia, Stiffness, Drag, Air;
		public Vector3 Low, High;       // bend around the bone's axes, radians
		public Vector3 Bend, Speed;
		public Vector3 Place, Velocity; // of the centre in the world, metres
	}

	const float StepsPerSecond = 240;
	/// <summary>Seconds from no bend at all to all of it. The game's own rate isn't known.</summary>
	const float WeightSeconds = 0.2f;

	readonly Part[] parts;
	readonly int[] partOfBone;
	readonly Transform[] before;
	readonly bool[] moved;
	bool settled;
	float shown = -1; // the weight applied now, below zero before the first pose

	LooseParts( Part[] parts, int bones )
	{
		this.parts = parts;
		before = new Transform[bones];
		moved = new bool[bones];
		partOfBone = Enumerable.Repeat( -1, bones ).ToArray();
		for ( int i = 0; i < parts.Length; i++ ) partOfBone[parts[i].Bone] = i;
	}

	/// <summary>The sprung parts of a file, or null when none of them is on the model. Parts without springs (a fishing line,
	/// hanging pipes) stay with the clip.</summary>
	public static LooseParts Of( PbaFile file, List<string> bones )
	{
		var found = new List<Part>();
		foreach ( var joint in file.Constraints )
		{
			if ( joint.ChildBodyIndex < 0 || joint.ChildBodyIndex >= file.RigidBodies.Count ) continue;
			var body = file.RigidBodies[joint.ChildBodyIndex];
			int bone = bones.IndexOf( body.BoneName );
			var limits = joint.AngularLimits;
			if ( bone < 0 || body.Type != PbaBodyType.Dynamic || body.Mass <= 0 || found.Any( p => p.Bone == bone ) ) continue;
			var swinging = limits.Where( l => l.Mode == PbaLimitMode.Enabled && l.SpringEnabled && l.SpringStiffness > 0 ).ToArray();
			if ( swinging.Length == 0 ) continue;

			// A ball right on the joint has no lever; its own size is the least there is.
			float length = body.Height + 2 * body.Radius, reach = MathF.Max( body.OffsetPosition.Length(), body.Radius );
			var part = new Part
			{
				Bone = bone,
				Centre = body.OffsetPosition.Length() > 0.001f ? He2Space.Direction( body.OffsetPosition ) : new Vector3( 0, reach, 0 ),
				Mass = body.Mass,
				Inertia = body.Mass * ((3 * body.Radius * body.Radius + length * length) / 12 + reach * reach),
				Stiffness = swinging.Max( l => l.SpringStiffness ),
			};
			part.Air = -MathF.Log( 1 - Math.Clamp( body.LinearDamping, 0, 0.99f ) );
			part.Drag = swinging.Max( l => l.SpringDamping ) / part.Inertia - MathF.Log( 1 - Math.Clamp( body.AngularDamping, 0, 0.99f ) )
				+ part.Air * part.Mass * reach * reach / part.Inertia;
			// The change of space moves the axes round: x, y, z become y, z, x.
			part.Low = He2Space.Direction( new( Low( limits[0] ), Low( limits[1] ), Low( limits[2] ) ) );
			part.High = He2Space.Direction( new( High( limits[0] ), High( limits[1] ), High( limits[2] ) ) );
			found.Add( part );
		}
		return found.Count > 0 ? new LooseParts( found.OrderBy( p => p.Bone ).ToArray(), bones.Count ) : null;
	}

	static float Low( PbaLimit l ) => l.Mode == PbaLimitMode.Enabled ? l.Low : l.Mode == PbaLimitMode.Disabled ? 0 : -MathF.PI;
	static float High( PbaLimit l ) => l.Mode == PbaLimitMode.Enabled ? l.High : l.Mode == PbaLimitMode.Disabled ? 0 : MathF.PI;

	/// <summary>Swings on by some seconds and bends the pose, by a weight on its way to <paramref name="weight"/>.</summary>
	public void Apply( Transform[] pose, He2Pose fit, Transform world, float seconds, float weight )
	{
		// With no time passed nothing swings on, but the pose is fresh from the clip and still has to be bent.
		int steps = seconds > 0 ? Math.Clamp( (int)MathF.Ceiling( seconds * StepsPerSecond ), 1, 24 ) : 0;
		float dt = steps > 0 ? MathF.Min( seconds, 0.1f ) / steps : 0;
		pose.CopyTo( before, 0 );
		// States set the weight at once while their poses cross-fade: taken as it comes, a bent quill would jump.
		shown = shown < 0 ? weight : MathX.Approach( shown, weight, seconds / WeightSeconds );
		for ( int i = 0; i < pose.Length; i++ )
		{
			int parent = fit.ParentOf( i ), index = partOfBone[i];
			moved[i] = index >= 0 || parent >= 0 && moved[parent];
			if ( !moved[i] ) continue;
			if ( parent >= 0 && moved[parent] )
				pose[i] = pose[parent].WithScale( 1 ).ToWorld( before[parent].WithScale( 1 ).ToLocal( before[i].WithScale( 1 ) ) ).WithScale( before[i].Scale );
			if ( index < 0 ) continue;

			ref var part = ref parts[index];
			var torque = Vector3.Zero;
			if ( steps > 0 )
			{
				var turn = world.Rotation * pose[i].Rotation;
				var place = world.PointToWorld( pose[i].Position ) / He2Space.Scale + turn * part.Centre;
				var velocity = settled ? (place - part.Place) / seconds : Vector3.Zero;
				var push = settled ? (velocity - part.Velocity) / seconds : Vector3.Zero;
				(part.Place, part.Velocity) = (place, velocity);
				// Being set down somewhere else is not a blow.
				if ( push.Length > 400 ) push = Vector3.Zero;
				// The air holds it back as well: long quills stream behind a runner.
				torque = Vector3.Cross( part.Centre, turn.Inverse * -(push + velocity * part.Air) ) * part.Mass;
			}
			for ( int s = 0; s < steps; s++ )
			{
				part.Speed += (torque - part.Bend * part.Stiffness) / part.Inertia * dt;
				part.Speed /= 1 + part.Drag * dt;
				var next = part.Bend + part.Speed * dt;
				part.Bend = Vector3.Max( part.Low, Vector3.Min( part.High, next ) );
				if ( part.Bend.x != next.x ) part.Speed.x = 0;
				if ( part.Bend.y != next.y ) part.Speed.y = 0;
				if ( part.Bend.z != next.z ) part.Speed.z = 0;
			}
			var bend = part.Bend * shown;
			if ( bend.Length > 0.0001f ) pose[i].Rotation = pose[i].Rotation * Rotation.FromAxis( bend.Normal, bend.Length * 180 / MathF.PI );
		}
		settled |= steps > 0;
	}
}
