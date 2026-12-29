namespace HedgehogEngine2.Formats;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>An ACF sound category (CategoryTable + CategoryNameTable): what cue command 65 refers to.</summary>
public sealed class AcfCategory
{
	public int Id { get; internal set; }
	public string Name { get; internal set; }
	public int GroupIndex { get; internal set; }
	public override string ToString() => $"{Name} ({Id}, group {GroupIndex})";
}

/// <summary>A DSP bus of an ACF bus setting: level, effects and links (sends) to other buses.</summary>
public sealed class AcfBus
{
	public string Name { get; internal set; }
	public int BusNo { get; internal set; }
	public float Volume { get; internal set; }

	/// <summary>DSP effect names (DspFxTable.DspName), e.g. reverb / limiter / echo.</summary>
	public IReadOnlyList<string> Effects { get; internal set; }

	/// <summary>Sends from this bus into others (name, level).</summary>
	public IReadOnlyList<AcbBusSend> Links { get; internal set; }

	public override string ToString() => $"{Name} {Volume:0.###}{(Effects.Count > 0 ? " [" + string.Join( ",", Effects ) + "]" : "")}{(Links.Count > 0 ? " -> " + string.Join( " ", Links ) : "")}";
}

/// <summary>A named DSP bus setting (DspSettingTable), e.g. <c>DspBusSetting_0</c>, the one the game attaches by default.</summary>
public sealed class AcfDspSetting
{
	public string Name { get; internal set; }
	public IReadOnlyList<AcfBus> Buses { get; internal set; }
	public override string ToString() => $"{Name}: {string.Join( "; ", Buses )}";
}

/// <summary>
/// CRI Atom configuration (.acf; SxSG: <c>sound/boot_sound/Miller_Shadow_SE.acf</c>, "ACF Format/PC Ver.1.31.4"): a one-row
/// @UTF "Header" table like an .acb, holding project-wide objects the cue sheets refer to by id or name: categories
/// (command 65), AISAC control names, global AISACs (GlobalAisacReferenceTable of a sheet, e.g. <c>Aisac_slomo</c>),
/// DSP bus names and settings (command 111). In SxSG no category carries volume commands, so category volumes are the
/// game's option sliders at runtime.
/// </summary>
public sealed class AcfConfig
{
	public string Path { get; }
	public string Name { get; }
	public uint Version { get; }
	public string VersionString { get; }

	/// <summary>Header.CategoriesParPlayback: how many categories one cue may belong to.</summary>
	public int CategoriesPerPlayback { get; }

	public IReadOnlyList<AcfCategory> Categories => categories;
	public IReadOnlyDictionary<int, string> AisacControlNames => controlNames;
	public IReadOnlyList<AcbAisac> GlobalAisacs => globalAisacs;
	public IReadOnlyList<string> BusNames => busNames;
	public IReadOnlyList<AcfDspSetting> DspSettings => dspSettings;
	public IReadOnlyList<AcbGraph> Graphs => graphs;

	/// <summary>Bus names for type-8 (bus send) AISAC graphs: GraphTypeIndexes → BusNameTable (unverified).</summary>
	public IReadOnlyList<string> AisacGraphBuses => aisacGraphBuses;

	public CriUtfTable Header { get; }

	readonly List<AcfCategory> categories = new();
	readonly Dictionary<int, string> controlNames = new();
	readonly List<AcbAisac> globalAisacs = new();
	readonly Dictionary<string, AcbAisac> globalByName = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> busNames = new();
	readonly List<string> aisacGraphBuses = new();
	readonly List<AcfDspSetting> dspSettings = new();
	readonly AcbGraph[] graphs;

	public static AcfConfig Open( IGameFiles files, string path ) => Read( StreamUtil.ReadAll( files, path ), path );

	public static AcfConfig Read( byte[] data, string path = "memory.acf" ) => new( data, path );

