using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Effects;

namespace HedgehogEngine2;

/// <summary>
/// One <c>.cemt</c> ready to play: its settings, the effects its particles start, and what drawing needs (textures, a mesh).
/// Loaded once per file and shared by everything that plays it.
/// </summary>
public sealed class EffectDefinition
{
	/// <summary>Effects within effects end here; none of the game's go deeper than six.</summary>
	const int MaxDepth = 8;

	public string Name;
	public EffectEmitter Emitter;
	public EffectParticle Particle;
	/// <summary>In step with <see cref="EffectParticle.Children"/>; null where the game doesn't ship the effect.</summary>
	public EffectDefinition[] Children;

	/// <summary>Triangles of a mesh particle, in metres along the particle's own axes; null for flat ones.</summary>
	internal Vertex[] Mesh;
	/// <summary>Drawn with the model's own material instead of the effect's textures.</summary>
	internal Model Model;
	/// <summary>Row of the emitter table on the GPU.</summary>
	internal int Row;
	/// <summary>Which draw it belongs to.</summary>
	internal EffectPass Pass;
	/// <summary>Colour texture, second colour texture and distortion map, or null.</summary>
	internal EffectTexture First, Second, Bend;
	internal readonly Texture[] Textures = new Texture[3];
	/// <summary>How far a particle of this effect can be from its middle, as a share of its size.</summary>
	internal float Reach = 0.75f;
	/// <summary>Metres around a particle that it bends the picture of: the engine copies only what lies within its bounds.</summary>
	internal float Margin;

	PacEntry entry;
	string modelPath;
	bool incomplete;

	/// <summary>
	/// Particles that can be seen. Helpers that only carry other effects are sprites too, but have neither a texture nor the
	/// flag every visible sprite has. A few leftovers name a colour texture or model the game doesn't ship.
	/// </summary>
	public bool IsDrawn => !incomplete && Particle.Type is (ParticleType.Plane or ParticleType.Billboard or ParticleType.Quad or ParticleType.Stripe or ParticleType.StripeOfParticles)
		&& ((Emitter.Flags & 0x10) != 0 || Particle.Textures.Any( t => t.Used ));

	/// <summary>Its colours are relative to the picture's brightness (see <see cref="EffectLight"/>), as of all that glows.</summary>
	internal bool Shines => (Emitter.Flags & 8) != 0;
	/// <summary>Smoke, dust and debris: what lights the scene lights them. The rest has its colours in a stage's units of light.</summary>
	internal bool IsLit => (Emitter.Flags & 10) == 2;

	/// <summary>
	/// A mark like soot or a ripple. The game draws a box and throws the picture down onto whatever lies in it; here it is a card
	/// that lies flat. Drawn as it is, the box would stand in the air.
	/// </summary>
	internal bool IsMark => (Emitter.Flags & 0x400) != 0 && Particle.HasModel;
	/// <summary>Those of solid ground, which has to be found (see <see cref="PlayingEffect.Ground"/>). Ripples are where the effect is.</summary>
	internal bool IsOnGround => IsMark && Emitter.DepthMode == 1;
	/// <summary>Of a whole effect: metres up and down in which its marks look for the ground, 0 when it has none.</summary>
	internal float MarkReach;

	/// <summary>What was loaded of each game, by its ident.</summary>
	static readonly Dictionary<string, (PacLibrary Library, Dictionary<string, Task<EffectDefinition>> Effects)> cache = new();

	/// <summary>
	/// The effect a file in <paramref name="near"/> means by this name, or null when the game has none. Call on the main
	/// thread; reading happens on a worker.
	/// </summary>
	public static Task<EffectDefinition> Load( He2Mount host, PacArchive near, string name ) => Once( host, near, name, "cemt", LoadTree );

	/// <summary>
	/// A glowing texture that belongs to no effect file, for what has a shape of its own to draw with it. Null when the game
	/// has none of this name.
	/// </summary>
	internal static Task<EffectDefinition> Glow( He2Mount host, PacArchive near, string texture ) => Once( host, near, texture, "dds", LoadGlow );

