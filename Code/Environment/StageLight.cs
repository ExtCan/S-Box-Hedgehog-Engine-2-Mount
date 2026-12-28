using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;
using HedgehogEngine2.Formats.Textures;

namespace HedgehogEngine2;

/// <summary>Reads and places a stage's light: suns, lamps, light field, reflection probes, and the looks it switches between.</summary>
sealed class StageLight
{
	readonly StageBuild stage;
	readonly List<PacEntry> clouds;
	readonly List<IReadOnlyList<PointCloudInstance>> lamps;
	readonly Dictionary<string, MirageLight> lights = new();
	readonly List<LightFieldNode> field = new();
	readonly List<ReflectionProbe> probes = new();
	readonly List<EnvironmentVolume> areas = new();
	readonly List<StageLook> looks = new();
	readonly List<StageSun> suns = new();
	readonly string sky, haze, table0, table1;

	/// <summary>The textures to load before placing.</summary>
	public List<string> Textures { get; } = new();

	/// <summary>The stage's settings file, or null.</summary>
	public RflObject Settings { get; }

	/// <summary>Reads everything; any thread. A damaged file costs only itself.</summary>
	public StageLight( StageBuild stage )
	{
		this.stage = stage;
		var name = stage.Row.Name;

		clouds = stage.OfExtension( "pcrt" );
		lamps = clouds.Select( c => stage.Read( c, d => PointCloud.Read( d ).Instances ) ?? [] ).ToList();
		foreach ( var resource in lamps.SelectMany( l => l ).Select( l => l.ResourceName ).Distinct() )
			if ( stage.Find( resource, "light" ) is { } entry && stage.Read( entry, d => MirageLight.Read( d ) ) is { } lamp ) lights[resource] = lamp;

		foreach ( var entry in stage.OfExtension( "light" ) )
		{
			// sunlight02_w01a11 is the sun areas call number 2.
			if ( !entry.Name.StartsWith( "sunlight", StringComparison.OrdinalIgnoreCase ) || !entry.Name.EndsWith( $"_{name}", StringComparison.OrdinalIgnoreCase ) ) continue;
			var sun = stage.Read( entry, d => MirageLight.Read( d ) );
			if ( sun is not { Type: MirageLightType.Sun } ) continue;
			int.TryParse( entry.Name.AsSpan( 8, entry.Name.Length - 9 - name.Length ), out var index );
			suns.Add( new() { Index = index, Direction = He2Space.Direction( sun.Direction ), Color = new Vector3( sun.Color.X, sun.Color.Y, sun.Color.Z ) / MathF.PI } );
		}
		suns.Sort( ( a, b ) => a.Index.CompareTo( b.Index ) );

		if ( stage.Find( name, "rfl" ) is { } settings && stage.Read( settings, _ => RflFile.Read( settings, SxsgTemplates.Get() ) ) is { } file )
		{
			Settings = file.Root;
			// The game's list has 16 entries; the areas of the shipped stages only use the first eight.
			foreach ( var item in Settings.GetArray( "items" ).OfType<RflObject>() ) looks.Add( StageLook.Read( item ) );
		}
		foreach ( var entry in stage.OfExtension( "fxcol" ) ) areas.AddRange( stage.Read( entry, d => EnvironmentVolumeFile.Read( d ).Shapes ) ?? [] );
		foreach ( var entry in stage.OfExtension( "lf" ) )
			field.AddRange( (stage.Read( entry, d => LightField.Read( d ).Nodes ) ?? []).Where( n => stage.Find( n.Name, "dds" ) is not null ) );
		foreach ( var entry in stage.OfExtension( "probe" ) )
			probes.AddRange( (stage.Read( entry, d => ReflectionProbeFile.Read( d ).Probes ) ?? []).Where( p => stage.Find( p.TextureName, "dds" ) is not null ) );

		haze = Raw( $"defaultibl_{name}" );
		if ( stage.Find( $"skycube_{name}", "dds" ) is not null && (haze is null || looks.Any( l => l.ShowSky )) ) sky = Made( $"sky_skycube_{name}" );
		haze ??= sky;
		table0 = Raw( $"{name}_rgb_table0" );
		table1 = Raw( $"{name}_rgb_table1" );
		foreach ( var path in new[] { sky, haze, table0, table1 } ) if ( path is not null ) Textures.Add( path );
		Textures.Add( Made( "sky_ambient" ) );
		Textures.Add( Made( $"open_{FarProbes}x{FarProbes}x{FarProbes}" ) );
		Textures.Add( Made( $"still_{FarProbes}x{FarProbes}x{FarProbes}" ) );
		if ( SkyCubeName( stage ) is { } cube ) Textures.Add( Made( $"cube_{cube}" ) );
		foreach ( var node in field ) Textures.AddRange( [Made( $"field_{node.Name}" ), Made( OpenName( node ) ), Made( StillName( node ) )] );
		foreach ( var probe in probes ) Textures.Add( Made( $"cube_{probe.TextureName}" ) );
	}

