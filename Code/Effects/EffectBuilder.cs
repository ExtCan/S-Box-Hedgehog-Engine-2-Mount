using System;
using HedgehogEngine2.Formats.Effects;
using HeVector = System.Numerics.Vector3;
using HeMatrix = System.Numerics.Matrix4x4;

namespace HedgehogEngine2;

/// <summary>
/// Turns the particles of a playing effect into what the shader draws: a record per particle and corners that name it. Runs on
/// any thread; <see cref="EffectSystem"/> hands the result to the engine.
/// </summary>
sealed class EffectBuilder
{
	// How the shader places corners, see he2_particle.shader
	const float InWorld = 0, FacingScreen = 1, AboutAxis = 2, Ribbon = 3;

	/// <summary>Corners that go into one draw.</summary>
	public sealed class Batch
	{
		public EffectPass Pass;
		public Vertex[] Vertices = new Vertex[384];
		public int Count;
		public BBox Bounds;
		public SceneDynamicObject Object;

		public void Add( in Vertex v )
		{
			if ( Count == Vertices.Length ) Array.Resize( ref Vertices, Count * 2 );
			Vertices[Count++] = v;
		}

		/// <summary>
		/// A corner of a flat particle: which one, where on its axes, and where on its texture. The ones stand for the opacity
		/// and the colour that a mesh has at each corner.
		/// </summary>
		public void Corner( int number, float x, float y, float u, float v ) => Add( new Vertex
		{
			Position = new Vector3( x, y, 0 ), TexCoord0 = new Vector4( u, v, 1, 0 ), TexCoord1 = new Vector4( number, 1, 1, 1 ),
		} );

		public void Clear() => (Count, Bounds) = (0, new BBox( new Vector3( float.MaxValue ), new Vector3( float.MinValue ) ));

		/// <summary>Makes room in the bounds for something at a place.</summary>
		public void Grow( Vector3 at, float reach )
		{
			Bounds.Mins = Vector3.Min( Bounds.Mins, at - reach );
			Bounds.Maxs = Vector3.Max( Bounds.Maxs, at + reach );
		}

		/// <summary>Hands the corners to the engine for this frame. Main thread.</summary>
		public void Show( SceneWorld world, EffectLight light )
		{
			if ( Object is null )
			{
				if ( Count == 0 ) return;
				Object = new SceneDynamicObject( world ) { Material = EffectTables.Material };
				Object.Flags.CastShadows = false;
				Object.Tags.Add( "effect" );
				Object.Attributes.SetCombo( "D_BLEND", (int)(Pass & EffectPass.BlendMask) );
				Object.Attributes.SetCombo( "D_ON_TOP", (Pass & EffectPass.OnTop) != 0 ? 1 : 0 );
				Object.Attributes.SetCombo( "D_SCREEN", (Pass & EffectPass.Screen) != 0 ? 1 : 0 );
				if ( (Pass & EffectPass.Screen) != 0 ) Object.Flags.WantsFrameBufferCopy = true;
			}
			Object.Init( Graphics.PrimitiveType.Triangles );
			Object.RenderingEnabled = Count > 0;
			if ( Count == 0 ) return;
			Object.AddVertex( Vertices.AsSpan( 0, Count ) );
			Object.Bounds = Bounds;
			Object.Attributes.Set( "Particles", EffectTables.Particles );
			Object.Attributes.Set( "Emitters", EffectTables.Emitters );
			Object.Attributes.Set( "StageBrightness", light.Measured );
			Object.Attributes.Set( "StageUnits", light.Units );
		}
	}

	public struct Light
	{
		public Vector3 Position;
		public float Radius;
		public Color Color;
	}

	public readonly List<Batch> Batches = new();
	public GpuParticle[] Records = new GpuParticle[64];
	public int RecordCount;
	public readonly List<Light> Lights = new();
	public readonly List<(Model Model, Transform Place, Color Tint)> Models = new();

	/// <summary>What was drawn, and how large the biggest particle was on screen, in pixels.</summary>
	public readonly List<(EffectDefinition Definition, float Pixels)> Drawn = new();

