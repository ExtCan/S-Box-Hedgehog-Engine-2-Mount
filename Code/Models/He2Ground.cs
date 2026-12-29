using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Materials;
using HedgehogEngine2.Formats.Textures;

namespace HedgehogEngine2;

/// <summary>
/// What one sees of an island's ground: a height for every metre, covered with some forty kinds of ground that run into each
/// other, each with textures for near and for far. The engine's own terrain cuts it into a mesh, finer where that shows, and the
/// shader he2_ground dresses it the way the game does. It isn't solid: the game keeps what one walks on in another file.
/// </summary>
[Title( "Ground Look" ), Category( "Hedgehog Engine 2" ), Icon( "terrain" )]
public sealed class He2Ground : Component, Component.ExecuteInEditor
{
	/// <summary>
	/// Pixels the ground may be off its exact shape by. The heights are uneven to the centimetre, so with the engine's one pixel
	/// a third more triangles would go into what nobody can see.
	/// </summary>
	const float PixelError = 2;

	/// <summary>The game's list of the kinds: <c>mount://game/archive/name.terrain-material</c>. The heights and textures lie beside it.</summary>
	[Property] public string Source { get; set; }

	/// <summary>Metres along a side of the ground.</summary>
	[Property] public float Size { get; set; }

	/// <summary>Metres from the lowest ground there can be to the highest.</summary>
	[Property] public float Height { get; set; }

	/// <summary>How often the near textures repeat along a side.</summary>
	[Property] public float NearRepeats { get; set; }

	/// <summary>How often the far textures repeat along a side.</summary>
	[Property] public float FarRepeats { get; set; }

	/// <summary>Metres from the camera to where the far textures have half taken over.</summary>
	[Property] public float NearReach { get; set; }

	/// <summary>Metres before and behind that within which they do.</summary>
	[Property] public float NearFade { get; set; }

	Texture[] textures;
	int[] uses;      // which of them each kind has, GroundLook.TexturesPerKind to a kind
	int[] numbers;   // their places in the engine's table, as the shader has them
	GpuBuffer<int> table;

	/// <summary>
	/// Puts the ground into a map that is being built, with the numbers the stage's settings file has for it. Stages without such
	/// ground have no list of its kinds. It shows when the map is opened.
	/// </summary>
	internal static void Place( StageBuild stage, RflObject settings )
	{
		if ( stage.OfExtension( "terrain-material" ).FirstOrDefault() is not { } file ) return;
		if ( settings?.GetObject( "stageConfig" )?.GetObject( "terrain" ) is not { } terrain )
		{
			Log.Warning( $"{stage.Row.Name}: no settings for the ground, so it isn't drawn" );
			return;
		}
		var ground = new GameObject( stage.Root, true, "Ground look" ).AddComponent<He2Ground>();
		ground.Source = stage.Host.Asset( MountPaths.Of( file, ".terrain-material" ) );
		ground.Size = terrain.GetFloat( "worldSize" );
		ground.Height = terrain.GetFloat( "precision.heightRange" );
		ground.NearRepeats = terrain.GetFloat( "material.uvScaleDetail" );
		ground.FarRepeats = terrain.GetFloat( "material.uvScaleBase" );
		ground.NearReach = terrain.GetFloat( "material.detailDistance" );
		ground.NearFade = terrain.GetFloat( "material.detailFadeRange" );
	}

	sealed record Files( He2Mount Host, PacArchive Archive, List<GroundKind> Kinds, List<DdsFile> Heights, DdsFile Map, int Size );

