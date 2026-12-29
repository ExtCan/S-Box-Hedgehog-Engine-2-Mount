namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

/// <summary>
/// A <c>.gedit</c> file (ResObjectWorld): the objects placed in one stage layer. BINA v2 container; offsets below are
/// relative to the data start.
/// <code>
/// ObjectWorldData (0x30)  +0x00 u32 unk0  +0x04 u32 unk1  +0x08 u8 flags  +0x10 MoveArray&lt;ObjectData*&gt; {ptr, count, capacity, allocator}
/// ObjectData v3 (0x98, Frontiers and Shadow Generations)
///   +0x00 u32 flags   +0x08 char* gameObjectClass   +0x10 VariableString name {char*, allocator}
///   +0x20 ObjectIdV2 id (16-byte GUID)   +0x30 ObjectIdV2 parentId (zero = none)
///   +0x40 world position (3 floats)  +0x4C world rotation (Euler radians)  +0x58 local position  +0x64 local rotation
///   +0x70 MoveArray&lt;ComponentData*&gt;   +0x90 void* spawnerData
/// ObjectData v2 (0x78, Forces)
///   +0x00 u32 flags   +0x08 char* gameObjectClass   +0x10 char* name   +0x18 u32 id   +0x1C u32 parentId
///   +0x20 world position  +0x2C world rotation  +0x38 local position  +0x44 local rotation
///   +0x50 MoveArray&lt;ComponentData*&gt;   +0x70 void* spawnerData
/// ComponentData (0x20)    +0x00 u64 unk  +0x08 char* type  +0x10 u64 size  +0x18 void* data
/// Spawner header (Shadow Generations, the 16 bytes before spawnerData)  "REF2" "1.00" u32 layoutHash u32 0
/// </code>
/// Spawner data is a struct of the object type's spawner class (<see cref="RflObjectType.Spawner"/>), whose layout hash
/// the spawner header repeats; component data is a struct of the component type's class (Shadow Generations uses only
/// <c>RangeSpawning</c> → GOCActivatorSpawner <c>{m_range, m_distance}</c>). The world transform places the object; the
/// local one is relative to the parent.
/// <para>
/// Damage is contained: an object whose own record cannot be read is skipped, and a spawner or component block that
/// cannot be decoded is left null; both add a <see cref="Problems"/> entry and the rest of the file is still read.
/// </para>
/// </summary>
public sealed class ObjectWorld
{
	/// <summary>2 (Forces) or 3 (Frontiers, Shadow Generations).</summary>
	public int Version { get; }

	public uint Unknown0 { get; }
	public uint Unknown1 { get; }
	public byte Flags { get; }

	/// <summary>Capacity stored with the object array (equals the count in every Shadow Generations file).</summary>
	public long Capacity { get; }

	/// <summary>The objects in stored order (objects that could not be read are left out, see <see cref="Problems"/>).</summary>
	public IReadOnlyList<WorldObject> Objects => objects;

	/// <summary>Archive the file came from (<see cref="PacArchive.Key"/>, e.g. <c>gedit/w01a11_gedit</c>), or null.</summary>
	public string ArchiveKey { get; }

	/// <summary>File name, e.g. <c>w01a11_obj_area01.gedit</c>, or null.</summary>
	public string FileName { get; }

	/// <summary><c>&lt;archive key&gt;:&lt;file name&gt;</c>, the file's key in an <see cref="ObjectWorldSet"/>.</summary>
	public string Source => $"{ArchiveKey}:{FileName}";

	public BinaFile Bina { get; }

	/// <summary>Data-relative positions of every non-null pointer field read (for <see cref="BinaRelocations.Compare"/>).</summary>
	public IReadOnlyList<long> PointerFields { get; }

	/// <summary>
	/// Content problems: unknown object or component types, size mismatches, spawner headers whose layout hash differs
	/// from the class's, objects or blocks that could not be decoded, and suspicious values (bool bytes not 0/1, enum
	/// values the enum lacks, NaN floats). Empty for clean files.
	/// </summary>
	public IReadOnlyList<string> Problems { get; }

	readonly List<WorldObject> objects;
	readonly Dictionary<Guid, WorldObject> byId = new();