	readonly List<EmitterState> order = new();
	Vector4 tint;
	HeVector camera;
	float nearness;

	/// <summary>Notes how close to the camera a particle is for its size. Below arm's length nothing gets sharper.</summary>
	void See( HeVector at, float size ) => nearness = Math.Max( nearness, size / Math.Max( HeVector.Distance( camera, at ), 0.5f ) );

	public void Build( PlayingEffect effect, Color color )
	{
		tint = new Vector4( color.r, color.g, color.b, color.a );
		camera = effect.Camera;
		Drawn.Clear();
		RecordCount = 0;
		Lights.Clear();
		Models.Clear();
		foreach ( var batch in Batches ) batch.Clear();

		order.Clear();
		foreach ( var emitter in effect.Emitters )
			if ( emitter.Particles.Count > 0 && (emitter.Definition.IsDrawn || emitter.Definition.Particle.Type == ParticleType.PointLight) ) order.Add( emitter );
		if ( order.Count > 1 )
		{
			// Lower layers first; within one the order of the files. List.Sort isn't stable, so the place in the list decides ties
			for ( int i = 1; i < order.Count; i++ )
				for ( int k = i; k > 0 && order[k - 1].Definition.Emitter.RenderLayer > order[k].Definition.Emitter.RenderLayer; k-- )
					(order[k - 1], order[k]) = (order[k], order[k - 1]);
		}

		foreach ( var emitter in order )
		{
			nearness = 0;
			switch ( emitter.Definition.Particle.Type )
			{
				case ParticleType.PointLight: AddLights( emitter ); break;
				case ParticleType.Stripe: AddTrails( emitter ); break;
				case ParticleType.StripeOfParticles: AddChain( emitter ); break;
				case ParticleType.Plane or ParticleType.Billboard or ParticleType.Quad: AddSprites( emitter, effect.Ground ); break;
			}
			if ( nearness > 0 ) Drawn.Add( (emitter.Definition, nearness * effect.PixelsPerMetre) );
		}
	}

	Batch BatchOf( EffectPass pass )
	{
		foreach ( var batch in Batches )
			if ( batch.Pass == pass ) return batch;
		var added = new Batch { Pass = pass };
		added.Clear();
		Batches.Add( added );
		return added;
	}

	int AddRecord( in GpuParticle record )
	{
		if ( RecordCount == Records.Length ) Array.Resize( ref Records, RecordCount * 2 );
		Records[RecordCount] = record;
		return RecordCount++;
	}

	// ---- Sprites and meshes