	static Task<EffectDefinition> Once( He2Mount host, PacArchive near, string name, string kind, Func<He2Mount, PacEntry, Task<EffectDefinition>> load )
	{
		if ( host.Library?.Resolve( near, name, kind ) is not { } entry ) return Task.FromResult<EffectDefinition>( null );
		// There is no shutdown hook for effects: a new library means the game was mounted again
		if ( !cache.TryGetValue( host.Ident, out var game ) || game.Library != host.Library )
			cache[host.Ident] = game = (host.Library, new( StringComparer.OrdinalIgnoreCase ));
		var key = $"{entry}";
		// Leaving a game cancels what is being read
		return game.Effects.TryGetValue( key, out var task ) && !task.IsFaulted && !task.IsCanceled ? task : game.Effects[key] = load( host, entry );
	}

	static async Task<EffectDefinition> LoadGlow( He2Mount host, PacEntry entry )
	{
		var texture = host.FindTexture( entry.Archive, entry.Name ) is { } loader ? await loader.GetOrCreate() as Texture : null;
		await GameTask.MainThread();
		if ( texture is null ) return null;
		var result = new EffectDefinition
		{
			Name = entry.Name, entry = entry,
			// Texture times colour, added to what is behind, and as bright as the picture makes it (see Shines)
			Emitter = new EffectEmitter { ColorOperation = 1, AlphaOperation = 1, AlphaSource = 2, Blend = EffectBlend.Add, Flags = 8 },
			Particle = new EffectParticle(),
			First = new EffectTexture { Name = entry.Name, Flags = 0x100, Columns = 1, Rows = 1, AddressU = 1, Layers = [new EffectUvLayer { Scale = Vector2.One }] },
		};
		result.Textures[0] = texture;
		result.Pass = EffectTables.PassOf( result );
		result.Row = EffectTables.Add( result );
		return result;
	}

	static async Task<EffectDefinition> LoadTree( He2Mount host, PacEntry entry )
	{
		var all = new List<EffectDefinition>();
		var root = await GameTask.RunInThreadAsync( () => Read( host, entry, 0, all, new Dictionary<PacEntry, EffectDefinition>() ) );
		await GameTask.MainThread();

		foreach ( var definition in all )
		{
			var used = new[] { definition.First, definition.Second, definition.Bend };
			for ( int i = 0; i < used.Length; i++ )
			{
				if ( used[i] is null ) continue;
				if ( host.FindTexture( definition.entry.Archive, used[i].Name ) is { } loader ) definition.Textures[i] = await loader.GetOrCreate() as Texture;
				else if ( i == 0 ) definition.incomplete = true;
			}
			if ( definition.modelPath is not null && host.GetByPath( definition.modelPath ) is { } model )
				definition.Model = await model.GetOrCreate() as Model;
		}
		await GameTask.MainThread();
		foreach ( var definition in all )
		{
			if ( definition.IsDrawn ) definition.Row = EffectTables.Add( definition );
			if ( definition.IsDrawn && definition.IsOnGround ) root.MarkReach = MathF.Max( root.MarkReach, definition.Particle.Size.Y.Value / 2 + 1 );
		}
		return root;
	}

	/// <summary>
	/// Tells the engine how large the textures are drawn, which it can't see for itself: the shader reads them by number.
	/// Main thread, every frame the effect is drawn.
	/// </summary>
	internal void KeepTextures( float pixels )
	{
		for ( int i = 0; i < Textures.Length; i++ )
		{
			if ( Textures[i] is not { IsValid: true } texture ) continue;
			var settings = i == 0 ? First : i == 1 ? Second : Bend;
			// A particle shows a part of a sheet of pictures, or several copies of a tiled texture
			float share = Math.Min( MathF.Abs( settings.Layers[0].Scale.X ) / Math.Max( settings.Columns, 1 ), MathF.Abs( settings.Layers[0].Scale.Y ) / Math.Max( settings.Rows, 1 ) );
			texture.MarkUsed( (int)Math.Clamp( pixels / Math.Max( share, 0.01f ), 1, 65535 ) );
		}
		EffectTables.Refresh( this );
	}

