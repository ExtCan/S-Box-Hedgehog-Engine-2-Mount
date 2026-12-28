using System;
using HedgehogEngine2.Formats.Level;

namespace HedgehogEngine2;

// A stage is cut into numbered sectors (the _sNN_ in its file names). Its .svcol boxes say which of them are there while
// the player is inside: without that, far parts of the run hang in the sky of the near ones.

/// <summary>A box of a stage inside which some of its sectors are there and the others are not.</summary>
public sealed class StageSectorArea
{
	[Property] public Transform Place { get; set; }

	/// <summary>Half the size, along the box's own axes.</summary>
	[Property] public Vector3 Size { get; set; }

	[Property] public int Priority { get; set; }

	/// <summary>The numbers of the sectors that are there.</summary>
	[Property] public List<int> Sectors { get; set; } = new();

	public bool Contains( Vector3 at )
	{
		var local = Place.PointToLocal( at );
		return MathF.Abs( local.x ) <= Size.x && MathF.Abs( local.y ) <= Size.y && MathF.Abs( local.z ) <= Size.z;
	}
}

/// <summary>Marks the part of a stage that belongs to one sector.</summary>
[Title( "Stage Sector" ), Category( "Hedgehog Engine 2" ), Icon( "grid_view" )]
public sealed class StageSector : Component
{
	[Property] public int Number { get; set; }
}

/// <summary>
/// Shows the sectors the game shows at the place the camera is. Outside every box the last choice stays. What is solid
/// stays solid: only what is seen and the lamps go.
/// </summary>
[Title( "Stage Sectors" ), Category( "Hedgehog Engine 2" ), Icon( "visibility" )]
public sealed class StageSectors : Component, Component.ExecuteInEditor
{
	[Property] public List<StageSectorArea> Areas { get; set; } = new();

	/// <summary>Shows the whole stage wherever the camera is.</summary>
	[Property] public bool ShowAll { get; set; }

	List<StageSector> parts;
	readonly HashSet<int> shown = new();
	bool all = true;

	protected override void OnUpdate()
	{
		if ( Game.IsPlaying && Scene.Camera is { } camera ) Look( camera.WorldPosition );
	}

	protected override void OnDisabled() => Show( null );

	/// <summary>Shows what is there for an eye at a place.</summary>
	public void Look( Vector3 eye )
	{
		if ( ShowAll )
		{
			Show( null );
			return;
		}
		int best = int.MinValue;
		var there = new HashSet<int>();
		foreach ( var area in Areas )
		{
			if ( area.Priority < best || !area.Contains( eye ) ) continue;
			if ( area.Priority > best ) there.Clear();
			best = area.Priority;
			there.UnionWith( area.Sectors );
		}
		if ( best != int.MinValue ) Show( there );
	}

	/// <summary>The sectors with these numbers, or all of them for null.</summary>
	void Show( HashSet<int> numbers )
	{
		if ( numbers is null ? all : !all && shown.SetEquals( numbers ) ) return;
		parts ??= GameObject.GetComponentsInChildren<StageSector>( true ).ToList();
		all = numbers is null;
		shown.Clear();
		if ( numbers is not null ) shown.UnionWith( numbers );
		foreach ( var part in parts )
			if ( part.IsValid() ) part.GameObject.Enabled = all || shown.Contains( part.Number );
	}
}

/// <summary>Reads a stage's sector boxes and marks its parts.</summary>
sealed class StageSectorData
{
	readonly List<StageSectorArea> areas = new();

	/// <summary>Any thread.</summary>
	public StageSectorData( StageBuild stage )
	{
		const byte Box = 2;
		foreach ( var entry in stage.OfExtension( "svcol" ) )
			foreach ( var shape in stage.Read( entry, d => SectorVisibilityFile.Read( d ) )?.Shapes ?? [] )
			{
				if ( shape.Shape != Box ) continue;
				areas.Add( new()
				{
					Place = He2Space.Transform( shape.Position, shape.Rotation ),
					Size = He2Space.ScaleFactors( shape.HalfExtents ) * He2Space.Scale,
					Priority = shape.Priority,
					Sectors = shape.GroundSectorFilters.Where( f => f.Enabled ).Select( f => (int)f.SectorId ).ToList(),
				} );
			}
	}

	/// <summary>The sector a file belongs to by its name (w04a10_s45_place_far), or null.</summary>
	static int? NumberOf( string name )
	{
		for ( int i = name.IndexOf( "_s", StringComparison.Ordinal ); i >= 0; i = name.IndexOf( "_s", i + 1, StringComparison.Ordinal ) )
			if ( i + 4 <= name.Length && char.IsDigit( name[i + 2] ) && char.IsDigit( name[i + 3] ) && (i + 4 == name.Length || name[i + 4] == '_') )
				return (name[i + 2] - '0') * 10 + name[i + 3] - '0';
		return null;
	}

	/// <summary>Marks the scenery and lamps of each sector under a stage's root.</summary>
	public void Place( GameObject root )
	{
		if ( areas.Count == 0 ) return;
		foreach ( var group in root.Children.Where( c => c.Name is "Scenery" or "Light" ) )
			foreach ( var part in group.Children )
				if ( NumberOf( part.Name ) is { } number ) part.AddComponent<StageSector>().Number = number;
		root.AddComponent<StageSectors>().Areas = areas;
	}
}
