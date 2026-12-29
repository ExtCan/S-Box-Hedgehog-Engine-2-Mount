namespace HedgehogEngine2;

/// <summary>
/// Sonic Frontiers ("rangers", PACx403 in <c>image/x64/raw</c>) with its later updates, which are part of the same archives.
/// Everything is read by the same code as Shadow Generations; where the two differ, the code asks for
/// <see cref="He2Mount.Game"/> or for what a file says.
/// </summary>
public sealed class SonicFrontiersMount : He2Mount
{
	public override string Ident => "sonicfrontiers";
	public override string Title => "Sonic Frontiers";
	public override long AppId => 1237320;
	public override He2Game Game => He2Game.Frontiers;
}
