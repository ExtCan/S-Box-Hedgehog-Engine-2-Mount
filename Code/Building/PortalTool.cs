using System;

namespace HedgehogEngine2;

/// <summary>Puts up gates to other stages.</summary>
sealed class PortalTool( StageBuilder builder ) : BuilderTool( builder )
{
	int stage = -1;
	(LevelPortal Thing, int Index)? aimed;
	LevelPortal held;

	public override string Title => "Level Portal";
	public override string Note => aimed is { } a ? $"Leads to {a.Thing.Target?.Title ?? "nowhere"}" : Chosen is { } to ? $"To {to.Title}" : "No game with stages is switched on";

	public override IEnumerable<(string, string)> Hints
	{
		get
		{
			if ( held.IsValid() ) yield return ("attack2", "Let go");
			else if ( aimed is not null )
			{
				yield return ("SlotNext", "Another stage");
				yield return ("attack2", "Hold: move it");
				yield return ("Reload", "Take it away");
			}
			else
			{
				yield return ("attack1", "Put up the gate");
				yield return ("SlotNext", "Another stage");
				yield return ("Walk", "Hold: ten stages further");
			}
		}
	}

	new PortalStage Chosen => stage >= 0 && stage < LevelPortal.Stages().Count ? LevelPortal.Stages()[stage] : null;

	int Turned( int at )
	{
		int count = LevelPortal.Stages().Count, by = (int)Builder.TakeWheel() * (Input.Down( "Walk" ) ? 10 : 1);
		// Turning the wheel towards oneself goes down the list.
		return count == 0 ? -1 : ((at - by) % count + count) % count;
	}

	public override bool Step()
	{
		if ( !held.IsValid() ) held = null;
		var stages = LevelPortal.Stages();
		// Begins with the first stage of the game the builder is from.
		if ( stage < 0 ) stage = Math.Max( 0, stages.ToList().FindIndex( s => s.Game == Builder.Game && s.Code is ['w', '0', '1', 'a', ..] ) );
		aimed = held is null ? Aimed<LevelPortal>() : null;
		if ( aimed is { } other && !Mine( other.Thing ) ) aimed = null;
		foreach ( var one in Scene.GetAllComponents<LevelPortal>() ) Handle( one.Handles[0], held == one || aimed is { } a && a.Thing == one ? BuilderTool.Chosen : Calm );

		Lift = 0;
		if ( held is not null )
		{
			held.WorldTransform = Place();
			if ( !Input.Down( "attack2" ) ) held = null;
			return true;
		}
		if ( aimed is { } at )
		{
			int now = stages.ToList().FindIndex( s => s == at.Thing.Target ), next = Turned( now );
			if ( next >= 0 && next != now ) at.Thing.Stage = stages[stage = next].Title;
			if ( Input.Pressed( "attack2" ) ) held = at.Thing;
			else if ( Input.Pressed( "Reload" ) ) at.Thing.GameObject.Destroy();
			return true;
		}
		stage = Turned( stage );
		var place = Place();
		// As large as the gate will be.
		var (wide, high) = LevelPortal.Room( Chosen );
		var box = new BBox( new Vector3( -0.3f, -wide / 2, 0 ) * M, new Vector3( 0.3f, wide / 2, high ) * M );
		Draw.Box( box, Bright, transform: place );
		Draw.Line( place.PointToWorld( Vector3.Up * M ), place.PointToWorld( new Vector3( 1.5f, 0, 1 ) * M ), Bright );
		if ( Chosen is { } to )
		{
			Draw.Text( place.PointToWorld( Vector3.Up * (high + 0.4f) * M ), to.Title, 22, color: Bright, overlay: true );
			if ( Input.Pressed( "attack1" ) ) BuiltThing.Place<LevelPortal>( Builder, "Level Portal", place, p => p.Stage = to.Title );
		}
		return false;
	}

	/// <summary>On the ground he points at, facing him.</summary>
	Transform Place()
	{
		var spot = Spot( false );
		var hit = Scene.Trace.Ray( spot + Vector3.Up * M, spot + Vector3.Down * 30 * M ).WithoutTags( "noclip", "trigger", "player" ).Run();
		return new Transform( hit.Hit && !hit.StartedSolid ? hit.HitPosition : spot, Facing * Rotation.FromYaw( 180 ) );
	}

	public override void Cancel() => held = null;
}