	/// <summary>A texture of the game as it is.</summary>
	string Raw( string name ) => stage.Find( name, "dds" ) is { } entry ? stage.Host.Asset( MountPaths.Of( entry, ".vtex" ) ) : null;

	/// <summary>A texture made for this stage by <see cref="StageLightLoader"/>.</summary>
	string Made( string name ) => stage.Host.Asset( $"{StageLightLoader.PathOf( stage.Row )}.vtex/{name}.vtex" );

	internal static string SkyCubeName( StageBuild stage )
	{
		foreach ( var name in new[] { $"defaultibl_{stage.Row.Name}", $"skycube_{stage.Row.Name}" } )
			if ( stage.Find( name, "dds" ) is not null ) return name;
		return null;
	}

	public void Place()
	{
		var root = new GameObject( stage.Root, true, "Light" );
		var sun = root.AddComponent<DirectionalLight>( false );
		sun.SkyColor = Color.Black;
		sun.Shadows = true;
		sun.Enabled = suns.Count > 0;

		var environment = root.AddComponent<StageEnvironment>( false );
		environment.Looks = looks;
		environment.Suns = suns;
		environment.Areas = areas.Where( a => a.Type is EnvironmentVolumeType.SceneParameterIndex or EnvironmentVolumeType.LightParameterIndex ).Select( Area ).ToList();
		environment.Sun = sun;
		environment.LightField = PlaceField( root );
		environment.Enabled = looks.Count > 0;
		PlaceLamps( root );
		PlaceProbes( root );

		// Wherever a camera is, the stage's air and exposure apply.
		var picture = new GameObject( root, true, "Picture" );
		var volume = picture.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new() { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 1000;
		var curve = picture.AddComponent<Tonemapping>();
		curve.AutoExposureEnabled = false;
		var effect = picture.AddComponent<StagePicture>();
		effect.Environment = environment;
		effect.Curve = curve;
		effect.Sky = stage.LoadedTexture( sky );
		effect.Haze = stage.LoadedTexture( haze );
		effect.ColorTable0 = stage.LoadedTexture( table0 );
		effect.ColorTable1 = stage.LoadedTexture( table1 );
	}

	static StageLookArea Area( EnvironmentVolume v )
	{
		bool box = v.Shape is EnvironmentVolumeShape.AnisotropicObb or EnvironmentVolumeShape.IsotropicObb;
		return new()
		{
			Place = He2Space.Transform( v.Position, v.Rotation ),
			Shape = box ? 2 : (int)v.Shape,
			Size = box ? He2Space.ScaleFactors( v.BoxSize ) * He2Space.Scale / 2 : new Vector3( v.Radius, v.Radius, v.HalfHeight ) * He2Space.Scale,
			Priority = v.Priority,
			IsSun = v.Type == EnvironmentVolumeType.LightParameterIndex,
			Index = (int)v.ParameterIndex,
			Seconds = v.InterpolationTime,
		};
	}

	/// <summary>
	/// Lamps. The game divides a lamp's power by 4 pi d^2 (d in metres) and by pi for the surface; the engine divides the
	/// colour by its attenuation times (d / 100 units)^2, so the colour is power / 4 pi^2 and the attenuation (100 units / 1 m)^2.
	/// </summary>
	void PlaceLamps( GameObject root )
	{
		const float Attenuation = 100 / He2Space.Scale * (100 / He2Space.Scale);
		for ( int i = 0; i < clouds.Count; i++ )
		{
			var section = new GameObject( root, true, clouds[i].Name );
			foreach ( var lamp in lamps[i] )
			{
				if ( !lights.TryGetValue( lamp.ResourceName, out var light ) || light.Type == MirageLightType.Sun ) continue;
				var go = new GameObject( section, true, lamp.Name );
				var turn = light.Type == MirageLightType.Spot
					? System.Numerics.Quaternion.Normalize( lamp.Orientation ) : System.Numerics.Quaternion.Identity;
				go.WorldPosition = He2Space.Position( lamp.Position );
				float radius = light.Radius * MathF.Max( lamp.Scale.X, MathF.Max( lamp.Scale.Y, lamp.Scale.Z ) ) * He2Space.Scale;
				var color = light.Color / (4 * MathF.PI * MathF.PI);
				Light made;
				if ( light.Type == MirageLightType.Spot )
				{
					go.WorldRotation = Rotation.LookAt( He2Space.Direction( System.Numerics.Vector3.Transform( light.Direction, turn ) ) );
					var spot = go.AddComponent<SpotLight>();
					// The file holds the full opening of the cones.
					spot.ConeInner = light.InnerCone.RadianToDegree() / 2;
					spot.ConeOuter = MathF.Min( light.OuterCone.RadianToDegree() / 2, 89 );
					spot.Radius = radius;
					spot.Attenuation = Attenuation;
					made = spot;
				}
				else
				{
					var point = go.AddComponent<PointLight>();
					point.Radius = radius;
					point.Attenuation = Attenuation;
					made = point;
				}
				made.LightColor = new Color( color.X, color.Y, color.Z );
				made.Shadows = light.Shadow != 0;
				made.FogMode = Light.FogInfluence.Disabled;
			}
		}
	}

	const int FarProbes = 4;

	/// <summary>
	/// Probes along a side of a field as the engine gets it: one more on either end than the game has, at least the 4 the
	/// engine insists on, and no more than the 128 it takes.
	/// </summary>
	internal static int Padded( int count ) => Math.Clamp( count + 2, 4, 128 );

	static string OpenName( LightFieldNode n ) => $"open_{Padded( n.ProbeCounts[2] )}x{Padded( n.ProbeCounts[0] )}x{Padded( n.ProbeCounts[1] )}";
	static string StillName( LightFieldNode n ) => $"still_{Padded( n.ProbeCounts[2] )}x{Padded( n.ProbeCounts[0] )}x{Padded( n.ProbeCounts[1] )}";

	/// <summary>
	/// The game's baked ambient light, as the engine's own kind of light field. The engine tries the volume with the smallest
	/// bounds first, bounds not counting the object's scale; so the scale carries the size, and the bounds only the order.
	/// </summary>
	IndirectLightVolume[] PlaceField( GameObject root )
	{
		var result = new List<IndirectLightVolume>();
		var section = new GameObject( root, true, "Ambient light" );
		int rank = 0;
		foreach ( var node in field.OrderBy( n => n.Scale.X * n.Scale.Y * n.Scale.Z ) )
		{
			var counts = new Vector3( node.ProbeCounts[2], node.ProbeCounts[0], node.ProbeCounts[1] );
			var probes = new Vector3( Padded( node.ProbeCounts[2] ), Padded( node.ProbeCounts[0] ), Padded( node.ProbeCounts[1] ) );
			var cell = He2Space.ScaleFactors( node.Scale ) * He2Space.Scale / counts;
			// A side too long for two more probes is spread evenly from the first to the last of the game's.
			for ( int a = 0; a < 3; a++ )
				if ( counts[a] + 2 > probes[a] ) cell[a] *= (counts[a] - 1) / (probes[a] - 1);
			var place = new Transform( He2Space.Position( node.Position ), He2Space.FromEuler( node.Rotation, EulerOrder.XYZ ) );
			float target = 1000 * MathF.Pow( 1.1f, rank++ );
			int density = Math.Max( 1, (int)MathF.Round( 1024 * MathF.Pow( (probes.x - 1) * (probes.y - 1) * (probes.z - 1) / target, 1 / 3f ) ) );
			Add( node.Name, place, probes, cell, density, $"field_{node.Name}", OpenName( node ), StillName( node ) );
		}
		// Everywhere else the game takes the light of the sky.
		var far = new Vector3( FarProbes );
		Add( "Sky", Transform.Zero, far, new Vector3( 300000 * He2Space.Scale / FarProbes ), 1, "sky_ambient", $"open_{FarProbes}x{FarProbes}x{FarProbes}", $"still_{FarProbes}x{FarProbes}x{FarProbes}" );
		return result.ToArray();

		void Add( string name, Transform place, Vector3 probes, Vector3 cell, int density, string light, string open, string still )
		{
			var irradiance = stage.LoadedTexture( Made( light ) );
			var distance = stage.LoadedTexture( Made( open ) );
			var offsets = stage.LoadedTexture( Made( still ) );
			if ( irradiance is null || distance is null || offsets is null ) return;
			// A little less than whole cells: the engine rounds the number of probes up.
			var size = (probes - 1.01f) * (1024f / density);
			var go = new GameObject( section, true, name ) { WorldTransform = place.WithScale( (probes - 1) * cell / size ) };
			var volume = go.AddComponent<IndirectLightVolume>( false );
			volume.Bounds = BBox.FromPositionAndSize( Vector3.Zero, size );
			volume.ProbeDensity = density;
			volume.NormalBias = He2Space.Scale * NormalBias;
			volume.ViewBias = 0;
			volume.IrradianceTexture = irradiance;
			volume.DistanceTexture = distance;
			// The engine leaves out a volume that doesn't say where its probes have moved to, even if none has.
			volume.RelocationTexture = offsets;
			volume.BakeVersion = 1;
			volume.Enabled = true;
			result.Add( volume );
		}
	}

	float NormalBias => Settings?.GetArray( "items" ).FirstOrDefault() is RflObject first ? first.GetFloat( "shlightfield.normalBias" ) : 0;

	void PlaceProbes( GameObject root )
	{
		var section = new GameObject( root, true, "Reflections" );
		if ( SkyCubeName( stage ) is { } sky && stage.LoadedTexture( Made( $"cube_{sky}" ) ) is { } far )
			Add( "Sky", Transform.Zero, new Vector3( 300000 * He2Space.Scale ), far, 0, 0, false );
		foreach ( var probe in probes )
		{
			if ( stage.LoadedTexture( Made( $"cube_{probe.TextureName}" ) ) is not { } texture ) continue;
			var m = probe.RotationScale;
			var place = System.Numerics.Matrix4x4.Decompose( m, out var scale, out var turn, out _ )
				? He2Space.Transform( probe.BoxPosition, turn ) : new Transform( He2Space.Position( probe.BoxPosition ) );
			// The matrix holds half sizes. The smaller a probe's box, the closer it describes what is in it.
			Add( probe.TextureName, place, He2Space.ScaleFactors( scale ) * 2 * He2Space.Scale, texture, 1000 - (int)Math.Clamp( MathF.Pow( scale.X * scale.Y * scale.Z, 1 / 3f ), 0, 900 ), 1 - probe.TransitionFade, probe.Parallax != 0 );
		}

		void Add( string name, Transform place, Vector3 size, Texture texture, int priority, float fade, bool parallax )
		{
			var go = new GameObject( section, true, name ) { WorldTransform = place };
			var env = go.AddComponent<EnvmapProbe>( false );
			env.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			env.Projection = parallax ? SceneCubemap.ProjectionMode.Box : SceneCubemap.ProjectionMode.Sphere;
			env.Bounds = BBox.FromPositionAndSize( Vector3.Zero, size );
			env.Feathering = Math.Clamp( fade, 0, 1 );
			env.Priority = priority;
			env.Texture = texture;
			env.Enabled = true;
		}
	}
}

public abstract partial class He2Mount
{
	void RegisterStageLight( MountContext context, StageRow row, MasterLevel levels ) =>
		context.Add( ResourceType.Texture, StageLightLoader.PathOf( row ), new StageLightLoader( row, levels ) { Flags = ResourceFlags.DeveloperOnly } );
}

/// <summary>
/// Textures the engine needs for a stage's light in another form than the game has them, as children of this one:
/// <c>field_NAME</c> (a light field's colours), <c>open_XxYxZ</c> (its "nothing in the way" companion),
/// <c>still_XxYxZ</c> (its "no probe moved" companion), <c>cube_NAME</c>
/// (a cube turned to the engine's axes), <c>sky_NAME</c> (a cube in the game's axes, in small colours), <c>sky_ambient</c>.
/// </summary>
sealed class StageLightLoader( StageRow row, MasterLevel levels ) : ResourceLoader<He2Mount>
{
	public static string PathOf( StageRow row ) => $"maps/light/{row.Name}";

