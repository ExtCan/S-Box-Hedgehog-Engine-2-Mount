using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>What the game uses a path for.</summary>
public enum StagePathKind
{
	/// <summary>A rail to grind on.</summary>
	Grind,
	/// <summary>Moves objects, or things flying through a dash ring.</summary>
	Object,
	/// <summary>Everything else: side-view sections, camera and quick-step lines.</summary>
	Guide,
}

/// <summary>A path of the stage. Objects find it by its name; anything can ride it.</summary>
[Title( "Stage Path" ), Group( "Hedgehog Engine 2" ), Icon( "timeline" )]
public sealed class StagePath : Component
{
	/// <summary>The name objects refer to it by, e.g. <c>SetPath_0010</c>.</summary>
	[Property] public string PathName { get; set; }
	[Property] public StagePathKind Kind { get; set; }
	[Property] public bool Closed { get; set; }

	/// <summary>Points in the space of this object, about a metre apart, with the direction away from the rail at each.</summary>
	[Property, Hide] public List<Vector3> Points { get; set; } = new();
	[Property, Hide] public List<Vector3> Ups { get; set; } = new();

	float[] distances;
	BBox bounds;

	protected override void OnEnabled()
	{
		if ( Kind == StagePathKind.Grind ) StageRails.Get( Scene )?.Add( this );
	}

	/// <summary>Makes the path a rail to grind on, or takes that away.</summary>
	internal void SetRail( bool on )
	{
		var rails = StageRails.Get( Scene );
		rails?.Remove( this );
		Kind = on ? StagePathKind.Grind : StagePathKind.Object;
		if ( on && Active ) rails?.Add( this );
	}

	protected override void OnDisabled() => StageRails.Get( Scene )?.Remove( this );

	void Measure()
	{
		if ( distances is not null && distances.Length == Points.Count ) return;
		distances = new float[Points.Count];
		for ( int i = 1; i < distances.Length; i++ ) distances[i] = distances[i - 1] + Points[i - 1].Distance( Points[i] );
		bounds = BBox.FromPoints( Points );
	}

	/// <summary>Length in units.</summary>
	public float Length
	{
		get
		{
			Measure();
			return distances.Length > 0 ? distances[^1] : 0;
		}
	}

	/// <summary>Place and direction (forward along the path, up away from it) at a distance from the start, in the world.</summary>
	public Transform At( float distance )
	{
		Measure();
		if ( Points.Count < 2 ) return WorldTransform;
		distance = Closed ? distance.UnsignedMod( Length ) : distance.Clamp( 0, Length );
		int i = Array.BinarySearch( distances, distance );
		if ( i < 0 ) i = ~i - 1;
		i = i.Clamp( 0, Points.Count - 2 );
		float span = distances[i + 1] - distances[i], t = span > 0 ? (distance - distances[i]) / span : 0;
		var ahead = Points[i + 1] - Points[i];
		var local = new Transform( Vector3.Lerp( Points[i], Points[i + 1], t ), Rotation.LookAt( ahead, Vector3.Lerp( Ups[i], Ups[i + 1], t ) ) );
		return WorldTransform.ToWorld( local );
	}

	/// <summary>
	/// The distance along the path nearest to a world position, or false if the path isn't within reach (units).
	/// </summary>
	public bool Nearest( Vector3 position, float reach, out float distance )
	{
		Measure();
		distance = 0;
		var local = WorldTransform.PointToLocal( position );
		if ( Points.Count < 2 || !bounds.Grow( reach ).Contains( local ) ) return false;
		float best = reach * reach;
		bool found = false;
		for ( int i = 0; i + 1 < Points.Count; i++ )
		{
			var along = Points[i + 1] - Points[i];
			float t = (Vector3.Dot( local - Points[i], along ) / MathF.Max( along.LengthSquared, 0.001f )).Clamp( 0, 1 );
			float off = (Points[i] + along * t - local).LengthSquared;
			if ( off >= best ) continue;
			(best, found) = (off, true);
			distance = distances[i] + (distances[i + 1] - distances[i]) * t;
		}
		return found;
	}