	void AddSprites( EmitterState emitter, (HeVector Point, HeVector Normal)? floor )
	{
		var d = emitter.Definition;
		var settings = d.Particle;
		var words = settings.TypeParameters;
		var batch = BatchOf( d.Pass );
		var draw = emitter.Draw;
		var axes = EmitterState.RotationOnly( draw );
		int pivotAt = settings.Type == ParticleType.Quad ? 12 : 8;
		var pivot = new Vector2( BitConverter.ToSingle( words, pivotAt ), BitConverter.ToSingle( words, pivotAt + 4 ) ) * 0.5f;
		int kind = settings.Type == ParticleType.Quad ? words[4] : 0;
		bool facesCamera = settings.Type == ParticleType.Quad && words[0] == 3;
		bool lies = settings.Type == ParticleType.Quad && words[9] != 0;

		for ( int i = 0; i < emitter.Particles.Count; i++ )
		{
			var p = emitter.Particles[i];
			if ( p.Color1.W <= 0 && p.Color3.W <= 0 ) continue;
			var size = p.Extent * emitter.Scale;
			if ( d.Model is not null )
			{
				var turned = System.Numerics.Quaternion.CreateFromRotationMatrix( EmitterState.Turn( p.Turn ) * axes );
				Models.Add( (d.Model, He2Space.Transform( HeVector.Transform( p.Position, draw ), turned, size ), new Color( tint.x, tint.y, tint.z, p.Color1.W * tint.w )) );
				continue;
			}

			var record = new GpuParticle();
			var at = HeVector.Transform( p.Position, draw );
			var centre = He2Space.Position( at );
			See( at, Math.Max( size.X, Math.Max( size.Y, size.Z ) ) );
			Vector3 x, y, z;
			float mode;
			if ( settings.Type == ParticleType.Billboard )
			{
				mode = FacingScreen;
				float sin = MathF.Sin( p.Turn.Z ), cos = MathF.Cos( p.Turn.Z );
				x = new Vector3( cos, -sin, 0 ) * (size.X * He2Space.Scale);
				y = new Vector3( sin, cos, 0 ) * (size.Y * He2Space.Scale);
				z = new Vector3( 0, 0, size.X * He2Space.Scale );
			}
			else
			{
				// Own turn first, then lined up with where the particle goes
				var turn = EmitterState.Turn( settings.Type == ParticleType.Quad ? -p.Turn : p.Turn );
				// The game turns these by a quarter about their direction
				if ( settings.Type == ParticleType.Quad && !facesCamera ) turn *= HeMatrix.CreateRotationY( MathF.PI / 2 );
				var direction = kind == 0 ? HeVector.UnitY : emitter.Direction( p, kind, i );
				if ( kind != 0 && !facesCamera ) turn *= EmitterState.Turn( new HeVector( MathF.Acos( Math.Clamp( direction.Y, -1, 1 ) ), MathF.Atan2( direction.X, direction.Z ), 0 ) );
				var own = facesCamera ? turn : turn * axes;
				var ax = new HeVector( own.M11, own.M12, own.M13 ) * size.X;
				var ay = new HeVector( own.M21, own.M22, own.M23 ) * size.Y;
				var az = new HeVector( own.M31, own.M32, own.M33 ) * size.Z;
				if ( d.IsOnGround )
				{
					var up = EmissionPoint.Unit( ay, HeVector.UnitY );
					if ( floor is not { } ground || HeVector.Dot( up, ground.Normal ) is var facing && facing < 0.3f ) continue;
					float far = HeVector.Dot( ground.Point - at, ground.Normal ) / facing;
					// Not everything is placed to the inch here: within a metre the ground counts as reached
					if ( MathF.Abs( far ) > Math.Max( size.Y / 2, 1 ) ) continue;
					centre = He2Space.Position( at + up * far );
					ax -= up * (HeVector.Dot( ax, ground.Normal ) / facing);
					az -= up * (HeVector.Dot( az, ground.Normal ) / facing);
				}
				if ( lies ) (ay, az) = (az, -ay);
				if ( facesCamera )
				{
					// The shader turns the frame about the direction; the axes are given within it
					mode = AboutAxis;
					x = new Vector3( ax.X, ax.Y, ax.Z ) * He2Space.Scale;
					z = new Vector3( ay.X, ay.Y, ay.Z ) * He2Space.Scale;
					y = He2Space.Direction( EmissionPoint.Unit( HeVector.TransformNormal( direction, axes ), HeVector.UnitY ) );
				}
				else
				{
					mode = InWorld;
					x = He2Space.Direction( ax ) * He2Space.Scale;
					y = He2Space.Direction( ay ) * He2Space.Scale;
					z = He2Space.Direction( az ) * He2Space.Scale;
				}
			}

			record.Centre = new Vector4( centre, mode );
			record.X = new Vector4( x, d.Row );
			// A mark on the ground is drawn a little nearer than it is, or bumps of the ground would come through
			record.Y = new Vector4( y, (d.IsMark ? Math.Clamp( size.X * 0.01f, 0.05f, 0.5f ) : settings.DepthOffset) * He2Space.Scale );
			record.Z = new Vector4( z, 0 );
			Fill( ref record, emitter, p, p.Color1, p.Color2, p.Color3, p.Color4 );
			int number = AddRecord( record );
			float reach = Math.Max( size.X, Math.Max( size.Y, size.Z ) ) * (d.Reach + pivot.Length) * He2Space.Scale + d.Margin * He2Space.Scale;
			batch.Grow( centre, reach );

			if ( d.Mesh is { } mesh )
			{
				for ( int k = 0; k < mesh.Length; k++ )
				{
					var v = mesh[k];
					v.TexCoord1.x = number;
					batch.Add( v );
				}
				continue;
			}
			// Counter-clockwise, as the engine wants a front
			batch.Corner( number, pivot.x - 0.5f, pivot.y + 0.5f, 0, 0 );
			batch.Corner( number, pivot.x + 0.5f, pivot.y - 0.5f, 1, 1 );
			batch.Corner( number, pivot.x + 0.5f, pivot.y + 0.5f, 1, 0 );
			batch.Corner( number, pivot.x - 0.5f, pivot.y + 0.5f, 0, 0 );
			batch.Corner( number, pivot.x - 0.5f, pivot.y - 0.5f, 0, 1 );
			batch.Corner( number, pivot.x + 0.5f, pivot.y - 0.5f, 1, 1 );
		}
	}