	readonly object sync = new();
	BakedLight baked;

	BakedLight Baked
	{
		get { lock ( sync ) return baked ??= new( StageBuild.Open( Host, row, levels ) ); }
	}

	protected override async Task<object> LoadAsync()
	{
		await GameTask.MainThread();
		return Texture.Create( 1, 1 ).WithName( Host.TextureName( PathOf( row ) ) ).WithAnonymous( true ).WithData( new byte[] { 0, 0, 0, 255 } ).Finish();
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		return name.EndsWith( ".vtex" ) && !name.Contains( '/' ) ? new Child( () => Baked, name[..^5] ) : null;
	}

	sealed class Child( Func<BakedLight> baked, string name ) : ResourceLoader<He2Mount>
	{
		protected override async Task<object> LoadAsync()
		{
			var made = await GameTask.RunInThreadAsync( () => LightTextures.Make( baked, name ) );
			await GameTask.MainThread();
			return made?.Create( Host.TextureName( RelativePath ) );
		}
	}
}

/// <summary>Pixels of a texture, ready to be created on the main thread.</summary>
sealed record LightTexture( int Width, int Height, int Depth, int Mips, ImageFormat Format, byte[] Data )
{
	/// <summary>A cube has no depth.</summary>
	public Texture Create( string name ) => Depth == 0
		? Texture.CreateCube( Width, Height, Format ).WithName( name ).WithAnonymous( true ).WithStaticUsage().WithMips( Mips ).WithData( Data ).Finish()
		: Texture.CreateVolume( Width, Height, Depth, Format ).WithName( name ).WithAnonymous( true ).WithStaticUsage().WithMips( 1 ).WithData( Data ).Finish();
}

/// <summary>The light of a stage's cubes on surfaces. Worked out once for all its light fields, on worker threads.</summary>
sealed class BakedLight( StageBuild stage )
{
	public StageBuild Stage => stage;

