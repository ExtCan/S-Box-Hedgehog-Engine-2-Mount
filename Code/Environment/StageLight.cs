using System;
using System.Threading;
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
	readonly StageFields fields;
	readonly List<ReflectionProbe> probes = new();
	readonly List<EnvironmentVolume> areas = new();
	readonly List<StageLook> looks = new();
	readonly List<StageSun> suns = new();
	readonly string sky, haze, table0, table1;

	/// <summary>The hours of a stage whose sky is calculated, or null; and its light fields and probes that change with them.</summary>
	readonly StageHours hours;
	readonly HashSet<string> skyLit = new();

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

		Settings = SettingsOf( stage );
		hours = StageHours.Read( Settings, stage.Row );
		if ( hours is not null )
		{
			var start = new StageMoment( hours, hours.Start );
			looks.AddRange( start.Looks );
			suns.Add( start.Sun( hours.ToSun( hours.Start ) ) );
		}
		// The game's list has 16 entries; the areas of the shipped stages only use the first eight.
		else if ( Settings is not null )
			foreach ( var item in Settings.GetArray( "items" ).OfType<RflObject>() ) looks.Add( StageLook.Read( item ) );
		foreach ( var entry in stage.OfExtension( "fxcol" ) ) areas.AddRange( stage.Read( entry, d => EnvironmentVolumeFile.Read( d ).Shapes ) ?? [] );
		fields = new( stage );
		foreach ( var entry in stage.OfExtension( "probe" ) )
			probes.AddRange( (stage.Read( entry, d => ReflectionProbeFile.Read( d ).Probes ) ?? []).Where( p => stage.Find( p.TextureName, "dds" ) is not null ) );
		if ( hours is not null )
		{
			// What comes with finished colours was made for one light and keeps it.
			skyLit.UnionWith( probes.Where( p => p.IsUnlit ).Select( p => p.TextureName ) );
			skyLit.UnionWith( fields.All.Select( n => n.Name ).Where( n => !fields.Colored.Contains( n ) ) );
		}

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
		foreach ( var node in fields.All ) Textures.AddRange( [Made( $"field_{node.Name}" ), Made( OpenName( node ) ), Made( StillName( node ) )] );
		foreach ( var probe in probes ) Textures.Add( Made( $"cube_{probe.TextureName}" ) );
	}

	/// <summary>A texture of the game as it is.</summary>
	string Raw( string name ) => stage.Find( name, "dds" ) is { } entry ? stage.Host.Asset( MountPaths.Of( entry, ".vtex" ) ) : null;

	/// <summary>A texture made for this stage by <see cref="StageLightLoader"/>.</summary>
	string Made( string name ) => stage.Host.Asset( $"{StageLightLoader.PathOf( stage.Row )}.vtex/{name}.vtex" );

	/// <summary>The settings of a stage's light and picture, or null.</summary>
	internal static RflObject SettingsOf( StageBuild stage ) =>
		stage.Find( stage.Row.Name, "rfl" ) is { } file ? stage.Read( file, _ => RflFile.Read( file, stage.Host.Templates ) )?.Root : null;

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
		var volumes = PlaceField( root );
		environment.LightField = volumes.Where( v => !FollowsSky( v.GameObject.Name ) ).ToArray();
		environment.SkyField = volumes.Where( v => FollowsSky( v.GameObject.Name ) ).ToArray();
		environment.Enabled = looks.Count > 0;
		PlaceLamps( root );
		var reflections = PlaceProbes( root );
		environment.SkyProbes = reflections.Where( r => skyLit.Contains( r.GameObject.Name ) ).ToArray();
		StageDay day = null;
		if ( hours is not null )
		{
			day = root.AddComponent<StageDay>();
			(day.Game, day.Stage, day.Hour, day.SecondsPerHour) = (stage.Host.Ident, stage.Row.Name, hours.Start, hours.SecondsPerHour);
			(day.Environment, day.Reflection) = (environment, reflections[0]);
		}

		// Wherever a camera is, the stage's air and exposure apply.
		var picture = new GameObject( root, true, "Picture" );
		var volume = picture.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new() { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 1000;
		var curve = picture.AddComponent<Tonemapping>();
		curve.AutoExposureEnabled = false;
		var effect = picture.AddComponent<StagePicture>();
		effect.Environment = environment;
		effect.Day = day;
		effect.Curve = curve;
		effect.Sky = stage.LoadedTexture( sky );
		effect.Haze = stage.LoadedTexture( haze );
		effect.ColorTable0 = stage.LoadedTexture( table0 );
		effect.ColorTable1 = stage.LoadedTexture( table1 );
	}

	bool FollowsSky( string field ) => hours is not null && (field == "Sky" || skyLit.Contains( field ));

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

	string OpenName( LightFieldNode n ) => $"open_{fields.Padded( n.ProbeCounts[2] )}x{fields.Padded( n.ProbeCounts[0] )}x{fields.Padded( n.ProbeCounts[1] )}";
	string StillName( LightFieldNode n ) => $"still_{fields.Padded( n.ProbeCounts[2] )}x{fields.Padded( n.ProbeCounts[0] )}x{fields.Padded( n.ProbeCounts[1] )}";

	/// <summary>
	/// The game's baked ambient light, as the engine's own kind of light field. The engine tries the volume with the smallest
	/// bounds first, bounds not counting the object's scale; so the scale carries the size, and the bounds only the order.
	/// </summary>
	IndirectLightVolume[] PlaceField( GameObject root )
	{
		var result = new List<IndirectLightVolume>();
		var section = new GameObject( root, true, "Ambient light" );
		int rank = 0;
		foreach ( var node in fields.All.OrderBy( n => n.Scale.X * n.Scale.Y * n.Scale.Z ) )
		{
			var counts = new Vector3( node.ProbeCounts[2], node.ProbeCounts[0], node.ProbeCounts[1] );
			var probes = new Vector3( fields.Padded( node.ProbeCounts[2] ), fields.Padded( node.ProbeCounts[0] ), fields.Padded( node.ProbeCounts[1] ) );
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

	List<EnvmapProbe> PlaceProbes( GameObject root )
	{
		var result = new List<EnvmapProbe>();
		var section = new GameObject( root, true, "Reflections" );
		var far = SkyCubeName( stage ) is { } sky ? stage.LoadedTexture( Made( $"cube_{sky}" ) ) : null;
		// A calculated sky gets its picture from StageDay.
		if ( far is not null || hours is not null ) Add( "Sky", Transform.Zero, new Vector3( 300000 * He2Space.Scale ), far, 0, 0, false );
		foreach ( var probe in probes )
		{
			if ( stage.LoadedTexture( Made( $"cube_{probe.TextureName}" ) ) is not { } texture ) continue;
			var m = probe.RotationScale;
			var place = System.Numerics.Matrix4x4.Decompose( m, out var scale, out var turn, out _ )
				? He2Space.Transform( probe.BoxPosition, turn ) : new Transform( He2Space.Position( probe.BoxPosition ) );
			// The matrix holds half sizes. The smaller a probe's box, the closer it describes what is in it.
			Add( probe.TextureName, place, He2Space.ScaleFactors( scale ) * 2 * He2Space.Scale, texture, 1000 - (int)Math.Clamp( MathF.Pow( scale.X * scale.Y * scale.Z, 1 / 3f ), 0, 900 ), 1 - probe.TransitionFade, probe.Parallax != 0 );
		}
		return result;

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
			result.Add( env );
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
	Task<BakedLight> baked;

	/// <summary>What the children are made from, read once for all of them. A read that was broken off is begun anew.</summary>
	Task<BakedLight> Baked
	{
		get
		{
			lock ( sync )
			{
				if ( baked is null or { IsFaulted: true } or { IsCanceled: true } )
					baked = GameTask.RunInThreadAsync( () => BakedLight.Read( StageBuild.Open( Host, row, levels ) ) );
				return baked;
			}
		}
	}

	protected override async Task<object> LoadAsync()
	{
		await GameTask.MainThread();
		return Texture.Create( 1, 1 ).WithName( Host.TextureName( PathOf( row ) ) ).WithAnonymous( true ).WithData( new byte[] { 0, 0, 0, 255 } ).Finish();
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		return name.EndsWith( ".vtex" ) && !name.Contains( '/' ) ? new Child( this, name[..^5] ) : null;
	}

	sealed class Child( StageLightLoader stage, string name ) : ResourceLoader<He2Mount>
	{
		/// <summary>Each of them uses all processors, so many at the same time only make each other slow.</summary>
		static readonly SemaphoreSlim turns = new( 2 );

		protected override async Task<object> LoadAsync()
		{
			// Those that hold no light need nothing of the stage.
			var baked = name.StartsWith( "open_" ) || name.StartsWith( "still_" ) ? null : await stage.Baked;
			var made = await GameTask.RunInThreadAsync( async () =>
			{
				await turns.WaitAsync();
				try { return await LightTextures.Make( baked, name ); }
				finally { turns.Release(); }
			} );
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

/// <summary>The light fields of a stage that have a texture, and how many of their probes the engine gets.</summary>
sealed class StageFields
{
	/// <summary>
	/// The most probes for one stage, at 390 bytes each. The largest stage of Shadow Generations has 820,000; an island of Sonic
	/// Frontiers has up to seven million, which would take 2.5 GB.
	/// </summary>
	const int Most = 900_000;

	public List<LightFieldNode> All { get; } = new();

	/// <summary>The ones whose texture holds light. The others say how much of the sky one sees.</summary>
	public HashSet<string> Colored { get; } = new();

	/// <summary>The share of the probes along each side that is left when all together are too many.</summary>
	float share = 1;

	public StageFields( StageBuild stage )
	{
		foreach ( var node in Nodes( stage ) ) Add( stage, node );
		Share();
	}

	StageFields() { }

	/// <summary>The same, in steps: an island has some two hundred textures to look at.</summary>
	public static async Task<StageFields> Read( StageBuild stage )
	{
		var fields = new StageFields();
		int looked = 0;
		foreach ( var node in Nodes( stage ).ToList() )
		{
			fields.Add( stage, node );
			if ( ++looked % 8 == 0 ) await GameTask.Yield();
		}
		fields.Share();
		return fields;
	}

	static IEnumerable<LightFieldNode> Nodes( StageBuild stage ) =>
		stage.OfExtension( "lf" ).SelectMany( e => stage.Read( e, d => LightField.Read( d ).Nodes ) ?? [] );

	void Add( StageBuild stage, LightFieldNode node )
	{
		if ( stage.Find( node.Name, "dds" ) is not { } entry || stage.Read( entry, _ => LightTextures.Open( stage, entry ) ) is not { } dds ) return;
		if ( dds.Format.IsFloat() ) Colored.Add( node.Name );
		// Nine blocks of probes. Some files of Sonic Frontiers have numbers from before their texture was made anew.
		int[] counts = dds.Width % 9 == 0 ? [dds.Width / 9, dds.Height, dds.Depth] : node.ProbeCounts;
		All.Add( new() { Name = node.Name, ProbeCounts = counts, Position = node.Position, Rotation = node.Rotation, Scale = node.Scale } );
	}

	void Share()
	{
		while ( All.Sum( n => (long)Padded( n.ProbeCounts[0] ) * Padded( n.ProbeCounts[1] ) * Padded( n.ProbeCounts[2] ) ) > Most ) share *= 0.95f;
	}

	/// <summary>
	/// Probes along a side of a field as the engine gets it: one more on either end than the game has, at least the 4 the
	/// engine insists on, and no more than the 128 it takes.
	/// </summary>
	public int Padded( int count ) => Math.Clamp( (int)MathF.Round( (count + 2) * share ), 4, 128 );
}

/// <summary>
/// The light of a stage's cubes on surfaces. Worked out once for all its light fields, on worker threads. An island's takes
/// seconds, so it is done in steps, and whoever waits for a worker meanwhile gets a turn between two of them.
/// </summary>
sealed class BakedLight( StageBuild stage )
{
	/// <summary>How many things are worked out at the same time before others get a turn.</summary>
	internal const int Together = 4;

	public StageBuild Stage => stage;
	public StageFields Fields { get; private set; }

	/// <summary>The light at the hour one arrives if the sky is calculated, else null.</summary>
	public StageMoment Start { get; private set; }

	/// <summary>The light of the sky on surfaces.</summary>
	public Vector3[] Sky { get; private set; }

	List<(System.Numerics.Matrix4x4 Into, bool Ball, float Border, Vector3[] Light)> probes;

	public static async Task<BakedLight> Read( StageBuild stage )
	{
		var light = new BakedLight( stage );
		light.Fields = await StageFields.Read( stage );
		if ( StageHours.Read( StageLight.SettingsOf( stage ), stage.Row ) is { } hours ) light.Start = new( hours, hours.Start );
		await GameTask.Yield();
		light.Sky = light.Start?.OnSurfaces() ?? LightTextures.Ambient( StageLight.SkyCubeName( stage ) is { } name ? LightTextures.Open( stage, stage.Find( name, "dds" ) ) : null );
		await GameTask.Yield();
		// Only fields that say how much of the sky a place sees take the rest of their light from the cubes around it.
		if ( light.Fields.All.Any( n => !light.Fields.Colored.Contains( n.Name ) ) ) light.probes = await light.Probes();
		return light;
	}

	/// <summary>Light of the reflection probes around a place (in the game's axes), the smallest first until they cover it.</summary>
	public void Near( System.Numerics.Vector3 at, Vector3[] result )
	{
		for ( int d = 0; d < result.Length; d++ ) result[d] = Vector3.Zero;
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
	}

	async Task<List<(System.Numerics.Matrix4x4, bool, float, Vector3[])>> Probes()
	{
		var all = stage.OfExtension( "probe" ).SelectMany( e => stage.Read( e, d => ReflectionProbeFile.Read( d ).Probes ) ?? [] )
			.Where( p => stage.Find( p.TextureName, "dds" ) is not null )
			.OrderBy( p => MathF.Abs( p.RotationScale.GetDeterminant() ) ).ToList();
		var result = new (System.Numerics.Matrix4x4, bool, float, Vector3[])[all.Count];
		var light = Start;
		for ( int first = 0; first < all.Count; first += Together )
		{
			Sandbox.Utility.Parallel.For( first, Math.Min( first + Together, all.Count ), Light );
			await GameTask.Yield();
		}
		return result.ToList();

		void Light( int i )
		{
			var m = all[i].RotationScale;
			m.Translation = all[i].BoxPosition;
			System.Numerics.Matrix4x4.Invert( m, out var into );
			var dds = LightTextures.Open( stage, stage.Find( all[i].TextureName, "dds" ) );
			result[i] = (into, all[i].Shape == ReflectionProbeShape.Sphere, all[i].TransitionFade, light is null || !all[i].IsUnlit ? LightTextures.Ambient( dds )
				: LightTextures.Ambient( LightTextures.Rays( LightTextures.Halved( LightTextures.Halved( LightTextures.Lit( dds, light ) ) ) ) ));
		}
	}
}

/// <summary>Turns the game's baked light into the engine's layout.</summary>
static class LightTextures
{
	/// <summary>Texels along a side of a light field probe's square of directions, as the engine's shader has it.</summary>
	const int Octa = 8, OctaDistance = 16;

	/// <summary>
	/// Makes one of the textures a stage's light needs, by the name <see cref="StageLightLoader"/> gives it. Runs on a worker; the
	/// large ones give way in between, so that nobody waits a second for a turn.
	/// </summary>
	public static async Task<LightTexture> Make( BakedLight baked, string name )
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
		var stage = baked.Stage;
		if ( name.StartsWith( "cube_" ) )
		{
			if ( stage.Find( name[5..], "dds" ) is not { } cube ) return null;
			var dds = Open( stage, cube );
			return dds.ArraySize > 1 && baked.Start is { } light ? Turned( Blurred( Lit( dds, light ) ) ) : Cube( dds );
		}
		if ( name.StartsWith( "sky_skycube" ) ) return stage.Find( name[4..], "dds" ) is { } dome ? await Sky( Open( stage, dome ) ) : null;
		if ( name == "sky_ambient" )
		{
			var sky = baked.Sky;
			return await Field( 4, 4, 4, ( x, y, z, light ) => sky.CopyTo( light, 0 ) );
		}
		if ( !name.StartsWith( "field_" ) ) return null;
		return baked.Fields.All.Find( n => n.Name == name[6..] ) is { } node ? await Field( baked, node, Open( stage, stage.Find( node.Name, "dds" ) ) ) : null;
	}

	internal static DdsFile Open( StageBuild stage, PacEntry entry ) => TextureResolver.For( stage.Host.Files ).Resolve( entry ).Dds;

	/// <summary>
	/// The game's light field: nine blocks of probes side by side, the first six used. In colour they are six broad lobes of
	/// light along the axes; with one channel they say how much sky each direction sees, and where it sees none the light of
	/// the reflection probes there comes in.
	/// </summary>
	static async Task<LightTexture> Field( BakedLight baked, LightFieldNode node, DdsFile dds )
	{
		int nx = node.ProbeCounts[0], ny = node.ProbeCounts[1], nz = node.ProbeCounts[2];
		if ( dds.Width < nx * 6 || dds.Height < ny || dds.Depth < nz ) return null;
		// One channel stays as it is: as colours the largest field of an island would take 200 MB.
		bool colored = dds.Format.IsFloat(), bare = dds.Format == DdsFormat.R8_UNORM;
		var (slices, bytes) = (new float[nz][], new byte[nz][]);
		for ( int z = 0; z < nz; z++ )
			if ( bare ) bytes[z] = dds.Subresource( 0, 0, z ).ToArray();
			else slices[z] = TextureDecoder.DecodeFloat( dds.Format, dds.Subresource( 0, 0, z ), dds.Width, dds.Height );
		Vector3 Block( int block, int x, int y, int z )
		{
			int at = (y * dds.Width) + block * nx + x;
			return bare ? new( bytes[z][at] / 255f, 0, 0 ) : new( slices[z][at * 4], slices[z][at * 4 + 1], slices[z][at * 4 + 2] );
		}
		var (sky, fields) = (colored ? null : baked.Sky, baked.Fields);
		var turn = He2Space.EulerQuaternion( node.Rotation, EulerOrder.XYZ );
		var weights = new float[Octa * Octa][];
		for ( int d = 0; d < weights.Length; d++ ) weights[d] = colored ? Lobes( GameNormal( d ) ) : Visibility( GameNormal( d ) );

		// The engine's x, y, z are the game's z, x, y. One more probe on every side repeats the edge; a side too long for
		// that is resampled, as PlaceField spaces it.
		int Clamp( int i, int n )
		{
			int count = fields.Padded( n );
			return n + 2 <= count ? Math.Clamp( i - 1, 0, n - 1 ) : (i * (n - 1) + (count - 1) / 2) / (count - 1);
		}
		return await Field( fields.Padded( nz ), fields.Padded( nx ), fields.Padded( ny ), ( x, y, z, light ) =>
		{
			(x, y, z) = (Clamp( y, nx ), Clamp( z, ny ), Clamp( x, nz ));
			if ( !colored )
			{
				var place = new System.Numerics.Vector3( (x + 0.5f) / nx - 0.5f, (y + 0.5f) / ny - 0.5f, (z + 0.5f) / nz - 0.5f ) * node.Scale;
				baked.Near( node.Position + System.Numerics.Vector3.Transform( place, turn ), light );
			}
			for ( int d = 0; d < light.Length; d++ )
			{
				var sum = Vector3.Zero;
				for ( int block = 0; block < 6; block++ ) sum += Block( block, x, y, z ) * weights[d][block];
				light[d] = colored ? sum : sky[d] * sum.x + light[d] * MathF.Max( 0, 1 - sum.x );
			}
		} );
	}

	internal static void InParallel( int count, Action<int> body ) => Sandbox.Utility.Parallel.For( 0, count, body );

	/// <summary>Fills an engine light field; <paramref name="fill"/> writes the colours of one probe (irradiance / pi) for all directions.</summary>
	static async Task<LightTexture> Field( int nx, int ny, int nz, Action<int, int, int, Vector3[]> fill )
	{
		int width = nx * Octa, height = ny * Octa;
		var data = new byte[width * height * nz * 4];
		for ( int first = 0; first < nz; first += BakedLight.Together )
		{
			Sandbox.Utility.Parallel.For( first, Math.Min( first + BakedLight.Together, nz ), Layer );
			await GameTask.Yield();
		}
		return new( width, height, nz, 1, ImageFormat.R11G11B10F, data );

		void Layer( int z )
		{
			var light = new Vector3[Octa * Octa];
			for ( int y = 0; y < ny; y++ )
				for ( int x = 0; x < nx; x++ )
				{
					fill( x, y, z, light );
					for ( int d = 0; d < Octa * Octa; d++ )
						WriteSmall( data, ((z * height + y * Octa + d / Octa) * width + x * Octa + d % Octa) * 4, light[d] );
				}
		}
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
		if ( dds is null ) return new Vector3[Octa * Octa];
		int mip = 0;
		while ( mip < dds.MipCount - 1 && dds.MipWidth( mip ) > 16 ) mip++;
		return Ambient( Rays( Faces( dds, mip ) ) );
	}

	internal static Vector3[] Ambient( List<(Vector3 Direction, Vector3 Light, float Angle)> rays ) =>
		Enumerable.Range( 0, Octa * Octa ).Select( d => On( rays, GameNormal( d ) ) ).ToArray();

	/// <summary>The light all rays together bring to a surface: irradiance / pi.</summary>
	internal static Vector3 On( List<(Vector3 Direction, Vector3 Light, float Angle)> rays, Vector3 normal )
	{
		var sum = Vector3.Zero;
		foreach ( var (direction, light, angle) in rays ) sum += light * (MathF.Max( 0, Vector3.Dot( normal, direction ) ) * angle / MathF.PI);
		return sum;
	}

	/// <summary>What a cube shows, texel by texel: the direction, the light, and how much of the view it takes (steradians).</summary>
	internal static List<(Vector3 Direction, Vector3 Light, float Angle)> Rays( float[][] faces )
	{
		int size = SizeOf( faces );
		var rays = new List<(Vector3, Vector3, float)>();
		for ( int face = 0; face < 6; face++ )
			for ( int i = 0; i < size * size; i++ )
			{
				var q = Shown( face, i, size );
				float length = q.Length;
				rays.Add( (q / length, new( faces[face][i * 4], faces[face][i * 4 + 1], faces[face][i * 4 + 2] ), 4f / (size * size) / (length * length * length)) );
			}
		return rays;
	}

	static float[][] Faces( DdsFile dds, int mip ) =>
		Enumerable.Range( 0, 6 ).Select( f => TextureDecoder.DecodeFloat( dds.Format, dds.Subresource( f, mip ), dds.MipWidth( mip ), dds.MipWidth( mip ) ) ).ToArray();

	static int SizeOf( float[][] faces ) => (int)MathF.Sqrt( faces[0].Length / 4 );

	/// <summary>The direction, in the game's axes, that a texel of a cube shows. Its longest part is 1.</summary>
	static Vector3 Shown( int face, int texel, int size )
	{
		float u = (texel % size + 0.5f) / size * 2 - 1, v = (texel / size + 0.5f) / size * 2 - 1;
		// The game looks cubes up with z turned round.
		return face switch { 0 => new( 1, -v, u ), 1 => new( -1, -v, -u ), 2 => new( u, 1, -v ), 3 => new( u, -1, v ), 4 => new( u, -v, -1 ), _ => new( -u, -v, 1 ) };
	}

	/// <summary>The texel of a cube that shows a direction in the game's axes.</summary>
	static (int Face, int Texel) Where( Vector3 d, int size )
	{
		float x = MathF.Abs( d.x ), y = MathF.Abs( d.y ), z = MathF.Abs( d.z );
		var (face, u, v, far) = x >= y && x >= z ? (d.x > 0 ? (0, d.z, -d.y, x) : (1, -d.z, -d.y, x))
			: y >= z ? (d.y > 0 ? (2, d.x, -d.z, y) : (3, d.x, d.z, y))
			: d.z < 0 ? (4, d.x, -d.y, z) : (5, -d.x, -d.y, z);
		int At( float t ) => Math.Clamp( (int)((t / far + 1) / 2 * size), 0, size - 1 );
		return (face, At( v ) * size + At( u ));
	}

	/// <summary>The light a cube shows in a direction in the game's axes.</summary>
	internal static Vector3 At( float[][] faces, Vector3 direction )
	{
		var (face, i) = Where( direction, SizeOf( faces ) );
		return new( faces[face][i * 4], faces[face][i * 4 + 1], faces[face][i * 4 + 2] );
	}

	/// <summary>Does something for each texel of a cube: its face, its number there, and the direction it shows in the game's axes.</summary>
	static void Each( int size, Action<int, int, Vector3> act ) => InParallel( 6 * size, row =>
	{
		for ( int i = row % size * size, end = i + size; i < end; i++ ) act( row / size, i, Shown( row / size, i, size ).Normal );
	} );

	/// <summary>A cube in the game's axes with the light from every direction.</summary>
	internal static float[][] Paint( int size, Func<Vector3, Vector3> light )
	{
		var faces = Enumerable.Range( 0, 6 ).Select( _ => new float[size * size * 4] ).ToArray();
		Each( size, ( face, i, way ) => Put( faces[face], i, light( way ) ) );
		return faces;
	}

	static void Put( float[] pixels, int texel, Vector3 c ) =>
		(pixels[texel * 4], pixels[texel * 4 + 1], pixels[texel * 4 + 2], pixels[texel * 4 + 3]) = (c.x, c.y, c.z, 1);

	/// <summary>The same as a texture to look at.</summary>
	internal static LightTexture Picture( int size, Func<Vector3, Vector3> light )
	{
		var data = new byte[size * size * 6 * 4];
		Each( size, ( face, i, way ) => WriteSmall( data, (face * size * size + i) * 4, light( way ) ) );
		return new( size, size, 0, 1, ImageFormat.R11G11B10F, data );
	}

	/// <summary>A cube with half as many texels along a side.</summary>
	internal static float[][] Halved( float[][] faces )
	{
		int size = SizeOf( faces ), half = size / 2;
		return faces.Select( from =>
		{
			var to = new float[half * half * 4];
			for ( int i = 0; i < to.Length; i++ )
			{
				int at = (i / 4 / half * 2 * size + i / 4 % half * 2) * 4 + i % 4;
				to[i] = (from[at] + from[at + 4] + from[at + size * 4] + from[at + size * 4 + 4]) / 4;
			}
			return to;
		} ).ToArray();
	}

	/// <summary>
	/// A cube with all its smaller sizes, the smallest first, for things from rough to smooth. The game's finished cubes have them;
	/// the ones worked out here don't.
	/// </summary>
	internal static List<float[][]> Blurred( float[][] faces )
	{
		var result = new List<float[][]> { faces };
		int count = (int)MathF.Log2( SizeOf( faces ) ) + 1;
		List<(Vector3 Direction, Vector3 Light, float Angle)> rays = null;
		for ( int mip = 1; mip < count; mip++ )
		{
			int size = SizeOf( faces ) >> mip;
			// Down to here a texel is wider than what the things it is for blur.
			if ( size >= 8 ) { result.Insert( 0, Halved( result[0] ) ); continue; }
			rays ??= Rays( result[0] );
			// The engine picks a size by the root of the roughness, and a rough surface spreads light by its fourth power (GGX).
			float spread = MathF.Pow( mip / (count - 1f), 8 );
			result.Insert( 0, Paint( size, way =>
			{
				var (sum, weight) = (Vector3.Zero, 0f);
				foreach ( var (direction, light, angle) in rays )
				{
					float facing = Vector3.Dot( way, direction );
					if ( facing <= 0 ) continue;
					float lobe = (1 + facing) / 2 * (spread - 1) + 1, share = facing * angle / (lobe * lobe);
					sum += light * share;
					weight += share;
				}
				return sum / weight;
			} ) );
		}
		return result;
	}

	/// <summary>
	/// What an unlit reflection probe shows in a light. It has a cube with colours, whose fourth number is 0 where one sees the
	/// sky, one with the way surfaces face, one with their distance in millimetres, and some have one with what glows. This is how
	/// the game lights them; but what is in the way of the sun it knows from its shadows, and here it is looked up in the
	/// distances.
	/// </summary>
	internal static float[][] Lit( DdsFile dds, StageMoment light )
	{
		int size = dds.Width;
		byte[][] Cube( int number ) => Enumerable.Range( number * 6, 6 ).Select( f => dds.Subresource( f, 0 ).ToArray() ).ToArray();
		var (colors, normals, distances, glow) = (Cube( 0 ), Cube( 1 ), Cube( 2 ), dds.ArraySize > 3 ? Cube( 3 ) : null);
		var (toSun, sun) = light.Falling;
		// The game takes the brightness of the sun here, not its colour.
		float bright = Vector3.Dot( sun, new Vector3( 0.2125f, 0.7154f, 0.0721f ) );
		var result = Enumerable.Range( 0, 6 ).Select( _ => new float[size * size * 4] ).ToArray();
		Each( size, ( face, i, way ) =>
		{
			var color = Vector3.Zero;
			if ( colors[face][i * 4 + 3] == 0 ) color = light.Lights( way );
			else
			{
				float x = normals[face][i * 4] / 127.5f - 1, z = normals[face][i * 4 + 1] / 127.5f - 1, y = 1 - MathF.Abs( x ) - MathF.Abs( z );
				if ( y < 0 ) (x, z) = ((1 - MathF.Abs( z )) * (x >= 0 ? 1 : -1), (1 - MathF.Abs( x )) * (z >= 0 ? 1 : -1));
				var normal = new Vector3( x, y, z ).Normal;
				float direct = Vector3.Dot( normal, toSun );
				if ( normal.y >= 0 ) color = light.OnSurface( normal );
				if ( direct > 0 && !IsShaded( way * Distance( face, i ) ) ) color += bright * direct;
				color *= Color( colors, face, i );
			}
			if ( glow is not null ) color += Color( glow, face, i ) * MathF.Exp( glow[face][i * 4 + 3] / 255f * 16 - 4 );
			Put( result[face], i, color );
		} );
		return result;

		static Vector3 Color( byte[][] cube, int face, int i ) => new Vector3( cube[face][i * 4], cube[face][i * 4 + 1], cube[face][i * 4 + 2] ) / 255;

		float Distance( int face, int i )
		{
			var d = distances[face];
			return (uint)(d[i * 4] << 24 | d[i * 4 + 1] << 16 | d[i * 4 + 2] << 8 | d[i * 4 + 3]) / 1000f;
		}

		// Whether something the probe sees stands between a place and the sun.
		bool IsShaded( Vector3 from )
		{
			float step = from.Length * 0.03f, gone = 0;
			for ( int i = 0; i < 14; i++, step *= 1.4f )
			{
				gone += step;
				var at = from + toSun * gone;
				float length = at.Length;
				var (face, texel) = Where( at, size );
				float behind = length - Distance( face, texel );
				// Nobody knows how thick things are; as thick as a step is long, so that none is stepped over.
				if ( behind > length * 0.02f && behind < step * 2 ) return true;
			}
			return false;
		}
	}

	/// <summary>A cube of the game as it is, but in 4 bytes a texel: with 2048 texels a side that saves 100 MB.</summary>
	static async Task<LightTexture> Sky( DdsFile dds )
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
				// A face of the largest size alone is four million texels.
				await GameTask.Yield();
			}
		}
		return new( size, size, 0, dds.MipCount, ImageFormat.R11G11B10F, data );
	}

	/// <summary>A cube of the game turned to the engine's axes, at most 256 texels wide.</summary>
	static LightTexture Cube( DdsFile dds )
	{
		int first = 0;
		while ( dds.MipWidth( first ) > 256 && first < dds.MipCount - 1 ) first++;
		return Turned( Enumerable.Range( first, dds.MipCount - first ).Reverse().Select( mip => Faces( dds, mip ) ) );
	}

	/// <summary>A cube in the game's axes turned to the engine's, its sizes from the smallest on as the engine wants them.</summary>
	internal static LightTexture Turned( IEnumerable<float[][]> sizes )
	{
		var data = new List<byte[]>();
		int size = 0;
		foreach ( var faces in sizes )
		{
			int n = size = SizeOf( faces );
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
		return new( size, size, 0, data.Count, ImageFormat.RGBA16161616F, all );
	}
}