	// ---- Colours and textures

	/// <summary>Factor for the colours of lit particles, from <see cref="EffectLight"/>.</summary>
	public float SurfaceLight = 1;

	void Fill( ref GpuParticle record, EmitterState emitter, ParticleState p, System.Numerics.Vector4 one, System.Numerics.Vector4 two, System.Numerics.Vector4 three, System.Numerics.Vector4 four )
	{
		var d = emitter.Definition;
		// The tint of whoever plays the effect goes onto what both stages come to: multiplying the first is the same where the
		// stages multiply; where they add, the second needs it too
		bool adds = d.Emitter.MergeColor != 0;
		float light = d.IsLit && d.Emitter.Blend != EffectBlend.Multiply ? SurfaceLight : 1;
		var tint = new Vector4( this.tint.x * light, this.tint.y * light, this.tint.z * light, this.tint.w );
		record.Color1 = new Vector4( one.X * tint.x, one.Y * tint.y, one.Z * tint.z, one.W * tint.w );
		record.Color2 = new Vector4( two.X * tint.x, two.Y * tint.y, two.Z * tint.z, two.W );
		record.Color3 = adds ? new Vector4( three.X * tint.x, three.Y * tint.y, three.Z * tint.z, three.W ) : new Vector4( three.X, three.Y, three.Z, three.W );
		record.Color4 = adds ? new Vector4( four.X * tint.x, four.Y * tint.y, four.Z * tint.z, four.W ) : new Vector4( four.X, four.Y, four.Z, four.W );

		record.Turn0 = record.Turn1 = record.TurnD = new Vector4( 1, 0, 0, 1 );
		if ( d.First is not null ) record.Z.w = Place( emitter, p, d.First, 0, out record.Turn0, out record.Shift0 );
		else record.Shift0 = default;
		if ( d.Second is not null ) Place( emitter, p, d.Second, 1, out record.Turn1, out record.Shift1 );
		if ( d.Bend is not null ) Place( emitter, p, d.Bend, 2, out record.TurnD, out record.ShiftD );
		record.ShiftD.z = p.Gamma1;
		record.ShiftD.w = p.Gamma2;
	}

