using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Animation;

namespace HedgehogEngine2;

/// <summary>
/// Moves the textures of a material, changes its colours and turns the pages of its flip-books, as the game's
/// <c>.uv-anim</c>, <c>.mat-anim</c> and <c>.pt-anim</c> files say.
/// Scenery runs by itself: a material with animations of its own name loops them for as long as it is loaded. For something
/// that follows one character's motion, such as its eyes, take <see cref="CopyFor"/> so that only that character changes,
/// and call <see cref="Show"/> every frame.
/// </summary>
public sealed class He2MaterialMotion
{
	/// <summary>The material this moves.</summary>
	public Material Material { get; }

	/// <summary>For a renderer's own copy: which of the renderer's materials it took the place of.</summary>
	public int Index { get; private init; } = -1;

	readonly He2Look look;
	readonly List<MirageAnimationFile> loops;
	readonly IReadOnlyDictionary<string, Texture> pictures;

	static readonly Dictionary<string, He2MaterialMotion> all = new();
	static readonly List<He2MaterialMotion> looping = new();

	He2MaterialMotion( Material material, He2Look look, List<MirageAnimationFile> loops, IReadOnlyDictionary<string, Texture> pictures )
	{
		Material = material;
		this.look = look;
		this.loops = loops;
		this.pictures = pictures;
	}

	/// <summary>
	/// Gives a renderer its own copy of the materials a file animates (<see cref="MirageAnimationFile.Target"/>) and returns
	/// what moves them; empty when the model has no such material. Main thread only. Keep the result while the renderer
	/// lives: every call makes new copies. <c>renderer.Materials.SetOverride( motion.Index, null )</c> puts the shared one back.
	/// </summary>
	public static He2MaterialMotion[] CopyFor( ModelRenderer renderer, string materialName )
	{
		var result = new List<He2MaterialMotion>();
		var materials = renderer.Materials;
		for ( int i = 0; i < materials.Count; i++ )
		{
			if ( materials.GetOriginal( i ) is not { } original || !IsNamed( original, materialName ) || !all.TryGetValue( original.Name, out var shared ) ) continue;
			var copy = new He2MaterialMotion( original.CreateCopy(), shared.look, [], shared.pictures ) { Index = i };
			materials.SetOverride( i, copy.Material );
			result.Add( copy );
		}
		return result.ToArray();
	}

	/// <summary>
	/// For rails, wires and wind roads, which the game builds along a path: how many metres of the path the textures take
	/// before they repeat (v = metres along the path / this). 0 for any other material.
	/// </summary>
	public static float RepeatLength( Material material ) =>
		material?.Name is { } name && all.TryGetValue( name, out var motion ) ? motion.look.RepeatLength : 0;