	ObjectWorld( int version, uint unknown0, uint unknown1, byte flags, long capacity, List<WorldObject> objects, string archiveKey, string fileName,
		BinaFile bina, IReadOnlyList<long> pointers, IReadOnlyList<string> problems )
	{
		Version = version;
		Unknown0 = unknown0;
		Unknown1 = unknown1;
		Flags = flags;
		Capacity = capacity;
		this.objects = objects;
		ArchiveKey = archiveKey;
		FileName = fileName;
		Bina = bina;
		PointerFields = pointers;
		Problems = problems;
		foreach ( var o in objects )
		{
			o.World = this;
			byId.TryAdd( o.Id, o );
		}
		foreach ( var o in objects )
		{
			if ( o.HasParent && byId.TryGetValue( o.ParentId, out var parent ) && parent != o ) o.Parent = parent;
		}
	}

	/// <summary>
	/// The object with this id in this file, or null. Ids are unique per file, not across the game; references into
	/// other files resolve through an <see cref="ObjectWorldSet"/>.
	/// </summary>
	public WorldObject Find( Guid id ) => byId.TryGetValue( id, out var o ) ? o : null;

	/// <summary>Reads a .gedit entry of an archive (see <see cref="Read(byte[], RflTemplates, int, string, string, bool)"/>).</summary>
	public static ObjectWorld Read( PacEntry entry, RflTemplates templates, int version = 0, bool inferSpawnerClass = true, Predicate<string> only = null ) =>
		Read( entry.Read(), templates, version, entry.Archive?.Key, entry.FileName, inferSpawnerClass, only );

	/// <summary>
	/// Reads a .gedit file. <paramref name="version"/> is 2 or 3, or 0 to tell them apart from the relocation table.
	/// Objects of types the templates lack are kept with a problem; their spawner data is decoded only when
	/// <paramref name="inferSpawnerClass"/> is set and exactly one class has the spawner header's layout hash (the
	/// object's <see cref="WorldObject.SpawnerClassInferred"/> is then true), else <see cref="WorldObject.Parameters"/>
	/// stays null. With null <paramref name="templates"/> (another game's file) only objects, transforms and components
	/// are read. <paramref name="archiveKey"/> and <paramref name="fileName"/> are kept as the file's source. With
	/// <paramref name="only"/> all objects are left out whose type it says no to, which saves nearly all the work.
	/// Throws <see cref="InvalidDataException"/> when the container or the object list itself is damaged and
	/// <see cref="NotSupportedException"/> for big-endian or non-v2 BINA containers and unknown versions.
	/// </summary>
	public static ObjectWorld Read( byte[] file, RflTemplates templates, int version = 0, string archiveKey = null, string fileName = null,
		bool inferSpawnerClass = true, Predicate<string> only = null )
	{
		var bina = BinaRelocations.ReadChecked( file );
		var reader = new RflReader( templates, bina );
		var d = bina.Data;
		int b = bina.DataStart;
		var problems = new List<string>();
		if ( bina.StringTableOffset < 0x30 ) throw new InvalidDataException( $"ObjectWorldData needs 0x30 bytes, the data has 0x{bina.StringTableOffset:X}" );

		uint unknown0 = BitConverter.ToUInt32( d, b );
		uint unknown1 = BitConverter.ToUInt32( d, b + 4 );
		byte flags = d[b + 8];
		long array = reader.ReadPointer( 0x10 );
		long count = BitConverter.ToInt64( d, b + 0x18 );
		long capacity = BitConverter.ToInt64( d, b + 0x20 );
		if ( count < 0 || count > 1 << 20 || count > 0 && array == 0 ) throw new InvalidDataException( $"bad object array (pointer 0x{array:X}, count {count})" );
		if ( count > 0 ) Check( reader, array, 8 * count, "object array" );

		if ( version == 0 ) version = DetectVersion( bina, array, (int)count );
		if ( version != 2 && version != 3 ) throw new NotSupportedException( $"ObjectWorld version {version} is not supported" );
		var layout = version == 3 ? Layout.V3 : Layout.V2;

		var list = new List<WorldObject>( (int)count );
		for ( int i = 0; i < count; i++ )
		{
			long o = reader.ReadPointer( array + 8L * i );
			int pointers = reader.Pointers.Count, anomalies = reader.Anomalies.Count, problemCount = problems.Count;
			try
			{
				if ( only != null && o != 0 && !(reader.ReadPointer( o + 0x08 ) is > 0 and var type && only( reader.ReadString( type ) )) ) continue;
				list.Add( ReadObject( reader, templates, layout, i, o, problems, inferSpawnerClass ) );
			}
			catch ( InvalidDataException ex )
			{
				// The object's own record or one of its strings or arrays is damaged: drop the object and what it recorded.
				Rollback( reader, pointers, anomalies );
				problems.RemoveRange( problemCount, problems.Count - problemCount );
				problems.Add( $"object {i} skipped: {ex.Message}" );
			}
		}

		problems.AddRange( reader.Anomalies );
		return new ObjectWorld( version, unknown0, unknown1, flags, capacity, list, archiveKey, fileName, bina, reader.Pointers, problems );
	}