	static Files Read( string source )
	{
		// mount://<game>/<archive>/<stage>_field.terrain-material
		var parts = source?.Split( '/' );
		if ( parts is not { Length: > 4 } || He2Mount.Find( parts[2] ) is not { } host ) return null;
		var name = parts[^1][..Math.Max( parts[^1].LastIndexOf( '.' ), 0 )];
		var stage = name[..Math.Max( name.LastIndexOf( '_' ), 0 )];
		try
		{
			if ( host.Library.Get( string.Join( '/', parts[3..^1] ) ) is not { } archive || archive.Find( name, "terrain-material" ) is not { } list ) return null;
			DdsFile Picture( PacEntry entry ) => TextureResolver.For( host.Files ).Resolve( entry ).Dds;
			var heights = new List<DdsFile>();
			while ( archive.Find( $"{stage}_heightmap_{heights.Count:000}", "dds" ) is { } entry ) heights.Add( Picture( entry ) );
			if ( host.Library.Resolve( archive, $"{stage}_splatmap", "dds" ) is not { } splatmap ) return null;
			var map = Picture( splatmap );
			return new( host, archive, GroundLook.Read( list.Read() ), heights, map, GroundLook.SizeOf( heights, map ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{source}: {e.GetType().Name}: {e.Message}" );
			return null;
		}
	}

	protected override async Task OnLoad( LoadingContext context )
	{
		context.Title = "Loading the look of the ground";
		var source = Source;
		var stage = System.IO.Path.GetFileNameWithoutExtension( source );
		StageSteps.Begin( stage, "loading the look of the ground" );
		if ( await GameTask.RunInThreadAsync( () => Read( source ) ) is not { } files ) return;
		await GameTask.MainThread();

		// 16 million heights for a big island, and as many squares
		var storage = new TerrainStorage();
		storage.SetResolution( files.Size );
		var (heights, squares) = (storage.HeightMap, storage.ControlMap);
		await GameTask.RunInThreadAsync( () => GroundLook.Fill( files.Heights, files.Map, files.Kinds, heights, squares, ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) ) );
		await GameTask.MainThread();

		var names = files.Kinds.SelectMany( k => k.Textures ).ToList();
		var distinct = names.Distinct().ToList();
		var loaded = await GameTask.WhenAll( distinct.Select( Load ) );
		await GameTask.MainThread();
		if ( !GameObject.IsValid() ) return;
		(textures, uses) = (loaded, names.Select( n => distinct.IndexOf( n ) ).ToArray());
		numbers = new int[uses.Length];
		StageSteps.Begin( stage, $"showing a ground of {files.Size} x {files.Size} heights with {distinct.Count} textures" );
		Show( storage, files.Map.Width );
		StageSteps.Begin( stage, "the ground shows" );

		// The engine hands a loader's exception to whoever asks while it is still loading; one bad picture must not cost the ground.
		async Task<Texture> Load( string name )
		{
			try { return files.Host.FindTexture( files.Archive, name ) is { } loader ? await loader.GetOrCreate() as Texture : null; }
			catch ( Exception e ) when ( e is not OperationCanceledException ) { return null; }
		}
	}

	void Show( TerrainStorage storage, int squares )
	{
		storage.TerrainSize = Size * He2Space.Scale;
		storage.TerrainHeight = Height * He2Space.Scale;

		var go = new GameObject( GameObject, false, "Mesh" ) { Flags = GameObjectFlags.Hidden | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
		// The engine's terrain starts at its corner, the game's ground lies around the middle. Nothing more is needed to fit it to
		// the solid ground: the engine draws a height in the middle of its square, not at its corner, and there it is solid too.
		go.LocalPosition = new Vector3( -Size / 2, -Size / 2, 0 ) * He2Space.Scale;
		var terrain = go.AddComponent<Terrain>();
		terrain.EnableCollision = false;
		terrain.RenderType = ModelRenderer.ShadowRenderType.On;
		terrain.LodPixelError = PixelError;
		terrain.MaterialOverride = Material.FromShader( "shaders/he2_ground.shader" );
		terrain.Storage = storage;

		table?.Dispose();
		table = new GpuBuffer<int>( numbers.Length, GpuBuffer.UsageFlags.Structured, "He2 ground textures" );
		table.SetData( numbers );
		float from = Math.Max( NearReach - NearFade, 0 ) * He2Space.Scale, to = Math.Max( (NearReach + NearFade) * He2Space.Scale, from + 1 );
		terrain.Attributes.Set( "GroundTextures", table );
		terrain.Attributes.Set( "GroundScale", new Vector3( NearRepeats, FarRepeats, squares ) );
		terrain.Attributes.Set( "GroundFade", new Vector2( from, 1 / (to - from) ) );
		KeepTextures();
		go.Enabled = true;
	}

	protected override void OnPreRender()
	{
		if ( table is not null ) KeepTextures();
	}

	/// <summary>
	/// The shader reads the textures by their numbers in the engine's table, so the engine can't see that they are in use, and
	/// may give one a new number when it changes size.
	/// </summary>
	void KeepTextures()
	{
		foreach ( var texture in textures )
			if ( texture.IsValid() ) texture.MarkUsed( 4096 );
		bool changed = false;
		for ( int i = 0; i < uses.Length; i++ )
		{
			int number = textures[uses[i]] is { IsValid: true } texture ? texture.Index : Texture.White.Index;
			changed |= numbers[i] != number;
			numbers[i] = number;
		}
		if ( changed ) table.SetData( numbers );
	}

	protected override void OnDestroy()
	{
		table?.Dispose();
		table = null;
	}
}
