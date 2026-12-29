namespace HedgehogEngine2.Formats;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// A CRI ADX2 cue sheet (.acb): one @UTF table "Header" with one row whose data columns hold nested @UTF tables
/// (CueTable, CueNameTable, SequenceTable, TrackTable, TrackEventTable, SynthTable, WaveformTable, command tables, AISAC
/// and graph tables, StringValueTable, AcfReferenceTable, StopAction...), the embedded wave bank (AwbFile, AFS2) and,
/// for streamed sheets, the name and header of the external .awb (StreamAwbHash, StreamAwbAfs2Header).
/// <para>
/// Cue graph: <c>CueName → Cue → Sequence → Tracks → TrackEvent noteOn (2000) → Synth → Waveform</c>; a noteOn of kind 3
/// and a synth item of kind 7 start another Sequence of the sheet. <see cref="CuePlan"/> turns a cue into playback data.
/// </para>
/// <para>
/// Opening reads the tables but not the embedded or external wave data: waveform bytes are read on demand
/// (<see cref="ReadWaveform"/>). Everything is parsed up front, so a sheet is safe to use from several threads.
/// </para>
/// </summary>
public sealed class AcbCueSheet
{
	/// <summary>The .acb path relative to the data root ('/' separators), or a label for sheets read from memory.</summary>
	public string Path { get; }

	/// <summary>Header.Name, e.g. <c>se_miller_character_shadow</c>.</summary>
	public string Name { get; }

	/// <summary>File name without folder and extension.</summary>
	public string FileName { get; }

	/// <summary>Folder of <see cref="Path"/> ("" at the root).</summary>
	public string Folder { get; }

	/// <summary>Header.Version, e.g. 0x01420100 for "ACB Format/PC Ver.1.42.1".</summary>
	public uint Version { get; }
	public string VersionString { get; }

	/// <summary>Number of the first AISAC control: sheets before version 1.39 count them from 1000, and command 75 leaves that out.</summary>
	public int FirstControl => Version < 0x01390000 ? 1000 : 0;

	/// <summary>Header.AcbVolume: a factor for every cue of the sheet (0.24 on Shadow's sheet, 1 elsewhere).</summary>
	public float Volume { get; }

	/// <summary>Header.CuePriorityType (0 on the gameplay voice sheets, 255 otherwise).</summary>
	public int CuePriorityType { get; }

	/// <summary>Header.NumCueLimit: 1 on the gameplay voice sheets = one cue of the sheet at a time (unverified); 0 = no limit.</summary>
	public int NumCueLimit { get; }

	/// <summary>Voice language from a <c>vo_*_&lt;xx&gt;</c> or <c>voice_*_&lt;xx&gt;</c> file name (<c>en</c>, <c>ja</c>...), else null.</summary>
	public string Language { get; }

	/// <summary>A <c>_adlib_</c> voice sheet (Japanese ad-lib takes).</summary>
	public bool IsAdlib { get; }

	/// <summary>The sheet is under <c>dlc/</c>.</summary>
	public bool IsDlc { get; }

	public CriUtfTable Header { get; }
	public IReadOnlyList<AcbCue> Cues => cues;
	public IReadOnlyList<AcbSequence> Sequences => sequences;
	public IReadOnlyList<AcbBlockSequence> BlockSequences => blockSequences;
	public IReadOnlyList<AcbTrack> Tracks => tracks;
	public IReadOnlyList<AcbSynth> Synths => synths;
	public IReadOnlyList<AcbWaveform> Waveforms => waveforms;
	public IReadOnlyList<AcbAisac> Aisacs => aisacs;
	public IReadOnlyList<AcbGraph> Graphs => graphs;

	/// <summary>StringValueTable (bus names for command 111).</summary>
	public IReadOnlyList<string> Strings => strings;

	public IReadOnlyList<AcbAcfReference> AcfReferences => acfReferences;
	public IReadOnlyDictionary<int, string> AisacControlNames => aisacControlNames;

	/// <summary>The embedded wave bank (AwbFile), or null for stream-only sheets.</summary>
	public Afs2Archive MemoryAwb { get; }

