namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;

/// <summary>Which point-cloud file kind placed an instance (it decides how the resource name resolves).</summary>
public enum PointCloudKind
{
	/// <summary><c>.pcmodel</c>: terrain-models and models.</summary>
	Model,
	/// <summary><c>.pccol</c>: collision meshes.</summary>
	Collision,
	/// <summary><c>.pcrt</c>: local lights.</summary>
	Light,
}

/// <summary>How a placed model is meant to be drawn, from its resource name.</summary>
public enum PointCloudModelUse
{
	/// <summary>A normal visible model.</summary>
	Render,
	/// <summary><c>*_ins_shadow</c>: a shadow-caster proxy (1 LOD, material m_shadow_mat) sharing the transform of its
	/// visible <c>*_noshadow_ins</c> twin. Render it shadows-only, or skip it.</summary>
	ShadowOnly,
	/// <summary><c>*_occluder*</c>: occlusion-culling geometry (material m_occluder_mat). Never render.</summary>
	Occluder,
}

/// <summary>
/// The game's rules for turning point-cloud resource names into files (verified on every table stage: 0 unresolved
/// among 56,445 instances). Pure functions: the caller passes a <c>find</c> delegate that looks a file name
/// (<c>name.ext</c>) up the way the stage loads archives (closure order, first archive wins, case-insensitive) and
/// returns its entry or null.
/// <list type="bullet">
/// <item>.pcmodel: <c>&lt;resource&gt;.terrain-model</c>, else <c>&lt;resource&gt;.model</c>;</item>
/// <item>.pccol: <c>&lt;resource&gt;.btmesh</c>, else <c>&lt;resource&gt;_col.btmesh</c> (the usual case for props);</item>
/// <item>.pcrt: <c>&lt;resource&gt;.light</c>.</item>
/// </list>
/// </summary>
public static class LevelResources
{
	public const string TerrainModelExtension = "terrain-model";
	public const string ModelExtension = "model";
	public const string CollisionExtension = "btmesh";
	public const string LightExtension = "light";

	/// <summary>The point-cloud kind of a file extension (<c>pcmodel</c>, <c>pccol</c>, <c>pcrt</c>; with or without the
	/// dot), or null for other extensions.</summary>
	public static PointCloudKind? KindOfExtension( string extension )
	{
		var ext = extension?.TrimStart( '.' );
		if ( string.Equals( ext, "pcmodel", StringComparison.OrdinalIgnoreCase ) ) return PointCloudKind.Model;
		if ( string.Equals( ext, "pccol", StringComparison.OrdinalIgnoreCase ) ) return PointCloudKind.Collision;
		if ( string.Equals( ext, "pcrt", StringComparison.OrdinalIgnoreCase ) ) return PointCloudKind.Light;
		return null;
	}

	/// <summary>The file names a resource may resolve to, in priority order.</summary>
	public static IReadOnlyList<string> Candidates( PointCloudKind kind, string resource ) => kind switch
	{
		PointCloudKind.Model => new[] { resource + "." + TerrainModelExtension, resource + "." + ModelExtension },
		PointCloudKind.Collision => new[] { resource + "." + CollisionExtension, resource + "_col." + CollisionExtension },
		_ => new[] { resource + "." + LightExtension },
	};

	/// <summary>The first candidate file <paramref name="find"/> returns, or null if none exists.</summary>
	public static T Resolve<T>( PointCloudKind kind, string resource, Func<string, T> find ) where T : class
	{
		if ( string.IsNullOrEmpty( resource ) ) return null;
		foreach ( var name in Candidates( kind, resource ) )
			if ( find( name ) is { } hit ) return hit;
		return null;
	}

	/// <summary>A .pcmodel resource: <c>&lt;res&gt;.terrain-model</c>, else <c>&lt;res&gt;.model</c>.</summary>
	public static T ResolveModel<T>( string resource, Func<string, T> find ) where T : class => Resolve( PointCloudKind.Model, resource, find );

	/// <summary>A .pccol resource: <c>&lt;res&gt;.btmesh</c>, else <c>&lt;res&gt;_col.btmesh</c>.</summary>
	public static T ResolveCollision<T>( string resource, Func<string, T> find ) where T : class => Resolve( PointCloudKind.Collision, resource, find );

	/// <summary>A .pcrt resource: <c>&lt;res&gt;.light</c>.</summary>
	public static T ResolveLight<T>( string resource, Func<string, T> find ) where T : class => Resolve( PointCloudKind.Light, resource, find );

	/// <summary>True for occlusion-culling geometry (<c>*_occluder*</c>, e.g. <c>w01a11_s55_occluder_001</c>): never render.</summary>
	public static bool IsOccluder( string resource ) =>
		resource != null && resource.Contains( "_occluder", StringComparison.OrdinalIgnoreCase );

	/// <summary>True for shadow-caster proxies (<c>*_ins_shadow</c>): draw shadows only, or skip.</summary>
	public static bool IsShadowProxy( string resource ) =>
		resource != null && resource.EndsWith( "_ins_shadow", StringComparison.OrdinalIgnoreCase );

	/// <summary>How a .pcmodel resource is meant to be drawn.</summary>
	public static PointCloudModelUse ModelUse( string resource ) =>
		IsOccluder( resource ) ? PointCloudModelUse.Occluder : IsShadowProxy( resource ) ? PointCloudModelUse.ShadowOnly : PointCloudModelUse.Render;

	/// <summary>
	/// The sector of a point-cloud file or instance name: the NN of <c>_sNN_</c> (<c>w01a11_s15_place_near</c> → 15), or
	/// -1. Sector ids are what .svcol filters switch.
	/// </summary>
	public static int SectorOf( string name )
	{
		if ( name == null ) return -1;
		for ( int i = 0; i + 4 < name.Length; i++ )
		{
			if ( name[i] == '_' && name[i + 1] == 's' && char.IsAsciiDigit( name[i + 2] ) && char.IsAsciiDigit( name[i + 3] ) && name[i + 4] == '_' )
				return (name[i + 2] - '0') * 10 + (name[i + 3] - '0');
		}
		return -1;
	}
}