	AcfConfig( byte[] data, string path )
	{
		Path = path;
		Header = CriUtfTable.Read( data );
		if ( Header.RowCount < 1 ) throw new InvalidDataException( $"{path}: empty ACF header." );
		Name = Header.GetString( 0, "Name", "" );
		Version = (uint)Header.GetInt( 0, "Version" );
		VersionString = (Header.GetString( 0, "VersionString", "" ) ?? "").Trim();
		CategoriesPerPlayback = (int)Header.GetInt( 0, "CategoriesParPlayback" );

		var names = Header.GetTable( 0, "CategoryNameTable" );
		var cats = Header.GetTable( 0, "CategoryTable" );
		for ( int r = 0; r < (names?.RowCount ?? 0); r++ )
		{
			int index = (int)names.GetInt( r, "Index" );
			if ( cats == null || index < 0 || index >= cats.RowCount ) continue;
			categories.Add( new AcfCategory
			{
				Id = (int)cats.GetInt( index, "Id" ),
				Name = names.GetString( r, "Name", "" ),
				GroupIndex = (int)cats.GetInt( index, "GroupIndex" ),
			} );
		}
		categories.Sort( ( a, b ) => a.Id.CompareTo( b.Id ) );

		var controls = Header.GetTable( 0, "AisacControlNameTable" );
		for ( int r = 0; r < (controls?.RowCount ?? 0); r++ )
			controlNames.TryAdd( (int)controls.GetInt( r, "AisacControlId" ), controls.GetString( r, "AisacControlName", "" ) );

		var bus = Header.GetTable( 0, "BusNameTable" );
		for ( int r = 0; r < (bus?.RowCount ?? 0); r++ ) busNames.Add( bus.GetString( r, "StringValue", "" ) );
		var graphBuses = Header.GetTable( 0, "BusNameIndexListForAisacGraphType" );
		for ( int r = 0; r < (graphBuses?.RowCount ?? 0); r++ ) aisacGraphBuses.Add( BusName( (int)graphBuses.GetInt( r, "Id" ) ) );

		graphs = AcbGraph.ReadAll( Header.GetTable( 0, "GraphTable" ) );
		var global = Header.GetTable( 0, "GlobalAisacTable" );
		var globalNames = Header.GetTable( 0, "GlobalAisacNameTable" );
		var aisacs = new AcbAisac[global?.RowCount ?? 0];
		for ( int r = 0; r < aisacs.Length; r++ ) aisacs[r] = AcbAisac.Read( global, r, graphs, controlNames );
		for ( int r = 0; r < (globalNames?.RowCount ?? 0); r++ )
		{
			int index = (int)globalNames.GetInt( r, "Index" );
			if ( index < 0 || index >= aisacs.Length ) continue;
			aisacs[index].Name ??= globalNames.GetString( r, "Name", "" );
			globalByName.TryAdd( globalNames.GetString( r, "Name", "" ), aisacs[index] );
		}
		globalAisacs.AddRange( aisacs );

		ReadDspSettings();
	}

	string BusName( int index ) => index >= 0 && index < busNames.Count ? busNames[index] : null;

	void ReadDspSettings()
	{
		var settings = Header.GetTable( 0, "DspSettingTable" );
		var buses = Header.GetTable( 0, "BusTable" );
		var links = Header.GetTable( 0, "BusLinkTable" );
		var fx = Header.GetTable( 0, "DspFxTable" );
		for ( int s = 0; s < (settings?.RowCount ?? 0); s++ )
		{
			var list = new List<AcfBus>();
			int first = (int)settings.GetInt( s, "StartIndex" ), count = (int)settings.GetInt( s, "NumBuses" );
			for ( int b = first; b < first + count && buses != null && b < buses.RowCount; b++ )
			{
				var effects = new List<string>();
				long fxFirst = buses.GetInt( b, "StartFxIndex", 0xFFFF ), fxCount = buses.GetInt( b, "NumFxs" );
				for ( long f = fxFirst; fx != null && fxFirst != 0xFFFF && f < fxFirst + fxCount && f < fx.RowCount; f++ )
					effects.Add( fx.GetString( (int)f, "DspName", "" ) );
				var sends = new List<AcbBusSend>();
				long linkFirst = buses.GetInt( b, "StartBusLinkIndex", 0xFFFF ), linkCount = buses.GetInt( b, "NumBusLinks" );
				for ( long l = linkFirst; links != null && linkFirst != 0xFFFF && l < linkFirst + linkCount && l < links.RowCount; l++ )
				{
					int nameIndex = (int)links.GetInt( (int)l, "BusNameIndex" );
					sends.Add( new AcbBusSend( nameIndex, BusName( nameIndex ), links.GetFloat( (int)l, "SendLevel" ) ) );
				}
				list.Add( new AcfBus
				{
					Name = BusName( (int)buses.GetInt( b, "BusNameIndex" ) ),
					BusNo = (int)buses.GetInt( b, "BusNo" ),
					Volume = buses.GetFloat( b, "Volume", 1 ),
					Effects = effects,
					Links = sends,
				} );
			}
			dspSettings.Add( new AcfDspSetting { Name = settings.GetString( s, "Name", "" ), Buses = list } );
		}
	}

	/// <summary>A category by id, or null.</summary>
	public AcfCategory Category( int id ) => categories.Find( c => c.Id == id );

	/// <summary>Id of an AISAC control by its name (case-insensitive), or null.</summary>
	public int? ControlNamed( string name )
	{
		foreach ( var (id, own) in controlNames ) if ( string.Equals( own, name, StringComparison.OrdinalIgnoreCase ) ) return id;
		return null;
	}

	/// <summary>A global AISAC by name (case-insensitive), or null.</summary>
	public AcbAisac GlobalAisac( string name ) => name != null && globalByName.TryGetValue( name, out var a ) ? a : null;

	/// <summary>A DSP bus setting by name, or null.</summary>
	public AcfDspSetting DspSetting( string name ) => dspSettings.Find( s => string.Equals( s.Name, name, StringComparison.OrdinalIgnoreCase ) );

	public override string ToString() => $"{Path} ({Name}: {categories.Count} categories, {globalAisacs.Count} global AISACs, {busNames.Count} bus names)";
}
