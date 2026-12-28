namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Text;

/// <summary>
/// Collision layer of a .btmesh shape or primitive (the exe's <c>HeightFieldConfigData::LayerType</c>, 32 values; names
/// in notes/gameplay.md 6.1). Level terrain uses 0..9 only: Solid* are walkable world collision, Through carries kill
/// and damage volumes, Camera blocks only the camera, SolidThrough holds the invisible air walls, Liquid is water.
/// </summary>
public enum CollisionLayer : uint
{
	None = 0,
	Solid = 1,
	Liquid = 2,
	Through = 3,
	Camera = 4,
	SolidOneway = 5,
	SolidThrough = 6,
	SolidTiny = 7,
	SolidDetail = 8,
	SolidMesh = 9,
	Land = 10,
	Rayblock = 11,
	Event = 12,
	RayblockEnemy = 13,
	EnemyBody = 14,
	Player = 15,
	Enemy = 16,
	ObjectBody = 17,
	Gimmick = 18,
	Dynamics = 19,
	Ring = 20,
	CharacterControl = 21,
	PlayerOnly = 22,
	DynamicsThrough = 23,
	EnemyOnly = 24,
	SensorPlayer = 25,
	SensorRing = 26,
	SensorGimmick = 27,
	SensorLand = 28,
	SensorAll = 29,
	SensorPlayerEnemy = 30,
	Reserved31 = 31,
}

/// <summary>
/// Surface material of a collision face (the exe's <c>::MaterialType</c>, 33 values; level.md calls it the surface
/// type): bits 24..31 of the per-face surface word. It drives footstep sounds/effects and hazards (Dead, DeadAnydir,
/// Damage, Lava), water (Water, Sea, MudWater on the Liquid layer) and invisible walls (Air).
/// </summary>
public enum CollisionMaterial : byte
{
	None = 0,
	Stone = 1,
	Earth = 2,
	Wood = 3,
	Grass = 4,
	Iron = 5,
	Sand = 6,
	Lava = 7,
	Glass = 8,
	Snow = 9,
	NoEntry = 10,
	Ice = 11,
	Water = 12,
	Sea = 13,
	Damage = 14,
	Dead = 15,
	Flower0 = 16,
	Flower1 = 17,
	Flower2 = 18,
	Air = 19,
	Deadleaves = 20,
	Wiremesh = 21,
	DeadAnydir = 22,
	DamageThrough = 23,
	DryGrass = 24,
	Relic = 25,
	Giant = 26,
	Gravel = 27,
	MudWater = 28,
	Wet3 = 29,
	Wet4 = 30,
	Wet1 = 31,
	Wet2 = 32,
}

/// <summary>
/// Surface attribute bits of a collision face: bits 0..23 of the per-face surface word (exe table of 22 names; bit 19 is
/// unnamed and unused). Common in SxSG: Unsupported (cannot be stood on), Loop (run on steep/inverted surfaces at
/// speed), Amoeba (Doom Morph), Decelerate, Slider, NotStand, Wall.
/// </summary>
[Flags]
public enum CollisionFlags : uint
{
	None = 0,
	NotStand = 1 << 0,
	Breakable = 1 << 1,
	Slider = 1 << 2,
	Unsupported = 1 << 3,
	ReflectLaser = 1 << 4,
	Loop = 1 << 5,
	Wall = 1 << 6,
	Slide = 1 << 7,
	Parkour = 1 << 8,
	Decelerate = 1 << 9,
	Movable = 1 << 10,
	Amoeba = 1 << 11,
	PressDead = 1 << 12,
	Rayblock = 1 << 13,
	Walljump = 1 << 14,
	PushBox = 1 << 15,
	StriderFloor = 1 << 16,
	GiantTower = 1 << 17,
	Localjump = 1 << 18,
	Unknown19 = 1 << 19,
	TestGrass = 1 << 20,
	TestWater = 1 << 21,
}

/// <summary>
/// The 32-bit surface word of a collision face or primitive: <c>material &lt;&lt; 24 | flags (24 bits)</c>.
/// </summary>
public readonly struct CollisionSurface : IEquatable<CollisionSurface>
{
	public readonly uint Value;

	public CollisionSurface( uint value ) => Value = value;

	public CollisionSurface( CollisionMaterial material, CollisionFlags flags ) => Value = (uint)material << 24 | (uint)flags & 0xFFFFFF;

	public CollisionMaterial Material => (CollisionMaterial)(Value >> 24);
	public CollisionFlags Flags => (CollisionFlags)(Value & 0xFFFFFF);

	public bool Has( CollisionFlags flag ) => (Value & (uint)flag) == (uint)flag;

	public bool Equals( CollisionSurface other ) => Value == other.Value;
	public override bool Equals( object obj ) => obj is CollisionSurface other && Equals( other );
	public override int GetHashCode() => (int)Value;
	public static bool operator ==( CollisionSurface a, CollisionSurface b ) => a.Value == b.Value;
	public static bool operator !=( CollisionSurface a, CollisionSurface b ) => a.Value != b.Value;

	/// <summary>e.g. <c>Iron|Loop</c> or <c>Air|NotStand,Unsupported</c>; unknown values print as numbers.</summary>
	public override string ToString()
	{
		var sb = new StringBuilder();
		var material = Material;
		sb.Append( material <= CollisionMaterial.Wet2 ? material.ToString() : $"material{(int)material}" );
		uint flags = Value & 0xFFFFFF;
		bool first = true;
		for ( int bit = 0; bit < 24; bit++ )
		{
			if ( (flags >> bit & 1) == 0 ) continue;
			sb.Append( first ? '|' : ',' );
			first = false;
			sb.Append( bit <= 21 ? ((CollisionFlags)(1u << bit)).ToString() : $"bit{bit}" );
		}
		return sb.ToString();
	}
}