	/// <summary>Finds a path of the scene by name.</summary>
	public static StagePath Find( Scene scene, string name ) =>
		string.IsNullOrEmpty( name ) ? null : scene.GetAllComponents<StagePath>().FirstOrDefault( p => string.Equals( p.PathName, name, StringComparison.OrdinalIgnoreCase ) );

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Kind == StagePathKind.Grind ? Color.Cyan : Kind == StagePathKind.Object ? Color.Orange : Color.Gray;
		for ( int i = 0; i + 1 < Points.Count; i++ ) Gizmo.Draw.Line( Points[i], Points[i + 1] );
	}
}

/// <summary>The visible rail along a path: one short piece of the game repeated and bent to follow it, a cap at each end.</summary>
[Title( "Rail Model" ), Group( "Hedgehog Engine 2" ), Icon( "linear_scale" )]
public sealed class RailModel : Component, Component.ExecuteInEditor
{
	/// <summary>Length of one piece, metres: the game doesn't say, but the texture of the piece is undistorted at this length.</summary>
	const float DefaultPiece = 2;

	/// <summary>Mount path of the piece.</summary>
	[Property] public string Source { get; set; }

	/// <summary>Length of a piece in metres; not above zero means the usual one.</summary>
	[Property] public float PieceLength { get; set; }

	ModelRenderer renderer;

	protected override void OnEnabled() => _ = Show();

	protected override void OnDisabled()
	{
		renderer?.Destroy();
		renderer = null;
	}

	async Task Show()
	{
		if ( string.IsNullOrEmpty( Source ) || GetComponent<StagePath>( true ) is not { Points.Count: > 1 } path ) return;
		float length = path.Length;
		int count = Math.Max( 1, (int)MathF.Round( length / ((PieceLength > 0 ? PieceLength : DefaultPiece) * He2Space.Scale) ) );

		// Where the pieces meet, in the space of this object.
		var joints = new Transform[count + 1];
		for ( int i = 0; i <= count; i++ ) joints[i] = WorldTransform.ToLocal( path.At( MathF.Min( length * i / count, length - 0.01f ) ) );
		if ( path.Closed ) joints[count] = joints[0];

		var model = await ShapedModel.Make( Source, $"{Id}", geometry => Sweep( geometry, joints ) );
		if ( !this.IsValid() || !Active || model is null || renderer.IsValid() ) return;
		renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotSaved;
		renderer.Model = model;
	}

	/// <summary>
	/// The piece is a flat outline (sideways and up) drawn twice: one copy stays at the start, the other hangs on the bone
	/// <c>Cos_top</c>, which the game moves to the start of the next piece.
	/// </summary>
	static void Sweep( He2Geometry geometry, Transform[] joints )
	{
		var top = ShapedModel.BonesUnder( geometry, "Cos_top" );
		foreach ( var part in geometry.Parts )
		{
			var vertices = part.Vertices.ToArray();
			var indices = part.Indices.ToArray();
			part.Vertices.Clear();
			part.Indices.Clear();
			for ( int i = 0; i + 1 < joints.Length; i++ )
			{
				int first = part.Vertices.Count;
				foreach ( var v in vertices )
				{
					float t = ShapedModel.WeightOn( v, top );
					// Model axes in this engine: x = the game's Z (up here), y = its X (sideways), z = its Y (along).
					Vector3 Turn( Transform joint, Vector3 a ) => joint.Rotation * new Vector3( a.z, -a.y, a.x );
					Vector3 Place( Transform joint ) => joint.Position + Turn( joint, v.Position );
					Vector3 Bend( Vector3 a ) => Vector3.Lerp( Turn( joints[i], a ), Turn( joints[i + 1], a ), t ).Normal;
					part.Vertices.Add( v with
					{
						Position = Vector3.Lerp( Place( joints[i] ), Place( joints[i + 1] ), t ),
						Normal = Bend( v.Normal ),
						Tangent = new Vector4( Bend( new Vector3( v.Tangent.x, v.Tangent.y, v.Tangent.z ) ), v.Tangent.w ),
					} );
				}
				foreach ( var index in indices ) part.Indices.Add( first + index );
			}
		}
	}
}