	static WorldObject ReadObject( RflReader reader, RflTemplates templates, Layout layout, int index, long o, List<string> problems, bool infer )
	{
		if ( o == 0 ) throw new InvalidDataException( "null pointer" );
		var d = reader.Data;
		int at = Check( reader, o, layout.Size, $"object {index}" );
		var obj = new WorldObject { Index = index, Offset = o, Flags = BitConverter.ToUInt32( d, at ) };

		long typePointer = reader.ReadPointer( o + 0x08 );
		obj.Type = typePointer != 0 ? reader.ReadString( typePointer ) : null;
		long namePointer = reader.ReadPointer( o + 0x10 );
		obj.Name = namePointer != 0 ? reader.ReadString( namePointer ) : "";

		if ( layout.Version == 3 )
		{
			obj.Id = new Guid( d.AsSpan( at + 0x20, 16 ) );
			obj.ParentId = new Guid( d.AsSpan( at + 0x30, 16 ) );
		}
		else
		{
			obj.Id = IdV1( d, at + 0x18 );
			obj.ParentId = IdV1( d, at + 0x1C );
		}

		obj.Transform = new ObjectTransform( Vec3( d, at + layout.Transform ), Vec3( d, at + layout.Transform + 12 ) );
		obj.LocalTransform = new ObjectTransform( Vec3( d, at + layout.Transform + 24 ), Vec3( d, at + layout.Transform + 36 ) );

		// Components.
		long components = reader.ReadPointer( o + layout.Components );
		long componentCount = BitConverter.ToInt64( d, at + layout.Components + 8 );
		if ( componentCount < 0 || componentCount > 1024 || componentCount > 0 && components == 0 )
			throw new InvalidDataException( $"{obj.Name}: bad component array (pointer 0x{components:X}, count {componentCount})" );
		if ( componentCount > 0 ) Check( reader, components, 8 * componentCount, $"{obj.Name} component array" );
		var componentList = new List<WorldComponent>( (int)componentCount );
		for ( int k = 0; k < componentCount; k++ )
		{
			long c = reader.ReadPointer( components + 8L * k );
			if ( c == 0 ) throw new InvalidDataException( $"{obj.Name}: component {k} is null" );
			int cat = Check( reader, c, 0x20, $"{obj.Name} component {k}" );
			long typeName = reader.ReadPointer( c + 8 );
			long data = reader.ReadPointer( c + 0x18 );
			var component = new WorldComponent
			{
				Unknown = BitConverter.ToUInt64( d, cat ),
				Type = typeName != 0 ? reader.ReadString( typeName ) : null,
				Size = BitConverter.ToInt64( d, cat + 0x10 ),
				DataOffset = data,
			};
			if ( templates != null )
			{
				component.ComponentType = templates.GetComponentType( component.Type );
				var spawner = component.ComponentType?.Spawner;
				if ( spawner == null )
					problems.Add( $"{obj.Name}: component type '{component.Type}' has no template" );
				else
				{
					if ( spawner.Size != component.Size )
						problems.Add( $"{obj.Name} component {component.Type}: size 0x{component.Size:X} != {spawner.Name} size 0x{spawner.Size:X}" );
					if ( data != 0 ) component.Data = ReadBlock( reader, spawner, data, $"{obj.Name} component {component.Type}", problems );
				}
			}
			componentList.Add( component );
		}
		obj.Components = componentList;

		// Spawner data and its header.
		long spawnerData = reader.ReadPointer( o + layout.Spawner );
		obj.SpawnerDataOffset = spawnerData;
		obj.SpawnerLayoutHash = SpawnerHeader( reader, spawnerData );
		if ( templates == null ) return obj;

		obj.ObjectType = templates.GetObjectType( obj.Type );
		var spawnerClass = obj.ObjectType?.Spawner;
		if ( spawnerClass != null )
		{
			obj.SpawnerClass = spawnerClass;
			if ( obj.SpawnerLayoutHash is uint stored && spawnerClass.LayoutHash is uint expected && stored != expected )
				problems.Add( $"{obj.Name}: spawner header layout hash 0x{stored:X8} != {spawnerClass.Name} 0x{expected:X8}" );
			if ( spawnerData != 0 ) obj.Parameters = ReadBlock( reader, spawnerClass, spawnerData, $"{obj.Name} spawner {spawnerClass.Name}", problems );
			return obj;
		}

		string problem = obj.ObjectType == null ? $"{obj.Name}: object type '{obj.Type}' unknown"
			: spawnerData != 0 ? $"{obj.Name}: object type '{obj.Type}' has spawner data but no spawner class" : null;
		if ( spawnerData != 0 && infer && obj.SpawnerLayoutHash is uint hash && UniqueClass( templates, hash ) is { } inferred )
		{
			obj.SpawnerClass = inferred;
			obj.SpawnerClassInferred = true;
			problem += $"; spawner data read as {inferred.Name}, the only class with the spawner header's layout hash 0x{hash:X8}";
			obj.Parameters = ReadBlock( reader, inferred, spawnerData, $"{obj.Name} spawner {inferred.Name}", problems );
		}
		if ( problem != null ) problems.Add( problem );
		return obj;
	}