	readonly object sync = new();
	Vector3[] sky;
	List<(System.Numerics.Matrix4x4 Into, bool Ball, float Border, Vector3[] Light)> probes;

	public Vector3[] Sky
	{
		get
		{
			lock ( sync ) return sky ??= LightTextures.Ambient( StageLight.SkyCubeName( stage ) is { } name ? LightTextures.Open( stage, stage.Find( name, "dds" ) ) : null );
		}
	}

	/// <summary>Light of the reflection probes around a place (in the game's axes), the smallest first until they cover it.</summary>
	public Vector3[] Near( System.Numerics.Vector3 at )
	{
		lock ( sync ) probes ??= Read();
		var result = new Vector3[Sky.Length];
		float left = 1;
		foreach ( var (into, ball, border, light) in probes )
		{
			// Inside the probe's shape this is within -1..1.
			var p = System.Numerics.Vector3.Transform( at, into );
			float outside = ball ? p.Length() : MathF.Max( MathF.Abs( p.X ), MathF.Max( MathF.Abs( p.Y ), MathF.Abs( p.Z ) ) );
			if ( outside >= 0.99f ) continue;
			float share = MathF.Min( left, Math.Clamp( 1 - (outside - border) / (1 - Math.Clamp( border, 0.01f, 0.99f )), 0, 1 ) );
			for ( int d = 0; d < result.Length; d++ ) result[d] += light[d] * share;
			if ( (left -= share) <= 0 ) break;
		}
		return result;
	}

