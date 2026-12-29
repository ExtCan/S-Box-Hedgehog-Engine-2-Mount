namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

/// <summary>
/// Member type ids of the HE2 reflection system: the ucsl "rangers" type set, used by Frontiers and Shadow Generations.
/// The id is stored in <c>RflClassMember.type</c> (and <c>subType</c> for enums, flags and arrays) inside the game exe.
/// Sizes and alignments: see <see cref="RflMemberTypes"/>.
/// </summary>
public enum RflMemberType : byte
{
	Void = 0,
	Bool = 1,
	Sint8 = 2,
	Uint8 = 3,
	Sint16 = 4,
	Uint16 = 5,
	Sint32 = 6,
	Uint32 = 7,
	Sint64 = 8,
	Uint64 = 9,
	Float = 10,

	/// <summary>x, y (8 bytes, align 4).</summary>
	Vector2 = 11,

	/// <summary>x, y, z plus 4 pad bytes (16 bytes, align 16).</summary>
	Vector3 = 12,

	Vector4 = 13,

	/// <summary>x, y, z, w.</summary>
	Quaternion = 14,

	/// <summary>An affine matrix stored as 16 floats (4 x Vector4), like <see cref="Matrix44"/>.</summary>
	Matrix34 = 15,

	Matrix44 = 16,

	/// <summary>A raw 64-bit pointer (unused by Shadow Generations).</summary>
	Pointer = 17,

	/// <summary><c>csl::ut::MoveArray&lt;T&gt;</c>: <c>T* data; u64 count; u64 capacity; IAllocator*</c> (32 bytes).</summary>
	Array = 18,

	/// <summary>A 16-byte array <c>{T* data; u64 count}</c> (unused by Shadow Generations; layout assumed).</summary>
	SimpleArray = 19,

	/// <summary>An integer of the member's sub type, named by the member's enum.</summary>
	Enum = 20,

	/// <summary>A nested struct (the member's class), laid out inline.</summary>
	Struct = 21,

	/// <summary>A bit set stored as an integer of the member's sub type.</summary>
	Flags = 22,

	/// <summary><c>const char*</c>.</summary>
	CString = 23,

	/// <summary><c>csl::ut::VariableString</c>: <c>char* str; IAllocator*</c> (16 bytes).</summary>
	String = 24,

	/// <summary><c>hh::game::ObjectId</c>: 16 bytes, a GUID in Windows byte order.</summary>
	ObjectIdV2 = 25,

	/// <summary>x, y, z without padding (12 bytes, align 4).</summary>
	Position = 26,

	/// <summary>Bytes a, b, g, r in memory.</summary>
	ColorByteAbgr = 27,

	/// <summary>Floats a, b, g, r in memory.</summary>
	ColorFloatAbgr = 28,
}

/// <summary>Names (as in ucsl and the template files), sizes and alignments of <see cref="RflMemberType"/>.</summary>
public static class RflMemberTypes
{
	/// <summary>The template-file name of a type id, e.g. <c>OBJECT_ID_V2</c>.</summary>
	public static string Name( RflMemberType type ) => type switch
	{
		RflMemberType.Void => "VOID",
		RflMemberType.Bool => "BOOL",
		RflMemberType.Sint8 => "SINT8",
		RflMemberType.Uint8 => "UINT8",
		RflMemberType.Sint16 => "SINT16",
		RflMemberType.Uint16 => "UINT16",
		RflMemberType.Sint32 => "SINT32",
		RflMemberType.Uint32 => "UINT32",
		RflMemberType.Sint64 => "SINT64",
		RflMemberType.Uint64 => "UINT64",
		RflMemberType.Float => "FLOAT",
		RflMemberType.Vector2 => "VECTOR2",
		RflMemberType.Vector3 => "VECTOR3",
		RflMemberType.Vector4 => "VECTOR4",
		RflMemberType.Quaternion => "QUATERNION",
		RflMemberType.Matrix34 => "MATRIX34",
		RflMemberType.Matrix44 => "MATRIX44",
		RflMemberType.Pointer => "POINTER",
		RflMemberType.Array => "ARRAY",
		RflMemberType.SimpleArray => "SIMPLE_ARRAY",
		RflMemberType.Enum => "ENUM",
		RflMemberType.Struct => "STRUCT",
		RflMemberType.Flags => "FLAGS",
		RflMemberType.CString => "CSTRING",
		RflMemberType.String => "STRING",
		RflMemberType.ObjectIdV2 => "OBJECT_ID_V2",
		RflMemberType.Position => "POSITION",
		RflMemberType.ColorByteAbgr => "COLOR_BYTE_ABGR",
		RflMemberType.ColorFloatAbgr => "COLOR_FLOAT_ABGR",
		_ => null,
	};

