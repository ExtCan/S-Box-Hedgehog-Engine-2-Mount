using System;

namespace HedgehogEngine2;

/// <summary>
/// Physical bodies for a character. The game has none (its characters never go limp), so they are worked out from the
/// skeleton and from which vertices hang on which bone: a capsule around each larger part of the body, joints that bend the way
/// limbs do, and weights shared out like a person's.
/// </summary>
sealed class He2Ragdoll
{
	public enum Role { Root, Chest, Head, UpperArm, ForeArm, Hand, Thigh, Calf, Foot, Extra }

	public sealed class Body
	{
		public int Bone;
		public Role Role;
		public int Parent = -1;

		/// <summary>Capsule in the bone's space; both ends the same for a ball.</summary>
		public Vector3 A, B;
		public float Radius;
		public float Mass;
		public float Volume => MathF.PI * Radius * Radius * ((B - A).Length + Radius * 4 / 3);
	}

	public readonly record struct Joint( int Parent, int Child, bool Hinge, float Swing, float TwistLow, float TwistHigh, Vector3 Pivot, Rotation Frame );

	public List<Body> Bodies { get; } = new();
	public List<Joint> Joints { get; } = new();
	public List<(int, int)> Apart { get; } = new();

	const float Metre = He2Space.Scale;
	const int MaxBodies = 24;

	/// <summary>Mass between two joined bodies differs at most this much, or the joints start to shake.</summary>
	const float MaxRatio = 10;

	/// <summary>Kilograms. Some bosses are as big as a building; nothing in a sandbox could push their real weight.</summary>
	const float MaxTotal = 50000;

	IReadOnlyList<He2Bone> bones;
	int[] parents;
	Vector3[] points;
	(int Bone, float Weight)[] weights; // four for each point
	float height;

	/// <summary>The bodies of a model, or null when it has no parts to move against each other.</summary>
	public static He2Ragdoll Of( He2Geometry geometry )
	{
		if ( geometry.Bones.Count < 3 ) return null;
		var ragdoll = new He2Ragdoll { bones = geometry.Bones };
		ragdoll.Gather( geometry );
		if ( ragdoll.points.Length < 50 || ragdoll.height <= 0 ) return null;
		var roles = ragdoll.Person() ?? ragdoll.Creature();
		if ( roles is null || roles.Count < 2 || ragdoll.IsHeap( roles.Keys ) ) return null;
		ragdoll.Build( roles );
		return ragdoll;
	}

	/// <summary>True for debris and the like: pieces that all turn about the same point, not a body with joints.</summary>
	bool IsHeap( ICollection<int> chosen ) =>
		chosen.Count( a => chosen.Any( b => b != a && bones[a].Position.AlmostEqual( bones[b].Position, 0.01f ) ) ) > chosen.Count / 2;

	/// <summary>Collects the skinned vertices, thinned out: a few thousand say as much about a shape as all of them.</summary>
	void Gather( He2Geometry geometry )
	{
		var index = new Dictionary<string, int>();
		parents = new int[bones.Count];
		for ( int i = 0; i < bones.Count; i++ )
		{
			index[bones[i].Name] = i;
			parents[i] = bones[i].Parent is { } p ? index[p] : -1;
		}

		var groups = geometry.Parts.Select( p => p.Group ?? "" ).Distinct().ToArray();
		var parts = geometry.Parts.Where( p => p.Lod == 0 && !He2Models.StartsHidden( p.Group ?? "", groups ) ).ToList();
		int total = parts.Sum( p => p.Vertices.Count ), step = Math.Max( 1, total / 8000 );
		var at = new List<Vector3>();
		var on = new List<(int, float)>();
		int n = 0;
		foreach ( var part in parts )
			foreach ( var v in part.Vertices )
			{
				if ( n++ % step != 0 ) continue;
				at.Add( v.Position );
				on.Add( (v.Bones.r, v.Weights.r / 255f) );
				on.Add( (v.Bones.g, v.Weights.g / 255f) );
				on.Add( (v.Bones.b, v.Weights.b / 255f) );
				on.Add( (v.Bones.a, v.Weights.a / 255f) );
			}
		points = at.ToArray();
		weights = on.ToArray();
		if ( points.Length > 0 ) height = BBox.FromPoints( points ).Size.z;
	}

