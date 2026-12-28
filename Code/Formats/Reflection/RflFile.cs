namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// A reflection data file: one reflected struct in a BINA v2 container. Plain <c>.rfl</c> files (ResReflection) hold
/// many classes; <c>.gismod</c> (ResGismoConfigDesign), <c>.gismop</c> (ResGismoConfigPlan) and <c>.occ</c>
/// (ResOcclusionCapsule) use the same layout with one fixed class each (<see cref="RflTemplates.ResourceTypes"/>).
/// <list type="bullet">
/// <item>v2 (Shadow Generations): payload <c>"REF2" "1.00" u32 layoutHash u32 0</c>, then the root struct at data+0x10.</item>
/// <item>v1 (Frontiers): no header, the root struct starts at data+0.</item>
/// </list>
/// The root struct is laid out exactly as in memory; the writer may drop its tail padding. The header hash is a
/// structural hash shared by many classes (and differs from the exe's for a few), so the root class is chosen by
/// <see cref="IdentifyClass"/>: the known-file map, then the resource type, then the hash rules.
/// </summary>
public sealed class RflFile
{
	/// <summary>"REF2" as a little-endian u32.</summary>
	public const uint Ref2Magic = 0x32464552;

	public BinaFile Bina { get; }

	/// <summary>True for v2 files (REF2 header).</summary>
	public bool HasHeader { get; }

	/// <summary>Header version text ("1.00"), or null without a header.</summary>
	public string Version { get; }

	/// <summary>The header's layout hash (0 without a header).</summary>
	public uint LayoutHash { get; }

	/// <summary>Where the root struct starts, relative to the data start (0x10 or 0).</summary>
	public int RootOffset { get; }

	/// <summary>Bytes stored for the root struct (data size minus the header).</summary>
	public int RootSize { get; }

	/// <summary>The root class, or null if it could not be identified (then <see cref="Root"/> is null too).</summary>
	public RflClass Class { get; }

	/// <summary>
	/// How <see cref="Class"/> was chosen: "forced", "file map", "resource type", "layout-hash", "layout-hash + file name",
	/// "layout-hash + outermost wrapper", "layout-hash (ambiguous, first of N)", "exact size (hash not in exe)",
	/// "pointer fields == BINA offset table (hash not in exe)" or "unidentified".
	/// </summary>
	public string ClassSource { get; }

	/// <summary>
	/// True when the rules could not tell several classes apart and took the first (<see cref="Candidates"/> lists
	/// them). The decoded values are then only one reading of the bytes.
	/// </summary>
	public bool IsAmbiguous => Candidates.Count > 1;

	/// <summary>
	/// The classes the deciding rule left, <see cref="Class"/> first: one class for a clear choice, several when
	/// <see cref="IsAmbiguous"/>, none when unidentified.
	/// </summary>
	public IReadOnlyList<RflClass> Candidates { get; }

	/// <summary>The decoded root struct.</summary>
	public RflObject Root { get; }

	/// <summary>Data-relative positions of the non-null pointer fields read (for <see cref="BinaRelocations.Compare"/>).</summary>
	public IReadOnlyList<long> PointerFields { get; }

	/// <summary>Suspicious values (bool bytes not 0/1, undefined enum values, NaN floats); empty for clean files.</summary>
	public IReadOnlyList<string> Anomalies { get; }

	RflFile( BinaFile bina, bool header, string version, uint hash, int rootOffset, int rootSize, RflClass type, string source,
		IReadOnlyList<RflClass> candidates, RflObject root, IReadOnlyList<long> pointers, IReadOnlyList<string> anomalies )
	{
		Bina = bina;
		HasHeader = header;
		Version = version;
		LayoutHash = hash;
		RootOffset = rootOffset;
		RootSize = rootSize;
		Class = type;
		ClassSource = source;
		Candidates = candidates;
		Root = root;
		PointerFields = pointers;
		Anomalies = anomalies;
	}

	/// <summary>
	/// Reads a reflection data entry of an archive (<c>.rfl</c>, <c>.gismod</c>, <c>.gismop</c>, <c>.occ</c>),
	/// identifying the class from the archive key, file name and resource type.
	/// </summary>
	public static RflFile Read( PacEntry entry, RflTemplates templates ) =>
		Read( entry.Read(), templates, entry.Archive?.Key, entry.FileName, resourceType: entry.Type );