	/// <summary>Decodes one spawner or component block; on damage records a problem, forgets the block's pointers and returns null.</summary>
	static RflObject ReadBlock( RflReader reader, RflClass type, long offset, string what, List<string> problems )
	{
		int pointers = reader.Pointers.Count, anomalies = reader.Anomalies.Count;
		try
		{
			return reader.Read( type, offset );
		}
		catch ( InvalidDataException ex )
		{
			Rollback( reader, pointers, anomalies );
			problems.Add( $"{what}: not decoded, {ex.Message}" );
			return null;
		}
	}

	static void Rollback( RflReader reader, int pointers, int anomalies )
	{
		reader.Pointers.RemoveRange( pointers, reader.Pointers.Count - pointers );
		reader.Anomalies.RemoveRange( anomalies, reader.Anomalies.Count - anomalies );
	}

	/// <summary>The layout hash of the <c>"REF2" "1.00" hash 0</c> header in the 16 bytes before spawner data, or null.</summary>
	static uint? SpawnerHeader( RflReader reader, long spawnerData )
	{
		if ( spawnerData < 0x10 || spawnerData > reader.Limit - reader.Base ) return null;
		int at = (int)(reader.Base + spawnerData - 0x10);
		if ( BitConverter.ToUInt32( reader.Data, at ) != RflFile.Ref2Magic ) return null;
		return BitConverter.ToUInt32( reader.Data, at + 8 );
	}

	/// <summary>The only registered class with this layout hash, or null.</summary>
	static RflClass UniqueClass( RflTemplates templates, uint hash )
	{
		RflClass found = null;
		foreach ( var c in templates.ClassesWithLayoutHash( hash ) )
		{
			if ( !c.Registered ) continue;
			if ( found != null ) return null;
			found = c;
		}
		return found;
	}

	/// <summary>
	/// Tells v2 from v3 by where the relocation table has pointers: v2 keeps the component array pointer at +0x50 (a float
	/// in v3), v3 keeps the spawner pointer at +0x90 (past a v2 object). Defaults to 3.
	/// </summary>
	public static int DetectVersion( BinaFile bina, long array, int count )
	{
		// In rising order, and up to hundreds of thousands of them.
		var relocations = BinaRelocations.Read( bina );
		int v2 = 0, v3 = 0;
		for ( int i = 0; i < Math.Min( count, 256 ); i++ )
		{
			long slot = bina.DataStart + array + 8L * i;
			if ( slot < 0 || slot > bina.Data.Length - 8 ) break;
			long o = BitConverter.ToInt64( bina.Data, (int)slot );
			if ( relocations.BinarySearch( o + 0x50 ) >= 0 ) v2++;
			if ( relocations.BinarySearch( o + 0x90 ) >= 0 ) v3++;
		}
		return v2 > v3 ? 2 : 3;
	}

