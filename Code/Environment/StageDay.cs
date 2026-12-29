using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

/// <summary>
/// The clock of a stage whose sky is calculated instead of being a picture, as in Sonic Frontiers. It has the sky, the sun and
/// the looks worked out for the hour, and where time passes again for every minute of the stage's day.
/// </summary>
[Title( "Stage Day" ), Category( "Hedgehog Engine 2" ), Icon( "schedule" )]
public sealed class StageDay : Component, Component.ExecuteInEditor
{
	/// <summary>The mount's ident, and the code of the stage whose settings count.</summary>
	[Property] public string Game { get; set; }
	[Property] public string Stage { get; set; }

	/// <summary>The time of the day.</summary>
	[Property, Range( 0, 24 )] public float Hour { get; set; }

	/// <summary>How long an hour takes while one plays; 0 stops the clock.</summary>
	[Property] public float SecondsPerHour { get; set; }

	[Property] public StageEnvironment Environment { get; set; }

	/// <summary>What shines on things that no other reflection is for.</summary>
	[Property] public EnvmapProbe Reflection { get; set; }

	/// <summary>The picture of the sky, laid out as the game keeps its cubes.</summary>
	public Texture Sky { get; private set; }

	/// <summary>The direction to the sun, also at night; half its width as an angle; and how bright its disc is.</summary>
	public Vector3 ToSun { get; private set; } = Vector3.Up;
	public float SunSize { get; private set; }
	public Vector3 SunDisc { get; private set; }

	StageHours hours;
	StageMoment shown;
	/// <summary>The light of the sky when the light fields and probes were worked out.</summary>
	Vector3 baked;
	bool busy, failed;

	/// <summary>The pictures made here. The older ones may still be in a frame that is being drawn, so they go a little later.</summary>
	readonly Queue<Texture> made = new();

	protected override async Task OnLoad( LoadingContext context )
	{
		// A server without a screen has no use for it.
		if ( Application.IsHeadless ) return;
		context.Title = "Working out the sky";
		StageSteps.Begin( Stage, "working out the sky" );
		await Show();
	}

	protected override void OnUpdate()
	{
		if ( shown is null ) return;
		if ( Sandbox.Game.IsPlaying && SecondsPerHour > 0 ) Hour = (Hour + Time.Delta / SecondsPerHour) % 24;
		if ( !busy && !failed && MathF.Abs( shown.Hour - Hour ) >= 1 / 60f ) _ = Show();
		TurnSun();
	}

	/// <summary>Works out everything for the hour on a worker, then shows it.</summary>
	async Task Show()
	{
		busy = true;
		try
		{
			var (host, code, hour, day) = (He2Mount.Find( Game ), Stage, Hour, hours);
			var (moment, sky, reflection, first) = await GameTask.RunInThreadAsync( () =>
			{
				day ??= Open( host, code );
				if ( day is null ) return default;
				var now = new StageMoment( day, hour );
				return (now, now.Picture(), now.Reflection(), hours is null ? new StageMoment( day, day.Start ).Ambient : baked);
			} );
			await GameTask.MainThread();
			if ( moment is null || !this.IsValid() ) return;
			(hours, shown, baked, SunSize) = (day, moment, first, day.SunSize);
			// Only what is under the open sky follows it; the looks of caves stay as they are.
			moment.Looks[0].Daylight = moment.Ambient / Vector3.Max( baked, 1e-6f );
			if ( Environment.IsValid() ) Environment.Looks = moment.Looks;
			Sky = sky.Create( "Stage sky" );
			made.Enqueue( Sky );
			if ( Reflection.IsValid() )
			{
				Reflection.Texture = reflection.Create( "Stage sky reflection" );
				made.Enqueue( Reflection.Texture );
			}
			while ( made.Count > 6 ) made.Dequeue().Dispose();
			TurnSun();
		}
		catch ( Exception e )
		{
			failed = true;
			Log.Warning( $"{Stage}: the sky can't be worked out: {e}" );
		}
		finally { busy = false; }
	}

	/// <summary>Moves the sun, or the moon at night.</summary>
	void TurnSun()
	{
		var to = hours.ToSun( Hour );
		(ToSun, SunDisc) = (He2Space.Direction( to ), shown.Disc( to ));
		if ( Environment.IsValid() ) Environment.Suns = [shown.Sun( to )];
	}

	protected override void OnDestroy()
	{
		foreach ( var texture in made ) texture.Dispose();
		made.Clear();
		Sky = null;
	}

	static StageHours Open( He2Mount host, string code )
	{
		if ( host is null || StageTable.Load( host.Library )?.Find( code ) is not { } row || MasterLevel.Load( host.Library ) is not { } levels ) return null;
		return StageHours.Read( StageLight.SettingsOf( StageBuild.Open( host, row, levels ) ), row );
	}
}