	/// <summary>
	/// Reads a reflection data file. <paramref name="archiveKey"/> and <paramref name="fileName"/> (e.g.
	/// <c>misc/gameparam</c>, <c>timeservice.rfl</c>) select the root class via the known-file map and the file-name rule;
	/// <paramref name="resourceType"/> (the PAC type, e.g. <c>ResGismoConfigPlan</c>) or else the file extension selects the
	/// fixed class of a REF2 resource type; pass <paramref name="rootClass"/> to force one. <paramref name="useFileMap"/>
	/// false skips the known-file map. Throws <see cref="InvalidDataException"/> for damaged files and
	/// <see cref="NotSupportedException"/> for big-endian or non-v2 BINA containers.
	/// </summary>
	public static RflFile Read( byte[] file, RflTemplates templates, string archiveKey = null, string fileName = null,
		RflClass rootClass = null, bool useFileMap = true, string resourceType = null )
	{
		if ( templates == null ) throw new ArgumentNullException( nameof( templates ) );
		var bina = BinaRelocations.ReadChecked( file );
		int dataSize = bina.StringTableOffset;
		var d = bina.Data;
		int start = bina.DataStart;
		bool header = dataSize >= 0x10 && BitConverter.ToUInt32( d, start ) == Ref2Magic;
		string version = header ? Encoding.ASCII.GetString( d, start + 4, 4 ) : null;
		uint hash = header ? BitConverter.ToUInt32( d, start + 8 ) : 0;
		int rootOffset = header ? 0x10 : 0;
		int rootSize = dataSize - rootOffset;

		string source = "forced";
		var type = rootClass;
		IReadOnlyList<RflClass> candidates;
		if ( type == null )
			type = Identify( templates, header ? hash : null, rootSize, archiveKey, fileName, resourceType, useFileMap, bina, rootOffset, out source, out candidates );
		else
			candidates = new[] { type };
		if ( type == null )
		{
			return new RflFile( bina, header, version, hash, rootOffset, rootSize, null, source, candidates, null,
				System.Array.Empty<long>(), System.Array.Empty<string>() );
		}

		var values = new RflReader( templates, bina );
		var root = values.Read( type, rootOffset );
		return new RflFile( bina, header, version, hash, rootOffset, rootSize, type, source, candidates, root, values.Pointers, values.Anomalies );
	}

	/// <summary>
	/// Chooses the root class of a reflection data file (notes/rfl.md 6.3):
	/// <list type="number">
	/// <item>the known-file map (<see cref="RflTemplates.KnownRflClass"/>), unless <paramref name="useFileMap"/> is false;</item>
	/// <item>the fixed class of a REF2 resource type (<see cref="RflTemplates.KnownResourceClass"/>, by
	/// <paramref name="resourceType"/> or the extension of <paramref name="fileName"/>);</item>
	/// <item>registered classes whose layout hash equals the header's and whose size fits the stored bytes (rounded up to
	/// the class alignment). One: done. Several: drop those wrapped by another candidate (derived from, or the only member
	/// of, another), then prefer the one whose name contains the file stem (without enm_/bos_/obj_/gfx_), then the single
	/// outermost, else the first;</item>
	/// <item>no hash match: the only registered class whose size fills exactly the stored bytes;</item>
	/// <item>given the file's <paramref name="bina"/> container: the class whose pointer fields equal the BINA relocation
	/// table (most pointers, then largest).</item>
	/// </list>
	/// Returns null if nothing fits; <paramref name="method"/> says which rule decided (see <see cref="ClassSource"/>).
	/// Throws <see cref="InvalidDataException"/> if <paramref name="bina"/>'s offset table lies outside its bytes.
	/// </summary>
	public static RflClass IdentifyClass( RflTemplates templates, uint? layoutHash, int available, string archiveKey, string fileName,
		out string method, bool useFileMap = true, BinaFile bina = null, int rootOffset = 0x10, string resourceType = null ) =>
		Identify( templates, layoutHash, available, archiveKey, fileName, resourceType, useFileMap, bina, rootOffset, out method, out _ );

