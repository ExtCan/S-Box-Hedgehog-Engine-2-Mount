namespace HedgehogEngine2;

/// <summary>
/// A power line between the towers of an island: a rail to grind on. Its path is an ordinary one, only this object makes a rail
/// of it.
/// </summary>
[Title( "Power Line" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "electrical_services" )]
public sealed class PowerLineGimmick : StageGimmick
{
	/// <summary>Mount path of the piece that is repeated along the line.</summary>
	[Property] public string Piece { get; set; }

	protected override void Begin()
	{
		if ( StagePath.Find( Scene, P.Text( "pathName" ) ) is not { } path ) return;
		path.SetRail( true );
		End( "Head", path.At( 0 ) );
		End( "Tail", path.At( path.Length ) );

		if ( path.GetComponent<RailModel>( true ).IsValid() ) return;
		var line = path.GameObject.AddComponent<RailModel>( false );
		(line.Source, line.PieceLength) = (Piece, path.GetComponent<StageObject>( true )?.Values?.Number( "setParameter.grindUnitLength" ) ?? 0);
		line.Enabled = true;

		void End( string name, Transform at )
		{
			if ( GameObject.Children.FirstOrDefault( c => c.Name == name ) is not { } end ) return;
			if ( path.Closed ) end.Enabled = false;
			else end.WorldTransform = at.WithScale( 1 );
		}
	}
}