	// ---------------------------------------------------------------- choosing bones

	/// <summary>Bones that place things, or belong to a face.</summary>
	static bool IsHelper( string name )
	{
		foreach ( var word in HelperWords )
			if ( name.Contains( word, StringComparison.OrdinalIgnoreCase ) ) return true;
		return name == "Reference" || name.StartsWith( "Free" ) || name.StartsWith( "Eff" ) || name.StartsWith( "Cos_" ) || name.EndsWith( "_end" ) || name.StartsWith( "HandItem" );
	}

	static readonly string[] HelperWords = ["_free", "EffectJet", "Muzzle", "Facial", "Brow", "Eye", "Pupil", "FaceRoot", "Mouth", "Cheek", "Lip", "Teeth", "Tongue", "Jaw", "Nose"];

	int Find( string name )
	{
		for ( int i = 0; i < bones.Count; i++ )
			if ( bones[i].Name == name ) return i;
		return -1;
	}

	bool IsUnder( int bone, int ancestor )
	{
		for ( ; bone >= 0; bone = parents[bone] )
			if ( bone == ancestor ) return true;
		return false;
	}

	int Common( int a, int b )
	{
		while ( a >= 0 && !IsUnder( b, a ) ) a = parents[a];
		return a;
	}

	/// <summary>The bones of a body with two arms and two legs, or null when it isn't one.</summary>
	Dictionary<int, Role> Person()
	{
		int hips = Find( "Hips" ), head = Find( "Head" );
		if ( hips < 0 || head < 0 ) return null;
		var roles = new Dictionary<int, Role> { [hips] = Role.Root };
		foreach ( var side in new[] { "_L", "_R" } )
			foreach ( var (name, role) in new[] { ("UpperArm", Role.UpperArm), ("ForeArm", Role.ForeArm), ("Hand", Role.Hand), ("Thigh", Role.Thigh), ("Calf", Role.Calf), ("Foot", Role.Foot) } )
			{
				int bone = Find( name + side );
				if ( bone >= 0 ) roles[bone] = role;
				else if ( role is not (Role.Hand or Role.Foot) ) return null;
			}
		int chest = Common( Common( Find( "UpperArm_L" ), Find( "UpperArm_R" ) ), head );
		if ( chest >= 0 && chest != hips && IsUnder( chest, hips ) ) roles[chest] = Role.Chest;
		roles[head] = Role.Head;

		// Wings, tails and coats: whole branches off the torso that are big and reach far.
		var top = new int[points.Length];
		for ( int i = 0; i < top.Length; i++ ) top[i] = weights[i * 4].Bone;
		for ( int b = 0; b < bones.Count; b++ )
		{
			if ( roles.ContainsKey( b ) || parents[b] < 0 || IsHelper( bones[b].Name ) ) continue;
			int owner = Owner( parents[b], roles );
			if ( owner < 0 || roles[owner] is not (Role.Root or Role.Chest) ) continue;
			if ( roles.Keys.Any( r => IsUnder( r, b ) ) ) continue;
			var reach = new List<float>();
			for ( int i = 0; i < points.Length; i++ )
				if ( IsUnder( top[i], b ) ) reach.Add( points[i].Distance( bones[parents[b]].Position ) );
			if ( reach.Count < MathF.Max( 40, points.Length * 0.03f ) || Percentile( reach, 95 ) < height * 0.15f ) continue;
			roles[b] = Role.Extra;
		}
		return roles;
	}

