using System;

namespace HedgehogEngine2;

// Doors, buttons, seats, people to talk to and other characters to become: what a player uses, he uses as well.
public sealed partial class PlayableCharacter
{
	/// <summary>How far to the side of his face something may be and still count as in front of him, degrees.</summary>
	const float UseAngle = 60;
	/// <summary>Something this many degrees to the side has to be twice as near to be meant. Of two standing side by side it is the one he faces.</summary>
	const float UseLean = 15;

	/// <summary>
	/// The engine looks for things to use only while it turns the player's eyes itself, and along the middle of the picture.
	/// Here the camera turns them, from behind him, so what is near and ahead of him comes first. The hint on the screen, holding
	/// the key and letting go of it stay the engine's.
	/// </summary>
	void LookForUse()
	{
		if ( !Controller.UseInputControls || !Controller.EnablePressing )
		{
			if ( !Controller.Hovered.IsValid() && Controller.Tooltips.Count == 0 ) return;
			Controller.Tooltips.Clear();
			Controller.StopPressing();
			Hover( null );
			return;
		}
		if ( Controller.Pressed.IsValid() || Ahead() is not { } near )
		{
			Controller.UpdateLookAt();
			return;
		}
		Controller.Tooltips.Clear();
		Hover( near );
		var thing = (IPressable)near;
		if ( thing.GetTooltip( Look() ) is { } hint ) Controller.Tooltips.Add( hint with { Pressable = thing } );
		// It may turn him into somebody else: nothing of his is to be touched after this.
		if ( Input.Pressed( Controller.UseButton ) ) Controller.StartPressing( near );
	}

	IPressable.Event Look() => new() { Ray = Controller.EyeTransform.ForwardRay, Source = Controller };

	void Hover( Component thing )
	{
		var old = Controller.Hovered;
		if ( old != thing )
		{
			if ( old.IsValid() && old is IPressable left ) left.Blur( Look() );
			Controller.Hovered = thing;
			if ( thing is IPressable met ) met.Hover( Look() );
		}
		if ( thing is IPressable seen ) seen.Look( Look() );
	}

	/// <summary>The nearest thing before him that can be used now, the more so the straighter ahead it is.</summary>
	Component Ahead()
	{
		var eyes = Middle + Up * 0.35f * He2Space.Scale;
		float reach = Controller.ReachLength, best = float.MaxValue;
		Component found = null;
		foreach ( var body in Scene.FindInPhysics( new Sphere( eyes, reach ) ) )
		{
			if ( !body.IsValid() || body.Root == GameObject.Root ) continue;
			var point = body.GetBounds().ClosestPoint( eyes );
			var way = point - eyes;
			float far = way.Length, aside = way.WithZ( 0 ).Length < 1 ? 0 : Vector3.GetAngle( Facing.WithZ( 0 ), way.WithZ( 0 ) );
			float worth = far * (1 + aside / UseLean);
			if ( far > reach || aside > UseAngle || worth >= best ) continue;
			foreach ( var thing in body.Components.GetAll<IPressable>( FindMode.EnabledInSelf | FindMode.InAncestors ) )
			{
				if ( thing is not Component { Active: true } part || !thing.CanPress( Look() ) || Hidden( eyes, body.GetBounds().Center, part ) ) continue;
				(best, found) = (worth, part);
				break;
			}
		}
		return found;
	}

	/// <summary>Whether something else stands between.</summary>
	bool Hidden( Vector3 eyes, Vector3 point, Component thing )
	{
		var hit = Scene.Trace.Ray( eyes, point ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return hit.Hit && hit.GameObject.IsValid() && hit.GameObject != thing.GameObject && !thing.GameObject.IsDescendant( hit.GameObject ) && !hit.GameObject.IsDescendant( thing.GameObject );
	}
}