	static RflClass Identify( RflTemplates templates, uint? layoutHash, int available, string archiveKey, string fileName, string resourceType,
		bool useFileMap, BinaFile bina, int rootOffset, out string method, out IReadOnlyList<RflClass> left )
	{
		if ( useFileMap && templates.KnownRflClass( archiveKey, fileName ) is { } known )
		{
			method = "file map";
			left = new[] { known };
			return known;
		}

		if ( templates.KnownResourceClass( resourceType, fileName ) is { } fixedClass )
		{
			method = "resource type";
			left = new[] { fixedClass };
			return fixedClass;
		}

		var candidates = new List<RflClass>();
		if ( layoutHash.HasValue )
		{
			foreach ( var c in templates.ClassesWithLayoutHash( layoutHash.Value ) )
				if ( c.Registered && Fits( c, available ) ) candidates.Add( c );
		}
		if ( candidates.Count == 1 )
		{
			method = "layout-hash";
			left = candidates;
			return candidates[0];
		}
		if ( candidates.Count > 1 )
		{
			var outer = new List<RflClass>();
			foreach ( var a in candidates )
			{
				bool wrapped = false;
				foreach ( var b in candidates )
					wrapped |= b != a && Wraps( b, a );
				if ( !wrapped ) outer.Add( a );
			}
			var key = Normalize( Stem( fileName ) );
			var named = new List<RflClass>();
			if ( key.Length > 0 )
			{
				foreach ( var c in outer )
					if ( Normalize( c.Name ).Contains( key, StringComparison.Ordinal ) ) named.Add( c );
			}
			if ( named.Count == 1 )
			{
				method = "layout-hash + file name";
				left = named;
				return named[0];
			}
			if ( outer.Count == 1 )
			{
				method = "layout-hash + outermost wrapper";
				left = outer;
				return outer[0];
			}
			var pick = named.Count > 0 ? named : outer.Count > 0 ? outer : candidates;
			method = $"layout-hash (ambiguous, first of {pick.Count})";
			left = pick;
			return pick[0];
		}

		RflClass exact = null;
		int exactCount = 0;
		foreach ( var c in templates.Classes )
		{
			if ( !c.Registered || !Fits( c, available ) || c.Size < available ) continue;
			exact = c;
			exactCount++;
		}
		if ( exactCount == 1 )
		{
			method = "exact size (hash not in exe)";
			left = new[] { exact };
			return exact;
		}

		if ( bina != null )
		{
			var table = new HashSet<long>( BinaRelocations.Read( bina ) );
			var best = new List<RflClass>();
			int bestCount = 0;
			foreach ( var c in templates.Classes )
			{
				if ( !c.Registered || !Fits( c, available ) ) continue;
				var reader = new RflReader( templates, bina );
				try
				{
					reader.Read( c, rootOffset );
				}
				catch ( InvalidDataException )
				{
					continue;
				}
				var found = new HashSet<long>( reader.Pointers );
				if ( found.Count == 0 || !found.SetEquals( table ) ) continue;
				if ( best.Count == 0 || found.Count > bestCount || found.Count == bestCount && c.Size > best[0].Size )
				{
					best.Clear();
					best.Add( c );
					bestCount = found.Count;
				}
				else if ( found.Count == bestCount && c.Size == best[0].Size )
				{
					best.Add( c );
				}
			}
			if ( best.Count > 0 )
			{
				method = "pointer fields == BINA offset table (hash not in exe)";
				left = best;
				return best[0];
			}
		}

		method = "unidentified";
		left = System.Array.Empty<RflClass>();
		return null;
	}

	/// <summary>True if the class fits the stored bytes, allowing for dropped tail padding.</summary>
	public static bool Fits( RflClass c, int available )
	{
		int a = Math.Max( c.Alignment, 1 );
		return c.Size <= (available + a - 1) / a * a;
	}

	/// <summary><paramref name="outer"/> derives from <paramref name="inner"/>, or its only own member is an inner struct at +0.</summary>
	static bool Wraps( RflClass outer, RflClass inner )
	{
		if ( outer.Parent == inner ) return true;
		return outer.Members.Count == 1 && outer.Members[0].Type == RflMemberType.Struct && outer.Members[0].StructType == inner && outer.Members[0].Offset == 0;
	}

	static string Stem( string fileName )
	{
		if ( string.IsNullOrEmpty( fileName ) ) return "";
		var name = fileName.Replace( '\\', '/' );
		int slash = name.LastIndexOf( '/' );
		if ( slash >= 0 ) name = name[(slash + 1)..];
		int dot = name.LastIndexOf( '.' );
		if ( dot > 0 ) name = name[..dot];
		foreach ( var prefix in new[] { "enm_", "bos_", "obj_", "gfx_" } )
		{
			if ( name.StartsWith( prefix, StringComparison.Ordinal ) ) name = name[prefix.Length..];
		}
		return name;
	}

	static string Normalize( string s )
	{
		var sb = new StringBuilder( s.Length );
		foreach ( char ch in s )
		{
			char c = char.ToLowerInvariant( ch );
			if ( c is >= 'a' and <= 'z' or >= '0' and <= '9' ) sb.Append( c );
		}
		return sb.ToString();
	}
}
