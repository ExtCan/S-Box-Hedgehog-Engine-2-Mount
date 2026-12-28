using System;
using System.Collections.Concurrent;
using HedgehogEngine2.Formats;
using HedgehogEngine2.Formats.Animation;
using HedgehogEngine2.Formats.AnimGraph;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	MotionLibrary motion;

	/// <summary>The game's skeletons, state machines and clips, read when something first needs them.</summary>
	internal MotionLibrary Motion => motion ??= new MotionLibrary( this );

	partial void ShutdownModels() => motion = null;
}

/// <summary>What a model needs to move: its skeleton, its state machine if it has one, and where its files are.</summary>
sealed class MotionSource
{
	public PacArchive Home { get; init; }
	public MotionRig Rig { get; init; }
	public AsmFile Machine { get; init; }
	public string MachineName { get; init; }

	/// <summary>Parts that swing by themselves, or null.</summary>
	public PbaFile Physics { get; init; }

	/// <summary>The part before the @ of clip names.</summary>
	public string SkeletonName { get; init; }
}

/// <summary>An animation that runs beside a clip: what is shown, or how a material changes.</summary>
sealed record SideAnimation( MirageAnimationKind Kind, MirageAnimationFile File );

/// <summary>
/// Reads and keeps animation files of a mounted game. Clips stay compressed, which makes all of a character's cost about as much
/// memory as one large texture; a playing clip is decoded frame by frame (see <see cref="AnimationSampler"/>).
/// </summary>
sealed class MotionLibrary( He2Mount mount )
{
	readonly ConcurrentDictionary<PacEntry, Lazy<SkeletonPxd>> skeletons = new();
	readonly ConcurrentDictionary<PacEntry, Lazy<MotionRig>> rigs = new();
	readonly ConcurrentDictionary<PacEntry, Lazy<AsmFile>> machines = new();
	readonly ConcurrentDictionary<(PacEntry, string), MotionClip> clips = new();
	readonly ConcurrentDictionary<(PacEntry, string), bool> loading = new();

	/// <summary>
	/// Finds the skeleton and state machine of a model. Variants of a character (<c>enm_man02</c>, <c>chr_shadow_aura</c>) use
	/// the ones of the name they extend. Null when nothing fits. Any thread.
	/// </summary>
	public MotionSource Find( string archive, string model, string machine = null, string skeleton = null )
	{
		if ( mount.Library.Get( archive ) is not { } home ) return null;
		var library = mount.Library;

		PacEntry asmEntry = null;
		if ( machine != "none" )
			foreach ( var name in string.IsNullOrEmpty( machine ) ? Shorter( model ) : [machine] )
				if ( (asmEntry = library.Resolve( home, name, "asm" )) is not null ) break;
		var asm = asmEntry is null ? null : machines.GetOrAdd( asmEntry, e => new Lazy<AsmFile>( () => AsmFile.Read( e.Read() ) ) ).Value;

		// The clips of a machine say whose skeleton it moves.
		var names = string.IsNullOrEmpty( skeleton ) ? Shorter( model ) : [skeleton];
		if ( string.IsNullOrEmpty( skeleton ) && !string.IsNullOrEmpty( machine ) && asm is { Clips.Count: > 0 } )
			names = names.Prepend( asm.Clips[0].ResourceName.Split( '@' )[0] );
		foreach ( var name in names )
		{
			if ( library.Resolve( home, name, "skl.pxd" ) is not { } entry ) continue;
			var rig = rigs.GetOrAdd( entry, e => new Lazy<MotionRig>( () => new MotionRig( Skeleton( e ) ) ) ).Value;
			var pba = library.Resolve( home, name, "pba" ) is { } file ? PbaFile.Read( file.Read() ) : null;
			return new MotionSource { Home = home, Rig = rig, Machine = asm, MachineName = asmEntry?.Name, SkeletonName = name, Physics = pba };
		}
		return null;
	}

	SkeletonPxd Skeleton( PacEntry entry ) => skeletons.GetOrAdd( entry, e => new Lazy<SkeletonPxd>( () => SkeletonPxd.Read( e.Read() ) ) ).Value;