	/// <summary>External stream banks by port.</summary>
	public IReadOnlyList<AcbStreamAwb> StreamAwbs => streamAwbs;

	/// <summary>Problems that don't stop the sheet from loading (e.g. a missing .awb).</summary>
	public IReadOnlyList<string> Warnings => warnings;

	/// <summary>Nested tables by Header column name (only those holding a @UTF table).</summary>
	public IReadOnlyDictionary<string, CriUtfTable> Tables => tables;

	readonly IGameFiles files;
	readonly Dictionary<string, CriUtfTable> tables = new( StringComparer.Ordinal );
	readonly List<string> warnings = new();
	readonly AcbCue[] cues;
	readonly AcbSequence[] sequences;
	readonly AcbBlockSequence[] blockSequences;
	readonly AcbTrack[] tracks;
	readonly AcbSynth[] synths;
	readonly AcbWaveform[] waveforms;
	readonly AcbAisac[] aisacs;
	readonly AcbGraph[] graphs;
	readonly string[] strings;
	readonly AcbAcfReference[] acfReferences;
	readonly Dictionary<int, string> aisacControlNames = new();
	readonly AcbStreamAwb[] streamAwbs;
	readonly Dictionary<string, AcbCue> cuesByName = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<uint, AcbCue> cuesById = new();
	readonly Dictionary<(int Cue, int Block), CuePlan> plans = new();

	/// <summary>Reads a sheet from the game files: the tables only (the embedded wave bank stays on disk), plus the external .awb tables of contents.</summary>
	public static AcbCueSheet Open( IGameFiles files, string path )
	{
		path = path.Replace( '\\', '/' ).TrimStart( '/' );
		using var s = files.OpenRead( path );
		var first = new byte[0x20];
		StreamUtil.ReadExactly( s, 0, first );
		if ( !CriUtfTable.IsUtf( first ) ) throw new InvalidDataException( $"{path}: not an ACB (@UTF) file." );
		int stringsStart = 8 + (int)BinaryPrimitives.ReadUInt32BigEndian( first.AsSpan( 0x0C ) );
		int head = CriUtfTable.HeadSize( first );
		if ( stringsStart > head ) head = (int)s.Length; // string pool after the data area: read everything
		var headBytes = new byte[head];
		StreamUtil.ReadExactly( s, 0, headBytes );
		var header = CriUtfTable.Read( headBytes );

		// Every non-empty data column except the wave bank: nested tables and small blobs (header copies, hashes).
		var blobs = new Dictionary<string, (byte[] Data, int Offset)>( StringComparer.Ordinal );
		CriUtfData awb = default;
		if ( header.RowCount > 0 )
		{
			for ( int c = 0; c < header.Columns.Count; c++ )
			{
				var column = header.Columns[c];
				if ( column.Type != CriUtfType.Data ) continue;
				var d = header.GetData( 0, c );
				if ( d.IsEmpty ) continue;
				if ( column.Name == "AwbFile" ) { awb = d; continue; }
				if ( d.Offset + (long)d.Size <= headBytes.Length ) { blobs[column.Name] = (headBytes, d.Offset); continue; }
				var bytes = new byte[d.Size];
				StreamUtil.ReadExactly( s, d.Offset, bytes );
				blobs[column.Name] = (bytes, 0);
			}
		}
		Afs2Archive memory = null;
		if ( !awb.IsEmpty )
		{
			var sig = new byte[0x10];
			StreamUtil.ReadExactly( s, awb.Offset, sig );
			if ( Afs2Archive.IsAfs2( sig ) ) memory = Afs2Archive.Open( files, path, awb.Offset, awb.Size );
		}
		return new AcbCueSheet( files, path, header, blobs, memory );
	}