	/// <summary>
	/// Where a texture is read: scrolling, tiling, turning, and the picture of an animated one. Returns how far the next
	/// picture has faded in; its place is in zw of the shift.
	/// </summary>
	static float Place( EmitterState emitter, ParticleState p, EffectTexture t, uint slot, out Vector4 turn, out Vector4 shift )
	{
		var layer = t.Layers[0];
		float seconds = (t.Flags & 0x200) != 0 ? emitter.Age : p.Age;
		uint seed = p.Seed + 50 + slot * 10;
		float One( EffectCurve c, int component, float value ) => c is { Tracks.Length: > 0 }
			? c.Evaluate( component, c.Frame( c.UseEmitterTime ? emitter.Age : p.Age, p.Lifetime ), seed, value ) : value;

		float signU = Sign( t, 1, seed ), signV = Sign( t, 2, seed );
		float scrollU = seconds * 60 * layer.Scroll.X * signU + EffectRandom.Hash( seed, 3 ) * layer.ScrollStart.X;
		float scrollV = seconds * 60 * layer.Scroll.Y * signV + EffectRandom.Hash( seed, 4 ) * layer.ScrollStart.Y;
		float tileU = One( layer.ScaleCurve, 0, layer.Scale.X ), tileV = One( layer.ScaleCurve, 1, layer.Scale.Y );
		if ( (t.Flags & 0x4000) != 0 ) tileU *= emitter.Scale.X;
		if ( (t.Flags & 0x8000) != 0 ) tileV *= emitter.Scale.Y;
		float angle = One( layer.RotationCurve, 0, layer.Rotation ), sin = MathF.Sin( angle ), cos = MathF.Cos( angle );
		float moveU = One( layer.TranslationCurve, 0, layer.Translation.X ) - 0.5f, moveV = One( layer.TranslationCurve, 1, layer.Translation.Y ) - 0.5f;

		// The sign of the scrolling mirrors the picture too: that is how smoke gets four looks from one texture
		tileU *= signU;
		tileV *= signV;
		int columns = Math.Max( t.Columns, 1 ), rows = Math.Max( t.Rows, 1 );
		tileU /= columns;
		tileV /= rows;
		turn = new Vector4( tileU * cos, tileV * sin, -tileU * sin, tileV * cos );
		float u = 0.5f + scrollU + tileU * (cos * moveU - sin * moveV), v = 0.5f + scrollV + tileV * (sin * moveU + cos * moveV);
		float share = 0;
		if ( columns * rows > 1 )
		{
			share = Picture( emitter, p, t, seed, out int now, out int next );
			shift = new Vector4( u + (now % columns + 0.5f) / columns - 0.5f, v + (now / columns + 0.5f) / rows - 0.5f,
				u + (next % columns + 0.5f) / columns - 0.5f, v + (next / columns + 0.5f) / rows - 0.5f );
		}
		else shift = new Vector4( u, v, u, v );
		return share;
	}

	static float Sign( EffectTexture t, int axis, uint seed ) =>
		(t.ScrollRandomFlags & axis) != 0 ? EffectRandom.Hash( seed, (uint)axis ) < 0.5f ? -1 : 1 : (t.ScrollFlags & axis) != 0 ? -1 : 1;

	/// <summary>Which picture of a sheet shows now and which comes next; returns how far the next one has faded in.</summary>
	static float Picture( EmitterState emitter, ParticleState p, EffectTexture t, uint seed, out int now, out int next )
	{
		int first = t.FirstFrame, last = Math.Max( t.LastFrame, first ), count = last - first + 1;
		int type = t.PatternType, start = Math.Clamp( t.StartFrame, first, last );
		bool anyStart = (t.Flags & 0x40) != 0;
		if ( anyStart ) start = first + (int)(EffectRandom.Hash( seed, 5 ) * count);
		if ( t.PatternCurve is { Tracks.Length: > 0 } curve )
		{
			float at = Math.Clamp( curve.Evaluate( 0, curve.Frame( curve.UseEmitterTime ? emitter.Age : p.Age, p.Lifetime ), seed, 0 ), 0, 255 );
			now = Wrap( (int)at, first, count, t.PatternRepeat );
			next = Wrap( (int)at + 1, first, count, t.PatternRepeat );
			return at - (int)at;
		}
		if ( type < 2 )
		{
			now = next = start;
			return 0;
		}
		float frame = (t.Flags & 8) != 0 && type is 3 or 4 && (t.Flags & 8) != 0 && p.Lifetime > 0 ? p.Age / p.Lifetime * count : p.Age * 60 / (t.FrameTime + 1);
		if ( type == 2 )
		{
			now = next = first + (int)(EffectRandom.Hash( seed, 100 + (uint)frame ) * count);
			return 0;
		}
		int step = (int)frame, direction = type % 2 == 1 ? 1 : -1;
		now = Wrap( start + step * direction, first, count, t.PatternRepeat );
		next = Wrap( start + (step + 1) * direction, first, count, t.PatternRepeat );
		return anyStart ? 0 : frame - step;   // from a random start the pictures change without a fade
	}

