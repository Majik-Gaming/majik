using Majik.Core.Counters;
namespace Majik.Core.Definitions;

/// <summary>Where a card returned from a graveyard goes (CR 400.7).</summary>
public abstract record ReturnTo : IDefinitionData
{
    internal LibraryPlace? LibraryDestination() => this switch
    {
        LibraryTop => LibraryPlace.Top,
        LibraryBottom => LibraryPlace.Bottom,
        _ => null,
    };

    private ReturnTo()
    {
    }

    /// <summary>Its owner's hand (CR 400.3).</summary>
    public sealed record Hand : ReturnTo;

    /// <summary>The battlefield, under the control of the player who puts it there (CR 110.2a), tapped or not (CR 110.5b).</summary>
    public sealed record Battlefield(bool Tapped = false) : ReturnTo
    {
        /// <summary>Each player returns their own cards in the same event (CR 110.2a, 603.6a).</summary>
        public bool UnderOwnersControl { get; init; }

        /// <summary>"With a [kind] counter on it": it enters with one (CR 122.6a, 614.1c, 614.12); null for none.</summary>
        public CounterType? WithCounter { get; init; }
    }

    /// <summary>The top of its owner's library (CR 401.7).</summary>
    public sealed record LibraryTop : ReturnTo;

    /// <summary>The bottom of its owner's library (CR 401.4).</summary>
    public sealed record LibraryBottom : ReturnTo;
}