	/// <summary>Size in bytes, or -1 for types whose size comes from the member (Void, Enum, Struct, Flags).</summary>
	public static int Size( RflMemberType type ) => type switch
	{
		RflMemberType.Bool or RflMemberType.Sint8 or RflMemberType.Uint8 => 1,
		RflMemberType.Sint16 or RflMemberType.Uint16 => 2,
		RflMemberType.Sint32 or RflMemberType.Uint32 or RflMemberType.Float or RflMemberType.ColorByteAbgr => 4,
		RflMemberType.Sint64 or RflMemberType.Uint64 or RflMemberType.Pointer or RflMemberType.CString => 8,
		RflMemberType.Vector2 => 8,
		RflMemberType.Position => 12,
		RflMemberType.Vector3 or RflMemberType.Vector4 or RflMemberType.Quaternion => 16,
		RflMemberType.String or RflMemberType.ObjectIdV2 or RflMemberType.SimpleArray or RflMemberType.ColorFloatAbgr => 16,
		RflMemberType.Array => 32,
		RflMemberType.Matrix34 or RflMemberType.Matrix44 => 64,
		_ => -1,
	};

	/// <summary>Alignment in bytes, or -1 where it comes from the member.</summary>
	public static int Alignment( RflMemberType type ) => type switch
	{
		RflMemberType.Bool or RflMemberType.Sint8 or RflMemberType.Uint8 => 1,
		RflMemberType.Sint16 or RflMemberType.Uint16 => 2,
		RflMemberType.Sint32 or RflMemberType.Uint32 or RflMemberType.Float or RflMemberType.Vector2 => 4,
		RflMemberType.Position or RflMemberType.ColorByteAbgr or RflMemberType.ColorFloatAbgr => 4,
		RflMemberType.Sint64 or RflMemberType.Uint64 or RflMemberType.Pointer or RflMemberType.CString => 8,
		RflMemberType.Array or RflMemberType.SimpleArray or RflMemberType.String or RflMemberType.ObjectIdV2 => 8,
		RflMemberType.Vector3 or RflMemberType.Vector4 or RflMemberType.Quaternion => 16,
		RflMemberType.Matrix34 or RflMemberType.Matrix44 => 16,
		_ => -1,
	};
}

/// <summary>
/// One reflected struct (<c>hh::fnd::RflClass</c>): a name, an optional parent whose members come first, a size and
/// alignment, the enums it declares and its own members. Offsets are natural C++ (MSVC) layout: the first own member
/// sits at the parent's size rounded up to the member's alignment.
/// </summary>
public sealed class RflClass
{
	/// <summary>Plain name, unique within a template set, e.g. <c>ObjRingSpawner</c>.</summary>
	public string Name { get; }

	/// <summary>C++ name with namespace, e.g. <c>heur::rfl::ObjRingSpawner</c> (may be empty).</summary>
	public string QualifiedName { get; }

	/// <summary>Base class (its members come first), or null.</summary>
	public RflClass Parent { get; internal set; }

	public int Size { get; }
	public int Alignment { get; }

	/// <summary>
	/// <c>RflClass+0x40</c>, the hash a REF2 <c>.rfl</c> header stores. It depends only on the flattened member layout, so
	/// many classes share one; null when the exe never builds the class statically.
	/// </summary>
	public uint? LayoutHash { get; }

	/// <summary>True for classes in the game's class registry; false for attribute payload types.</summary>
	public bool Registered { get; }

	/// <summary>Enums declared by this class (members of other classes may use them).</summary>
	public IReadOnlyList<RflEnum> Enums => enums;

	/// <summary>This class's own members in declaration order (parent members not included).</summary>
	public IReadOnlyList<RflMember> Members => members;

	/// <summary>Every member: the parent chain's first (outermost base first), then this class's own.</summary>
	public IReadOnlyList<RflMember> AllMembers { get; internal set; }

	internal readonly List<RflEnum> enums = new();
	internal readonly List<RflMember> members = new();
	internal string ParentName;

	internal RflClass( string name, string qualifiedName, int size, int alignment, uint? layoutHash, bool registered )
	{
		Name = name;
		QualifiedName = qualifiedName;
		Size = size;
		Alignment = alignment;
		LayoutHash = layoutHash;
		Registered = registered;
	}

	/// <summary>An enum declared by this class, or null.</summary>
	public RflEnum FindEnum( string name )
	{
		foreach ( var e in enums )
			if ( e.Name == name ) return e;
		return null;
	}

	/// <summary>A member of this class or its parents by name, or null.</summary>
	public RflMember FindMember( string name )
	{
		// From the end: a member redeclared by a derived class hides the parent's (ObjDashRollerSpawner.visual).
		for ( int i = AllMembers.Count - 1; i >= 0; i-- )
			if ( AllMembers[i].Name == name ) return AllMembers[i];
		return null;
	}

