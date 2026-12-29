using System;
using HedgehogEngine2.Formats.Materials;

namespace HedgehogEngine2;

/// <summary>
/// The mouth of Sonic and Shadow is modelled on the right cheek only. The games' shader mirrors that piece of the model to the
/// left one while that is the side one sees. Here the bones it hangs on do it.
/// </summary>
sealed class TurningMouth
{
	/// <summary>The bone the games mirror by. It doesn't move on the face.</summary>
	const string Middle = "MouthR_Reference";

	/// <summary>How far past the middle of the face the camera has to be until the mouth changes sides, as a share of its distance. By eye.</summary>
	const float Enough = 0.03f;

	static readonly Rotation HalfTurn = new( 0, 1, 0, 0 );

	readonly int middle;
	readonly int[] bones;
	readonly Transform modelled; // in model space, where the middle of the face is y = 0
	bool left;

	TurningMouth( int middle, List<(string Name, int Parent, Transform Place)> all )
	{
		this.middle = middle;
		modelled = all[middle].Place.WithScale( 1 );
		bones = Enumerable.Range( 0, all.Count ).Where( i => all[i].Name.StartsWith( "MouthR_" ) ).ToArray();
	}

	/// <summary>Null for everyone whose mouth stays where it is. Knuckles has bones of the same names, only the shader tells. Any thread.</summary>
	public static TurningMouth Of( He2Mount mount, string archive, string[] materials, List<(string Name, int Parent, Transform Place)> bones )
	{
		int middle = bones.FindIndex( b => b.Name == Middle );
		bool turns = middle >= 0 && materials.Where( m => m.Contains( "mouth" ) ).Any( m => mount.Library.Resolve( mount.Library.Get( archive ), m, "material" ) is { } file && MaterialFile.Read( file.Read(), file.Name ).ShaderName.StartsWith( "ChrMouthFlip" ) );
		return turns ? new TurningMouth( middle, bones ) : null;
	}

	/// <summary>
	/// Shadow's nose hangs on the same bones, but it is a piece of its own and only drawn from outside. Mirrored that would be its
	/// inside, so it is drawn from both. Main thread.
	/// </summary>
	public static void KeepNose( ModelRenderer renderer )
	{
		var materials = renderer.Materials;
		for ( int i = 0; i < materials.Count; i++ )
		{
			if ( materials.GetOriginal( i ) is not { } original || original.Name?.Contains( "_parts.vmat" ) != true ) continue;
			var copy = original.CreateCopy();
			copy.SetFeature( "F_RENDER_BACKFACES", 1 );
			materials.SetOverride( i, copy );
		}
	}

	/// <summary>Changes a pose in model space so that the mouth is on the side of the eye that looks, also in model space.</summary>
	public void Apply( Transform[] pose, Vector3 eye )
	{
		// How the head moved from where it was modelled.
		var face = pose[middle].ToWorld( modelled.ToLocal( Transform.Zero ) );
		var at = face.PointToLocal( eye );
		if ( MathF.Abs( at.y ) > at.Length * Enough ) left = at.y > 0;
		if ( !left ) return;
		foreach ( int bone in bones )
		{
			// Mirrored at y = 0: a scale of -1 mirrors at a point, and half a turn about y makes that a mirror at a plane.
			var on = face.ToLocal( pose[bone] );
			pose[bone] = face.ToWorld( new Transform( on.Position.WithY( -on.Position.y ), HalfTurn * on.Rotation, -on.Scale ) );
		}
	}
}