/// <summary>What the light of a stage with a calculated sky is like at one hour. Any thread. Directions are in the game's axes.</summary>
sealed class StageMoment
{
	public float Hour { get; }

	/// <summary>The looks of the stage at that hour.</summary>
	public List<StageLook> Looks { get; } = new();

	/// <summary>The light of the sky on surfaces, the mean of all ways they can face (irradiance / pi).</summary>
	public Vector3 Ambient { get; }

	/// <summary>
	/// The older model of the air, which Cyber Space uses, works its sky out with the light of the sun in it. By day that is made
	/// up for; at night the brightness of the moon comes on top of it.
	/// </summary>
	static readonly System.Numerics.Vector3 SunInOlderSky = new( 1.474f, 1.8504f, 1.91198f );

	readonly SkySettings settings;
	/// <summary>How much brighter the sky is where it lights things than where one sees it. Stages at night need it.</summary>
	readonly float lighting = 1;
	readonly Atmosphere air;
	readonly Sky sky;
	readonly System.Numerics.Vector3 toSun;
	readonly List<(Vector3 Direction, Vector3 Light, float Angle)> rays;
	readonly float[][] surfaces;

	public StageMoment( StageHours hours, float hour )
	{
		Hour = hour;
		toSun = hours.ToSun( hour );
		var looks = hours.LooksAt( hour );
		settings = hours.SkyOf( looks[0] );
		air = new( settings.Air, LightTextures.InParallel );
		var moon = new System.Numerics.Vector3( settings.Moon );
		if ( looks[0].GetString( "atmosphere.commonSkyParam.skyModel" ) == "BRUNETON" )
		{
			moon *= SunInOlderSky;
			lighting = looks[0].GetFloat( "atmosphere.brunetonSkyParam.debugSkyCubeIntensity" );
		}
		sky = air.SkyWith( toSun, new( settings.Sun ), moon, LightTextures.InParallel );
		foreach ( var look in looks )
		{
			var own = StageLook.Read( look );
			var over = hours.SkyOf( look );
			own.ShowSky = over is not null;
			// In caves there is nothing in the air to be lit: their sky is black.
			if ( over is not null && over.Air.Gas.Length() + over.Air.Haze.Length() < 1e-4f ) own.SkyAmount = 0;
			own.SetHaze( over?.HazeWith( toSun ), look.GetFloat( "atmosphere.heightFogParam.distanceScale" ), look.GetFloat( "atmosphere.heightFogParam.noiseBlend" ) );
			Looks.Add( own );
		}
		rays = LightTextures.Rays( LightTextures.Paint( 16, Lights ) );
		surfaces = LightTextures.Paint( 8, normal => LightTextures.On( rays, normal ) );
		foreach ( var light in OnSurfaces() ) Ambient += light / 64;
	}

	/// <summary>Where the light on things comes from when the sun is in a direction, and its colour (irradiance / pi): from the sun, or at night from the moon.</summary>
	(Vector3 To, Vector3 Color) From( System.Numerics.Vector3 sun )
	{
		var (to, light) = settings.LightOnThings( air, sun );
		return (to, light / MathF.PI);
	}

	/// <summary>The light on things at that hour: the direction to it, and its colour.</summary>
	public (Vector3 To, Vector3 Color) Falling => From( toSun );

	/// <summary>The same for a sun that has moved on a little.</summary>
	public StageSun Sun( System.Numerics.Vector3 sun )
	{
		var (to, color) = From( sun );
		return new() { Direction = He2Space.Direction( -to ), Color = color };
	}

	/// <summary>How bright the disc of the sun looks through the air.</summary>
	public Vector3 Disc( System.Numerics.Vector3 sun ) => air.Through( 0.5f, sun.Y ) * settings.Sun;

	/// <summary>How bright the sky is in a direction where it lights things.</summary>
	public Vector3 Lights( Vector3 direction ) => sky.At( direction ) * lighting * (direction.y < settings.GroundUpTo ? settings.GroundColor : System.Numerics.Vector3.One);

	/// <summary>The light of the sky on a surface: irradiance / pi.</summary>
	public Vector3 OnSurface( Vector3 normal ) => LightTextures.At( surfaces, normal );

	/// <summary>The same for each direction of a light field's probe.</summary>
	public Vector3[] OnSurfaces() => LightTextures.Ambient( rays );

	/// <summary>The sky as one sees it.</summary>
	public LightTexture Picture() => LightTextures.Picture( 256, direction => sky.At( direction ) );

	/// <summary>The sky as things reflect it, in the engine's axes.</summary>
	public LightTexture Reflection() => LightTextures.Turned( LightTextures.Blurred( LightTextures.Paint( 64, Lights ) ) );
}
