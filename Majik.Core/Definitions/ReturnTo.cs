namespace Majik.Core.Definitions;

/// <summary>Where a card returned from a graveyard goes (CR 400.7).</summary>
public abstract record ReturnTo : IDefinitionData
{
    private ReturnTo()
    {
    }

    /// <summary>Its owner's hand (CR 400.3).</summary>
    public sealed record Hand : ReturnTo;

    /// <summary>The battlefield, under the control of the player who puts it there (CR 110.2a), tapped or not (CR 110.5b).</summary>
    public sealed record Battlefield(bool Tapped = false) : ReturnTo;

    /// <summary>The top of its owner's library (CR 401.7).</summary>
    public sealed record LibraryTop : ReturnTo;

    /// <summary>The bottom of its owner's library (CR 401.4).</summary>
    public sealed record LibraryBottom : ReturnTo;
}