	List<(System.Numerics.Matrix4x4, bool, float, Vector3[])> Read()
	{
		var all = stage.OfExtension( "probe" ).SelectMany( e => stage.Read( e, d => ReflectionProbeFile.Read( d ).Probes ) ?? [] )
			.Where( p => stage.Find( p.TextureName, "dds" ) is not null )
			.OrderBy( p => MathF.Abs( p.RotationScale.GetDeterminant() ) ).ToList();
		var result = new (System.Numerics.Matrix4x4, bool, float, Vector3[])[all.Count];
		Sandbox.Utility.Parallel.For( 0, all.Count, i =>
		{
			var m = all[i].RotationScale;
			m.Translation = all[i].BoxPosition;
			System.Numerics.Matrix4x4.Invert( m, out var into );
			result[i] = (into, all[i].Shape == ReflectionProbeShape.Sphere, all[i].TransitionFade, LightTextures.Ambient( LightTextures.Open( stage, stage.Find( all[i].TextureName, "dds" ) ) ));
		} );
		return result.ToList();
	}
}

/// <summary>Turns the game's baked light into the engine's layout.</summary>
static class LightTextures
{
	/// <summary>Texels along a side of a light field probe's square of directions, as the engine's shader has it.</summary>
	const int Octa = 8, OctaDistance = 16;

