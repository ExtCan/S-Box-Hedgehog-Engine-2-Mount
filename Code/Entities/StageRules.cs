using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

/// <summary>
/// The numbers of the game's own player that stage objects need (gravity of a jump, rail speeds, what a hit costs), read
/// from its <c>player_common.rfl</c>. Units, not metres.
/// </summary>
public sealed class StageRules
{
	/// <summary>Pull on someone who jumps or falls, units per second squared.</summary>
	public float Gravity { get; private init; }

	/// <summary>
	/// Pull on whoever a spring, ring or board throws. The game's code sets it to 35 m/s2 for as long as such a flight lasts,
	/// whatever the player's own is; it is in no file. A spring's height is its steady part plus speed * speed / 70.
	/// </summary>
	public const float LaunchGravity = 35 * He2Space.Scale;

	public float JumpSpeed { get; private init; }
	public float GrindSpeed { get; private init; }
	public float GrindMaxSpeed { get; private init; }
	public float GrindAcceleration { get; private init; }
	public float GrindBrake { get; private init; }
	/// <summary>How strongly a slope speeds up someone on a rail.</summary>
	public float GrindGravity { get; private init; }
	/// <summary>How near a ring has to be, from the middle of the player.</summary>
	public float RingReach { get; private init; }
	public int MaxRings { get; private init; }
	/// <summary>Seconds without further damage after a hit.</summary>
	public float SafeTime { get; private init; }
	public float KnockBack { get; private init; }
	public float KnockUp { get; private init; }

	static StageRules current;

	/// <summary>The rules of the mounted game.</summary>
	public static StageRules Current => current ??= Read( He2Mount.Find( "shadowgenerations" ) );

	internal static void Clear() => current = null;

	static StageRules Read( He2Mount host )
	{
		var entry = host?.Library.Get( "character/playercommon" )?.Find( "player_common", "rfl" );
		var p = new StageParameters( entry is null ? "" : StageParameters.Write( RflFile.Read( entry, SxsgTemplates.Get() ).Root ) );
		// The second numbers only count when the file can't be found.
		float Metres( string name, float fallback ) => p.Number( "forwardView." + name, fallback ) * He2Space.Scale;
		return new StageRules
		{
			Gravity = Metres( "jump.gravitySize", 30 ),
			JumpSpeed = Metres( "jump.force", 12 ),
			GrindSpeed = Metres( "grind.speed", 20 ),
			GrindMaxSpeed = Metres( "grind.maxSpeed", 60 ),
			GrindAcceleration = Metres( "grind.acceleForce", 100 ),
			GrindBrake = Metres( "grind.overSpeedBrake", 10 ),
			GrindGravity = Metres( "grind.gravityForce", 5 ),
			RingReach = Metres( "common.collectRingRange", 0.8f ),
			MaxRings = p.Whole( "forwardView.common.capacityRings", 999 ),
			SafeTime = p.Number( "forwardView.damage.common.invincibleTime", 1.5f ),
			KnockBack = Metres( "damage.normal.initialHorzSpeed", 10 ),
			KnockUp = Metres( "damage.normal.initialVertSpeed", 10 ),
		};
	}
}