	/// <summary>True if this class is <paramref name="other"/> or derives from it.</summary>
	public bool Is( RflClass other )
	{
		for ( var c = this; c != null; c = c.Parent )
			if ( c == other ) return true;
		return false;
	}

	public override string ToString() => Name;
}

/// <summary>
/// One member of an <see cref="RflClass"/> (<c>hh::fnd::RflClassMember</c>). A member is a scalar, a fixed C array of
/// <see cref="ArrayLength"/> elements, or a dynamic array (<see cref="RflMemberType.Array"/>) of <see cref="SubType"/>.
/// </summary>
public sealed class RflMember
{
	/// <summary>The class that declares the member.</summary>
	public RflClass Owner { get; internal set; }

	public string Name { get; }
	public RflMemberType Type { get; }

	/// <summary>Storage type of an enum or flags member; element type of a dynamic array; otherwise Void.</summary>
	public RflMemberType SubType { get; }

	/// <summary>Byte offset from the start of the outermost class (parent members included).</summary>
	public int Offset { get; }

	/// <summary>Size of the whole member (all elements of a fixed array).</summary>
	public int Size { get; }

	public int Alignment { get; }

	/// <summary>Element count of a fixed C array; 0 for a scalar.</summary>
	public int ArrayLength { get; }

	/// <summary>Raw member flags: 0x100 marks dynamic arrays; 0x400 and 0x800 are set on debug-looking members.</summary>
	public uint Flags { get; }

	/// <summary>Class of a struct member or of the elements of a struct array; otherwise null.</summary>
	public RflClass StructType { get; internal set; }

	/// <summary>Enum naming the values of an enum member (declared by some class); null if none.</summary>
	public RflEnum EnumType { get; internal set; }

	/// <summary>Stride of one element: of a dynamic array's elements, of a fixed array's elements, or the member size.</summary>
	public int ElementSize { get; internal set; }

	/// <summary>Alignment of a dynamic array's elements (0 if not recorded).</summary>
	public int ElementAlignment { get; }

	/// <summary>Japanese caption from the game's <c>Caption</c> attribute ("" if none).</summary>
	public string Caption { get; }

	/// <summary>The game's <c>Range*</c> attribute (editor min, max and step), or null.</summary>
	public RflRange Range { get; internal set; }

	/// <summary>Editor widget from the <c>UI</c> attribute (e.g. <c>ComboBoxResourcePath</c>), or null.</summary>
	public string UiWidget { get; internal set; }

	/// <summary>Argument of the <c>UI</c> attribute, or null.</summary>
	public string UiArgument { get; internal set; }

	/// <summary>Names of fixed-array element indices or of flag bits (<c>DisplayIndex</c> attribute); empty if none.</summary>
	public IReadOnlyList<RflDisplayIndex> DisplayIndices => displayIndices ?? (IReadOnlyList<RflDisplayIndex>)System.Array.Empty<RflDisplayIndex>();

	/// <summary>True for a fixed C array (<see cref="ArrayLength"/> elements stored inline).</summary>
	public bool IsFixedArray => ArrayLength > 0;

	/// <summary>True for a dynamic array (<see cref="RflMemberType.Array"/> or <see cref="RflMemberType.SimpleArray"/>).</summary>
	public bool IsDynamicArray => Type is RflMemberType.Array or RflMemberType.SimpleArray;

	/// <summary>The type of one element: <see cref="SubType"/> for dynamic arrays, <see cref="Type"/> otherwise.</summary>
	public RflMemberType ElementType => IsDynamicArray ? SubType : Type;

	internal List<RflDisplayIndex> displayIndices;
	internal readonly string StructName, EnumOwnerName, EnumName;
	internal readonly int RecordedElementSize;

	internal RflMember( string name, RflMemberType type, RflMemberType subType, int offset, int size, int alignment, int arrayLength,
		uint flags, string structName, string enumOwner, string enumName, int elementSize, int elementAlignment, string caption )
	{
		Name = name;
		Type = type;
		SubType = subType;
		Offset = offset;
		Size = size;
		Alignment = alignment;
		ArrayLength = arrayLength;
		Flags = flags;
		StructName = structName;
		EnumOwnerName = enumOwner;
		EnumName = enumName;
		RecordedElementSize = elementSize;
		ElementAlignment = elementAlignment;
		Caption = caption;
	}

	public override string ToString() => $"{Owner?.Name}.{Name} ({RflMemberTypes.Name( Type )}{(SubType != RflMemberType.Void ? "/" + RflMemberTypes.Name( SubType ) : "")} @0x{Offset:X})";
}

