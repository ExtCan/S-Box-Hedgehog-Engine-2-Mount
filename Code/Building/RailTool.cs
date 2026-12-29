using System;

namespace HedgehogEngine2;

/// <summary>Draws rails point by point, and changes the points of finished ones.</summary>
sealed class RailTool( StageBuilder builder ) : BuilderTool( builder )
{
	/// <summary>The rail that is being drawn, and whether it grows at its first point.</summary>
	BuiltRail rail;
	bool atStart;

	/// <summary>A point that is being moved.</summary>
	(BuiltRail Rail, int Index)? held;

	(BuiltRail Thing, int Index)? aimed;

	/// <summary>A place on a finished rail he points at, and the point before it.</summary>
	(BuiltRail Rail, Vector3 At, int After)? between;

	bool closes;

	public override string Title => "Rail";

	public override string Note => held is not null || rail.IsValid() || aimed is null && between is null ? SpotText : aimed is { } a ? $"Point {a.Index + 1} of {a.Thing.Points.Count}" : "On a rail";

	public override IEnumerable<(string, string)> Hints
	{
		get
		{
			if ( held is not null )
			{
				yield return ("attack2", "Let go");
				yield return ("SlotNext", WheelText);
				yield return ("Walk", "Hold: in the air");
			}
			else if ( rail.IsValid() )
			{
				yield return ("attack1", closes ? "Close the loop" : "Next point");
				yield return ("attack2", "Finish the rail");
				yield return ("Reload", "Take the last point back");
				yield return ("SlotNext", WheelText);
				yield return ("Walk", "Hold: in the air");
			}
			else if ( aimed is { } a )
			{
				if ( IsEnd( a.Thing, a.Index ) ) yield return ("attack1", "Go on from here");
				yield return ("attack2", "Hold: move this point");
				yield return ("Reload", a.Thing.Points.Count > 2 ? "Take this point away" : "Take the rail away");
			}
			else
			{
				yield return ("attack1", between is null ? "First point of a new rail" : "Add a point here");
				yield return ("Walk", "Hold: in the air");
			}
		}
	}

	static bool IsEnd( BuiltRail rail, int index ) => !rail.ClosedLoop && (index == 0 || index == rail.Points.Count - 1);

	public override bool Step()
	{
		if ( !rail.IsValid() ) rail = null;
		if ( held is { } gone && !gone.Rail.IsValid() ) held = null;
		aimed = held is null ? Aimed<BuiltRail>() : null;
		if ( aimed is { } other && !Mine( other.Thing ) ) aimed = null;
		between = rail is null && held is null && aimed is null ? Between() : null;
		Show();

		if ( held is { } moving )
		{
			var points = moving.Rail.Handles.ToList();
			points[moving.Index] = Spot();
			moving.Rail.SetPoints( points );
			if ( !Input.Down( "attack2" ) ) held = null;
			return true;
		}
		if ( rail is not null )
		{
			DrawOn();
			return true;
		}

		// Between two rails the wheel still changes weapons.
		var spot = Spot( false );
		if ( aimed is { } at )
		{
			if ( Input.Pressed( "attack1" ) && IsEnd( at.Thing, at.Index ) ) (rail, atStart) = (at.Thing, at.Index == 0 && at.Thing.Points.Count > 1);
			else if ( Input.Pressed( "attack2" ) ) Take( at.Thing, at.Index );
			else if ( Input.Pressed( "Reload" ) ) Remove( at.Thing, at.Index );
			return true;
		}
		if ( between is { } gap )
		{
			Handle( gap.At, Chosen );
			if ( !Input.Pressed( "attack1" ) ) return false;
			var points = gap.Rail.Handles.ToList();
			points.Insert( gap.After + 1, gap.At );
			gap.Rail.SetPoints( points );
			return true;
		}
		Handle( spot, Bright );
		Drop( spot );
		if ( !Input.Pressed( "attack1" ) ) return false;
		rail = BuiltThing.Place<BuiltRail>( Builder, "Rail", new Transform( spot ), r => r.Corners = "0 0 0" );
		atStart = false;
		return true;
	}

