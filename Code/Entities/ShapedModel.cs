using System;
using HedgehogEngine2.Formats;
using System.Globalization;

namespace HedgehogEngine2;

/// <summary>
/// Shows a model of the game after changing its shape the way the game does with its bones: a laser drawn out to its
/// length, a floor paved with one spike panel. The result has no bones and is shared by everything with the same shape.
/// </summary>
[Title( "Shaped Model" ), Group( "Hedgehog Engine 2" ), Icon( "straighten" )]
public sealed class ShapedModel : Component, Component.ExecuteInEditor
{
	/// <summary>Mount path of the model.</summary>
	[Property] public string Source { get; set; }

	/// <summary>
	/// <c>stretch bone from to</c> moves a bone along its Y from one height to another (metres), and with one more word keeps
	/// only what has a material ending like that;
	/// <c>tile nx ny nz dx dy dz</c> repeats the model in a centred grid (the game's axes, metres).
	/// </summary>
	[Property] public string Shape { get; set; }

	static readonly Dictionary<string, Task<Model>> made = new();

	/// <summary>Forgets the shaped models, for when the game is unmounted.</summary>
	internal static void Clear() => made.Clear();

	ModelRenderer renderer;

	protected override void OnEnabled() => _ = Show();

	protected override void OnDisabled()
	{
		renderer?.Destroy();
		renderer = null;
	}

	/// <summary>The model, unless it is still being made.</summary>
	internal Model Ready => made.TryGetValue( $"{Source}|{Shape}", out var task ) && task.IsCompletedSuccessfully ? task.Result : null;

	/// <summary>A model in its new shape, made only once. Main thread.</summary>
	internal static Task<Model> Of( string source, string shape )
	{
		var key = $"{source}|{shape}";
		// A read that failed, was called off or found no game is tried again.
		if ( !made.TryGetValue( key, out var task ) || task.IsCompleted && !(task.IsCompletedSuccessfully && task.Result.IsValid()) ) made[key] = task = Make( source, key, g => Apply( g, shape ) );
		return task;
	}

	async Task Show()
	{
		if ( string.IsNullOrEmpty( Source ) ) return;
		var model = await Of( Source, Shape );
		if ( !this.IsValid() || !Active || model is null || renderer.IsValid() ) return;
		renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotSaved;
		renderer.Model = model;
	}

	/// <summary>Reads a model of the mount, lets <paramref name="change"/> edit its triangles and makes a new model of it.</summary>
	internal static async Task<Model> Make( string source, string name, Action<He2Geometry> change )
	{
		var rest = source.Replace( "mount://", "" );
		int slash = rest.IndexOf( '/' ), last = rest.LastIndexOf( '/' );
		if ( slash < 0 || He2Mount.Find( rest[..slash] ) is not { } host ) return null;
		var file = rest[(last + 1)..].Replace( ".vmdl", "" );
		var pac = host.Library.Get( rest[(slash + 1)..last] );
		var (entry, extension) = pac?.Find( file, "model" ) is { } model ? (model, "model") : (pac?.Find( file.Replace( "_terrain", "" ), "terrain-model" ), "terrain-model");
		if ( entry is null ) return null;

		var geometry = await GameTask.RunInThreadAsync( () =>
		{
			var read = He2Geometry.Read( entry, extension );
			change( read );
			Harden( read );
			return read;
		} );
		var materials = await GameTask.WhenAll( geometry.Parts.Select( p => host.LoadMaterial( entry.Archive, p.MaterialName, p.Slot ) ) );
		await GameTask.MainThread();
		return He2Models.Build( $"objects/shaped/{name.GetHashCode( StringComparison.Ordinal ):x8}_{file}.vmdl", geometry, materials ).Create();
	}

	/// <summary>Leaves the vertices where they are and removes the skeleton.</summary>
	static void Harden( He2Geometry geometry )
	{
		geometry.Bones.Clear();
		foreach ( var part in geometry.Parts )
		{
			for ( int i = 0; i < part.Vertices.Count; i++ )
			{
				var v = part.Vertices[i];
				v.Bones = default;
				v.Weights = new Color32( 255, 0, 0, 0 );
				part.Vertices[i] = v;
			}
			part.Bounds = BBox.FromPoints( part.Vertices.Select( v => v.Position ) );
		}
	}