	/// <summary>The bones of anything else: the ones that carry a fair share of it, the smallest left out until few enough remain.</summary>
	Dictionary<int, Role> Creature()
	{
		var load = new float[bones.Count];
		foreach ( var (bone, weight) in weights ) load[bone] += weight;
		var chosen = new Dictionary<int, Role>();
		for ( int b = 0; b < bones.Count; b++ )
			if ( load[b] > 0.001f && !IsHelper( bones[b].Name ) ) chosen[b] = Role.Extra;
		if ( chosen.Count < 2 ) return null;

		int root = chosen.Keys.First();
		foreach ( int b in chosen.Keys ) root = Common( root, b );
		if ( root < 0 || !chosen.ContainsKey( root ) )
			root = chosen.Keys.Where( b => Owner( parents[b], chosen ) < 0 ).MaxBy( b => load[b] );
		chosen[root] = Role.Root;

		// The longest side: some creatures are flat or lie down.
		float size = MathF.Max( height, BBox.FromPoints( points ).Size.Length * 0.5f );
		while ( chosen.Count > 1 )
		{
			var owners = Owners( chosen, out var share );
			var spread = Spread( owners, share );
			int victim = -1;
			float least = float.MaxValue;
			bool small = false;
			foreach ( int b in chosen.Keys )
			{
				if ( b == root ) continue;
				var (count, extent) = spread[b];
				bool tiny = count < MathF.Max( 8, points.Length * 0.01f ) || extent < 0.08f * size;
				if ( small && !tiny ) continue;
				float worth = count * MathF.Max( extent, 0.01f );
				if ( tiny == small && worth >= least ) continue;
				(small, least, victim) = (tiny, worth, b);
			}
			if ( victim < 0 || !small && chosen.Count <= MaxBodies ) break;
			chosen.Remove( victim );
		}
		return chosen;
	}

	int Owner( int bone, Dictionary<int, Role> chosen )
	{
		while ( bone >= 0 && !chosen.ContainsKey( bone ) ) bone = parents[bone];
		return bone;
	}

	/// <summary>The chosen bone each vertex follows most, counting the bones below it, and how much of the vertex it moves.</summary>
	int[] Owners( Dictionary<int, Role> chosen, out float[] share )
	{
		var ownerOf = new int[bones.Count];
		for ( int b = 0; b < bones.Count; b++ ) ownerOf[b] = chosen.ContainsKey( b ) ? b : parents[b] >= 0 ? ownerOf[parents[b]] : -1;
		var result = new int[points.Length];
		share = new float[points.Length];
		for ( int i = 0; i < points.Length; i++ )
		{
			result[i] = -1;
			for ( int k = 0; k < 4; k++ )
			{
				int owner = ownerOf[weights[i * 4 + k].Bone];
				if ( owner < 0 ) continue;
				float sum = 0;
				for ( int m = 0; m < 4; m++ )
					if ( ownerOf[weights[i * 4 + m].Bone] == owner ) sum += weights[i * 4 + m].Weight;
				if ( sum > share[i] ) (share[i], result[i]) = (sum, owner);
			}
		}
		return result;
	}

	/// <summary>Number of vertices on each bone and how long the cloud of them is.</summary>
	(int Count, float Extent)[] Spread( int[] owners, float[] share )
	{
		var count = new int[bones.Count];
		var low = new Vector3[bones.Count];
		var high = new Vector3[bones.Count];
		for ( int i = 0; i < points.Length; i++ )
		{
			int b = owners[i];
			if ( b < 0 || share[i] < 0.5f ) continue;
			low[b] = count[b] == 0 ? points[i] : Vector3.Min( low[b], points[i] );
			high[b] = count[b] == 0 ? points[i] : Vector3.Max( high[b], points[i] );
			count[b]++;
		}
		return count.Select( ( c, b ) => (c, (high[b] - low[b]).Length) ).ToArray();
	}

	// ---------------------------------------------------------------- shaping

