namespace HedgehogEngine2;

/// <summary>
/// SONIC X SHADOW GENERATIONS, Shadow half ("miller", PACx405 in <c>image/x64/raw</c>). The Sonic Generations half
/// (<c>image/x64/generations</c>) is Hedgehog Engine 1 and isn't read here. The ident differs from the HE1 mount's
/// <c>sonicxshadowgenerations</c>, since mount idents must be unique.
/// </summary>
public sealed class ShadowGenerationsMount : He2Mount
{
	public override string Ident => "shadowgenerations";
	public override string Title => "Shadow Generations";
	public override long AppId => 2513280;
	public override He2Game Game => He2Game.ShadowGenerations;
}