	static Guid IdV1( byte[] d, int at )
	{
		// rip's convention: the u32 becomes the GUID's first group, the rest is zero.
		var bytes = new byte[16];
		Buffer.BlockCopy( d, at, bytes, 0, 4 );
		return new Guid( bytes );
	}

	static Vector3 Vec3( byte[] d, int at ) => new( BitConverter.ToSingle( d, at ), BitConverter.ToSingle( d, at + 4 ), BitConverter.ToSingle( d, at + 8 ) );

	/// <summary>The absolute index of <paramref name="size"/> bytes at a non-null data offset; throws if they leave the data.</summary>
	static int Check( RflReader reader, long offset, long size, string what )
	{
		if ( offset <= 0 || size < 0 || offset > reader.Limit - reader.Base - size )
			throw new InvalidDataException( $"{what}: offset 0x{offset:X} (+0x{size:X}) is outside the data" );
		return (int)(reader.Base + offset);
	}

	readonly struct Layout
	{
		public readonly int Version, Size, Transform, Components, Spawner;

		Layout( int version, int size, int transform, int components, int spawner )
		{
			Version = version;
			Size = size;
			Transform = transform;
			Components = components;
			Spawner = spawner;
		}

		public static Layout V2 => new( 2, 0x78, 0x20, 0x50, 0x70 );
		public static Layout V3 => new( 3, 0x98, 0x40, 0x70, 0x90 );
	}
}

/// <summary>One placed object of a <see cref="ObjectWorld"/> (<c>hh::game::ObjectData</c>).</summary>
public sealed class WorldObject
{
	/// <summary>The file holding the object.</summary>
	public ObjectWorld World { get; internal set; }

	/// <summary>Position in the file's object list.</summary>
	public int Index { get; internal set; }

	/// <summary>Data-relative offset of the ObjectData.</summary>
	public long Offset { get; internal set; }

	/// <summary>Object flags (4 in every Shadow Generations object; bit 2 is unnamed).</summary>
	public uint Flags { get; internal set; }

	/// <summary>Object type (<c>gameObjectClass</c>), e.g. <c>Ring</c>, <c>Spring</c>, <c>StartPosition</c>.</summary>
	public string Type { get; internal set; }

	/// <summary>Editor name, e.g. <c>Ring42</c>.</summary>
	public string Name { get; internal set; }

	/// <summary>Object id. v3: the stored 16-byte GUID. v2: the stored u32 in the first group, zeros after.</summary>
	public Guid Id { get; internal set; }

	/// <summary>Parent object id (<see cref="Guid.Empty"/> for none).</summary>
	public Guid ParentId { get; internal set; }

	/// <summary><see cref="Id"/> as text, <c>{1BFFDFE7-3040-43EC-AC91-1B4E30168A34}</c> (rip/HSON form).</summary>
	public string IdText => GuidText( Id );

	/// <summary><see cref="ParentId"/> as text.</summary>
	public string ParentIdText => GuidText( ParentId );

	public bool HasParent => ParentId != Guid.Empty;

	/// <summary>The parent object, when it is in the same file (it always is in Shadow Generations), else null.</summary>
	public WorldObject Parent { get; internal set; }

	/// <summary>World transform: use this to place the object.</summary>
	public ObjectTransform Transform { get; internal set; }

	/// <summary>Transform relative to the parent (or to an editor group that is not exported, for objects without one).</summary>
	public ObjectTransform LocalTransform { get; internal set; }

	public IReadOnlyList<WorldComponent> Components { get; internal set; }

	/// <summary>The object type's template, or null if the templates do not know the type.</summary>
	public RflObjectType ObjectType { get; internal set; }

	/// <summary>
	/// The class <see cref="Parameters"/> was read with: the object type's spawner class, or for a type the templates lack
	/// the only class with the spawner header's layout hash (<see cref="SpawnerClassInferred"/>); null otherwise.
	/// </summary>
	public RflClass SpawnerClass { get; internal set; }

