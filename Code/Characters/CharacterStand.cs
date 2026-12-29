namespace HedgehogEngine2;

/// <summary>
/// A character standing about. Whoever uses him is him from then on, right where he stood: nobody stays behind. Using another
/// one of him gives them their old body back, and so does the key for it.
/// </summary>
[Title( "Character Stand" ), Group( "Hedgehog Engine 2" ), Icon( "accessibility_new" )]
public sealed class CharacterStand : Component, Component.IPressable
{
	[Property] public string Title { get; set; }
	[Property] public string Game { get; set; } = "shadowgenerations";

	/// <summary>His model inside the mount, without the ending.</summary>
	[Property] public string Character { get; set; }

	/// <summary>The state machine whose moves he makes, when he has none of his own.</summary>
	[Property] public string Moves { get; set; } = "";

	static PlayableCharacter Now( IPressable.Event e ) => e.Source?.GetComponent<PlayableCharacter>();

	bool IPressable.CanPress( IPressable.Event e ) => e.Source?.GetComponent<PlayerController>().IsValid() ?? false;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( e.Source?.GetComponent<PlayerController>() is not { } player ) return false;
		if ( Now( e ) is { } him && him.Character == Character ) him.Leave();
		else
		{
			if ( PlayableCharacter.Become( player, Character, Game, Moves, WorldPosition ) is null ) return false;
			if ( IsProxy ) Go();
			else GameObject.Destroy();
		}
		return true;
	}

	/// <summary>Somebody else put him there: only the host may take him away then.</summary>
	[Rpc.Host]
	void Go() => GameObject.Destroy();

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Now( e )?.Character == Character
		? new IPressable.Tooltip( "Change Back", "undo", null )
		: new IPressable.Tooltip( $"Play as {Title}", "sprint", null );
}