	public static LightTexture Make( Func<BakedLight> source, string name )
	{
		if ( name.StartsWith( "open_" ) )
		{
			// All white, in the smallest format there is: 4 by 4 texels in 8 bytes, two colours and then which one each texel has.
			var n = name[5..].Split( 'x' ).Select( int.Parse ).ToArray();
			var data = new byte[n[0] * OctaDistance * n[1] * OctaDistance * n[2] / 2];
			for ( int i = 0; i < data.Length; i++ ) data[i] = (byte)(i % 8 < 4 ? 255 : 0);
			return new( n[0] * OctaDistance, n[1] * OctaDistance, n[2], 1, ImageFormat.DXT1, data );
		}
		if ( name.StartsWith( "still_" ) )
		{
			// Per probe how far it was moved out of a wall (nowhere) and that it counts.
			var n = name[6..].Split( 'x' ).Select( int.Parse ).ToArray();
			var data = new byte[n[0] * n[1] * n[2] * 4];
			for ( int i = 3; i < data.Length; i += 4 ) data[i] = 255;
			return new( n[0], n[1], n[2], 1, ImageFormat.RGBA8888, data );
		}
		var baked = source();
		var stage = baked.Stage;
		if ( name.StartsWith( "cube_" ) ) return stage.Find( name[5..], "dds" ) is { } cube ? Cube( Open( stage, cube ) ) : null;
		if ( name.StartsWith( "sky_skycube" ) ) return stage.Find( name[4..], "dds" ) is { } dome ? Sky( Open( stage, dome ) ) : null;
		if ( name == "sky_ambient" )
		{
			var sky = baked.Sky;
			return Field( 4, 4, 4, ( x, y, z, d ) => sky[d] );
		}
		if ( name.StartsWith( "field_" ) && stage.Find( name[6..], "dds" ) is { } field )
			foreach ( var file in stage.OfExtension( "lf" ) )
				if ( stage.Read( file, d => LightField.Read( d ).Nodes )?.FirstOrDefault( n => n.Name == name[6..] ) is { } node ) return Field( baked, node, Open( stage, field ) );
		return null;
	}

	internal static DdsFile Open( StageBuild stage, PacEntry entry ) => TextureResolver.For( stage.Host.Files ).Resolve( entry ).Dds;

	/// <summary>
	/// The game's light field: nine blocks of probes side by side, the first six used. In colour they are six broad lobes of
	/// light along the axes; with one channel they say how much sky each direction sees, and where it sees none the light of
	/// the reflection probes there comes in.
	/// </summary>
	static LightTexture Field( BakedLight baked, LightFieldNode node, DdsFile dds )
	{
		int nx = node.ProbeCounts[0], ny = node.ProbeCounts[1], nz = node.ProbeCounts[2];
		if ( dds.Width < nx * 6 || dds.Height < ny || dds.Depth < nz ) return null;
		var slices = new float[nz][];
		for ( int z = 0; z < nz; z++ ) slices[z] = TextureDecoder.DecodeFloat( dds.Format, dds.Subresource( 0, 0, z ), dds.Width, dds.Height );
		Vector3 Block( int block, int x, int y, int z )
		{
			int at = ((y * dds.Width) + block * nx + x) * 4;
			return new( slices[z][at], slices[z][at + 1], slices[z][at + 2] );
		}
		bool colored = dds.Format.IsFloat();
		var sky = colored ? null : baked.Sky;
		var near = colored ? null : new Vector3[nx * ny * nz][];
		if ( near is not null )
		{
			var turn = He2Space.EulerQuaternion( node.Rotation, EulerOrder.XYZ );
			Sandbox.Utility.Parallel.For( 0, near.Length, i =>
			{
				var place = new System.Numerics.Vector3( (i % nx + 0.5f) / nx - 0.5f, (i / nx % ny + 0.5f) / ny - 0.5f, (i / nx / ny + 0.5f) / nz - 0.5f ) * node.Scale;
				near[i] = baked.Near( node.Position + System.Numerics.Vector3.Transform( place, turn ) );
			} );
		}
		var weights = new float[Octa * Octa][];
		for ( int d = 0; d < weights.Length; d++ ) weights[d] = colored ? Lobes( GameNormal( d ) ) : Visibility( GameNormal( d ) );

		// The engine's x, y, z are the game's z, x, y. One more probe on every side repeats the edge; a side too long for
		// that is resampled, as PlaceField spaces it.
		int Clamp( int i, int n )
		{
			int count = StageLight.Padded( n );
			return n + 2 <= count ? Math.Clamp( i - 1, 0, n - 1 ) : (i * (n - 1) + (count - 1) / 2) / (count - 1);
		}
		return Field( StageLight.Padded( nz ), StageLight.Padded( nx ), StageLight.Padded( ny ), ( x, y, z, d ) =>
		{
			var sum = Vector3.Zero;
			for ( int block = 0; block < 6; block++ ) sum += Block( block, Clamp( y, nx ), Clamp( z, ny ), Clamp( x, nz ) ) * weights[d][block];
			return colored ? sum : sky[d] * sum.x + near[(Clamp( x, nz ) * ny + Clamp( z, ny )) * nx + Clamp( y, nx )][d] * MathF.Max( 0, 1 - sum.x );
		} );
	}

