namespace Majik.Core.Definitions;

/// <summary>When an activated ability may be activated: any time its controller has
/// priority (CR 117.1b), only as a sorcery (CR 602.5d), or once each turn (CR 602.5b).</summary>
public sealed record TimingDef : IDefinitionData
{
    private TimingDef(bool sorcerySpeed, bool onceEachTurn = false)
    {
        SorcerySpeed = sorcerySpeed;
        OnceEachTurn = onceEachTurn;
    }

    public bool SorcerySpeed { get; }

    public bool OnceEachTurn { get; }

    public static TimingDef AnyTime { get; } = new(false);

    public static TimingDef Sorcery { get; } = new(true);

    public static TimingDef OncePerTurn { get; } = new(false, onceEachTurn: true);
}
