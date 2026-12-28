namespace HedgehogEngine2;

/// <summary>
/// A character standing about. Whoever uses it plays as him from then on; using it again, or removing it, gives them their
/// old body back. It stays where it is, so several players can be him at once.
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
		else PlayableCharacter.Become( player, Character, Game, GameObject, Moves );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Now( e )?.Character == Character
		? new IPressable.Tooltip( "Change Back", "undo", null )
		: new IPressable.Tooltip( $"Play as {Title}", "sprint", null );
}
