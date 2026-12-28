using System;
using System.Collections;

namespace HedgehogEngine2;

/// <summary>
/// What an NPC does, written down one step after another: a method that yields. <c>yield return null</c> waits for the next
/// frame, yielding another such method runs that first. Starting something new drops everything that was going on, which is
/// how a hit interrupts an attack.
/// </summary>
sealed class NpcRoutine
{
	readonly Stack<IEnumerator> running = new();

	public bool Busy => running.Count > 0;

	public void Start( IEnumerator what )
	{
		running.Clear();
		if ( what is not null ) running.Push( what );
	}

	/// <summary>Goes on until something wants to wait.</summary>
	public void Step()
	{
		// The limit only stops a routine that never waits from hanging the game.
		for ( int i = 0; i < 100 && running.Count > 0; i++ )
		{
			var top = running.Peek();
			bool more;
			try { more = top.MoveNext(); }
			catch ( Exception e )
			{
				Log.Warning( e, $"NPC: {e.Message}" );
				running.Clear();
				return;
			}
			// It started something else itself.
			if ( running.Count == 0 || running.Peek() != top ) return;
			if ( !more ) running.Pop();
			else if ( top.Current is IEnumerator inner ) running.Push( inner );
			else return;
		}
	}
}
