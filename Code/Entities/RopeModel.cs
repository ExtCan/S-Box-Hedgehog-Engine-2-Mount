using System;
using HedgehogEngine2.Formats.Materials;

namespace HedgehogEngine2;

/// <summary>
/// The rope of a jump rope. The game has no model for it: it makes one while it runs, from a few points and the rope
/// textures of Kingdom Valley. This does the same, and moves the mesh when the points move.
/// </summary>
[Title( "Rope" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "linear_scale" )]
public sealed class RopeModel : Component, Component.ExecuteInEditor
{
	/// <summary>Metres from one end to the other, along the object's left.</summary>
	[Property] public float Length { get; set; } = 10;

	/// <summary>How thick it is, metres. An estimate; the game's number is only in its code.</summary>
	[Property] public float Thickness { get; set; } = 0.1f;

	/// <summary>Points of the rope, their number as in the game.</summary>
	public const int Joints = 32;
	const int Sides = 8;

	/// <summary>Metres of rope one picture covers; chosen so that its strands look round.</summary>
	const float Picture = 1;

	readonly Vector3[] points = new Vector3[Joints];
	readonly List<He2Vertex> vertices = new();
	Mesh mesh;
	ModelRenderer renderer;

	protected override void OnEnabled()
	{
		Straighten();
		_ = Show();
	}

	protected override void OnDisabled()
	{
		renderer?.Destroy();
		(renderer, mesh) = (null, null);
	}

	void Straighten()
	{
		for ( int i = 0; i < Joints; i++ ) points[i] = new Vector3( 0, Length * He2Space.Scale * ((float)i / (Joints - 1) - 0.5f), 0 );
	}

	/// <summary>Bends the rope: how high each point is, in units, by its way along the rope from -1 to 1.</summary>
	public void Bend( Func<float, float> height )
	{
		for ( int i = 0; i < Joints; i++ ) points[i].z = height( 2f * i / (Joints - 1) - 1 );
		if ( mesh is null || !mesh.IsValid ) return;
		Fill();
		mesh.SetVertexBufferData( vertices );
	}

	async Task Show()
	{
		if ( He2Mount.Find( "shadowgenerations" ) is not { } mount ) return;
		var near = mount.Library.Get( "stage/w03_common" );
		// The stages have a material for the same kind of rope; the object brings its own pictures for it.
		var plain = await mount.LoadMaterial( near, "m03_kdv_rope01_dfsp_r_ih1", MeshRenderSlot.Opaque );
		var material = plain.CreateCopy();
		foreach ( var (field, name) in new[] { ("Color", "abd"), ("Normal", "nrm"), ("Prm", "prm") } )
			if ( mount.FindTexture( near, $"w03_kdv_rope01_dfsp_r_sf1_{name}" ) is { } loader && await loader.GetOrCreate() is Texture picture ) material.Set( field, picture );
		if ( !this.IsValid() || !Active || renderer.IsValid() ) return;

		Fill();
		float half = Length * He2Space.Scale / 2;
		var indices = new List<int>();
		for ( int i = 0; i + 1 < Joints; i++ )
			for ( int s = 0; s < Sides; s++ )
			{
				int a = i * (Sides + 1) + s, b = a + Sides + 1;
				indices.AddRange( [a, a + 1, b, b, a + 1, b + 1] );
			}
		// Room for the deepest bend.
		mesh = new Mesh( material ) { Bounds = new BBox( new Vector3( -20, -half, -6 * He2Space.Scale ), new Vector3( 20, half, He2Space.Scale ) ) };
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		renderer = AddComponent<ModelRenderer>();
		renderer.Flags |= ComponentFlags.NotSaved;
		renderer.Model = Model.Builder.AddMesh( mesh ).Create();
	}

	void Fill()
	{
		vertices.Clear();
		float along = 0;
		for ( int i = 0; i < Joints; i++ )
		{
			if ( i > 0 ) along += points[i].Distance( points[i - 1] );
			var way = (points[Math.Min( i + 1, Joints - 1 )] - points[Math.Max( i - 1, 0 )]).Normal;
			var up = Vector3.Cross( Vector3.Forward, way ).Normal;
			for ( int s = 0; s <= Sides; s++ )
			{
				float turn = MathF.Tau * s / Sides;
				var normal = Vector3.Forward * MathF.Cos( turn ) + up * MathF.Sin( turn );
				vertices.Add( new He2Vertex
				{
					Position = points[i] + normal * (Thickness / 2 * He2Space.Scale),
					Normal = normal,
					Tangent = new Vector4( Vector3.Cross( way, normal ), 1 ),
					Uv = new Vector2( (float)s / Sides, along / (Picture * He2Space.Scale) ),
					Color = Color32.White,
				} );
			}
		}
	}
}
