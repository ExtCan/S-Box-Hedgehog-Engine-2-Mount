using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// The streaks a homing attack or a stomp leaves in the air: ribbons along the way he came, each at a place of its own around
/// the middle of his body. Drawn with the shader of the effects. Main thread.
/// </summary>
sealed class HedgehogTrail
{
	/// <summary>The game keeps the places of his last 32 frames, and draws through them and the middles between them.</summary>
	const float Memory = 32 / 60f;
	/// <summary>How far behind him the streaks have come up, and how far before their end they begin to go.</summary>
	const float Front = 2 * He2Space.Scale, Back = 3 * He2Space.Scale;
	/// <summary>Seconds until they are gone after the move. In footage of the game they still show after 0.13 s.</summary>
	const float Fade = 0.15f;

	readonly record struct Ribbon( Vector3 Offset, float Width, float Upper, float Lower );
	readonly record struct Place( Vector3 At, Rotation Turn, float Age );

	readonly List<Ribbon> ribbons = new();
	/// <summary>Where he was, the newest first, and the same as a curve with the way back to each place.</summary>
	readonly List<Place> places = new();
	readonly List<(Vector3 At, Rotation Turn, float Way)> curve = new();
	readonly EffectBuilder.Batch batch = new();
	readonly float longest;
	GpuParticle[] records = new GpuParticle[64];
	EffectDefinition look;
	float strength;

	/// <param name="numbers">The parameters all playable characters share.</param>
	/// <param name="texture">What the streaks are drawn with.</param>
	public HedgehogTrail( He2Mount host, PacArchive near, StageParameters numbers, string texture )
	{
		for ( int i = 0; numbers.Has( $"common.locus.data[{i}].width" ); i++ )
		{
			float Of( string field ) => numbers.Number( $"common.locus.data[{i}].{field}" );
			// Each a quarter further round than the one before; how far out and how far ahead is chance, in the game too.
			var offset = Rotation.FromRoll( i * 90 ) * Vector3.Up * Game.Random.Float( 0.1f, 0.4f ) + Vector3.Forward * Game.Random.Float( -1, 1 );
			ribbons.Add( new Ribbon( offset * He2Space.Scale, Of( "width" ) * He2Space.Scale, Of( "u0" ), Of( "u1" ) ) );
		}
		// Further than this from one frame to the next, and he didn't go there himself.
		longest = numbers.Number( "common.locus.data[0].distance", 10 ) * He2Space.Scale;
		_ = Load();
		async Task Load() => look = await EffectDefinition.Glow( host, near, texture );
	}

	/// <summary>Once a frame, after he was moved.</summary>
	/// <param name="on">He makes a move that leaves streaks.</param>
	/// <param name="at">The middle of his body.</param>
	/// <param name="seconds">The time that passed for him.</param>
	public void Step( Scene scene, bool on, Vector3 at, Rotation turn, float seconds )
	{
		// While they vanish they still follow him, such as along the rail a stomp ended on.
		if ( on || strength > 0 )
		{
			if ( on && strength < 1 || places.Count > 0 && places[0].At.Distance( at ) > longest ) places.Clear();
			turn = Along( at, turn );
			for ( int i = 1; i < places.Count; i++ ) places[i] = places[i] with { Age = places[i].Age + seconds };
			places.RemoveAll( p => p.Age > Memory );
			// One place for about every frame of the game: until then the newest just goes with him.
			if ( places.Count > 1 && places[1].Age < 0.75f / 60 ) places.RemoveAt( 0 );
			places.Insert( 0, new Place( at, turn, 0 ) );
		}
		strength = on ? 1 : MathF.Max( 0, strength - seconds / Fade );
		batch.Clear();
		if ( strength > 0 && places.Count > 1 && look is not null ) Draw();
		batch.Show( scene.SceneWorld, EffectLight.Of( scene ) );
	}

	/// <summary>The ribbons lie along his way, whatever he looks at: in a stomp he stays upright.</summary>
	Rotation Along( Vector3 at, Rotation turn )
	{
		if ( places.Count == 0 ) return turn;
		var way = at - places[0].At;
		if ( way.Length < 0.5f ) return places[0].Turn;
		turn = Rotation.FromToRotation( turn.Forward, way.Normal ) * turn;
		if ( places.Count == 1 ) places[0] = places[0] with { Turn = turn };
		return turn;
	}

	/// <summary>The way he came no longer counts: what is left of the streaks begins where he is now.</summary>
	public void Forget() => places.Clear();

	/// <summary>Removes them at once.</summary>
	public void Clear()
	{
		strength = 0;
		places.Clear();
		batch.Object?.Delete();
		batch.Object = null;
	}

	void Draw()
	{
		curve.Clear();
		for ( int i = 0; i < places.Count; i++ )
		{
			Bend( places[i].At, places[i].Turn );
			if ( i + 1 == places.Count ) break;
			var (before, after) = (places[Math.Max( i - 1, 0 )].At, places[Math.Min( i + 2, places.Count - 1 )].At);
			Bend( Vector3.CatmullRomSpline( before, places[i].At, places[i + 1].At, after, 0.5f ), Rotation.Slerp( places[i].Turn, places[i + 1].Turn, 0.5f ) );
		}
		float length = curve[^1].Way;
		if ( length <= 0 ) return;

		int count = 0, start = EffectTables.Reserve( curve.Count * ribbons.Count );
		if ( records.Length < curve.Count * ribbons.Count ) records = new GpuParticle[curve.Count * ribbons.Count * 2];
		foreach ( var ribbon in ribbons )
			for ( int i = 0; i < curve.Count; i++ )
			{
				var (at, turn, way) = curve[i];
				float older = curve[Math.Min( i + 1, curve.Count - 1 )].Way;
				float light = strength * Math.Clamp( way / Front, 0, 1 ) * Math.Clamp( (length - older) / Back, 0, 1 );
				var middle = at + turn * ribbon.Offset;
				var plain = new Vector4( 1, 0, 0, 1 );
				records[count] = new GpuParticle
				{
					Centre = new Vector4( middle, 0 ), X = new Vector4( turn.Up * ribbon.Width, look.Row ), Color1 = new Vector4( light, light, light, 1 ),
					Turn0 = plain, Turn1 = plain, TurnD = plain, ShiftD = new Vector4( 0, 0, 1, 1 ),
				};
				batch.Grow( middle, ribbon.Width );
				int here = start + count++;
				if ( i == 0 ) continue;
				float v0 = curve[i - 1].Way / length, v1 = way / length;
				batch.Corner( here - 1, 0.5f, 0, ribbon.Upper, v0 );
				batch.Corner( here - 1, -0.5f, 0, ribbon.Lower, v0 );
				batch.Corner( here, -0.5f, 0, ribbon.Lower, v1 );
				batch.Corner( here - 1, 0.5f, 0, ribbon.Upper, v0 );
				batch.Corner( here, -0.5f, 0, ribbon.Lower, v1 );
				batch.Corner( here, 0.5f, 0, ribbon.Upper, v1 );
			}
		if ( count == 0 ) return;
		EffectTables.Particles.SetData( records.AsSpan( 0, count ), start );
		look.KeepTextures( 512 );
	}

	void Bend( Vector3 at, Rotation turn ) => curve.Add( (at, turn, curve.Count == 0 ? 0 : curve[^1].Way + curve[^1].At.Distance( at )) );
}