	void Build( Dictionary<int, Role> roles )
	{
		var order = roles.Keys.OrderBy( b => b ).ToList();
		// Parents come first, and the first body is what everything loose hangs on.
		int root = order.First( b => roles[b] == Role.Root );
		order.Remove( root );
		order.Insert( 0, root );
		var owners = Owners( roles, out var share );
		var bodyOf = new Dictionary<int, int>();

		foreach ( int bone in order )
		{
			var place = new Transform( bones[bone].Position, bones[bone].Rotation );
			var near = Cloud( owners, share, bone, 0.5f, place );
			if ( near.Count < 8 ) near = Cloud( owners, share, bone, 0.25f, place );
			var next = roles[bone] switch { Role.UpperArm => Role.ForeArm, Role.ForeArm => Role.Hand, Role.Thigh => Role.Calf, Role.Calf => Role.Foot, _ => Role.Root };
			int tip = next == Role.Root ? -1 : order.FirstOrDefault( b => roles[b] == next && b != bone && Owner( parents[b], roles ) == bone, -1 );

			var body = new Body { Bone = bone, Role = roles[bone] };
			if ( near.Count < 4 ) body.Radius = 0.02f * Metre;
			else if ( tip >= 0 ) Limb( body, near, place.PointToLocal( bones[tip].Position ) );
			else Lump( body, near, body.Role == Role.Head ? BoneAxis : null );
			bodyOf[bone] = Bodies.Count;
			body.Parent = bone == root ? -1 : Owner( parents[bone], roles ) is int p and >= 0 ? bodyOf.GetValueOrDefault( p, 0 ) : 0;
			Bodies.Add( body );
		}
		Weigh();
		for ( int i = 1; i < Bodies.Count; i++ ) Join( i );
		Separate();
	}

	/// <summary>The game's bones run along their own X axis, which the change of space turned into Y.</summary>
	static readonly Vector3 BoneAxis = new( 0, 1, 0 );

	List<Vector3> Cloud( int[] owners, float[] share, int bone, float least, Transform place )
	{
		var result = new List<Vector3>();
		for ( int i = 0; i < points.Length; i++ )
			if ( owners[i] == bone && share[i] >= least ) result.Add( place.PointToLocal( points[i] ) );
		return result;
	}

	/// <summary>A capsule from joint to joint, as thick as most of the flesh around that line.</summary>
	static void Limb( Body body, List<Vector3> cloud, Vector3 tip )
	{
		float length = tip.Length;
		var axis = tip.Normal;
		var around = cloud.Where( p => Vector3.Dot( p, axis ) is var t && t > -0.1f * length && t < 1.1f * length ).ToList();
		if ( around.Count < 4 ) around = cloud;
		float radius = MathF.Max( MathF.Min( Percentile( around.Select( p => (p - axis * Vector3.Dot( p, axis )).Length ).ToList(), 65 ), HalfWidth( around ) ), 0.01f * Metre );
		if ( length > 2.2f * radius )
		{
			body.A = axis * MathF.Min( radius, 0.3f * length );
			body.B = axis * MathF.Max( length - radius, 0.7f * length );
			body.Radius = radius;
		}
		else
		{
			body.A = body.B = axis * length / 2;
			body.Radius = MathF.Max( radius, length / 2 );
		}
	}

	/// <summary>A capsule along the longest direction of a cloud of points, or along a given one.</summary>
	static void Lump( Body body, List<Vector3> cloud, Vector3? along )
	{
		var axis = along ?? LongestAxis( cloud );
		var middle = new Vector3( Percentile( cloud.Select( p => p.x ).ToList(), 50 ), Percentile( cloud.Select( p => p.y ).ToList(), 50 ), Percentile( cloud.Select( p => p.z ).ToList(), 50 ) );
		var ahead = cloud.Select( p => Vector3.Dot( p - middle, axis ) ).ToList();
		float radius = MathF.Max( MathF.Min( Percentile( cloud.Select( ( p, i ) => (p - middle - axis * ahead[i]).Length ).ToList(), 65 ), HalfWidth( cloud ) ), 0.01f * Metre );
		float low = Percentile( ahead, 4 ), high = Percentile( ahead, 96 );
		float a = low + 0.9f * radius, b = high - 0.9f * radius;
		if ( b > a )
		{
			body.A = middle + axis * a;
			body.B = middle + axis * b;
			body.Radius = radius;
			return;
		}
		float half = MathF.Max( radius, (high - low) / 2 );
		body.A = body.B = middle + axis * (a + b) / 2;
		body.Radius = Math.Clamp( 0.6f * half, radius, half );
	}