/// <summary>An enum declared by a class (<c>hh::fnd::RflClassEnum</c>).</summary>
public sealed class RflEnum
{
	public string Name { get; }

	/// <summary>The class declaring the enum.</summary>
	public RflClass Owner { get; }

	public IReadOnlyList<RflEnumMember> Values => values;

	internal readonly List<RflEnumMember> values = new();

	internal RflEnum( string name, RflClass owner )
	{
		Name = name;
		Owner = owner;
	}

	/// <summary>The first value named <paramref name="value"/> in declaration order, or null if the enum lacks it.</summary>
	public RflEnumMember Find( long value )
	{
		foreach ( var v in values )
			if ( v.Value == value ) return v;
		return null;
	}

	/// <summary>The value with this name, or null.</summary>
	public RflEnumMember Find( string name )
	{
		foreach ( var v in values )
			if ( v.Name == name ) return v;
		return null;
	}

	public override string ToString() => $"{Owner?.Name}::{Name}";
}

/// <summary>One named value of an <see cref="RflEnum"/> (<c>hh::fnd::RflClassEnumMember</c>).</summary>
public sealed class RflEnumMember
{
	public string Name { get; }
	public long Value { get; }

	/// <summary>Japanese display name ("" if none).</summary>
	public string Caption { get; }

	internal RflEnumMember( string name, long value, string caption )
	{
		Name = name;
		Value = value;
		Caption = caption;
	}

	public override string ToString() => $"{Name} = {Value}";
}

/// <summary>
/// An editor range attribute: <see cref="Kind"/> is the attribute name without "Range" (Float, Sint32, Uint32, Sint64,
/// Uint64, Vector2, Vector3, Vector4, Color8); vectors have one value per component (Color8: a, b, g, r). 64-bit integer
/// limits are rounded to the nearest double.
/// </summary>
public sealed class RflRange
{
	public string Kind { get; }
	public IReadOnlyList<double> Min { get; }
	public IReadOnlyList<double> Max { get; }
	public IReadOnlyList<double> Step { get; }

	internal RflRange( string kind, double[] min, double[] max, double[] step )
	{
		Kind = kind;
		Min = min;
		Max = max;
		Step = step;
	}
}

/// <summary>A <c>DisplayIndex</c> item: a display name for a fixed-array index or a flag bit.</summary>
public sealed class RflDisplayIndex
{
	public int Index { get; }
	public string Name { get; }
	public string Caption { get; }

	internal RflDisplayIndex( int index, string name, string caption )
	{
		Index = index;
		Name = name;
		Caption = caption;
	}
}

/// <summary>
/// A gedit object type (<c>hh::game::GameObjectClass</c>): the name stored in <c>ObjectData.gameObjectClass</c> and the
/// RflClass of its spawner data, plus the class attributes the game registers (category, objinfo, spawntype).
/// </summary>
public sealed class RflObjectType
{
	/// <summary>Type name as stored in .gedit files, e.g. <c>Ring</c>.</summary>
	public string Name { get; }

	/// <summary>Class of the object's spawner data, or null (the object has no parameters).</summary>
	public RflClass Spawner { get; internal set; }

	/// <summary>C++ class, e.g. <c>app::ObjRing</c>.</summary>
	public string CppClass { get; }

	public string ScopedName { get; }

	/// <summary>Size of the C++ game object (not of the spawner data).</summary>
	public int ObjectSize { get; }

	/// <summary>True if the exe registers the type in its GameObjectRegistry (only those can be spawned).</summary>
	public bool Registered { get; }

	/// <summary>Editor category, e.g. <c>Gimmick/Common</c>, <c>Enemy</c>, <c>Camera</c> ("" if none).</summary>
	public string Category { get; }

	/// <summary>Name of the object's ObjInfo (resource bundle) class ("" if none).</summary>
	public string ObjInfo { get; }

	/// <summary>Spawn type attribute, e.g. <c>ETERNAL</c> or <c>EXTRINSIC</c> ("" if none).</summary>
	public string SpawnType { get; }

	internal readonly string SpawnerName;

	internal RflObjectType( string name, string spawner, string cppClass, string scopedName, int objectSize, bool registered,
		string category, string objInfo, string spawnType )
	{
		Name = name;
		SpawnerName = spawner;
		CppClass = cppClass;
		ScopedName = scopedName;
		ObjectSize = objectSize;
		Registered = registered;
		Category = category;
		ObjInfo = objInfo;
		SpawnType = spawnType;
	}

	public override string ToString() => Name;
}