	static int Wrap( int frame, int first, int count, int repeat ) => repeat == 0 ? first + ((frame - first) % count + count) % count : Math.Clamp( frame, first, first + count - 1 );

	// ---- Ribbons

	readonly List<ParticleTrail.Point> line = new();

	/// <summary>A ribbon behind every particle.</summary>
	void AddTrails( EmitterState emitter )
	{
		var words = emitter.Definition.Particle.TypeParameters;
		float life = words[9] / 60f, fade = words[10] / 60f;
		int between = Math.Clamp( BitConverter.ToInt32( words, 4 ), 0, 6 );
		foreach ( var p in emitter.Particles )
		{
			line.Clear();
			for ( int i = p.Trail.Points.Count - 1; i >= 0; i-- )
			{
				var point = p.Trail.Points[i];
				// The colour is the particle's of now; only age thins a ribbon out along its length
				point.Color1 = p.Color1;
				point.Color2 = p.Color2;
				point.Color3 = p.Color3;
				point.Color4 = p.Color4;
				if ( life > 0 && fade > 0 ) point.Color1.W *= Math.Clamp( (life - point.Age) / fade, 0, 1 );
				line.Add( point );
			}
			AddRibbon( emitter, p, words[0], words[8], between );
		}
	}

	/// <summary>One ribbon through all particles of the emitter.</summary>
	void AddChain( EmitterState emitter )
	{
		var words = emitter.Definition.Particle.TypeParameters;
		if ( emitter.Particles.Count < 2 ) return;
		line.Clear();
		for ( int i = emitter.Particles.Count - 1; i >= 0; i-- )
		{
			var p = emitter.Particles[i];
			line.Add( new ParticleTrail.Point
			{
				Position = HeVector.Transform( p.Position, emitter.Draw ), Width = p.Extent.X * emitter.Scale.X,
				Color1 = p.Color1, Color2 = p.Color2, Color3 = p.Color3, Color4 = p.Color4,
			} );
		}
		AddRibbon( emitter, emitter.Particles[^1], words[0], words[8], Math.Clamp( BitConverter.ToInt32( words, 4 ), 0, 6 ) );
	}