	/// <summary>Whether a mounted material is the one an animation file means: they name it without its folder.</summary>
	static bool IsNamed( Material material, string name )
	{
		if ( material?.Name is not { } path || string.IsNullOrEmpty( name ) ) return false;
		int end = path.IndexOf( ".vmat", StringComparison.OrdinalIgnoreCase );
		if ( end < 0 ) return false;
		int start = path.LastIndexOf( '/', end ) + 1;
		return string.Equals( path[start..end], name, StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>Puts the material where an animation has it after some seconds. Other animations of it keep their effect.</summary>
	public void Show( MirageAnimationFile file, float seconds, bool loop )
	{
		foreach ( var animation in file.Animations )
		{
			float frame = animation.FrameAt( seconds, loop );
			if ( file.Kind == MirageAnimationKind.TexturePattern ) ShowPage( file, animation, frame );
			else Show( file.Kind, animation, frame );
		}
	}

	/// <summary>The same for one animation of a file at a frame. Kinds that don't change materials do nothing.</summary>
	public void Show( MirageAnimationKind kind, MirageAnimation animation, float frame )
	{
		if ( kind == MirageAnimationKind.Material ) ShowColors( animation, frame );
		else if ( kind == MirageAnimationKind.Uv ) ShowShift( animation, frame );
	}

	/// <summary>
	/// Set types 0 to 14 are the parts of the four colours, four numbers each. They replace the material's own.
	/// </summary>
	void ShowColors( MirageAnimation animation, float frame )
	{
		for ( int slot = 0; slot < Colors.Length; slot++ )
		{
			var value = look.Values[Colors[slot]];
			bool moves = false;
			foreach ( var set in animation.Sets )
			{
				if ( set.Type / 4 != slot || set.Count == 0 ) continue;
				value[set.Type % 4] = set.Sample( frame, value[set.Type % 4] );
				moves = true;
			}
			if ( moves ) Material.Set( Colors[slot], value );
		}
	}

	static readonly string[] Colors = ["Diffuse", "Ambient", "Specular", "Emissive"];

	/// <summary>
	/// Offset, turn and size of the textures the animation names. The files measure v upwards from the bottom of the picture
	/// for size and turn, while the offset adds to the v the shader uses; the eyes of a cutscene that grow 78 times around
	/// their middle show it.
	/// </summary>
	void ShowShift( MirageAnimation animation, float frame )
	{
		animation.SampleUv( frame, out var offset, out float turn, out var size );
		float cos = MathF.Cos( turn ), sin = MathF.Sin( turn );
		var matrix = new Vector4( cos * size.X, -sin * size.X, sin * size.Y, cos * size.Y );
		var shift = new Vector4( offset.X - sin * size.Y, 1 - cos * size.Y + offset.Y, 0, 0 );
		foreach ( var name in animation.TargetNames )
			foreach ( var (texture, field) in look.TextureNames )
			{
				if ( !string.Equals( texture, name, StringComparison.OrdinalIgnoreCase ) || field == "Surroundings" ) continue;
				Material.Set( field + "Turn", matrix );
				Material.Set( field + "Shift", shift );
			}
	}

	/// <summary>A flip-book's picture for this moment, such as the waves of a sea: its values are numbers in the file's list of pictures.</summary>
	void ShowPage( MirageAnimationFile file, MirageAnimation animation, float frame )
	{
		if ( animation.Find( 0 ) is not { } pages ) return;
		int page = (int)pages.SampleStep( frame );
		if ( page < 0 || page >= file.Textures.Length || !pictures.TryGetValue( file.Textures[page], out var picture ) ) return;
		foreach ( var name in animation.TargetNames )
			foreach ( var (texture, field) in look.TextureNames )
				if ( string.Equals( texture, name, StringComparison.OrdinalIgnoreCase ) ) Material.Set( field, picture );
	}

	/// <summary>
	/// The animations a material runs by itself, from its archive or failing that one the archive builds on: those that carry
	/// its name, or its name and an ending the game gives endless ones or the state a thing is in at first. Safe on any thread.
	/// </summary>
	internal static List<MirageAnimationFile> LoopsOf( PacEntry material, PacLibrary library )
	{
		// Shadow Generations keeps to its own archive and the full name, and its flip-books stand still.
		bool frontiers = material.Archive.Version == "403";
		int end = frontiers ? material.Name.LastIndexOf( '_' ) : -1;
		// The files for "body_m" may be called "body_idle"
		string[] names = end > 0 ? [material.Name, material.Name[..end]] : [material.Name];
		List<PacArchive> places = frontiers ? library.SearchOrder( material.Archive ) : [material.Archive];

		var result = new List<MirageAnimationFile>();
		if ( LoopOf( material, names, places, MirageAnimationKind.Uv ) is { } shifts ) result.Add( shifts );
		if ( LoopOf( material, names, places, MirageAnimationKind.Material ) is { } colors ) result.Add( colors );
		if ( frontiers && LoopOf( material, names, places, MirageAnimationKind.TexturePattern ) is { } pages ) result.Add( pages );
		return result;
	}

	static MirageAnimationFile LoopOf( PacEntry material, string[] names, List<PacArchive> places, MirageAnimationKind kind )
	{
		// A body that can dissolve brings the motion for it along under its material's name. It is played once, at the end.
		if ( kind == MirageAnimationKind.Material && material.Name.EndsWith( "_vanish", StringComparison.OrdinalIgnoreCase ) ) return null;
		foreach ( var place in places )
			foreach ( var name in names )
				foreach ( var ending in new[] { "", "_loop", "_idle", "_02", "__normal", "__nomal", "_dark" } ) // the small portals' files are misspelt
				{
					if ( place.Find( name + ending, MirageAnimationFile.ExtensionOf( kind ) ) is not { } entry ) continue;
					var file = MirageAnimationFile.Read( entry.Read(), kind );
					if ( string.Equals( file.Target, material.Name, StringComparison.OrdinalIgnoreCase ) ) return file;
				}
		return null;
	}

	/// <summary>
	/// Remembers a new material, and sets it moving if it has animations of its own. <paramref name="pictures"/> has the
	/// pages of its flip-books by name.
	/// </summary>
	internal static void Add( Material material, He2Look look, List<MirageAnimationFile> loops, IReadOnlyDictionary<string, Texture> pictures )
	{
		var motion = new He2MaterialMotion( material, look, loops, pictures );
		all[material.Name] = motion;
		foreach ( var file in loops ) motion.Show( file, 0, true );
		if ( look.Scrolls.Count > 0 || loops.Any( f => f.Animations.Any( Changes ) ) ) looping.Add( motion );
	}

	static bool Changes( MirageAnimation animation ) =>
		animation.Duration > 0 && animation.Sets.Any( s => s.Values.Any( v => MathF.Abs( v - s.Values[0] ) > 0.00001f ) );

	/// <summary>Moves every material that runs by itself to a time.</summary>
	internal static void Tick( float seconds )
	{
		looping.RemoveAll( m => !m.Material.IsValid() );
		foreach ( var motion in looping )
		{
			foreach ( var (field, speed) in motion.look.Scrolls )
				motion.Material.Set( field + "Shift", new Vector4( speed.x * seconds % 1, speed.y * seconds % 1, 0, 0 ) );
			foreach ( var file in motion.loops )
				motion.Show( file, seconds, true );
		}
	}

	/// <summary>Lets go of the materials of a game that is switched off. Those of another one go on moving.</summary>
	internal static void Forget( He2Mount game )
	{
		var its = game.Asset( "" );
		foreach ( var name in all.Keys.Where( n => n.StartsWith( its ) ).ToList() ) all.Remove( name );
		looping.RemoveAll( m => !m.Material.IsValid() || m.Material.Name.StartsWith( its ) );
	}
}
