using Majik.Core.Cards;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Abilities;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2h / 602.2b — "Return a land you control to its owner's hand" as an
/// activation cost (Tameshi, Quirion Ranger's Forest, Wirewood Symbiote's Elf).
/// The player chooses which (<see cref="IChooseCardsCost"/>, asked before
/// anything is paid; with one eligible permanent there is nothing to ask). It
/// holds no player and no source: whoever pays returns one they control, so a
/// copied or granted ability needs nothing rebound.
/// </summary>
public sealed class ReturnPermanentYouControlCost : ICost, IChooseCardsCost, IRemovesPermanentCost
{
    private readonly Func<Permanent, bool> _eligible;
    private readonly bool _youControl;

    internal bool Resolving { get; }

    /// <param name="noun">What is returned, as printed ("a land", "an Elf").</param>
    /// <param name="eligible">Whether a permanent is one; asked as it is now.</param>
    /// <param name="count">How many are returned, each a different one (CR 118.3).</param>
    public ReturnPermanentYouControlCost(string noun, Func<Permanent, bool> eligible, int count = 1)
        : this(noun, eligible, count, youControl: true, resolving: false) { }

    internal ReturnPermanentYouControlCost(string noun, Func<Permanent, bool> eligible, int count,
        bool youControl, bool resolving)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        CardCount = count;
        ArgumentException.ThrowIfNullOrEmpty(noun);
        _eligible = eligible ?? throw new ArgumentNullException(nameof(eligible));
        _youControl = youControl;
        Resolving = resolving;
        Description = $"Return {noun}{(youControl ? " you control" : "")} to {(count == 1 ? "its" : "their")} owner's hand";
    }

    public string Description { get; }

    public int CardCount { get; }

    public BotIntent ChoiceIntent => BotIntent.None;

    public IReadOnlyList<ICard>? ChosenCards { get; private set; }

    public void ChooseCards(IReadOnlyList<ICard>? chosen) => ChosenCards = chosen;

    /// <summary>The player's matching permanents, a tapped one first: what a
    /// bot gives up.</summary>
    public IReadOnlyList<ICard> EligibleCards(Player player)
    {
        if (player is null) return [];
        var candidates = Candidates(player);
        return Resolving ? ReturnPricePolicy.Order(candidates, player).ToList<ICard>()
            : candidates.OrderByDescending(p => p.IsTapped).ToList<ICard>();
    }

    private IEnumerable<Permanent> Candidates(Player payer) =>
        (!_youControl && payer.Game is { } game ? game.Players.SelectMany(SacrificeChoice.Controlled)
            : SacrificeChoice.Controlled(payer)).Where(_eligible);

    public bool CanPay(Player player) => player is not null && Candidates(player).Take(CardCount).Count() == CardCount;

    public void Pay(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!CanPay(player)) throw new InvalidPlayerActionException($"Cannot pay cost: {Description}.");
        // CR 602.2b — the one the player chose; the cost never chooses between two.
        var returned = Majik.Core.Costs.ChosenCards.Resolve(this, player);
        ChosenCards = null;
        // CR 108.3, 400.3 — to its owner's hand, whoever controls it.
        // CR 603.10a — several are returned at once.
        using var together = Majik.Core.Services.ZoneService.SimultaneouslyIn(player);
        foreach (var permanent in returned.Cast<Permanent>().ToArray())
            Majik.Core.Primitives.Fx.BounceToHand(permanent, Majik.Core.Services.ZoneServiceRegistry.Get(player));
    }

    internal async ValueTask<bool> PayOnResolutionAsync(Player payer, ResolutionContext context)
    {
        var eligible = EligibleCards(payer);
        var chosen = ChosenCards;
        ChosenCards = null;
        var returned = chosen ?? eligible;
        if (returned.Count != CardCount || returned.Distinct(ReferenceEqualityComparer.Instance).Count() != CardCount
            || returned.Any(card => !eligible.Contains(card, ReferenceEqualityComparer.Instance)))
            return false;
        // CR 118.11, 603.10a — the whole price is one move batch, even if a replacement changes a destination.
        await Fx.BounceToHandAsync(returned, context, ResolvingGame.Zones(context, null)).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => true;
}