	/// <summary>A sheet held entirely in memory (e.g. from an archive). External .awb files are looked up through <paramref name="files"/> when given.</summary>
	public static AcbCueSheet FromBytes( byte[] data, string path = "memory.acb", IGameFiles files = null )
	{
		var header = CriUtfTable.Read( data );
		var blobs = new Dictionary<string, (byte[] Data, int Offset)>( StringComparer.Ordinal );
		Afs2Archive memory = null;
		if ( header.RowCount > 0 )
		{
			for ( int c = 0; c < header.Columns.Count; c++ )
			{
				var column = header.Columns[c];
				if ( column.Type != CriUtfType.Data ) continue;
				var d = header.GetData( 0, c );
				if ( d.IsEmpty ) continue;
				if ( column.Name == "AwbFile" )
				{
					if ( Afs2Archive.IsAfs2( data.AsSpan( d.Offset, d.Size ) ) ) memory = Afs2Archive.FromBytes( data, d.Offset, d.Size );
					continue;
				}
				blobs[column.Name] = (data, d.Offset);
			}
		}
		return new AcbCueSheet( files, path.Replace( '\\', '/' ), header, blobs, memory );
	}

	AcbCueSheet( IGameFiles files, string path, CriUtfTable header, Dictionary<string, (byte[] Data, int Offset)> blobs, Afs2Archive memory )
	{
		this.files = files;
		Path = path;
		Header = header;
		MemoryAwb = memory;
		int slash = path.LastIndexOf( '/' );
		Folder = slash < 0 ? "" : path[..slash];
		FileName = path[(slash + 1)..];
		int dot = FileName.LastIndexOf( '.' );
		if ( dot > 0 ) FileName = FileName[..dot];
		IsDlc = path.StartsWith( "dlc/", StringComparison.OrdinalIgnoreCase );

		if ( header.Name != "Header" ) throw new InvalidDataException( $"{path}: root table is '{header.Name}', not 'Header'." );
		if ( header.RowCount < 1 ) throw new InvalidDataException( $"{path}: empty Header table." );
		Name = header.GetString( 0, "Name", "" );
		if ( string.IsNullOrEmpty( Name ) ) Name = FileName;
		Version = (uint)header.GetInt( 0, "Version" );
		VersionString = (header.GetString( 0, "VersionString", "" ) ?? "").Trim();
		Volume = header.HasColumn( "AcbVolume" ) ? header.GetFloat( 0, "AcbVolume", 1 ) : 1;
		CuePriorityType = (int)header.GetInt( 0, "CuePriorityType", 255 );
		NumCueLimit = (int)header.GetInt( 0, "NumCueLimit" );
		(Language, IsAdlib) = LanguageOf( FileName );

		foreach ( var (name, blob) in blobs )
			if ( CriUtfTable.IsUtf( blob.Data.AsSpan( blob.Offset ) ) )
				tables[name] = CriUtfTable.Read( blob.Data, blob.Offset );

		strings = ReadStrings();
		acfReferences = ReadAcfReferences();
		var controlNames = Table( "AisacControlNameTable" );
		for ( int r = 0; r < (controlNames?.RowCount ?? 0); r++ )
			aisacControlNames.TryAdd( (int)controlNames.GetInt( r, "AisacControlId" ), controlNames.GetString( r, "AisacControlName" ) );
		var globalNames = ReadGlobalAisacNames();
		var stopActions = ReadStopActions();
		graphs = ReadGraphs();
		aisacs = ReadAisacs();
		waveforms = ReadWaveforms();
		synths = ReadSynths( globalNames );
		tracks = ReadTracks( globalNames );
		sequences = ReadSequences( globalNames, stopActions, ReadActionTracks() );
		blockSequences = ReadBlockSequences( globalNames );
		cues = ReadCues();
		streamAwbs = ReadStreamAwbs( blobs );
	}

	/// <summary>A nested table by Header column name, or null.</summary>
	public CriUtfTable Table( string column ) => tables.TryGetValue( column, out var t ) ? t : null;

	/// <summary>("en", false) for vo_miller_act_en, ("ja", true) for vo_miller_act_adlib_ja, (null, false) for non-voice sheets.</summary>
	public static (string Language, bool Adlib) LanguageOf( string fileName )
	{
		if ( !fileName.StartsWith( "vo_", StringComparison.OrdinalIgnoreCase ) && !fileName.StartsWith( "voice_", StringComparison.OrdinalIgnoreCase ) ) return (null, false);
		string last = fileName[(fileName.LastIndexOf( '_' ) + 1)..].ToLowerInvariant();
		// The voices both games come with; two other letters name a speaker (the Koco of voice_rangers_ck)
		if ( last is not ("de" or "en" or "es" or "fr" or "it" or "ja") ) return (null, false);
		return (last, fileName.Contains( "_adlib_", StringComparison.OrdinalIgnoreCase ));
	}

