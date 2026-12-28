using System;
using HedgehogEngine2.Formats.Animation;

namespace HedgehogEngine2;

/// <summary>
/// Shows the animations that come with a clip: which parts are visible, where the eyes look (their textures slide) and how
/// materials change. Works on copies of the materials, so two characters never share a glance.
/// </summary>
sealed class SideAnimations( SkinnedModelRenderer renderer ) : IDisposable
{
	readonly Dictionary<string, He2MaterialMotion[]> materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, int> groups = new( StringComparer.OrdinalIgnoreCase );
	SideAnimation[] showing;
	bool changed;

	/// <summary>Puts everything where it is at a moment of the clip.</summary>
	public void Show( SideAnimation[] animations, float seconds )
	{
		if ( !renderer.IsValid() ) return;
		if ( animations != showing )
		{
			// Nothing says what the last clip's parts do now, so they go back to how the model starts.
			if ( changed ) Reset();
			showing = animations;
		}
		if ( animations is null ) return;
		foreach ( var (kind, file) in animations )
			foreach ( var animation in file.Animations )
			{
				float frame = animation.FrameAt( seconds, false );
				if ( kind == MirageAnimationKind.Visibility ) SetVisible( animation.Name, animation.SampleVisible( frame ) );
				else SetMaterial( kind, file, animation, frame );
			}
	}

	void SetVisible( string part, bool visible )
	{
		if ( !groups.TryGetValue( part, out int group ) )
		{
			// Files write both Mesh_MouthR and Mesh_MouthR_vis.
			var found = renderer.Model.Parts.All.FirstOrDefault( p => p.Name.Equals( part, StringComparison.OrdinalIgnoreCase ) || p.Name.Equals( part + "_vis", StringComparison.OrdinalIgnoreCase ) );
			groups[part] = group = found?.Index ?? -1;
		}
		if ( group < 0 ) return;
		// The choice that shows the part is the first one, except for parts that start hidden.
		var name = renderer.Model.Parts.All.First( p => p.Index == group ).Name;
		int choice = visible == He2Models.StartsHidden( name, renderer.Model.Parts.All.Select( p => p.Name ) ) ? 1 : 0;
		if ( renderer.GetBodyGroup( group ) != choice ) renderer.SetBodyGroup( group, choice );
		changed = true;
	}

	/// <summary>Moves this renderer's own copy of a material, everywhere the model uses it.</summary>
	void SetMaterial( MirageAnimationKind kind, MirageAnimationFile file, MirageAnimation animation, float frame )
	{
		if ( file.Target is null ) return;
		if ( !materials.TryGetValue( file.Target, out var copies ) ) materials[file.Target] = copies = He2MaterialMotion.CopyFor( renderer, OwnName( file.Target ) );
		foreach ( var copy in copies ) copy.Show( kind, animation, frame );
		changed |= copies.Length > 0;
	}

	/// <summary>
	/// The model's own material for one that a clip names. Who plays the clips of somebody else has eyes too, only under his
	/// own name: <c>chr_shadow_eyeL</c> is <c>chr_sonic_eyeL</c> on Sonic.
	/// </summary>
	string OwnName( string material )
	{
		int second = material.IndexOf( '_', material.IndexOf( '_' ) + 1 );
		if ( second < 0 ) return material;
		string alike = null;
		for ( int i = 0; i < renderer.Materials.Count; i++ )
		{
			if ( renderer.Materials.GetOriginal( i )?.Name is not { } path || path.IndexOf( ".vmat", StringComparison.OrdinalIgnoreCase ) is not (int end and > 0) ) continue;
			var name = path[(path.LastIndexOf( '/', end ) + 1)..end];
			if ( name.Equals( material, StringComparison.OrdinalIgnoreCase ) ) return material;
			if ( name.EndsWith( material[second..], StringComparison.OrdinalIgnoreCase ) ) alike ??= name;
		}
		return alike ?? material;
	}

	void Reset()
	{
		changed = false;
		foreach ( int group in groups.Values )
			if ( group >= 0 ) renderer.SetBodyGroup( group, 0 );
		foreach ( var copy in materials.Values.SelectMany( m => m ) ) renderer.Materials.SetOverride( copy.Index, null );
		materials.Clear();
	}

	public void Dispose()
	{
		if ( renderer.IsValid() && changed ) Reset();
	}
}
