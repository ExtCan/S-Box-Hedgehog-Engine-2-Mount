namespace HedgehogEngine2.Cameras;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>Widens the view when a boost starts and lets it settle again.</summary>
public sealed class BoostZoom
{
	float time, strength, released;
	bool boosting;

	public void Reset() => (time, strength, released, boosting) = (0, 0, 0, false);

	/// <summary>The angle of view to use instead of <paramref name="normal"/>.</summary>
	/// <param name="turned">The angle between where the player goes and where the camera looks.</param>
	public float Step( bool isBoosting, float normal, float turned, in ZoomSettings settings, float dt )
	{
		if ( settings.EffectTime <= 0 ) return normal;
		if ( isBoosting )
		{
			if ( !boosting ) time = 0;
			time += dt;
			float peak = MathF.Max( settings.PeakTime, 1e-3f ), rest = MathF.Max( settings.EffectTime - peak, 1e-3f );
			// Boosting again before the view is back must not make it jump.
			float now = time < peak ? CameraMath.HalfCosine( time / peak ) : 1 - CameraMath.HalfCosine( (time - peak) / rest );
			strength = time < peak ? MathF.Max( now, strength ) : now;
			released = strength;
		}
		else strength = MathF.Max( 0, strength - released * dt / MathF.Max( settings.EndTime, 1e-3f ) );
		boosting = isBoosting;
		float wide = CameraMath.Lerp( settings.Along, settings.Against, turned / MathF.PI );
		return CameraMath.Lerp( normal, wide, strength );
	}
}

/// <summary>The shakes going on. They move the eye and the point it looks at together.</summary>
public sealed class CameraShakes
{
	sealed class Running
	{
		public ShakeSettings Settings;
		public Vector3? From;
		public float Time;
	}

	readonly List<Running> running = new();

	public void Start( in ShakeSettings settings, Vector3? from = null )
	{
		if ( settings.Duration > 0 ) running.Add( new Running { Settings = settings, From = from } );
	}

	public void Clear() => running.Clear();

	public Vector3 Step( in CameraView view, Vector3 player, float dt )
	{
		var moved = Vector3.Zero;
		for ( int i = running.Count - 1; i >= 0; i-- )
		{
			var shake = running[i];
			var s = shake.Settings;
			shake.Time += dt;
			if ( shake.Time >= s.Duration ) { running.RemoveAt( i ); continue; }
			float size = s.Amplitude * (1 - shake.Time / s.Duration * s.Fading);
			if ( s.Reach > 0 && shake.From is { } from ) size *= CameraMath.Clamp( 1 - Vector3.Distance( from, player ) / s.Reach, 0, 1 );
			float swing = MathF.Tau * s.Frequency * shake.Time;
			moved += size * s.Kind switch
			{
				ShakeKind.WorldY => CameraMath.Up * MathF.Sin( swing ),
				// Not random at all: two axes a quarter turn apart.
				ShakeKind.Random => view.Right * MathF.Sin( swing + MathF.PI / 4 ) + view.Up * MathF.Sin( swing + 3 * MathF.PI / 4 ),
				_ => CameraMath.Rotate( view.Up, view.Forward, -s.Angle ) * MathF.Sin( swing ),
			};
		}
		return moved;
	}
}
