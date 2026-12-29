using System;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Level;
using HedgehogEngine2.Formats.Textures;
using Numerics = System.Numerics;

namespace HedgehogEngine2;

/// <summary>
/// The grass, flowers and pebbles of an island of Sonic Frontiers. The game has no list of them: pictures say which meadow
/// is where, how lush it is and how high it stands, the plants' settings say what grows in a meadow, and the game sows it
/// around the camera. This sows by the same rules. Only where exactly a single plant stands is ours: the pattern the game
/// scatters them with isn't among its files.
/// </summary>
sealed class Meadow
{
	/// <summary>What is sown at once, metres along a side.</summary>
	public const float Tile = 64;

	/// <summary>The pattern of places repeats after so many cells.</summary>
	const int Pattern = 32;

	/// <summary>
	/// The picture of how lush a meadow is knows the steps 128, 160 and 192, but was compressed: a step can be a few too low.
	/// </summary>
	const int Blur = 8;

	/// <summary>
	/// Something that grows in a meadow: what, how close together (a step of <see cref="spacing"/>), how often compared to the
	/// others of that step, from which lushness on, and between which sizes. Without a kind it is a gap.
	/// </summary>
	readonly record struct Seed( int Kind, int Step, uint Share, int From, float Smallest, float Biggest );

	readonly Seed[][] meadows;
	/// <summary>Per meadow, and there for every lushness: the highest step that is reached. What grows from there on grows here.</summary>
	readonly byte[][] steps;
	/// <summary>Metres between two plants of a step, and how much a kind leans with the ground.</summary>
	readonly float[] spacing, leaning;
	readonly int[] used;
	/// <summary>For each kind the first one that looks like it. They only differ in how they are sown, and are drawn together.</summary>
	readonly int[] looks;
	readonly byte[] which, lush, high;
	readonly int side;
	readonly Numerics.Vector2 world;
	readonly HeightField ground;
	static readonly Numerics.Vector2?[] places = Scatter();

	/// <summary>The kinds that grow somewhere, as numbers of the settings' groups.</summary>
	public IEnumerable<int> Kinds => meadows.SelectMany( m => m ).Where( s => s.Kind >= 0 ).Select( s => looks[s.Kind] ).Distinct();

	/// <summary>Reads what an island's meadows need. Null when it has none. Slow, so on a worker.</summary>
	public static Meadow Read( StageBuild stage, PacEntry settings, DensitySettings plants )
	{
		if ( plants.AreaMap is null || plants.LayerMap is null || stage.OfExtension( "heightfield" ).FirstOrDefault() is not { } field ) return null;
		return new( stage, LevelBinaReader.Open( settings.Read(), "density settings", null ), plants, HeightField.Read( field.Read() ) );
	}

	Meadow( StageBuild stage, LevelBinaReader file, DensitySettings plants, HeightField field )
	{
		(ground, world) = (field, plants.WorldSize);
		(which, side) = Picture( stage, plants.AreaMap );
		(lush, _) = Picture( stage, plants.LayerMap );
		high = plants.ScaleMap is null ? null : Picture( stage, plants.ScaleMap ).Texels;
		if ( lush.Length != which.Length || high is not null && high.Length != which.Length ) throw new NotSupportedException( "the pictures of the meadows differ in size" );

		// 32 distances at 0x98; how much a kind leans is 0x20 into its group of 0x40 bytes.
		spacing = Enumerable.Range( 0, 32 ).Select( i => file.F32( 0x98 + i * 4 ) ).ToArray();
		long groups = file.Pointer( 0x148 );
		leaning = Enumerable.Range( 0, plants.Groups.Count ).Select( i => file.F32( groups + i * 0x40 + 0x20 ) ).ToArray();

		looks = plants.Groups.Select( g => plants.Groups.TakeWhile( other => !other.Details.SequenceEqual( g.Details ) ).Count() ).ToArray();
		meadows = plants.Biomes.Select( b => b.Plants
			.Select( p => new Seed( p.Group < plants.Groups.Count && plants.Groups[Math.Max( p.Group, 0 )].Details.Count > 0 ? p.Group : -1, Bit( p.Flags ), p.Density, (int)p.Share, p.SmallestScale, p.BiggestScale ) )
			.Where( s => s.Step >= 0 && spacing[s.Step] > 0 ).ToArray() ).ToArray();
		steps = meadows.Select( m => Enumerable.Range( 0, 256 ).Select( v => (byte)m.Select( s => s.From ).Where( f => f <= v + Blur ).DefaultIfEmpty().Max() ).ToArray() ).ToArray();
		used = meadows.SelectMany( m => m ).Select( s => s.Step ).Distinct().ToArray();
	}

	/// <summary>One channel of a picture of the island seen from above, x running first, and its width.</summary>
	static (byte[] Texels, int Side) Picture( StageBuild stage, string name )
	{
		if ( stage.Find( name, "dds" ) is not { } entry ) throw new InvalidOperationException( $"there is no picture {name}" );
		var dds = TextureResolver.For( stage.Host.Files ).Resolve( entry ).Dds;
		var data = dds.Subresource( 0, 0, 0 );
		if ( dds.Format == DdsFormat.R8_UNORM ) return (data[..(dds.Width * dds.Height)].ToArray(), dds.Width);
		var all = TextureDecoder.DecodeRgba8( dds.Format, data, dds.Width, dds.Height );
		var red = new byte[all.Length / 4];
		for ( int i = 0; i < red.Length; i++ ) red[i] = all[i * 4];
		return (red, dds.Width);
	}