	/// <summary>Half the middle side of the box around some points. Of a crate all vertices are corners, far outside its walls.</summary>
	static float HalfWidth( List<Vector3> cloud )
	{
		var size = BBox.FromPoints( cloud ).Size;
		return MathF.Max( MathF.Min( size.x, size.y ), MathF.Min( MathF.Max( size.x, size.y ), size.z ) ) / 2;
	}

	static Vector3 LongestAxis( List<Vector3> cloud )
	{
		var mean = Vector3.Zero;
		foreach ( var p in cloud ) mean += p;
		mean /= cloud.Count;
		float xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
		foreach ( var q in cloud )
		{
			var p = q - mean;
			xx += p.x * p.x; yy += p.y * p.y; zz += p.z * p.z;
			xy += p.x * p.y; xz += p.x * p.z; yz += p.y * p.z;
		}
		// Multiplying by the spread again and again turns any direction towards the longest one.
		var axis = new Vector3( xx + 0.01f, yy + 0.02f, zz + 0.03f ).Normal;
		for ( int i = 0; i < 40; i++ )
		{
			var next = new Vector3( xx * axis.x + xy * axis.y + xz * axis.z, xy * axis.x + yy * axis.y + yz * axis.z, xz * axis.x + yz * axis.y + zz * axis.z );
			if ( next.Length < 1e-6f ) break;
			axis = next.Normal;
		}
		return axis;
	}

	static float Percentile( List<float> values, float percent )
	{
		values.Sort();
		float at = (values.Count - 1) * percent / 100;
		int i = (int)at;
		return i + 1 < values.Count ? values[i] + (values[i + 1] - values[i]) * (at - i) : values[i];
	}

	/// <summary>
	/// Shares of a person's weight (Winter, Biomechanics and Motor Control of Human Movement, the belly split between hips and
	/// chest).
	/// </summary>
	static float ShareOf( Role role ) => role switch
	{
		Role.Root => 0.2115f,
		Role.Chest => 0.2855f,
		Role.Head => 0.081f,
		Role.UpperArm => 0.028f,
		Role.ForeArm => 0.016f,
		Role.Hand => 0.006f,
		Role.Thigh => 0.1f,
		Role.Calf => 0.0465f,
		Role.Foot => 0.0145f,
		_ => 0,
	};

	void Weigh()
	{
		// As heavy as water.
		foreach ( var body in Bodies ) body.Mass = body.Volume / (Metre * Metre * Metre) * 1000;

		if ( Bodies.Any( b => b.Role == Role.Head ) )
		{
			// These characters have huge heads and shoes. Half-way between their volume and a person's proportions they still
			// fall like what they look like, without a head that whips the body around.
			float total = Bodies.Sum( b => b.Mass );
			foreach ( var body in Bodies.Where( b => b.Role == Role.Extra ) ) body.Mass = MathF.Min( body.Mass, 0.05f * total );
			var core = Bodies.Where( b => b.Role != Role.Extra ).ToList();
			float rest = total - Bodies.Where( b => b.Role == Role.Extra ).Sum( b => b.Mass );
			foreach ( var body in core ) body.Mass = MathF.Sqrt( body.Mass * rest * ShareOf( body.Role ) );
			float scale = rest / core.Sum( b => b.Mass );
			foreach ( var body in core ) body.Mass *= scale;
		}

		for ( int pass = 0; pass < 4; pass++ )
			foreach ( var body in Bodies.Skip( 1 ) )
			{
				var parent = Bodies[body.Parent];
				if ( parent.Mass > body.Mass * MaxRatio ) body.Mass = parent.Mass / MaxRatio;
				else if ( body.Mass > parent.Mass * MaxRatio ) parent.Mass = body.Mass / MaxRatio;
			}
		float all = Bodies.Sum( b => b.Mass );
		if ( all > MaxTotal )
			foreach ( var body in Bodies ) body.Mass *= MaxTotal / all;
		foreach ( var body in Bodies )
		{
			body.Mass = MathF.Max( body.Mass, 0.2f );
			// A heavy speck can't hold a limb: whatever pulls at it from a distance spins it out of control.
			if ( body.Volume / (Metre * Metre * Metre) * 1000 < body.Mass / 50 )
				body.Radius = MathF.Max( body.Radius, MathF.Cbrt( body.Mass / 50 / 1000 / (MathF.PI * 4 / 3) ) * Metre );
		}
	}