	static EffectDefinition Read( He2Mount host, PacEntry entry, int depth, List<EffectDefinition> all, Dictionary<PacEntry, EffectDefinition> known )
	{
		if ( known.TryGetValue( entry, out var done ) ) return done;
		var file = EffectFile.Read( entry.Read() );
		var result = new EffectDefinition { Name = file.Name, Emitter = file.EmitterParameters, Particle = file.ParticleParameters, entry = entry };
		var particle = result.Particle;
		result.Children = new EffectDefinition[particle.Children.Length];
		if ( depth < MaxDepth )
			for ( int i = 0; i < result.Children.Length; i++ )
				if ( host.Library.Resolve( entry.Archive, particle.Children[i].Name, "cemt" ) is { } child )
					result.Children[i] = Read( host, child, depth + 1, all, known );

		if ( result.IsDrawn )
		{
			result.First = particle.Textures.FirstOrDefault( t => t.Used && t.Role == 0 );
			result.Second = particle.Textures.FirstOrDefault( t => t.Used && t.Role == 1 );
			result.Bend = particle.Textures.FirstOrDefault( t => t.Used && t.Role is 4 or 8 or 512 );
			result.Pass = EffectTables.PassOf( result );
			if ( (result.Pass & EffectPass.Screen) != 0 )
				result.Margin = Math.Min( Math.Max( MathF.Abs( result.Bend.Strength.X ), MathF.Abs( result.Bend.Strength.Y ) ) * (result.Bend.Role == 512 ? 0.05f : 1) * 2, 20 );
			if ( particle.HasModel )
			{
				if ( host.Library.Resolve( entry.Archive, particle.ModelName, "model" ) is not { } model ) result.incomplete = true;
				else if ( particle.ModelSetting == 2 && result.First is null ) result.modelPath = host.Asset( MountPaths.Of( model, ".vmdl" ) );
				else if ( result.IsMark ) result.Mesh = [Corner( 0, 0 ), Corner( 0, 1 ), Corner( 1, 1 ), Corner( 0, 0 ), Corner( 1, 1 ), Corner( 1, 0 )];
				else result.ReadMesh( model );
			}
		}
		all.Add( result );
		return known[entry] = result;
	}

	/// <summary>A corner of a square metre that lies on the ground.</summary>
	static Vertex Corner( float u, float v ) =>
		new() { Position = new Vector3( u - 0.5f, 0, v - 0.5f ), Normal = new Vector3( 0, 1, 0 ), TexCoord0 = new Vector4( u, v, 1, 0 ), TexCoord1 = new Vector4( 0, 1, 1, 1 ) };

	void ReadMesh( PacEntry model )
	{
		var vertices = new List<Vertex>();
		foreach ( var part in He2Geometry.Read( model, "model" ).Parts )
			foreach ( var index in part.Indices )
			{
				var v = part.Vertices[index];
				var position = v.Position / He2Space.Scale;
				Color color = v.Color;
				vertices.Add( new Vertex
				{
					// Back from s&box's axes to the game's: the particle's axes are the game's x, y and z
					Position = new Vector3( position.y, position.z, position.x ),
					Normal = new Vector3( v.Normal.y, v.Normal.z, v.Normal.x ),
					// Its own opacity and colour: most of these meshes fade out towards their borders
					TexCoord0 = new Vector4( v.Uv.x, v.Uv.y, color.a, 0 ),
					TexCoord1 = new Vector4( 0, color.r, color.g, color.b ),
				} );
			}
		Mesh = vertices.ToArray();
		if ( Mesh.Length > 0 ) Reach = Mesh.Max( v => v.Position.Length );
	}
}
