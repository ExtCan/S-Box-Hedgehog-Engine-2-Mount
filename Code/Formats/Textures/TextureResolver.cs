namespace HedgehogEngine2.Formats.Textures;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

/// <summary>A texture with all its pixel data, from a complete pac entry or rebuilt from an NTSI stub and its package.</summary>
public sealed class ResolvedTexture
{
	/// <summary>The pac entry name without ".dds".</summary>
	public string Name { get; }
	/// <summary>The complete DDS (header + every mip of every slice).</summary>
	public DdsFile Dds { get; }
	/// <summary>The stub, for streamed textures; null when the pac entry was a complete DDS.</summary>
	public NtsiStub Stub { get; }
	/// <summary>The package the pixels came from, for streamed textures.</summary>
	public NtspPackage Package { get; }
	/// <summary>The package entry, for streamed textures.</summary>
	public NtspEntry PackageEntry { get; }
	/// <summary>Streamed textures: whether the stub's inline mip equals the package's copy; null when there is none.</summary>
	public bool? InlineMipMatches { get; }

	public bool IsStreamed => Stub != null;

	internal ResolvedTexture( string name, DdsFile dds, NtsiStub stub, NtspPackage package, NtspEntry entry, bool? inlineMipMatches )
	{
		Name = name;
		Dds = dds;
		Stub = stub;
		Package = package;
		PackageEntry = entry;
		InlineMipMatches = inlineMipMatches;
	}

	public override string ToString() => IsStreamed ? $"{Name}: {Dds.Describe()} from {Package.Path} {PackageEntry}" : $"{Name}: {Dds.Describe()}";
}

/// <summary>
/// Turns a texture's <c>.dds</c> pac entry into a complete DDS (notes/ntsp.md section 4): a complete entry is used as it
/// is; an NTSI stub is rebuilt as the stub's DDS header (128 or 148 bytes) followed by its package entry's blocks, read
/// in one go: byte-identical to tools/ntsp.py <c>rebuild_dds</c>. The entry is found by the pac entry's name in
/// <c>texture_streaming/&lt;package&gt;.ntsp</c>.
/// <para>
/// Packages are opened once per resolver and kept (tables only, at most 315 KiB each; 12 packages in SxSG); a missing or
/// unreadable package is remembered too and reported by <see cref="TryResolve(PacEntry, out ResolvedTexture, out string)"/>
/// as a message, or by <see cref="Resolve(PacEntry)"/> as <see cref="FileNotFoundException"/>. <see cref="For"/> shares
/// one resolver per <see cref="IGameFiles"/>; call <see cref="Forget"/> when the game is unmounted. Thread-safe.
/// </para>
/// Games without streaming (Forces, Origins) only ever take the complete-entry path.
/// </summary>
public sealed class TextureResolver
{
	static readonly ConditionalWeakTable<IGameFiles, TextureResolver> shared = new();

	public IGameFiles Files { get; }

	readonly object gate = new();
	readonly Dictionary<string, PackageSlot> packages = new( StringComparer.Ordinal );

	sealed class PackageSlot
	{
		public NtspPackage Package;
		public string Error;
	}

	public TextureResolver( IGameFiles files )
	{
		Files = files ?? throw new ArgumentNullException( nameof( files ) );
	}

	/// <summary>The resolver shared by everything reading <paramref name="files"/> (created on first use).</summary>
	public static TextureResolver For( IGameFiles files )
	{
		if ( files == null ) throw new ArgumentNullException( nameof( files ) );
		return shared.GetValue( files, f => new TextureResolver( f ) );
	}

	/// <summary>Drops the shared resolver of <paramref name="files"/> and its cached packages.</summary>
	public static void Forget( IGameFiles files )
	{
		if ( files != null ) shared.Remove( files );
	}

	/// <summary>True if the entry bytes are an NTSI stub (the pixels live in a package).</summary>
	public static bool IsStreamed( ReadOnlySpan<byte> entryData ) => NtsiStub.IsStub( entryData );

	/// <summary>
	/// The package <c>texture_streaming/&lt;name&gt;.ntsp</c>, opened on first use. False, with a message, when the file is
	/// missing or not a valid package; the answer is cached either way.
	/// </summary>
	public bool TryGetPackage( string name, out NtspPackage package, out string error )
	{
		PackageSlot slot;
		lock ( gate )
		{
			if ( !packages.TryGetValue( name ?? "", out slot ) )
			{
				slot = Load( name );
				packages[name ?? ""] = slot;
			}
		}
		package = slot.Package;
		error = slot.Error;
		return package != null;
	}

	/// <summary>The package named <paramref name="name"/>, or null if it is missing or invalid.</summary>
	public NtspPackage GetPackage( string name ) => TryGetPackage( name, out var package, out _ ) ? package : null;

