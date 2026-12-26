using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>What a cost node is bound to: the card whose ability it pays for and
/// the player who pays (CR 602.2, 118.3).</summary>
public sealed class CostContext
{
    internal CostContext(ICard card, Player owner)
    {
        Card = card ?? throw new ArgumentNullException(nameof(card));
        Owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    public ICard Card { get; }

    /// <summary>Whether the same cost also taps the source with {T}, so no other part can tap it (CR 601.2h).</summary>
    internal bool TapsSource { get; init; }

    public Player Owner { get; }

    /// <summary>The cost is paid as an ability resolves (CR 118.12).</summary>
    internal bool Resolving { get; init; }

    /// <summary>The original source is no longer the same object (CR 400.7).</summary>
    internal bool SourceHasLeft { get; init; }

    /// <summary>The source as a permanent: an ability on the battlefield is the
    /// ability of a permanent (CR 602.1).</summary>
    internal Permanent Permanent =>
        Card as Permanent ?? throw new InvalidOperationException($"{Card.Name} is not a permanent.");
}