	/// <summary>True when <see cref="SpawnerClass"/> was found from <see cref="SpawnerLayoutHash"/> because the type is unknown.</summary>
	public bool SpawnerClassInferred { get; internal set; }

	/// <summary>Data-relative offset of the spawner data (0 = none).</summary>
	public long SpawnerDataOffset { get; internal set; }

	/// <summary>
	/// Layout hash from the <c>REF2</c> header stored right before the spawner data (Shadow Generations; equals the
	/// spawner class's <see cref="RflClass.LayoutHash"/>), or null when there is none (Frontiers, Forces).
	/// </summary>
	public uint? SpawnerLayoutHash { get; internal set; }

	/// <summary>The decoded spawner data (the object's parameters), or null.</summary>
	public RflObject Parameters { get; internal set; }

	/// <summary>The first component of this type, or null.</summary>
	public WorldComponent Component( string type )
	{
		foreach ( var c in Components )
			if ( c.Type == type ) return c;
		return null;
	}

	/// <summary><c>RangeSpawning.m_range</c>: the object spawns when the player is within this distance (null without the component).</summary>
	public float? SpawnRange => Component( "RangeSpawning" )?.Data is { } d && d.Get( "m_range" ) is float f ? f : null;

	/// <summary><c>RangeSpawning.m_distance</c> (null without the component).</summary>
	public float? SpawnDistance => Component( "RangeSpawning" )?.Data is { } d && d.Get( "m_distance" ) is float f ? f : null;

	public override string ToString() => $"{Type} '{Name}' {IdText}";

	internal static string GuidText( Guid g ) => g.ToString( "B" ).ToUpperInvariant();
}

/// <summary>A component of a <see cref="WorldObject"/> (<c>ComponentData</c>).</summary>
public sealed class WorldComponent
{
	/// <summary>Component type, e.g. <c>RangeSpawning</c>.</summary>
	public string Type { get; internal set; }

	/// <summary>Stored data size (equals the component class size).</summary>
	public long Size { get; internal set; }

	/// <summary>First field of ComponentData (0 in every Shadow Generations file).</summary>
	public ulong Unknown { get; internal set; }

	public long DataOffset { get; internal set; }

	public RflComponentType ComponentType { get; internal set; }

	/// <summary>The decoded component data, or null.</summary>
	public RflObject Data { get; internal set; }

	public override string ToString() => Type;
}

/// <summary>
/// Object layouts loaded together, e.g. every <c>.gedit</c> of a stage (one per layer: areas, design, camera, sound
/// ...). Object references (<c>ObjectIdV2</c> parameters) may name an object of another file: of the 19,352 non-zero
/// id parameters in Shadow Generations, 17,509 resolve in their own file, 23 in another .gedit of the same archive and
/// 202 in another archive, while 1,618 name no object at all. Parent links always stay in the file. Ids are unique in a
/// file but not across the game, so <see cref="Find"/> prefers the asking object's file, then its archive, then the
/// order files were added. Add files from one thread; lookups are safe from any number of threads after that.
/// </summary>
public sealed class ObjectWorldSet
{
	/// <summary>The files, in the order they were added.</summary>
	public IReadOnlyList<ObjectWorld> Worlds => worlds;

	/// <summary>Files <see cref="Read"/> could not read: <c>&lt;archive key&gt;:&lt;file name&gt;: message</c>.</summary>
	public IReadOnlyList<string> Errors => errors;

	readonly List<ObjectWorld> worlds = new();
	readonly List<string> errors = new();
	readonly Dictionary<Guid, List<WorldObject>> byId = new();

	/// <summary>Adds a file; its objects become findable.</summary>
	public void Add( ObjectWorld world )
	{
		if ( world == null ) throw new ArgumentNullException( nameof( world ) );
		worlds.Add( world );
		foreach ( var o in world.Objects )
		{
			if ( o.Id == Guid.Empty ) continue;
			if ( !byId.TryGetValue( o.Id, out var list ) ) byId[o.Id] = list = new List<WorldObject>( 1 );
			list.Add( o );
		}
	}

	/// <summary>Every object of every file, file by file.</summary>
	public List<WorldObject> Objects()
	{
		var all = new List<WorldObject>();
		foreach ( var w in worlds ) all.AddRange( w.Objects );
		return all;
	}