	// ---------------------------------------------------------------------------------------------------- table readers

	CriUtfTable CommandTable( string preferred )
	{
		// Older ACB versions keep every command list in one "CommandTable".
		return Table( preferred ) ?? Table( "CommandTable" );
	}

	static AcbCommand[] CommandsAt( CriUtfTable table, long row )
	{
		if ( table == null || row < 0 || row >= table.RowCount || row == 0xFFFF ) return Array.Empty<AcbCommand>();
		var d = table.GetData( (int)row, "Command" );
		return d.IsEmpty ? Array.Empty<AcbCommand>() : AcbCommand.ParseList( table.Buffer.AsSpan( d.Offset, d.Size ) );
	}

	AcbParameters ParametersAt( CriUtfTable table, long row )
	{
		var list = CommandsAt( table, row );
		return list.Length == 0 ? AcbParameters.Empty : new AcbParameters( list, strings );
	}

	string[] ReadStrings()
	{
		var t = Table( "StringValueTable" );
		var list = new string[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ ) list[r] = t.GetString( r, "StringValue", "" );
		return list;
	}

	AcbAcfReference[] ReadAcfReferences()
	{
		var t = Table( "AcfReferenceTable" );
		var list = new AcbAcfReference[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
			list[r] = new AcbAcfReference
			{
				Type = (int)t.GetInt( r, "Type" ),
				Name = t.GetString( r, "Name", "" ),
				Name2 = t.GetString( r, "Name2", "" ),
				Id = (uint)t.GetInt( r, "Id", 0xFFFFFFFF ),
			};
		return list;
	}

	string[] ReadGlobalAisacNames()
	{
		var t = Table( "GlobalAisacReferenceTable" );
		var list = new string[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ ) list[r] = t.GetString( r, "Name", "" );
		return list;
	}

	static IReadOnlyList<string> Slice( string[] names, long start, long count )
	{
		if ( count <= 0 || start < 0 || start == 0xFFFF || start >= names.Length ) return Array.Empty<string>();
		int n = (int)Math.Min( count, names.Length - start );
		var list = new string[n];
		Array.Copy( names, (int)start, list, 0, n );
		return list;
	}

	AcbAction[] ReadStopActions()
	{
		var t = Table( "StopAction" );
		var list = new AcbAction[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
			list[r] = new AcbAction
			{
				ActionType = (int)t.GetInt( r, "ActionType" ),
				TargetType = (int)t.GetInt( r, "TargetType" ),
				TargetName = t.GetString( r, "TargetName", "" ),
				TargetId = (uint)t.GetInt( r, "TargetID", t.GetInt( r, "TargetId", 0xFFFFFFFF ) ),
				TargetAcbName = t.GetString( r, "TargetAcbName", "" ),
				TargetScope = (int)t.GetInt( r, "TargetScope", t.GetInt( r, "Scope" ) ),
				TargetTrackNo = (int)t.GetInt( r, "TargetTrackNo", 0xFFFF ),
			};
		return list;
	}

	/// <summary>
	/// The actions of every ActionTrackTable row. Unlike a normal track's, its list of events is the one CommandIndex
	/// names; the waits between them say when each action runs.
	/// </summary>
	AcbAction[][] ReadActionTracks()
	{
		var t = Table( "ActionTrackTable" );
		var events = CommandTable( "TrackEventTable" );
		var list = new AcbAction[t?.RowCount ?? 0][];
		for ( int r = 0; r < list.Length; r++ )
		{
			var actions = new List<AcbAction>();
			int time = 0;
			foreach ( var e in CommandsAt( events, t.GetInt( r, "CommandIndex", 0xFFFF ) ) )
			{
				if ( e.Code == AcbCommandCode.Wait ) time += (int)Math.Min( e.U32(), int.MaxValue / 4 );
				if ( e.Code is < AcbAction.Start or > AcbAction.Fade ) continue;
				actions.Add( new AcbAction
				{
					ActionType = e.Code,
					AtMs = time,
					FadeMs = e.Code == AcbAction.Fade ? e.U16() : 0,
					Level = e.Code == AcbAction.Fade ? e.U16( 2 ) / 100f : 1,
					TargetType = (int)t.GetInt( r, "TargetType" ),
					TargetName = t.GetString( r, "TargetName", "" ),
					TargetId = (uint)t.GetInt( r, "TargetId", 0xFFFFFFFF ),
					TargetAcbName = t.GetString( r, "TargetAcbName", "" ),
					TargetScope = (int)t.GetInt( r, "Scope" ),
					TargetTrackNo = (int)t.GetInt( r, "TargetTrackNo", 0xFFFF ),
				} );
			}
			list[r] = actions.ToArray();
		}
		return list;
	}

	AcbGraph[] ReadGraphs() => AcbGraph.ReadAll( Table( "GraphTable" ) );

	AcbAisac[] ReadAisacs()
	{
		var t = Table( "AisacTable" );
		var list = new AcbAisac[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ ) list[r] = AcbAisac.Read( t, r, graphs, aisacControlNames );
		return list;
	}

	AcbWaveform[] ReadWaveforms()
	{
		var t = Table( "WaveformTable" );
		var ext = Table( "WaveformExtensionDataTable" );
		var list = new AcbWaveform[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
		{
			long id = t.GetInt( r, "Id", -1 ); // older ACBs: one Id for both banks
			var w = new AcbWaveform
			{
				Index = r,
				EncodeType = (int)t.GetInt( r, "EncodeType" ),
				Streaming = (AcbStreaming)t.GetInt( r, "Streaming" ),
				MemoryAwbId = (int)t.GetInt( r, "MemoryAwbId", id ),
				StreamAwbId = (int)t.GetInt( r, "StreamAwbId", id ),
				StreamAwbPort = (int)t.GetInt( r, "StreamAwbPortNo", 0 ),
				Channels = (int)t.GetInt( r, "NumChannels" ),
				SampleRate = (int)t.GetInt( r, "SamplingRate" ),
				SampleCount = (int)t.GetInt( r, "NumSamples" ),
				LoopFlag = (int)t.GetInt( r, "LoopFlag" ),
			};
			long e = t.GetInt( r, "ExtensionData", 0xFFFF );
			if ( ext != null && e >= 0 && e < ext.RowCount && e != 0xFFFF )
			{
				w.ExtensionIndex = (int)e;
				w.LoopStart = (int)ext.GetInt( (int)e, "LoopStart", -1 );
				w.LoopEnd = (int)ext.GetInt( (int)e, "LoopEnd", -1 );
			}
			list[r] = w;
		}
		return list;
	}

	AcbSynth[] ReadSynths( string[] globalNames )
	{
		var t = Table( "SynthTable" );
		var commands = CommandTable( "SynthCommandTable" );
		var list = new AcbSynth[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
		{
			var raw = t.GetU16List( r, "ReferenceItems" );
			var items = new List<AcbSynthItem>();
			for ( int i = 0; i + 1 < raw.Length; i += 2 )
			{
				if ( raw[i] == 0 ) break; // kind 0: no item (end)
				items.Add( new AcbSynthItem( raw[i], raw[i + 1] ) );
			}
			list[r] = new AcbSynth
			{
				Index = r,
				Type = (AcbSequenceType)t.GetInt( r, "Type" ),
				Items = items,
				Weights = t.GetU16List( r, "TrackValues" ),
				Parameters = ParametersAt( commands, t.GetInt( r, "CommandIndex", 0xFFFF ) ),
				LocalAisacs = t.GetU16List( r, "LocalAisacs" ),
				GlobalAisacs = Slice( globalNames, t.GetInt( r, "GlobalAisacStartIndex", 0xFFFF ), t.GetInt( r, "GlobalAisacNumRefs" ) ),
			};
		}
		return list;
	}

	AcbTrack[] ReadTracks( string[] globalNames )
	{
		var t = Table( "TrackTable" );
		var events = CommandTable( "TrackEventTable" );
		var commands = CommandTable( "TrackCommandTable" );
		var list = new AcbTrack[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
			list[r] = new AcbTrack
			{
				Index = r,
				Events = CommandsAt( events, t.GetInt( r, "EventIndex", 0xFFFF ) ),
				Parameters = ParametersAt( commands, t.GetInt( r, "CommandIndex", 0xFFFF ) ),
				LocalAisacs = t.GetU16List( r, "LocalAisacs" ),
				GlobalAisacs = Slice( globalNames, t.GetInt( r, "GlobalAisacStartIndex", 0xFFFF ), t.GetInt( r, "GlobalAisacNumRefs" ) ),
			};
		return list;
	}

	AcbSequence[] ReadSequences( string[] globalNames, AcbAction[] stopActions, AcbAction[][] actionTracks )
	{
		var t = Table( "SequenceTable" );
		var commands = CommandTable( "SeqCommandTable" );
		var list = new AcbSequence[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
		{
			var atStop = new List<AcbAction>();
			long first = t.GetInt( r, "StopActionStartIndex", 0xFFFF ), count = t.GetInt( r, "NumStopAction" );
			for ( long i = 0; i < count && first != 0xFFFF && first + i < stopActions.Length; i++ )
				atStop.Add( stopActions[first + i] );
			var actions = new List<AcbAction>();
			first = t.GetInt( r, "ActionTrackStartIndex", 0xFFFF );
			count = t.GetInt( r, "NumActionTracks" );
			for ( long i = 0; i < count && first != 0xFFFF && first + i < actionTracks.Length; i++ )
				actions.AddRange( actionTracks[first + i] );
			list[r] = new AcbSequence
			{
				Index = r,
				Type = (AcbSequenceType)t.GetInt( r, "Type" ),
				Tracks = TrackList( t, r ),
				Weights = t.GetU16List( r, "TrackValues" ),
				Parameters = ParametersAt( commands, t.GetInt( r, "CommandIndex", 0xFFFF ) ),
				LocalAisacs = t.GetU16List( r, "LocalAisacs" ),
				GlobalAisacs = Slice( globalNames, t.GetInt( r, "GlobalAisacStartIndex", 0xFFFF ), t.GetInt( r, "GlobalAisacNumRefs" ) ),
				StopActions = atStop,
				Actions = actions,
				PlaybackRatio = (int)t.GetInt( r, "PlaybackRatio", 100 ),
			};
		}
		return list;
	}

	/// <summary>The first NumTracks entries of a row's TrackIndex.</summary>
	static int[] TrackList( CriUtfTable t, int row )
	{
		var all = t.GetU16List( row, "TrackIndex" );
		var list = new int[(int)Math.Min( t.GetInt( row, "NumTracks", all.Length ), all.Length )];
		Array.Copy( all, list, list.Length );
		return list;
	}

	AcbBlockSequence[] ReadBlockSequences( string[] globalNames )
	{
		var t = Table( "BlockSequenceTable" );
		var b = Table( "BlockTable" );
		var commands = CommandTable( "SeqCommandTable" );
		var list = new AcbBlockSequence[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
		{
			var blocks = new List<AcbBlock>();
			foreach ( int row in t.GetU16List( r, "BlockIndex" ) )
			{
				if ( b == null || row >= b.RowCount || blocks.Count >= t.GetInt( r, "NumBlocks" ) ) break;
				long name = b.GetInt( row, "Name", 0xFFFF ), divisions = b.GetInt( row, "TransitionTimingValue", 0xFFFF ), repeats = b.GetInt( row, "NumLoops" );
				var targets = b.GetU16List( row, "DestinationBlocks" );
				blocks.Add( new AcbBlock
				{
					Index = row,
					Name = name < strings.Length ? strings[name] : null,
					LengthMs = b.GetInt( row, "Length" ) + b.GetInt( row, "LengthUs" ) / 1000.0,
					End = (AcbBlockEnd)b.GetInt( row, "PlaybackType" ),
					Repeats = repeats == 0xFFFF ? -1 : (int)repeats,
					Target = targets.Length > 0 ? targets[0] : -1,
					Divisions = b.GetInt( row, "TransitionTiming" ) == 1 && divisions != 0xFFFF ? (int)divisions : 0,
					Tracks = TrackList( b, row ),
					LocalAisacs = b.GetU16List( row, "Aisacs" ),
				} );
			}
			list[r] = new AcbBlockSequence
			{
				Index = r,
				Tracks = TrackList( t, r ),
				Blocks = blocks,
				Parameters = ParametersAt( commands, t.GetInt( r, "CommandIndex", 0xFFFF ) ),
				LocalAisacs = t.GetU16List( r, "LocalAisacs" ),
				GlobalAisacs = Slice( globalNames, t.GetInt( r, "GlobalAisacStartIndex", 0xFFFF ), t.GetInt( r, "GlobalAisacNumRefs" ) ),
			};
		}
		return list;
	}

	AcbCue[] ReadCues()
	{
		var t = Table( "CueTable" );
		var list = new AcbCue[t?.RowCount ?? 0];
		for ( int r = 0; r < list.Length; r++ )
		{
			list[r] = new AcbCue
			{
				Index = r,
				Id = (uint)t.GetInt( r, "CueId" ),
				ReferenceType = (AcbReferenceType)t.GetInt( r, "ReferenceType" ),
				ReferenceIndex = (int)t.GetInt( r, "ReferenceIndex" ),
				Length = (uint)t.GetInt( r, "Length" ),
				UserData = t.GetString( r, "UserData", "" ),
				NumRelatedWaveforms = (int)t.GetInt( r, "NumRelatedWaveforms" ),
			};
			cuesById.TryAdd( list[r].Id, list[r] );
		}
		var names = Table( "CueNameTable" );
		for ( int r = 0; r < (names?.RowCount ?? 0); r++ )
		{
			int index = (int)names.GetInt( r, "CueIndex" );
			string name = names.GetString( r, "CueName", "" );
			if ( index < 0 || index >= list.Length || string.IsNullOrEmpty( name ) ) continue;
			list[index].Name ??= name;
			cuesByName.TryAdd( name, list[index] );
		}
		return list;
	}

	AcbStreamAwb[] ReadStreamAwbs( Dictionary<string, (byte[] Data, int Offset)> blobs )
	{
		var hash = Table( "StreamAwbHash" );
		var headers = Table( "StreamAwbAfs2Header" );
		var result = new List<AcbStreamAwb>();
		string prefix = Folder.Length > 0 ? Folder + "/" : "";
		for ( int port = 0; port < (hash?.RowCount ?? 0); port++ )
		{
			var awb = new AcbStreamAwb { Port = port, Name = hash.GetString( port, "Name", "" ), Hash = hash.GetBytes( port, "Hash" ) };
			awb.Path = prefix + awb.Name + ".awb";
			if ( headers != null && port < headers.RowCount ) awb.HeaderCopy = headers.GetBytes( port, "Header" );
			result.Add( awb );
		}
		if ( result.Count == 0 && waveforms.Length > 0 && Array.Exists( waveforms, w => w.IsStreamed ) )
		{
			// Older sheets have no StreamAwbHash: the stream bank is named after the .acb (vgmstream's fallback).
			var awb = new AcbStreamAwb { Port = 0, Name = FileName, Path = prefix + FileName + ".awb", Hash = Array.Empty<byte>() };
			if ( blobs.TryGetValue( "StreamAwbAfs2Header", out var raw ) && Afs2Archive.IsAfs2( raw.Data.AsSpan( raw.Offset ) ) )
				awb.HeaderCopy = raw.Data.AsSpan( raw.Offset ).ToArray();
			result.Add( awb );
		}

		foreach ( var awb in result )
		{
			if ( files == null || !files.FileExists( awb.Path ) )
			{
				warnings.Add( $"stream bank {awb.Path} is missing" );
				continue;
			}
			try
			{
				long size = files.FileSize( awb.Path );
				awb.Archive = awb.HeaderCopy != null && Afs2Archive.IsAfs2( awb.HeaderCopy )
					? Afs2Archive.FromHeader( awb.HeaderCopy, files, awb.Path, size )
					: Afs2Archive.Open( files, awb.Path );
			}
			catch ( Exception ex ) when ( ex is InvalidDataException or IOException )
			{
				warnings.Add( $"stream bank {awb.Path}: {ex.Message}" );
			}
		}
		return result.ToArray();
	}

	// ---------------------------------------------------------------------------------------------------- lookups

	/// <summary>A cue of this sheet by name, case-insensitive, or null.</summary>
	public AcbCue FindCue( string name ) => name != null && cuesByName.TryGetValue( name, out var cue ) ? cue : null;

	public AcbCue CueById( uint id ) => cuesById.TryGetValue( id, out var cue ) ? cue : null;

	/// <summary>Name of an ACF category id as this sheet references it (AcfReferenceTable type 3), or null.</summary>
	public string CategoryName( int id )
	{
		foreach ( var r in acfReferences )
			if ( r.Type == 3 && r.Id == (uint)id ) return r.Name;
		return null;
	}

	/// <summary>The bank and id holding a waveform's complete stream: the embedded bank for memory waves, the external one for streamed and prefetched waves.</summary>
	public bool TryLocate( int waveform, out Afs2Archive archive, out int id )
	{
		archive = null;
		id = -1;
		if ( waveform < 0 || waveform >= waveforms.Length ) return false;
		var w = waveforms[waveform];
		if ( w.Streaming == AcbStreaming.Memory )
		{
			archive = MemoryAwb;
			id = w.MemoryAwbId;
		}
		else
		{
			int port = w.StreamAwbPort is >= 0 and < 0xFFFF ? w.StreamAwbPort : 0;
			archive = port < streamAwbs.Length ? streamAwbs[port].Archive : null;
			id = w.StreamAwbId;
		}
		return archive != null && archive.Contains( id );
	}

	/// <summary>The encoded bytes of a waveform (an HCA stream in SxSG), read from the .acb or the .awb.</summary>
	public byte[] ReadWaveform( int waveform )
	{
		if ( !TryLocate( waveform, out var archive, out int id ) )
			throw new FileNotFoundException( $"{Path}: waveform {waveform} ({(waveform >= 0 && waveform < waveforms.Length ? waveforms[waveform].ToString() : "out of range")}) has no data." );
		return archive.Read( id );
	}

	/// <summary>The AFS2 subkey that applies to a waveform (0 in SxSG).</summary>
	public ushort SubkeyOf( int waveform ) => TryLocate( waveform, out var archive, out _ ) ? archive.Subkey : (ushort)0;

	/// <summary>
	/// Reads and decodes a waveform to 16-bit PCM (see <see cref="HcaDecoder.Decode"/>). <paramref name="key"/> is the
	/// game's HCA key (0 for both games); the bank's subkey is applied. <paramref name="stopAtLoopEnd"/> drops the tail after a
	/// loop's end, which CRI never plays.
	/// </summary>
	public HcaAudio DecodeWaveform( int waveform, ulong key = 0, bool stopAtLoopEnd = false )
	{
		var w = waveforms[waveform];
		if ( !w.IsHca ) throw new NotSupportedException( $"{Path}: waveform {waveform} has encode type {w.EncodeType}; only HCA is supported." );
		return HcaDecoder.Decode( ReadWaveform( waveform ), key, SubkeyOf( waveform ), stopAtLoopEnd );
	}

	/// <summary>
	/// The playback plan of a cue of this sheet (built once, then cached). Music made of blocks can start at a later one:
	/// <paramref name="block"/> counts within <see cref="CuePlan.Blocks"/>.
	/// </summary>
	public CuePlan GetPlan( AcbCue cue, int block = 0 )
	{
		if ( cue == null ) return null;
		lock ( plans )
		{
			if ( plans.TryGetValue( (cue.Index, block), out var cached ) ) return cached;
		}
		var plan = CuePlan.Build( this, cue, block );
		lock ( plans )
		{
			if ( plans.TryGetValue( (cue.Index, block), out var cached ) ) return cached;
			plans[(cue.Index, block)] = plan;
		}
		return plan;
	}

	public CuePlan GetPlan( string cueName ) => GetPlan( FindCue( cueName ) );

	public override string ToString() => $"{Path} ({Name}: {cues.Length} cues, {waveforms.Length} waveforms)";
}