	/// <summary>A name, then the same name with its last part or digits taken off, again and again.</summary>
	static IEnumerable<string> Shorter( string name )
	{
		while ( name.Length > 4 )
		{
			yield return name;
			var digits = name.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' );
			int cut = name.LastIndexOf( '_' );
			if ( digits.Length < name.Length && !digits.EndsWith( '_' ) ) name = digits;
			else if ( cut > 4 ) name = name[..cut];
			else yield break;
		}
	}

	/// <summary>The clips a model of this source can play, without the part before the @.</summary>
	public IEnumerable<string> ClipNames( MotionSource source ) =>
		mount.Library.SearchOrder( source.Home ).Take( 1 ).SelectMany( a => a.OfExtension( "anm.pxd" ) )
			.Where( e => e.Name.StartsWith( source.SkeletonName + "@", StringComparison.OrdinalIgnoreCase ) )
			.Select( e => e.Name[(source.SkeletonName.Length + 1)..] );

	/// <summary>A clip for a source's skeleton, or null while it is being read on another thread. Any thread.</summary>
	public MotionClip Clip( MotionSource source, string name )
	{
		if ( !name.Contains( '@' ) ) name = $"{source.SkeletonName}@{name}";
		if ( mount.Library?.Resolve( source.Home, name, "anm.pxd" ) is not { } entry ) return MotionClip.Missing;
		var key = (entry, source.SkeletonName);
		if ( clips.TryGetValue( key, out var clip ) ) return clip;
		if ( loading.TryAdd( key, true ) ) _ = Load( source, entry, name, key );
		return null;
	}

	async Task Load( MotionSource source, PacEntry entry, string name, (PacEntry, string) key )
	{
		await GameTask.RunInThreadAsync( () =>
		{
			try { clips[key] = Read( source, entry, name ); }
			catch ( Exception e )
			{
				Log.Warning( $"{entry}: {e.Message}" );
				clips[key] = MotionClip.Missing;
			}
			loading.TryRemove( key, out _ );
		} );
	}

	/// <summary>Reads a clip at once, on the calling thread.</summary>
	public MotionClip Read( MotionSource source, PacEntry entry, string name )
	{
		var file = AnimationPxd.Read( entry.Read(), false );
		int[] map = null;
		var owner = name.Split( '@' )[0];
		if ( !owner.Equals( source.SkeletonName, StringComparison.OrdinalIgnoreCase ) && mount.Library.Resolve( entry.Archive, owner, "skl.pxd" ) is { } other )
			map = source.Rig.Skeleton.Names.Select( Skeleton( other ).IndexOf ).ToArray();
		else if ( file.TrackCount != source.Rig.BoneCount )
			return MotionClip.Missing;
		return new MotionClip { File = file, TrackOfBone = map, Extras = Beside( entry ) };
	}

	/// <summary>
	/// Animations named after a clip, alone or with an ending (<c>x@idle.vis-anim</c>, <c>x@idle_eyeL.uv-anim</c>). One whose
	/// name also fits a longer clip name belongs to that clip.
	/// </summary>
	static SideAnimation[] Beside( PacEntry clip )
	{
		var found = new List<SideAnimation>();
		foreach ( var extension in new[] { "vis-anim", "uv-anim", "mat-anim", "pt-anim" } )
			foreach ( var entry in clip.Archive.OfExtension( extension ) )
			{
				if ( !entry.Name.StartsWith( clip.Name, StringComparison.OrdinalIgnoreCase ) ) continue;
				if ( entry.Name.Length > clip.Name.Length && (entry.Name[clip.Name.Length] != '_' || Longer( clip, entry.Name )) ) continue;
				MirageAnimationFile.TryGetKind( extension, out var kind );
				found.Add( new SideAnimation( kind, MirageAnimationFile.Read( entry.Read(), kind ) ) );
			}
		return found.Count > 0 ? found.ToArray() : null;
	}

	static bool Longer( PacEntry clip, string name )
	{
		for ( int cut = name.Length; cut > clip.Name.Length; cut = name.LastIndexOf( '_', cut - 1 ) )
			if ( clip.Archive.Find( name[..cut], "anm.pxd" ) is not null ) return true;
		return false;
	}
}