	/// <summary>Fills an engine light field from a colour (irradiance / pi) per probe and direction.</summary>
	static LightTexture Field( int nx, int ny, int nz, Func<int, int, int, int, Vector3> light )
	{
		int width = nx * Octa, height = ny * Octa;
		var data = new byte[width * height * nz * 4];
		Sandbox.Utility.Parallel.For( 0, nz, z =>
		{
			for ( int y = 0; y < ny; y++ )
				for ( int x = 0; x < nx; x++ )
					for ( int d = 0; d < Octa * Octa; d++ )
						WriteSmall( data, ((z * height + y * Octa + d / Octa) * width + x * Octa + d % Octa) * 4, light( x, y, z, d ) );
		} );
		return new( width, height, nz, 1, ImageFormat.R11G11B10F, data );
	}

	/// <summary>
	/// A colour as three small floats in 4 bytes: half floats without their sign and the last 4, 4 and 5 bits of their fraction.
	/// A large stage has 800,000 probes of 64 texels, and smooth light needs no more.
	/// </summary>
	static void WriteSmall( byte[] data, int at, Vector3 c )
	{
		uint Cut( float v, int bits )
		{
			int half = BitConverter.HalfToUInt16Bits( (Half)Math.Clamp( v, 0, 64512 ) );
			return (uint)Math.Min( (half + (1 << (bits - 1))) >> bits, 0x7BFF >> bits );
		}
		uint all = Cut( c.x, 4 ) | Cut( c.y, 4 ) << 11 | Cut( c.z, 5 ) << 22;
		for ( int i = 0; i < 4; i++ ) data[at + i] = (byte)(all >> (i * 8));
	}

	static void Write( byte[] data, int at, Vector3 c )
	{
		void Put( int i, float v )
		{
			var bits = BitConverter.HalfToUInt16Bits( (Half)Math.Clamp( v, 0, 65504 ) );
			(data[at + i * 2], data[at + i * 2 + 1]) = ((byte)bits, (byte)(bits >> 8));
		}
		Put( 0, c.x ); Put( 1, c.y ); Put( 2, c.z ); Put( 3, 1 );
	}

	/// <summary>The surface normal a texel of a probe's square is read for, in the game's axes. The engine looks up the opposite of the normal.</summary>
	static Vector3 GameNormal( int texel )
	{
		float x = (texel % Octa + 0.5f) / Octa * 2 - 1, y = (texel / Octa + 0.5f) / Octa * 2 - 1, z = 1 - MathF.Abs( x ) - MathF.Abs( y );
		if ( z < 0 ) (x, y) = ((1 - MathF.Abs( y )) * (x >= 0 ? 1 : -1), (1 - MathF.Abs( x )) * (y >= 0 ? 1 : -1));
		var n = -new Vector3( x, y, z ).Normal;
		return new( n.y, n.z, n.x );
	}

	/// <summary>What each of the six lobes adds to a surface facing n. Constants of the game's lighting shader.</summary>
	static float[] Lobes( Vector3 n )
	{
		var result = new float[6];
		for ( int i = 0; i < 6; i++ )
		{
			var axis = Vector3.Zero;
			axis[i / 2] = i % 2 == 0 ? 3 : -3;
			float l = (new Vector3( n.x, n.y, -n.z ) * (32 / 15f) + axis).Length;
			result[i] = 14.7026539f * MathF.Sinh( l ) / (l * 169.524918f) / MathF.PI;
		}
		return result;
	}

	static float[] Visibility( Vector3 n )
	{
		var result = new float[6];
		for ( int i = 0; i < 3; i++ )
		{
			result[i * 2] = n[i] * n[i] * (n[i] * 0.5f + 0.5f);
			result[i * 2 + 1] = n[i] * n[i] * (0.5f - n[i] * 0.5f);
		}
		return result;
	}