/// <summary>
/// A resource type stored as reflection data whose files always hold one root class, e.g. <c>.gismop</c>
/// (<c>ResGismoConfigPlan</c>) → GismoConfigPlanData. Plain <c>.rfl</c> files (ResReflection) hold many classes and are
/// not listed.
/// </summary>
public sealed class RflResourceType
{
	/// <summary>File extension without the dot, e.g. <c>gismop</c>.</summary>
	public string Extension { get; }

	/// <summary>PAC resource type name, e.g. <c>ResGismoConfigPlan</c>.</summary>
	public string ResourceType { get; }

	/// <summary>The root class of every file of this type.</summary>
	public RflClass Class { get; internal set; }

	internal readonly string ClassName;

	internal RflResourceType( string extension, string resourceType, string className )
	{
		Extension = extension;
		ResourceType = resourceType;
		ClassName = className;
	}

	public override string ToString() => $"{ResourceType} (.{Extension}) → {Class?.Name ?? ClassName}";
}

/// <summary>A gedit component type (<c>GOComponentRegistryItem</c>), e.g. <c>RangeSpawning</c> → GOCActivatorSpawner.</summary>
public sealed class RflComponentType
{
	public string Name { get; }

	/// <summary>Class of the component's data.</summary>
	public RflClass Spawner { get; internal set; }

	/// <summary>C++ component class, e.g. <c>heur::gocs::GOCActivator</c>.</summary>
	public string ComponentClass { get; }

	internal readonly string SpawnerName;

	internal RflComponentType( string name, string spawner, string componentClass )
	{
		Name = name;
		SpawnerName = spawner;
		ComponentClass = componentClass;
	}

	public override string ToString() => Name;
}

/// <summary>
/// A game's reflection templates: every RflClass with members, offsets and enums, the gedit object types with their
/// spawner classes, the component types, the known <c>.rfl</c> file → root class map and the resource types with a
/// fixed root class. Built from a compact text (see <see cref="Parse"/>). Immutable, so one instance can be shared by any number of threads.
/// </summary>
public sealed class RflTemplates
{
	/// <summary>Game the templates were extracted from, e.g. "SONIC X SHADOW GENERATIONS (miller)".</summary>
	public string Game { get; }

	/// <summary>COFF timestamp of the exe they came from, e.g. "0x6751AAA1".</summary>
	public string ExeTimestamp { get; }

	/// <summary>The identifier of the text these templates were parsed from, as given to <see cref="Parse"/> (null if none).</summary>
	public string TextHash { get; }

	/// <summary>Every class, in template order (sorted by name).</summary>
	public IReadOnlyList<RflClass> Classes => classes;

	public IReadOnlyList<RflObjectType> ObjectTypes => objectTypes;
	public IReadOnlyList<RflComponentType> ComponentTypes => componentTypes;

	/// <summary>Resource types whose files always hold one root class (<c>.gismod</c>, <c>.gismop</c>, <c>.occ</c>).</summary>
	public IReadOnlyList<RflResourceType> ResourceTypes => resourceTypes;

	/// <summary>Known <c>.rfl</c> files: <c>&lt;archive key&gt;:&lt;file name&gt;</c> → root class name.</summary>
	public IReadOnlyDictionary<string, string> RflFiles => rflFiles;

	readonly List<RflClass> classes = new();
	readonly Dictionary<string, RflClass> classByName = new( StringComparer.Ordinal );
	readonly List<RflObjectType> objectTypes = new();
	readonly Dictionary<string, RflObjectType> objectByName = new( StringComparer.Ordinal );
	readonly List<RflComponentType> componentTypes = new();
	readonly Dictionary<string, RflComponentType> componentByName = new( StringComparer.Ordinal );
	readonly List<RflResourceType> resourceTypes = new();
	readonly Dictionary<uint, List<RflClass>> byLayoutHash = new();
	readonly Dictionary<string, string> rflFiles = new( StringComparer.OrdinalIgnoreCase );

	RflTemplates( string game, string exe, string textHash )
	{
		Game = game;
		ExeTimestamp = exe;
		TextHash = textHash;
	}

	/// <summary>A class by exact name, or null.</summary>
	public RflClass GetClass( string name ) => name != null && classByName.TryGetValue( name, out var c ) ? c : null;

	/// <summary>A gedit object type by name (e.g. "Ring"), or null.</summary>
	public RflObjectType GetObjectType( string name ) => name != null && objectByName.TryGetValue( name, out var o ) ? o : null;

	/// <summary>A gedit component type by name (e.g. "RangeSpawning"), or null.</summary>
	public RflComponentType GetComponentType( string name ) => name != null && componentByName.TryGetValue( name, out var c ) ? c : null;

	/// <summary>Classes whose layout hash equals <paramref name="hash"/>, in template order (empty if none).</summary>
	public IReadOnlyList<RflClass> ClassesWithLayoutHash( uint hash ) =>
		byLayoutHash.TryGetValue( hash, out var list ) ? list : (IReadOnlyList<RflClass>)System.Array.Empty<RflClass>();