	/// <summary>Every object with this id, in the order their files were added (empty if none).</summary>
	public IReadOnlyList<WorldObject> FindAll( Guid id ) =>
		byId.TryGetValue( id, out var list ) ? list : System.Array.Empty<WorldObject>();

	/// <summary>
	/// The object an id names, seen from <paramref name="from"/> (the object holding the reference, may be null): an
	/// object of its own file first, then one of its archive, then the first added. Null if no file has the id.
	/// </summary>
	public WorldObject Find( Guid id, WorldObject from = null )
	{
		if ( !byId.TryGetValue( id, out var list ) ) return null;
		if ( list.Count == 1 || from?.World == null ) return list[0];
		foreach ( var o in list )
			if ( o.World == from.World ) return o;
		foreach ( var o in list )
			if ( o.World.ArchiveKey != null && string.Equals( o.World.ArchiveKey, from.World.ArchiveKey, StringComparison.OrdinalIgnoreCase ) ) return o;
		return list[0];
	}

	/// <summary>
	/// Reads .gedit entries into a set, in the given order. <paramref name="parallelFor"/> runs a body for 0..n-1,
	/// possibly concurrently; null runs it in sequence. Files that fail to read are listed in <see cref="Errors"/>.
	/// <paramref name="only"/> picks the types to read, all without it; it is asked from any thread.
	/// </summary>
	public static ObjectWorldSet Read( IReadOnlyList<PacEntry> entries, RflTemplates templates, Action<int, Action<int>> parallelFor = null, Predicate<string> only = null )
	{
		if ( entries == null ) throw new ArgumentNullException( nameof( entries ) );
		var read = new ObjectWorld[entries.Count];
		var failures = new string[entries.Count];
		void ReadOne( int i )
		{
			try
			{
				read[i] = ObjectWorld.Read( entries[i], templates, only: only );
			}
			// Whatever a damaged file throws (a cut one ends early), it costs only that file's layer
			catch ( Exception ex )
			{
				failures[i] = $"{entries[i].Archive?.Key}:{entries[i].FileName}: {ex.Message}";
			}
		}
		if ( parallelFor != null ) parallelFor( entries.Count, ReadOne );
		else for ( int i = 0; i < entries.Count; i++ ) ReadOne( i );

		var set = new ObjectWorldSet();
		for ( int i = 0; i < entries.Count; i++ )
		{
			if ( failures[i] != null ) set.errors.Add( failures[i] );
			if ( read[i] != null ) set.Add( read[i] );
		}
		return set;
	}
}

/// <summary>
/// A gedit transform in HE2 space (Y up, metres): a position and Euler angles in radians. The rotation is
/// <c>R = Ry(y) · Rx(x) · Rz(z)</c> for column vectors (Z applied first, then X, then Y), i.e. the quaternion
/// <c>qY * qX * qZ</c>; checked on the game's own parent/child pairs (world = parent ∘ local).
/// </summary>
public readonly struct ObjectTransform
{
	public Vector3 Position { get; }

	/// <summary>Euler angles in radians as stored (x, y, z); not normalised.</summary>
	public Vector3 Rotation { get; }

	public ObjectTransform( Vector3 position, Vector3 rotation )
	{
		Position = position;
		Rotation = rotation;
	}

	/// <summary>The rotation as a quaternion.</summary>
	public Quaternion Quaternion => EulerToQuaternion( Rotation );

	/// <summary>Rotation then translation as a System.Numerics matrix (row vectors: <c>v' = v · M</c>).</summary>
	public Matrix4x4 Matrix
	{
		get
		{
			var m = Matrix4x4.CreateFromQuaternion( Quaternion );
			m.Translation = Position;
			return m;
		}
	}

	/// <summary>The gedit Euler convention: <c>qY(y) * qX(x) * qZ(z)</c>.</summary>
	public static Quaternion EulerToQuaternion( Vector3 radians )
	{
		var qx = Quaternion.CreateFromAxisAngle( Vector3.UnitX, radians.X );
		var qy = Quaternion.CreateFromAxisAngle( Vector3.UnitY, radians.Y );
		var qz = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, radians.Z );
		return qy * qx * qz;
	}

	public override string ToString() => $"pos {RflValue.Format( Position )} rot {RflValue.Format( Rotation )}";
}
