using System;

namespace HedgehogEngine2;

/// <summary>
/// Gives a thing from the spawn menu something that a physics gun and a remover can get hold of: many things of the games are
/// only a picture and a trigger, and those tools look through both. It stays where it is let go, as the others of a stage do.
/// </summary>
[Title( "Held Thing" ), Group( "Hedgehog Engine 2 Stage" ), Icon( "pan_tool" )]
public sealed class HeldThing : Component
{
	/// <summary>What it weighs, in kilograms. The gun makes what it carries hundreds of times as heavy, and that shows whether it does.</summary>
	const float Weight = 50;

	Rigidbody body;
	bool held;

	/// <summary>Call it when the prefab is complete. What is solid can be got hold of already.</summary>
	internal static void Add( GameObject root )
	{
		if ( root.GetComponentInChildren<Rigidbody>( true ).IsValid() || root.GetComponentsInChildren<Collider>( true ).Any( c => !c.IsTrigger ) ) return;
		bool any = false;
		foreach ( var part in root.Children.Where( c => c.Enabled ).Prepend( root ).ToArray() )
		{
			if ( (part.GetComponent<ModelRenderer>( true )?.Model ?? part.GetComponent<ShapedModel>( true )?.Ready) is not { } model ) continue;
			// Solid, but with a tag that makes it a trigger for everything that moves: players walk through and bullets fly through.
			var grip = new GameObject( part, true, "Grip" );
			grip.Tags.Add( "trigger" );
			var box = grip.AddComponent<BoxCollider>();
			(box.Center, box.Scale) = (model.Bounds.Center, Vector3.Max( model.Bounds.Size, 2 ));
			any = true;
		}
		if ( !any ) return;
		var body = root.AddComponent<Rigidbody>();
		(body.MotionEnabled, body.Gravity, body.EnableImpactDamage, body.MassOverride) = (false, false, false, Weight);
		root.AddComponent<HeldThing>();
	}

	protected override void OnStart() => body = GetComponent<Rigidbody>();

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !body.IsValid() ) return;
		bool now = body.MotionEnabled && body.Mass > Weight * 10;
		if ( held && !now ) body.MotionEnabled = false;
		held = now;
	}
}