	void AddRibbon( EmitterState emitter, ParticleState look, int kind, int sides, int between )
	{
		int points = line.Count;
		if ( points < 2 ) return;
		var d = emitter.Definition;
		var batch = BatchOf( d.Pass );
		int steps = between + 1, count = (points - 1) * steps + 1, first = RecordCount;
		var record = new GpuParticle();
		for ( int i = 0; i < count; i++ )
		{
			int at = Math.Min( i / steps, points - 2 );
			float t = (i - at * steps) / (float)steps;
			var a = line[at];
			var b = line[at + 1];
			var before = line[Math.Max( at - 1, 0 )].Position;
			var after = line[Math.Min( at + 2, points - 1 )].Position;
			var place = Smooth( before, a.Position, b.Position, after, t );
			var along = Smooth( before, a.Position, b.Position, after, Math.Min( t + 0.05f, 1 ) ) - Smooth( before, a.Position, b.Position, after, Math.Max( t - 0.05f, 0 ) );
			along = EmissionPoint.Unit( along, HeVector.UnitY );
			float width = (a.Width + (b.Width - a.Width) * t) * He2Space.Scale;

			var centre = He2Space.Position( place );
			See( place, Math.Max( a.Width, HeVector.Distance( a.Position, b.Position ) * points ) );
			record.Centre = new Vector4( centre, Ribbon );
			record.X = new Vector4( He2Space.Direction( along ), d.Row );
			if ( kind is 0 or 1 or 5 )
			{
				// Flat in the emitter's frame, crossed, or a tube: both directions across are fixed in the world
				var across = EmissionPoint.Unit( HeVector.Cross( along, MathF.Abs( along.Y ) < 0.95f ? HeVector.UnitY : HeVector.UnitX ), HeVector.UnitX );
				record.Centre.w = InWorld;
				record.X = new Vector4( He2Space.Direction( across ) * width, d.Row );
				record.Y = new Vector4( He2Space.Direction( HeVector.Cross( across, along ) ) * width, 0 );
			}
			else record.Y = new Vector4( width, 0, 0, 0 );
			record.Y.w = d.Particle.DepthOffset * He2Space.Scale;
			Fill( ref record, emitter, look, Lerp( a.Color1, b.Color1, t ), Lerp( a.Color2, b.Color2, t ), Lerp( a.Color3, b.Color3, t ), Lerp( a.Color4, b.Color4, t ) );
			AddRecord( record );
			batch.Grow( centre, width + d.Margin * He2Space.Scale );
		}

		int strips = kind switch { 1 => 2, 5 => Math.Clamp( sides, 3, 16 ), _ => 1 };
		for ( int s = 0; s < strips; s++ )
		{
			float x0, y0, x1, y1, u0 = 0, u1 = 1;
			if ( kind == 5 )
			{
				float a0 = MathF.Tau * s / strips, a1 = MathF.Tau * (s + 1) / strips;
				(x0, y0, x1, y1) = (MathF.Cos( a0 ) * 0.5f, MathF.Sin( a0 ) * 0.5f, MathF.Cos( a1 ) * 0.5f, MathF.Sin( a1 ) * 0.5f);
				(u0, u1) = ((float)s / strips, (s + 1f) / strips);
			}
			else (x0, y0, x1, y1) = s == 0 ? (-0.5f, 0f, 0.5f, 0f) : (0f, -0.5f, 0f, 0.5f);
			for ( int i = 0; i + 1 < count; i++ )
			{
				float v0 = i / (count - 1f), v1 = (i + 1) / (count - 1f);
				batch.Corner( first + i, x0, y0, u0, v0 );
				batch.Corner( first + i, x1, y1, u1, v0 );
				batch.Corner( first + i + 1, x1, y1, u1, v1 );
				batch.Corner( first + i, x0, y0, u0, v0 );
				batch.Corner( first + i + 1, x1, y1, u1, v1 );
				batch.Corner( first + i + 1, x0, y0, u0, v1 );
			}
		}
	}

	static System.Numerics.Vector4 Lerp( System.Numerics.Vector4 a, System.Numerics.Vector4 b, float t ) => a + (b - a) * t;

	/// <summary>A curve through b and c that comes from a and goes on to d.</summary>
	static HeVector Smooth( HeVector a, HeVector b, HeVector c, HeVector d, float t )
	{
		float t2 = t * t, t3 = t2 * t;
		return (b * 2 + (c - a) * t + (a * 2 - b * 5 + c * 4 - d) * t2 + (b * 3 - a - c * 3 + d) * t3) * 0.5f;
	}

	// ---- Lights

	/// <summary>As for the lamps of a stage: the game divides a lamp's power by 4 pi d^2 and by pi for the surface.</summary>
	const float LightScale = 1 / (4 * MathF.PI * MathF.PI);

	/// <summary>Factor of the units a stage's lamps are in, from <see cref="EffectLight"/>.</summary>
	public float LightUnits = 1;

	void AddLights( EmitterState emitter )
	{
		foreach ( var p in emitter.Particles )
		{
			// The game leaves a lamp's own opacity out, and many files have next to none; only the end of the effect dims it
			float strength = emitter.Alpha * tint.w * LightScale * LightUnits, radius = p.Extent.X * emitter.Scale.X * He2Space.Scale;
			if ( strength <= 0 || radius <= 0 ) continue;
			Lights.Add( new Light
			{
				Position = He2Space.Position( HeVector.Transform( p.Position, emitter.Draw ) ), Radius = radius,
				Color = new Color( p.Color1.X * tint.x * strength, p.Color1.Y * tint.y * strength, p.Color1.Z * tint.z * strength ),
			} );
		}
	}
}