	static void Apply( He2Geometry geometry, string shape )
	{
		var words = shape.Split( ' ' );
		float At( int i ) => float.Parse( words[i], CultureInfo.InvariantCulture );
		if ( words[0] == "stretch" )
		{
			if ( words.Length > 4 ) geometry.Parts.RemoveAll( p => !p.MaterialName.EndsWith( words[4], StringComparison.OrdinalIgnoreCase ) );
			Stretch( geometry, words[1], new Vector3( 0, 0, (At( 3 ) - At( 2 )) * He2Space.Scale ) );
		}
		else if ( words[0] == "tile" ) Tile( geometry, (int)At( 1 ), (int)At( 2 ), (int)At( 3 ), new System.Numerics.Vector3( At( 4 ), At( 5 ), At( 6 ) ) );
		else if ( words[0] == "stagger" ) Copy( geometry, Stagger( At( 1 ), At( 2 ), At( 3 ), At( 4 ) ) );
	}

	/// <summary>Moves everything that hangs on a bone or its children.</summary>
	static void Stretch( He2Geometry geometry, string bone, Vector3 by )
	{
		var share = BonesUnder( geometry, bone );
		foreach ( var part in geometry.Parts )
			for ( int i = 0; i < part.Vertices.Count; i++ )
			{
				var v = part.Vertices[i];
				v.Position += by * WeightOn( v, share );
				part.Vertices[i] = v;
			}
	}

	/// <summary>Which bones are the named one or hang on it.</summary>
	internal static bool[] BonesUnder( He2Geometry geometry, string bone )
	{
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { bone };
		var under = new bool[Math.Max( geometry.Bones.Count, 1 )];
		for ( int i = 0; i < geometry.Bones.Count; i++ )
			if ( names.Contains( geometry.Bones[i].Name ) || geometry.Bones[i].Parent is { } parent && names.Contains( parent ) )
			{
				names.Add( geometry.Bones[i].Name );
				under[i] = true;
			}
		return under;
	}

	/// <summary>How much of a vertex hangs on the chosen bones, 0 to 1.</summary>
	internal static float WeightOn( He2Vertex v, bool[] bones )
	{
		int sum = 0;
		if ( v.Weights.r > 0 && bones[v.Bones.r] ) sum += v.Weights.r;
		if ( v.Weights.g > 0 && bones[v.Bones.g] ) sum += v.Weights.g;
		if ( v.Weights.b > 0 && bones[v.Bones.b] ) sum += v.Weights.b;
		if ( v.Weights.a > 0 && bones[v.Bones.a] ) sum += v.Weights.a;
		return sum / 255f;
	}

	static void Tile( He2Geometry geometry, int nx, int ny, int nz, System.Numerics.Vector3 step )
	{
		var places = new List<System.Numerics.Vector3>();
		for ( int x = 0; x < nx; x++ )
			for ( int y = 0; y < ny; y++ )
				for ( int z = 0; z < nz; z++ )
					places.Add( new( (x - (nx - 1) / 2f) * step.X, (y - (ny - 1) / 2f) * step.Y, (z - (nz - 1) / 2f) * step.Z ) );
		Copy( geometry, places );
	}

	/// <summary>Rows of spikes, every second one shifted by half a gap, spread over an area the way the game's code does it.</summary>
	static List<System.Numerics.Vector3> Stagger( float width, float depth, float stepX, float stepZ )
	{
		var places = new List<System.Numerics.Vector3>();
		int even = (int)MathF.Max( (width + 0.5f) / stepX, 1 ), odd = (int)(width / stepX), rows = (int)MathF.Max( depth / stepZ, 1 );
		for ( int row = 0; row < rows; row++ )
		{
			int count = row % 2 == 0 ? even : odd;
			float shift = even == odd ? row % 2 == 0 ? 0.75f : 0.25f : 0.5f;
			for ( int i = 0; i < count; i++ ) places.Add( new( (count * 0.5f - i - shift) * stepX, 0, (rows * 0.5f - row - 0.5f) * stepZ ) );
		}
		return places;
	}

	/// <summary>Repeats a model at every place, in the game's axes and metres.</summary>
	static void Copy( He2Geometry geometry, List<System.Numerics.Vector3> places )
	{
		foreach ( var part in geometry.Parts )
		{
			var vertices = part.Vertices.ToArray();
			var indices = part.Indices.ToArray();
			part.Vertices.Clear();
			part.Indices.Clear();
			foreach ( var place in places )
			{
				int first = part.Vertices.Count;
				var by = He2Space.Position( place );
				foreach ( var vertex in vertices ) part.Vertices.Add( vertex with { Position = vertex.Position + by } );
				foreach ( var index in indices ) part.Indices.Add( first + index );
			}
		}
	}
}
