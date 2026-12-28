using System;
using HedgehogEngine2.Formats;

namespace HedgehogEngine2;

public abstract partial class He2Mount
{
	/// <summary>The key of the game's encrypted waves, or 0 when they aren't encrypted.</summary>
	protected virtual ulong AudioKey => 0;

	/// <summary>Every cue sheet of the game, or null before the mount is ready.</summary>
	public AcbLibrary Sounds { get; private set; }

	partial void RegisterSounds( MountContext context )
	{
		// Only the sheets' tables are read here; waves are read and decoded when something asks for them.
		Sounds = AcbLibrary.Scan( Files, ( count, body ) => Sandbox.Utility.Parallel.For( 0, count, body ) );
		Sounds.Key = AudioKey;
		foreach ( var error in Sounds.Errors.Take( 20 ) ) Log.Warning( $"{error}" );

		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var sheet in Sounds.Sheets )
		{
			foreach ( var cue in sheet.Cues )
			{
				var plan = sheet.GetPlan( cue );
				if ( plan.IsEmpty ) continue;
				var path = CuePath( sheet, cue.Name );
				if ( !taken.Add( path ) ) continue; // the game finds a cue by its name, so a second one can't be reached either
				context.Add( ResourceType.Sound, path, new CueSoundLoader( plan, 0 ) );
				int variants = CueMix.VariantCount( plan );
				for ( int i = 1; i < variants; i++ )
					context.Add( ResourceType.Sound, $"{path}/{i + 1}", new CueSoundLoader( plan, i ) { Flags = ResourceFlags.DeveloperOnly } );
			}
		}
	}

	partial void ShutdownSounds()
	{
		He2Audio.Shutdown( this );
		Sounds = null;
	}

	/// <summary>Where a cue is mounted, without the extension: <c>sound/bgm_miller/bgm_w01a11</c>.</summary>
	public static string CuePath( AcbCueSheet sheet, string cue ) => $"sound/{sheet.FileName}/{cue}".ToLowerInvariant();
}

/// <summary>
/// A cue as one sound file: its layers mixed, its loop kept. A cue that picks one of several sounds each time it plays has
/// one resource per choice. Playing cues the way the game does (volumes, random pitch, distances) is <see cref="He2Audio"/>'s job.
/// </summary>
sealed class CueSoundLoader( CuePlan plan, int variant ) : ResourceLoader<He2Mount>
{
	protected override async Task<object> LoadAsync()
	{
		ulong key = Host.Sounds.Key;
		CueClip clip = null;
		var pcm = await GameTask.RunInThreadAsync( () => (clip = CueMix.Render( plan, variant, key ))?.ToBytes() );
		if ( pcm is null ) return null;
		await GameTask.MainThread();
		return CueSounds.Create( Path, pcm, clip.Channels, clip.SampleRate, clip.LoopStart, clip.LoopEnd );
	}
}

static class CueSounds
{
	/// <summary>Main thread only: the engine keeps every sound file in a list it doesn't lock (and never frees).</summary>
	public static SoundFile Create( string name, byte[] pcm, int channels, int rate, int loopStart, int loopEnd ) =>
		SoundFile.FromPcm( name, pcm, new SoundFile.PcmOptions { Channels = channels, Rate = (uint)rate, Bits = 16, LoopStart = loopStart, LoopEnd = loopEnd } );
}