	/// <summary>Every package opened so far.</summary>
	public List<NtspPackage> OpenedPackages()
	{
		var list = new List<NtspPackage>();
		lock ( gate )
		{
			foreach ( var slot in packages.Values )
				if ( slot.Package != null ) list.Add( slot.Package );
		}
		list.Sort( ( a, b ) => string.CompareOrdinal( a.Name, b.Name ) );
		return list;
	}

	PackageSlot Load( string name )
	{
		if ( string.IsNullOrEmpty( name ) || name.Contains( '/' ) || name.Contains( '\\' ) || name.Contains( ':' ) || name.Contains( ".." ) )
			return new PackageSlot { Error = $"invalid texture package name '{name}'" };
		string path = NtspPackage.PathOf( name );
		try
		{
			if ( !Files.FileExists( path ) ) return new PackageSlot { Error = $"texture package {path} does not exist" };
			return new PackageSlot { Package = NtspPackage.Open( Files, path ) };
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			return new PackageSlot { Error = $"texture package {path} can't be read: {e.Message}" };
		}
	}

	/// <summary>Resolves a <c>.dds</c> pac entry; throws when a package or package entry is missing or data is invalid.</summary>
	public ResolvedTexture Resolve( PacEntry entry )
	{
		if ( entry == null ) throw new ArgumentNullException( nameof( entry ) );
		return Resolve( entry.Name, entry.Read(), entry.ToString() );
	}

	/// <summary>
	/// Resolves texture <paramref name="name"/> (pac entry name without ".dds") from the entry's bytes.
	/// <paramref name="origin"/> names the entry in messages.
	/// </summary>
	public ResolvedTexture Resolve( string name, byte[] entryData, string origin = null )
	{
		if ( entryData == null ) throw new ArgumentNullException( nameof( entryData ) );
		origin ??= name;
		if ( DdsFile.IsDds( entryData ) ) return new ResolvedTexture( name, DdsFile.Read( entryData ), null, null, null, null );
		if ( !NtsiStub.IsStub( entryData ) ) throw new InvalidDataException( $"{origin}: neither a DDS file nor an NTSI stub" );

		var (stub, package, entry) = Locate( name, entryData, origin );
		int headerSize = stub.Header.HeaderSize;
		var data = new byte[headerSize + entry.DataSize];
		stub.HeaderBytes.CopyTo( data );
		package.ReadEntry( entry, data.AsSpan( headerSize ) );
		var dds = DdsFile.Read( data );

		bool? inline = null;
		if ( stub.InlineMipSize > 0 )
			inline = stub.InlineMipIndex >= 0 && stub.InlineMipIndex < dds.MipCount &&
				stub.InlineMip.SequenceEqual( dds.Subresource( 0, stub.InlineMipIndex ) );
		return new ResolvedTexture( name, dds, stub, package, entry, inline );
	}

	/// <summary>Where the pixels of a stub are; throws when they are missing or don't fit the stub.</summary>
	internal (NtsiStub Stub, NtspPackage Package, NtspEntry Entry) Locate( string name, byte[] stubData, string origin )
	{
		var stub = NtsiStub.Read( stubData );
		if ( !TryGetPackage( stub.Package, out var package, out string error ) )
			throw new FileNotFoundException( $"{origin}: streamed texture, but {error}" );
		var entry = package.Find( name ) ?? throw new FileNotFoundException( $"{origin}: texture {name} is not in {package.Path}" );
		var problems = stub.CheckEntry( package, entry );
		if ( problems.Count > 0 )
			throw new InvalidDataException( $"{origin}: stub does not match {package.Path} entry {entry.Index}: {string.Join( "; ", problems )}" );
		return (stub, package, entry);
	}

	/// <summary>Like <see cref="Resolve(PacEntry)"/>, but reports missing packages, missing entries and bad data as a message.</summary>
	public bool TryResolve( PacEntry entry, out ResolvedTexture texture, out string error )
	{
		if ( entry == null ) throw new ArgumentNullException( nameof( entry ) );
		byte[] data;
		try
		{
			data = entry.Read();
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or ArgumentException )
		{
			texture = null;
			error = $"{entry}: {e.Message}";
			return false;
		}
		return TryResolve( entry.Name, data, out texture, out error, entry.ToString() );
	}

	/// <summary>Like <see cref="Resolve(string, byte[], string)"/>, but reports problems as a message.</summary>
	public bool TryResolve( string name, byte[] entryData, out ResolvedTexture texture, out string error, string origin = null )
	{
		try
		{
			texture = Resolve( name, entryData, origin );
			error = null;
			return true;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			texture = null;
			error = e.Message;
			return false;
		}
	}
}
