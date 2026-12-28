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

	/// <summary>The archive with the skeleton its clips are named after: another one for a model that borrows them.</summary>
	public PacArchive ClipHome { get; init; }

	/// <summary>The bones of the model itself, also when it plays the clips of somebody else.</summary>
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
	readonly ConcurrentDictionary<(PacEntry, MotionRig), MotionClip> clips = new();
	readonly ConcurrentDictionary<(PacEntry, MotionRig), bool> loading = new();

	/// <summary>
	/// Finds the skeleton and state machine of a model. Variants of a character (<c>enm_man02</c>, <c>chr_shadow_aura</c>) use
	/// the ones of the name they extend. <paramref name="skeleton"/> says whose clips it plays when it has none of its own.
	/// Null when nothing fits. Any thread.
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
			if ( library.Resolve( home, name, "skl.pxd" ) is not { } clipBones ) continue;
			// Who borrows clips still has bones, and quills that swing, of his own.
			var bones = string.IsNullOrEmpty( skeleton ) ? clipBones : Shorter( model ).Select( n => home.Find( n, "skl.pxd" ) ).FirstOrDefault( e => e is not null ) ?? clipBones;
			var rig = rigs.GetOrAdd( bones, e => new Lazy<MotionRig>( () => new MotionRig( Skeleton( e ) ) ) ).Value;
			var pba = library.Resolve( home, bones.Name, "pba" ) is { } file ? PbaFile.Read( file.Read() ) : null;
			return new MotionSource { Home = home, ClipHome = clipBones.Archive, Rig = rig, Machine = asm, MachineName = asmEntry?.Name, SkeletonName = name, Physics = pba };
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
		new[] { source.Home, source.ClipHome }.Distinct().SelectMany( a => a.OfExtension( "anm.pxd" ) )
			.Where( e => e.Name.StartsWith( source.SkeletonName + "@", StringComparison.OrdinalIgnoreCase ) )
			.Select( e => e.Name[(source.SkeletonName.Length + 1)..] );

	/// <summary>A clip's file, and its name with whose it is. Clips made for one scene are found by its archive: "event/scene/x/chr_y@z".</summary>
	PacEntry FileOf( MotionSource source, ref string name )
	{
		var home = source.Home;
		if ( name.LastIndexOf( '/' ) is > 0 and var cut ) (home, name) = (mount.Library?.Get( name[..cut] ), name[(cut + 1)..]);
		if ( !name.Contains( '@' ) ) name = $"{source.SkeletonName}@{name}";
		return home is null ? null : mount.Library?.Resolve( home, name, "anm.pxd" );
	}

	public bool Has( MotionSource source, string name ) => FileOf( source, ref name ) is not null;

	/// <summary>A clip for a source's skeleton, or null while it is being read on another thread. Any thread.</summary>
	public MotionClip Clip( MotionSource source, string name )
	{
		if ( FileOf( source, ref name ) is not { } entry ) return MotionClip.Missing;
		var key = (entry, source.Rig);
		if ( clips.TryGetValue( key, out var clip ) ) return clip;
		if ( loading.TryAdd( key, true ) ) _ = Load( source, entry, name, key );
		return null;
	}

	async Task Load( MotionSource source, PacEntry entry, string name, (PacEntry, MotionRig) key )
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
		var extras = Beside( entry );
		var body = source.Rig.Skeleton;
		// Its tracks are the bones of the skeleton it is named after.
		var owner = name.Split( '@' )[0];
		var tracks = mount.Library.Resolve( entry.Archive, owner, "skl.pxd" ) is { } named ? Skeleton( named ) : body;
		if ( file.TrackCount != tracks.BoneCount ) return MotionClip.Missing;
		var madeOn = MadeOn( entry, extras, owner ) ?? tracks;
		if ( madeOn == body && tracks == body ) return new MotionClip { File = file, Extras = extras };
		if ( file.IsAdditive || ClipFitter.Alike( madeOn, body ) )
			return new MotionClip { File = file, TrackOfBone = body.Names.Select( tracks.IndexOf ).ToArray(), Extras = extras };
		return new MotionClip { File = new ClipFitter( tracks, madeOn, source.Rig ).Fit( file ), Extras = extras };
	}

	/// <summary>
	/// The body a clip was made on, when that isn't the one it is named after: over two hundred of Shadow's clips are Sonic's,
	/// made on his body. The eyes that move along with a clip are named after the body it was made on.
	/// </summary>
	SkeletonPxd MadeOn( PacEntry clip, SideAnimation[] extras, string owner )
	{
		const string Eye = "_eyeL";
		foreach ( var (_, file) in extras ?? [] )
			if ( file.Target is { } eye && eye.EndsWith( Eye, StringComparison.OrdinalIgnoreCase ) && !eye[..^Eye.Length].Equals( owner, StringComparison.OrdinalIgnoreCase )
				&& mount.Library.Resolve( clip.Archive, eye[..^Eye.Length], "skl.pxd" ) is { } bones ) return Skeleton( bones );
		return null;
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
