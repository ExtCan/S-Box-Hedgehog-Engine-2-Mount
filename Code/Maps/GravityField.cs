using System;

namespace HedgehogEngine2;

/// <summary>
/// A part of a stage with a gravity of its own. Space Colony ARK's green floors stand upright, and near them down is towards
/// them, so that one runs up them as if they lay flat. Only characters of the game feel it: an ordinary player's movement
/// knows no other down.
/// </summary>
[Title( "Gravity Field" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "swap_vert" )]
public sealed class GravityField : StageGimmick
{
	protected override void Begin() => IsOn = P.Flag( "defaultON" );

	public override void Signal( StageSignal signal ) => IsOn = signal == StageSignal.On;

	/// <summary>The field a place is in, the most important one where several meet, or null. Up is the box's own up.</summary>
	public static GravityField At( Scene scene, Vector3 place )
	{
		GravityField best = null;
		foreach ( var field in scene.GetAllComponents<GravityField>() )
			if ( field.IsOn && field.Holds( place ) && (best is null || field.P.Whole( "prio" ) > best.P.Whole( "prio" )) ) best = field;
		return best;
	}

	bool Holds( Vector3 place )
	{
		var at = WorldTransform.PointToLocal( place ) / (M / 2);
		return MathF.Abs( at.y ) <= P.Number( "x" ) && MathF.Abs( at.z ) <= P.Number( "y" ) && MathF.Abs( at.x ) <= P.Number( "z" );
	}
}
