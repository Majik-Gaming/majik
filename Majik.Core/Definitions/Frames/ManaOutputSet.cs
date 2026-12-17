namespace Majik.Core.Definitions;

/// <summary>Whose lands a "mana that a land … could produce" ability reads (CR 106.7).</summary>
public enum ReflectedLands
{
    /// <summary>"a land you control".</summary>
    YouControl,
    /// <summary>"a land an opponent controls".</summary>
    OpponentControls,
    /// <summary>"a basic land you control".</summary>
    BasicYouControl,
    /// <summary>"a Gate you control".</summary>
    GateYouControl,
}

/// <summary>
/// The set the output of a "{T}: Add one mana of …" line is picked from, when the set is read
/// from the game each time the ability is used rather than printed (CR 605.1a, 106.1b).
/// </summary>
public abstract record ManaOutputSet : IDefinitionData
{
    private protected ManaOutputSet() { }

    /// <summary>"any color in your commander's color identity" (CR 903.4).</summary>
    public sealed record CommanderIdentity : ManaOutputSet;

    /// <summary>"any color (or type) that a land … could produce" (CR 106.7). A color is one of
    /// five; a type is a color or colorless (CR 106.1b).</summary>
    public sealed record CouldProduce(ReflectedLands Lands, bool ColorsOnly) : ManaOutputSet;
}