	/// <summary>How far a joint bends: a cone and a turn for balls, from straight to folded for hinges. Degrees.</summary>
	static (float, float) LimitsOf( Role role ) => role switch
	{
		Role.Chest => (30, 20),
		Role.Head => (45, 40),
		Role.UpperArm => (75, 40),
		Role.Hand => (45, 25),
		Role.Thigh => (55, 20),
		Role.Foot => (30, 10),
		Role.ForeArm or Role.Calf => (-5, 140),
		_ => (30, 15),
	};

	void Join( int index )
	{
		var body = Bodies[index];
		var parent = Bodies[body.Parent];
		var turn = bones[body.Bone].Rotation;
		var pivot = bones[body.Bone].Position;
		var (first, second) = LimitsOf( body.Role );

		// Along the body, away from the joint.
		var ahead = turn * (body.B.Length >= body.A.Length ? body.B - body.A : body.A - body.B);
		if ( ahead.Length < 0.01f ) ahead = turn * body.A;
		if ( ahead.Length < 0.01f ) ahead = turn * BoneAxis;
		ahead = ahead.Normal;

		if ( body.Role is Role.ForeArm or Role.Calf )
		{
			// Elbows fold to the front, knees to the back.
			var fold = body.Role == Role.ForeArm ? Vector3.Forward : Vector3.Backward;
			var hinge = Vector3.Cross( ahead, fold );
			if ( hinge.Length < 0.25f ) hinge = Vector3.Cross( ahead, body.Role == Role.ForeArm ? Vector3.Up : Vector3.Left );
			hinge = hinge.Normal;
			// The limb may be bent already when the model stands still.
			var before = (pivot - bones[parent.Bone].Position).Normal;
			float bent = MathF.Atan2( Vector3.Dot( Vector3.Cross( before, ahead ), hinge ), Vector3.Dot( before, ahead ) ) * 180 / MathF.PI;
			Joints.Add( new Joint( body.Parent, index, true, 0, MathF.Min( first - bent, 0 ), MathF.Max( second - bent, 5 ), pivot, Frame( hinge, ahead ) ) );
		}
		else Joints.Add( new Joint( body.Parent, index, false, first, -second, second, pivot, Frame( ahead, turn * Vector3.Up ) ) );
	}

	/// <summary>A joint's axes: it turns around Z.</summary>
	static Rotation Frame( Vector3 z, Vector3 hint )
	{
		var x = hint - z * Vector3.Dot( hint, z );
		if ( x.Length < 0.01f ) x = Vector3.Cross( z, MathF.Abs( z.z ) < 0.9f ? Vector3.Up : Vector3.Forward );
		return Rotation.LookAt( x.Normal, z );
	}

	/// <summary>Bodies that touch while the model stands still would push each other away for ever.</summary>
	void Separate()
	{
		for ( int i = 0; i < Bodies.Count; i++ )
			for ( int j = i + 1; j < Bodies.Count; j++ )
			{
				if ( Bodies[j].Parent == i || Bodies[i].Parent == j ) continue;
				var (a, b) = (Bodies[i], Bodies[j]);
				float gap = Distance( InModel( a, a.A ), InModel( a, a.B ), InModel( b, b.A ), InModel( b, b.B ) ) - a.Radius - b.Radius;
				if ( gap < 0.15f * MathF.Min( a.Radius, b.Radius ) + 0.005f * Metre ) Apart.Add( (i, j) );
			}
	}