	/// <summary>A line down to the ground: in the air it is hard to see where a point is.</summary>
	void Drop( Vector3 from )
	{
		var hit = Scene.Trace.Ray( from, from + Vector3.Down * 200 * M ).WithoutTags( "noclip", "trigger", "player" ).Run();
		Draw.Line( from, hit.EndPosition, Bright.WithAlpha( 0.35f ) );
	}

	void DrawOn()
	{
		var points = rail.Handles.ToList();
		// Pointing at the other end joins the two.
		closes = points.Count > 2 && aimed is { } end && end.Thing == rail && end.Index == (atStart ? points.Count - 1 : 0);
		var spot = Spot();
		if ( closes ) spot = points[aimed.Value.Index];
		else points.Insert( atStart ? 0 : points.Count, spot );
		var line = RailCurve.Through( points, closes, rail.Roundness ).Points;
		if ( line.Count > 1 ) Draw.Line( line, Bright, overlay: true );
		Handle( spot, Bright );
		Drop( spot );

		if ( Input.Pressed( "attack1" ) )
		{
			if ( closes )
			{
				rail.ClosedLoop = true;
				rail = null;
			}
			// Two points in one place have no direction between them.
			else if ( points.Count < 2 || spot.Distance( atStart ? points[1] : points[^2] ) > 0.3f * M ) rail.SetPoints( points );
		}
		else if ( Input.Pressed( "attack2" ) ) Cancel();
		else if ( Input.Pressed( "Reload" ) )
		{
			Remove( rail, atStart ? 0 : rail.Points.Count - 1, 1 );
			if ( !rail.IsValid() || rail.Points.Count == 0 ) rail = null;
		}
	}

	/// <summary>A rail of one point is none.</summary>
	public override void Cancel()
	{
		if ( rail.IsValid() && rail.Points.Count < 2 ) rail.GameObject.Destroy();
		(rail, held) = (null, null);
	}

	void Take( BuiltRail from, int index )
	{
		held = (from, index);
		var at = from.Handles[index];
		// It keeps the height it has, or its distance when there is no ground close below.
		var down = Scene.Trace.Ray( at, at + Vector3.Down * 60 * M ).WithoutTags( "noclip", "trigger", "player" ).Run();
		if ( down.Hit ) Lift = down.Distance;
		Far = at.Distance( Builder.AimRay.Position );
	}

	static void Remove( BuiltRail from, int index, int least = 2 )
	{
		if ( from.Points.Count <= least )
		{
			from.GameObject.Destroy();
			return;
		}
		var points = from.Handles.ToList();
		points.RemoveAt( index );
		from.SetPoints( points );
	}

	(BuiltRail, Vector3, int)? Between()
	{
		var ray = Builder.AimRay;
		(BuiltRail, Vector3, int)? found = null;
		float best = 1;
		foreach ( var one in Scene.GetAllComponents<BuiltRail>() )
		{
			if ( !Mine( one ) || one.Path is not { } path || !path.IsValid() ) continue;
			for ( float d = 0; d < path.Length; d += 0.5f * M )
			{
				var way = path.At( d ).Position - ray.Position;
				float along = Vector3.Dot( way, ray.Forward );
				if ( along < 0 || along > 60 * M ) continue;
				float off = (way - ray.Forward * along).Length / MathF.Max( 0.15f * M, along * 0.012f );
				if ( off >= best ) continue;
				// The line goes through every point in turn: the last one that lies before this place is where it belongs.
				int after = 0;
				for ( int i = 1; i < one.Points.Count; i++ )
					if ( path.Nearest( one.WorldTransform.PointToWorld( one.Points[i] ), M, out float there ) && there < d ) after = i;
				(best, found) = (off, (one, path.At( d ).Position, after));
			}
		}
		return found;
	}

	void Show()
	{
		foreach ( var one in Scene.GetAllComponents<BuiltRail>() )
		{
			if ( one.WorldPosition.Distance( Builder.AimRay.Position ) > 200 * M ) continue;
			var handles = one.Handles;
			for ( int i = 0; i < handles.Count; i++ )
			{
				bool hot = aimed is { } a && a.Thing == one && a.Index == i || held is { } h && h.Rail == one && h.Index == i;
				Handle( handles[i], hot ? Chosen : Calm, hot ? 1.25f : 1 );
			}
		}
	}
}