	/// <summary>The number of the one bit that is set.</summary>
	static int Bit( uint flags )
	{
		for ( int i = 0; i < 32; i++ )
			if ( flags == 1u << i ) return i;
		return -1;
	}

	/// <summary>
	/// A place in some of the cells of a square that fits to itself on all sides, none nearer to another than a cell is wide.
	/// </summary>
	static Numerics.Vector2?[] Scatter()
	{
		var made = new Numerics.Vector2?[Pattern * Pattern];
		var random = new Random( 1 );
		foreach ( int cell in Enumerable.Range( 0, 40 * made.Length ).Select( _ => random.Next( made.Length ) ) )
		{
			if ( made[cell] is not null ) continue;
			int x = cell % Pattern, z = cell / Pattern;
			var at = new Numerics.Vector2( random.NextSingle(), random.NextSingle() );
			bool free = true;
			for ( int dz = -1; dz <= 1 && free; dz++ )
				for ( int dx = -1; dx <= 1 && free; dx++ )
					if ( made[(z + dz + Pattern) % Pattern * Pattern + (x + dx + Pattern) % Pattern] is { } other )
						free = (other + new Numerics.Vector2( dx, dz ) - at).LengthSquared() >= 1;
			if ( free ) made[cell] = at;
		}
		return made;
	}

	/// <summary>Everything that grows on a tile, by kind. For any thread; the same tile is always sown the same.</summary>
	public Dictionary<int, List<Transform>> Sow( int column, int row )
	{
		var grown = new Dictionary<int, List<Transform>>();
		float left = column * Tile, top = row * Tile;
		foreach ( int step in used )
		{
			float size = spacing[step];
			int right = (int)MathF.Floor( (left + Tile) / size ), bottom = (int)MathF.Floor( (top + Tile) / size );
			for ( int z = (int)MathF.Floor( top / size ); z <= bottom; z++ )
				for ( int x = (int)MathF.Floor( left / size ); x <= right; x++ )
				{
					if ( places[(z & Pattern - 1) * Pattern + (x & Pattern - 1)] is not { } place ) continue;
					float atX = (x + place.X) * size, atZ = (z + place.Y) * size;
					// A cell can reach over the edge; its plant belongs to the tile it stands on.
					if ( atX < left || atX >= left + Tile || atZ < top || atZ >= top + Tile ) continue;
					Grow( grown, step, atX, atZ, new Dice( x, z, step ) );
				}
		}
		return grown;
	}

	void Grow( Dictionary<int, List<Transform>> grown, int step, float x, float z, Dice dice )
	{
		int column = (int)((x / world.X + 0.5f) * side), row = (int)((z / world.Y + 0.5f) * side);
		if ( column < 0 || row < 0 || column >= side || row >= side ) return;
		int texel = row * side + column;
		// 0 is no meadow at all.
		int meadow = which[texel] - 1;
		float size = high is null ? 1 : high[texel] / 255f;
		if ( meadow < 0 || meadow >= meadows.Length || size <= 0 ) return;

		int from = steps[meadow][lush[texel]];
		if ( from == 0 ) return;
		uint all = 0;
		foreach ( var seed in meadows[meadow] )
			if ( seed.Step == step && seed.From == from ) all += seed.Share;
		if ( all == 0 ) return;
		uint left = (uint)MathF.Round( all * dice.Next() );
		foreach ( var seed in meadows[meadow] )
		{
			if ( seed.Step != step || seed.From != from ) continue;
			if ( left > seed.Share )
			{
				left -= seed.Share;
				continue;
			}
			if ( seed.Kind < 0 || ground.HeightAt( x, z ) is not { } height ) return;
			size *= seed.Smallest + (seed.Biggest - seed.Smallest) * dice.Next();
			if ( size <= 0 ) return;
			float turn = dice.Next() * MathF.Tau;
			if ( !grown.TryGetValue( looks[seed.Kind], out var list ) ) grown[looks[seed.Kind]] = list = new();
			list.Add( He2Space.Transform( new( x, height, z ), Leaning( x, z, height, leaning[seed.Kind] ) * Numerics.Quaternion.CreateFromAxisAngle( Numerics.Vector3.UnitY, turn ), new( size ) ) );
			return;
		}
	}

	/// <summary>Turns something upright so that it stands on the slope, wholly or in part.</summary>
	Numerics.Quaternion Leaning( float x, float z, float height, float part )
	{
		float dx = (ground.HeightAt( x + 1, z ) ?? height) - (ground.HeightAt( x - 1, z ) ?? height);
		float dz = (ground.HeightAt( x, z + 1 ) ?? height) - (ground.HeightAt( x, z - 1 ) ?? height);
		var up = Numerics.Vector3.Normalize( Numerics.Vector3.Lerp( Numerics.Vector3.UnitY, Numerics.Vector3.Normalize( new( -dx / 2, 1, -dz / 2 ) ), part ) );
		// The shortest way from straight up to there.
		return Numerics.Quaternion.Normalize( new( up.Z, 0, -up.X, 1 + up.Y ) );
	}

	/// <summary>Random numbers from 0 to 1 that are the same every time for a cell.</summary>
	struct Dice( int x, int z, int step )
	{
		uint state = Mixed( (uint)x * 0x9E3779B1 ^ Mixed( (uint)z * 0x85EBCA77 ^ (uint)step ) );

		public float Next() => (state = Mixed( state + 0x9E3779B9 )) / (float)uint.MaxValue;

		static uint Mixed( uint n )
		{
			n = (n ^ n >> 16) * 0x7FEB352D;
			n = (n ^ n >> 15) * 0x846CA68B;
			return n ^ n >> 16;
		}
	}
}