	Vector3 InModel( Body body, Vector3 point ) => bones[body.Bone].Position + bones[body.Bone].Rotation * point;

	/// <summary>Shortest distance between two line segments.</summary>
	static float Distance( Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1 )
	{
		float best = float.MaxValue;
		// The nearest point of the other segment, back and forth, settles quickly.
		float t = 0.5f;
		for ( int i = 0; i < 12; i++ )
		{
			var p = a0 + (a1 - a0) * t;
			var q = Nearest( b0, b1, p, out _ );
			Nearest( a0, a1, q, out t );
			best = MathF.Min( best, (a0 + (a1 - a0) * t).Distance( q ) );
		}
		return best;
	}

	static Vector3 Nearest( Vector3 a, Vector3 b, Vector3 p, out float t )
	{
		var d = b - a;
		t = d.LengthSquared < 1e-8f ? 0 : Math.Clamp( Vector3.Dot( p - a, d ) / d.LengthSquared, 0, 1 );
		return a + d * t;
	}

	// ---------------------------------------------------------------- handing over

	/// <summary>Adds bodies, joints and hitboxes to a model.</summary>
	public void AddTo( ModelBuilder builder )
	{
		// Limbs swing; round machines would roll for ever.
		bool person = Bodies.Any( b => b.Role == Role.Head );
		foreach ( var body in Bodies )
		{
			var bone = bones[body.Bone];
			var shape = builder.AddBody( body.Mass, null, bone.Name ).SetBindPose( new Transform( bone.Position, bone.Rotation ) ).SetDamping( 0.1f, person ? 0.6f : 1.5f );
			if ( body.A.AlmostEqual( body.B, 0.01f ) ) shape.AddSphere( new Sphere( body.A, body.Radius ) );
			else shape.AddCapsule( new Capsule( body.A, body.B, body.Radius ) );
		}
		foreach ( var joint in Joints )
		{
			var world = new Transform( joint.Pivot, joint.Frame );
			var one = Place( joint.Parent ).ToLocal( world );
			var two = Place( joint.Child ).ToLocal( world );
			if ( joint.Hinge ) builder.AddHingeJoint( joint.Parent, joint.Child, one, two, false ).WithTwistLimit( joint.TwistLow, joint.TwistHigh );
			else builder.AddBallJoint( joint.Parent, joint.Child, one, two, false ).WithSwingLimit( joint.Swing ).WithTwistLimit( joint.TwistLow, joint.TwistHigh );
		}
		foreach ( var (a, b) in Apart ) builder.AddCollisionExclusion( a, b );

		var hitboxes = builder.AddHitboxSet( "default" );
		foreach ( var body in Bodies )
		{
			var name = bones[body.Bone].Name;
			var box = body.A.AlmostEqual( body.B, 0.01f )
				? hitboxes.AddSphere( name, name, new Sphere( body.A, body.Radius ) )
				: hitboxes.AddCapsule( name, name, new Capsule( body.A, body.B, body.Radius ) );
			foreach ( var tag in TagsOf( body.Role ) ) box.AddTag( tag );
		}
	}

	Transform Place( int body ) => new( bones[Bodies[body].Bone].Position, bones[Bodies[body].Bone].Rotation );

	static string[] TagsOf( Role role ) => role switch
	{
		Role.Head => ["head"],
		Role.Chest => ["chest"],
		Role.UpperArm or Role.ForeArm => ["arm"],
		Role.Hand => ["arm", "hand"],
		Role.Thigh or Role.Calf => ["leg"],
		Role.Foot => ["leg", "foot"],
		_ => ["body"],
	};
}