	/// <summary>Light of a cube on a surface, for each direction of a probe's square: irradiance / pi.</summary>
	internal static Vector3[] Ambient( DdsFile dds )
	{
		var result = new Vector3[Octa * Octa];
		if ( dds is null ) return result;
		int mip = 0;
		while ( mip < dds.MipCount - 1 && dds.MipWidth( mip ) > 16 ) mip++;
		int size = dds.MipWidth( mip );
		var rays = new List<(Vector3 Direction, Vector3 Light, float Angle)>();
		for ( int face = 0; face < 6; face++ )
		{
			var pixels = TextureDecoder.DecodeFloat( dds.Format, dds.Subresource( face, mip ), size, size );
			for ( int i = 0; i < size * size; i++ )
			{
				float u = (i % size + 0.5f) / size * 2 - 1, v = (i / size + 0.5f) / size * 2 - 1;
				var q = face switch { 0 => new Vector3( 1, -v, -u ), 1 => new( -1, -v, u ), 2 => new( u, 1, v ), 3 => new( u, -1, -v ), 4 => new( u, -v, 1 ), _ => new( -u, -v, -1 ) };
				float length = q.Length;
				// The game looks cubes up with z turned round.
				rays.Add( (new Vector3( q.x, q.y, -q.z ) / length, new( pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2] ), 4f / (size * size) / (length * length * length)) );
			}
		}
		for ( int d = 0; d < result.Length; d++ )
		{
			var n = GameNormal( d );
			foreach ( var (direction, light, angle) in rays ) result[d] += light * (MathF.Max( 0, Vector3.Dot( n, direction ) ) * angle / MathF.PI);
		}
		return result;
	}

	/// <summary>A cube of the game as it is, but in 4 bytes a texel: with 2048 texels a side that saves 100 MB.</summary>
	static LightTexture Sky( DdsFile dds )
	{
		int size = dds.MipWidth( 0 ), at = 0;
		var data = new byte[Enumerable.Range( 0, dds.MipCount ).Sum( m => dds.MipWidth( m ) * dds.MipWidth( m ) * 6 * 4 )];
		// Smallest first, as the engine wants its textures.
		for ( int mip = dds.MipCount - 1; mip >= 0; mip-- )
		{
			int n = dds.MipWidth( mip );
			for ( int face = 0; face < 6; face++, at += n * n * 4 )
			{
				var pixels = TextureDecoder.DecodeFloat( dds.Format, dds.Subresource( face, mip ), n, n );
				for ( int i = 0; i < n * n; i++ ) WriteSmall( data, at + i * 4, new( pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2] ) );
			}
		}
		return new( size, size, 0, dds.MipCount, ImageFormat.R11G11B10F, data );
	}

	/// <summary>A cube of the game turned to the engine's axes, at most 256 texels wide.</summary>
	static LightTexture Cube( DdsFile dds )
	{
		int first = 0;
		while ( dds.MipWidth( first ) > 256 && first < dds.MipCount - 1 ) first++;
		int size = dds.MipWidth( first ), mips = dds.MipCount - first;
		var data = new List<byte[]>();
		// Smallest first, as the engine wants its textures.
		for ( int mip = dds.MipCount - 1; mip >= first; mip-- )
		{
			int n = dds.MipWidth( mip );
			var faces = new float[6][];
			for ( int f = 0; f < 6; f++ ) faces[f] = TextureDecoder.DecodeFloat( dds.Format, dds.Subresource( f, mip ), n, n );
			var level = new byte[n * n * 6 * 8];
			for ( int f = 0; f < 6; f++ )
				for ( int v = 0; v < n; v++ )
					for ( int u = 0; u < n; u++ )
					{
						int U = n - 1 - u, V = n - 1 - v;
						var (face, x, y) = f switch { 0 => (5, v, u), 1 => (4, V, U), 2 => (0, u, V), 3 => (1, U, v), 4 => (2, V, U), _ => (3, V, U) };
						int from = (y * n + x) * 4;
						Write( level, ((f * n + v) * n + u) * 8, new( faces[face][from], faces[face][from + 1], faces[face][from + 2] ) );
					}
			data.Add( level );
		}
		var all = new byte[data.Sum( d => d.Length )];
		int at = 0;
		foreach ( var level in data ) { level.CopyTo( all, at ); at += level.Length; }
		return new( size, size, 0, mips, ImageFormat.RGBA16161616F, all );
	}
}