	/// <summary>The root class of a known <c>.rfl</c> file (archive key like <c>misc/gameparam</c>), or null.</summary>
	public RflClass KnownRflClass( string archiveKey, string fileName )
	{
		if ( fileName == null ) return null;
		var key = (archiveKey ?? "").Replace( '\\', '/' ).Trim( '/' ) + ":" + fileName;
		return rflFiles.TryGetValue( key, out var name ) ? GetClass( name ) : null;
	}

	/// <summary>
	/// The fixed root class of a resource type, looked up by PAC resource type (e.g. <c>ResGismoConfigPlan</c>) or,
	/// when that is null or unknown, by the extension of <paramref name="fileName"/> (e.g. <c>x.gismop</c>); null for
	/// <c>.rfl</c> and anything else without a fixed class.
	/// </summary>
	public RflClass KnownResourceClass( string resourceType, string fileName )
	{
		if ( resourceType != null )
		{
			foreach ( var r in resourceTypes )
				if ( string.Equals( r.ResourceType, resourceType, StringComparison.OrdinalIgnoreCase ) ) return r.Class;
		}
		if ( fileName == null ) return null;
		int dot = fileName.LastIndexOf( '.' );
		if ( dot < 0 ) return null;
		var ext = fileName.Substring( dot + 1 );
		foreach ( var r in resourceTypes )
			if ( string.Equals( r.Extension, ext, StringComparison.OrdinalIgnoreCase ) ) return r.Class;
		return null;
	}

	/// <summary>The template text as a generated file holds it: raw deflate in base64, cut into pieces.</summary>
	public static string Unpack( string[] packed )
	{
		var deflated = Convert.FromBase64String( string.Concat( packed ) );
		using var inflater = new DeflateStream( new MemoryStream( deflated ), CompressionMode.Decompress );
		using var text = new MemoryStream( deflated.Length * 6 );
		inflater.CopyTo( text );
		return System.Text.Encoding.UTF8.GetString( text.GetBuffer(), 0, (int)text.Length );
	}

	/// <summary>
	/// Parses the template text. One record per line, TAB-separated fields, escapes <c>\\ \t \n \r</c>:
	/// <c>HE2RFL 1 game exe</c> header; <c>T</c> type ids; <c>C</c> class, followed by its <c>E</c> enums (each followed
	/// by <c>V</c> values) and <c>M</c> members (each followed by <c>R</c> range, <c>U</c> UI and <c>D</c> display-index
	/// attributes); <c>O</c> object types; <c>P</c> component types; <c>F</c> known .rfl files; <c>X</c> resource
	/// types with a fixed root class. The generator script's docstring lists every field. <paramref name="textHash"/> is
	/// kept as <see cref="TextHash"/>. Throws <see cref="InvalidDataException"/> for malformed text.
	/// </summary>
	public static RflTemplates Parse( string text, string textHash = null )
	{
		RflTemplates t = null;
		RflClass cls = null;
		RflEnum en = null;
		RflMember member = null;
		int lineNumber = 0;
		int start = 0;
		while ( start < text.Length )
		{
			int end = text.IndexOf( '\n', start );
			if ( end < 0 ) end = text.Length;
			var line = text.Substring( start, end - start );
			start = end + 1;
			lineNumber++;
			if ( line.Length == 0 ) continue;

			var f = line.Split( '\t' );
			try
			{
				if ( t == null )
				{
					if ( f.Length < 4 || f[0] != "HE2RFL" || f[1] != "1" ) throw new InvalidDataException( "not an HE2RFL v1 template text" );
					t = new RflTemplates( Unescape( f[2] ), Unescape( f[3] ), textHash );
					continue;
				}

				int needed = f[0] switch { "T" => 5, "C" => 8, "E" => 2, "V" => 4, "M" => 15, "R" => 5, "U" => 3, "D" => 4, "O" => 10, "P" => 4, "F" => 3, "X" => 4, _ => 0 };
				if ( needed == 0 ) throw new InvalidDataException( $"unknown record '{f[0]}'" );
				if ( f.Length < needed ) throw new InvalidDataException( $"'{f[0]}' record has {f.Length} fields, expected {needed}" );
				bool inClass = f[0] is "E" or "V" or "M" or "R" or "U" or "D";
				if ( inClass && cls == null ) throw new InvalidDataException( $"'{f[0]}' record before any class" );
				if ( f[0] == "V" && en == null ) throw new InvalidDataException( "enum value before any enum" );
				if ( f[0] is "R" or "U" or "D" && member == null ) throw new InvalidDataException( $"'{f[0]}' attribute before any member" );

				switch ( f[0] )
				{
					case "T":
					{
						var id = (RflMemberType)Int( f[1] );
						int expected = RflMemberTypes.Size( id ), got = Int( f[3] );
						if ( RflMemberTypes.Name( id ) != f[2] || expected > 0 && got != expected )
							throw new InvalidDataException( $"type id {f[1]} is {f[2]} (size {f[3]}), this reader has {RflMemberTypes.Name( id )} (size {expected})" );
						break;
					}
					case "C":
					{
						uint? hash = f[6].Length > 0 ? Hex( f[6] ) : null;
						cls = new RflClass( Unescape( f[1] ), Unescape( f[2] ), Int( f[4] ), Int( f[5] ), hash, f[7] == "1" )
						{
							ParentName = NullIfEmpty( f[3] ),
						};
						if ( !t.classByName.TryAdd( cls.Name, cls ) ) throw new InvalidDataException( $"duplicate class {cls.Name}" );
						t.classes.Add( cls );
						if ( hash.HasValue )
						{
							if ( !t.byLayoutHash.TryGetValue( hash.Value, out var list ) ) t.byLayoutHash[hash.Value] = list = new List<RflClass>( 1 );
							list.Add( cls );
						}
						en = null;
						member = null;
						break;
					}
					case "E":
						en = new RflEnum( Unescape( f[1] ), cls );
						cls.enums.Add( en );
						break;
					case "V":
						en.values.Add( new RflEnumMember( Unescape( f[2] ), Long( f[1] ), Unescape( f[3] ) ) );
						break;
					case "M":
						member = new RflMember( Unescape( f[1] ), (RflMemberType)Int( f[2] ), f[3].Length > 0 ? (RflMemberType)Int( f[3] ) : RflMemberType.Void,
							Int( f[4] ), Int( f[5] ), Int( f[6] ), Int( f[7] ), UInt( f[8] ),
							NullIfEmpty( f[9] ), NullIfEmpty( f[10] ), NullIfEmpty( f[11] ), Int( f[12] ), Int( f[13] ), Unescape( f[14] ) )
						{
							Owner = cls,
						};
						if ( RflMemberTypes.Name( member.Type ) == null ) throw new InvalidDataException( $"{member.Name}: unknown type id {f[2]}" );
						cls.members.Add( member );
						break;
					case "R":
						member.Range = new RflRange( f[1], Doubles( f[2] ), Doubles( f[3] ), Doubles( f[4] ) );
						break;
					case "U":
						member.UiWidget = Unescape( f[1] );
						member.UiArgument = Unescape( f[2] );
						break;
					case "D":
						(member.displayIndices ??= new List<RflDisplayIndex>()).Add( new RflDisplayIndex( Int( f[1] ), Unescape( f[2] ), Unescape( f[3] ) ) );
						break;
					case "O":
					{
						var o = new RflObjectType( Unescape( f[1] ), NullIfEmpty( f[2] ), Unescape( f[3] ), Unescape( f[4] ), Int( f[5] ), f[6] == "1",
							Unescape( f[7] ), Unescape( f[8] ), Unescape( f[9] ) );
						if ( !t.objectByName.TryAdd( o.Name, o ) ) throw new InvalidDataException( $"duplicate object type {o.Name}" );
						t.objectTypes.Add( o );
						break;
					}
					case "P":
					{
						var c = new RflComponentType( Unescape( f[1] ), NullIfEmpty( f[2] ), Unescape( f[3] ) );
						t.componentByName[c.Name] = c;
						t.componentTypes.Add( c );
						break;
					}
					case "F":
						t.rflFiles[Unescape( f[1] )] = Unescape( f[2] );
						break;
					case "X":
						t.resourceTypes.Add( new RflResourceType( Unescape( f[1] ), Unescape( f[2] ), Unescape( f[3] ) ) );
						break;
				}
			}
			catch ( InvalidDataException ex )
			{
				// Number fields are parsed with TryParse (see Int/Hex/Doubles), so malformed text only ever throws this type.
				throw new InvalidDataException( $"template text line {lineNumber}: {ex.Message}", ex );
			}
		}
		if ( t == null ) throw new InvalidDataException( "empty template text" );
		t.Link();
		return t;
	}

	/// <summary>Resolves names to objects and flattens member lists.</summary>
	void Link()
	{
		foreach ( var c in classes )
		{
			if ( c.ParentName != null )
				c.Parent = GetClass( c.ParentName ) ?? throw new InvalidDataException( $"{c.Name}: parent {c.ParentName} is not defined" );
		}

		foreach ( var c in classes )
		{
			foreach ( var m in c.members )
			{
				if ( m.StructName != null )
					m.StructType = GetClass( m.StructName ) ?? throw new InvalidDataException( $"{m}: struct {m.StructName} is not defined" );
				if ( m.EnumName != null && m.EnumOwnerName != null )
					m.EnumType = GetClass( m.EnumOwnerName )?.FindEnum( m.EnumName );
				if ( (m.Type == RflMemberType.Struct || m.IsDynamicArray && m.SubType == RflMemberType.Struct) && m.StructType == null )
					throw new InvalidDataException( $"{m}: struct member without a class" );
			}
		}

		// Element sizes need struct sizes, so they come after every class is known.
		foreach ( var c in classes )
		{
			foreach ( var m in c.members )
			{
				if ( m.IsDynamicArray )
					m.ElementSize = m.RecordedElementSize > 0 ? m.RecordedElementSize : ScalarSize( m.SubType, m );
				else if ( m.ArrayLength > 0 )
					m.ElementSize = ScalarSize( m.Type, m );
				else
					m.ElementSize = m.Size;
			}
		}

		foreach ( var c in classes )
			Flatten( c, 0 );

		foreach ( var o in objectTypes )
		{
			if ( o.SpawnerName != null )
				o.Spawner = GetClass( o.SpawnerName ) ?? throw new InvalidDataException( $"object type {o.Name}: spawner {o.SpawnerName} is not defined" );
		}
		foreach ( var p in componentTypes )
		{
			if ( p.SpawnerName != null )
				p.Spawner = GetClass( p.SpawnerName ) ?? throw new InvalidDataException( $"component {p.Name}: spawner {p.SpawnerName} is not defined" );
		}
		foreach ( var r in resourceTypes )
			r.Class = GetClass( r.ClassName ) ?? throw new InvalidDataException( $"resource type {r.ResourceType}: class {r.ClassName} is not defined" );
	}

	static IReadOnlyList<RflMember> Flatten( RflClass c, int depth )
	{
		if ( c.AllMembers != null ) return c.AllMembers;
		if ( depth > 64 ) throw new InvalidDataException( $"{c.Name}: parent chain too deep (cycle?)" );
		if ( c.Parent == null )
		{
			c.AllMembers = c.members;
			return c.AllMembers;
		}
		var all = new List<RflMember>( Flatten( c.Parent, depth + 1 ) );
		all.AddRange( c.members );
		c.AllMembers = all;
		return all;
	}

	/// <summary>Size of one value of <paramref name="type"/> as the given member stores it.</summary>
	static int ScalarSize( RflMemberType type, RflMember m )
	{
		switch ( type )
		{
			case RflMemberType.Struct:
				return m.StructType?.Size ?? throw new InvalidDataException( $"{m}: struct without a class" );
			case RflMemberType.Enum:
			case RflMemberType.Flags:
				int s = RflMemberTypes.Size( m.SubType );
				return s > 0 ? s : throw new InvalidDataException( $"{m}: enum/flags storage type {m.SubType} has no size" );
			default:
				int size = RflMemberTypes.Size( type );
				return size > 0 ? size : throw new InvalidDataException( $"{m}: type {type} has no size" );
		}
	}

	// Numbers are parsed with TryParse so that malformed text throws InvalidDataException only (Parse would also throw
	// OverflowException, which the s&box whitelist does not allow code to name).
	static int Int( string s ) =>
		int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v ) ? v : throw new InvalidDataException( $"'{s}' is not an int" );

	static uint UInt( string s ) =>
		uint.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v ) ? v : throw new InvalidDataException( $"'{s}' is not a uint" );

	static long Long( string s ) =>
		long.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v ) ? v : throw new InvalidDataException( $"'{s}' is not a long" );

	static uint Hex( string s ) =>
		uint.TryParse( s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v ) ? v : throw new InvalidDataException( $"'{s}' is not a hex uint" );

	static double[] Doubles( string s )
	{
		var parts = s.Split( ',' );
		var values = new double[parts.Length];
		for ( int i = 0; i < parts.Length; i++ )
		{
			if ( !double.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i] ) )
				throw new InvalidDataException( $"'{parts[i]}' is not a number" );
		}
		return values;
	}

	static string NullIfEmpty( string s ) => s.Length == 0 ? null : Unescape( s );

	static string Unescape( string s )
	{
		if ( s.IndexOf( '\\' ) < 0 ) return s;
		var sb = new System.Text.StringBuilder( s.Length );
		for ( int i = 0; i < s.Length; i++ )
		{
			char ch = s[i];
			if ( ch != '\\' || i + 1 >= s.Length )
			{
				sb.Append( ch );
				continue;
			}
			char next = s[++i];
			sb.Append( next switch { 't' => '\t', 'n' => '\n', 'r' => '\r', _ => next } );
		}
		return sb.ToString();
	}
}
