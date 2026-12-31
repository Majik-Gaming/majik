using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

// #4014 — CR 601.2f-h: the cost classes behind the printed wordings
// AdditionalCostSentence reads, beyond the older single-wording classes.

/// <summary>"Exile a creature card from your graveyard", "exile an instant or
/// sorcery card from your graveyard" (CR 601.2h).</summary>
public sealed class ExileGraveyardCardsAdditionalCost : IAdditionalCost, IChooseCardsCost
{
    private readonly Func<ICard, bool> _eligible;
    private readonly List<ICard> _exiled = new();

    public ExileGraveyardCardsAdditionalCost(int count, string noun, Func<ICard, bool> eligible)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        Count = count;
        _eligible = eligible ?? throw new ArgumentNullException(nameof(eligible));
        Description = $"exile {noun} from your graveyard";
    }

    public int Count { get; }
    public string Description { get; }
    public IReadOnlyList<ICard> Exiled => _exiled;

    public int CardCount => Count;

    public BotIntent ChoiceIntent => BotIntent.GraveyardExileCost;

    /// <summary>The cards the player chose (CR 601.2h).</summary>
    public IReadOnlyList<ICard>? ChosenCards { get; private set; }

    public void ChooseCards(IReadOnlyList<ICard>? chosen) => ChosenCards = chosen;

    public IReadOnlyList<ICard> EligibleCards(Player player) =>
        player == null
            ? Array.Empty<ICard>()
            : Majik.Core.Players.Agents.GraveyardExileCostPolicy.LeastValuableFirst(Eligible(player));

    private IEnumerable<ICard> Eligible(Player caster) => caster.Zones.Graveyard.GetCards().Where(_eligible);

    public bool CanPay(Player caster) => CanPayToCast(caster, null);

    /// <summary>CR 601.2a, 601.2h. The spell is already on the stack when the player pays this price.</summary>
    public bool CanPayToCast(Player caster, ICard? spell)
    {
        if (caster is null) return false;
        var remaining = Count;
        foreach (var card in caster.Zones.Graveyard.CardsView)
            if (!ReferenceEquals(card, spell) && _eligible(card) && --remaining == 0) return true;
        return false;
    }

    public bool Pay(Player caster)
    {
        if (!CanPay(caster)) return false;
        // CR 601.2h — exactly the cards the player chose (ChosenCards.Resolve).
        var selected = Majik.Core.Costs.ChosenCards.Resolve(this, caster).ToArray();
        Majik.Core.Services.ZoneService.MoveNonbattlefieldCards(selected, ZoneType.Exile);
        _exiled.AddRange(selected.Where(paymentCard => paymentCard.Zone == ZoneType.Exile));
        return true;
    }
}

/// <summary>"Reveal a creature card from your hand" (CR 701.20): nothing
/// moves; the cast is illegal without such a card (CR 601.2g).</summary>
public sealed class RevealACardAdditionalCost : IAdditionalCost
{
    private readonly Func<ICard, bool> _eligible;

    public RevealACardAdditionalCost(string noun, Func<ICard, bool> eligible)
    {
        _eligible = eligible ?? throw new ArgumentNullException(nameof(eligible));
        Description = $"reveal {noun} from your hand";
    }

    public string Description { get; }
    public ICard? Revealed { get; private set; }

    public bool CanPay(Player caster) => CanPayToCast(caster, null);

    public bool CanPayToCast(Player caster, ICard? spell) =>
        caster != null && AdditionalCostHand.Without(caster, spell).Any(_eligible);

    public bool Pay(Player caster)
    {
        if (caster == null) return false;
        Revealed = AdditionalCostHand.Without(caster, null).FirstOrDefault(_eligible);
        return Revealed != null;
    }
}

/// <summary>"Return a land you control to its owner's hand" (CR 601.2h).</summary>
public sealed class ReturnPermanentYouControlAdditionalCost : IAdditionalCost, IRemovesPermanentCost, IChooseCardsCost
{
    private readonly Func<Permanent, bool> _eligible;

    public ReturnPermanentYouControlAdditionalCost(string noun, Func<Permanent, bool> eligible)
    {
        _eligible = eligible ?? throw new ArgumentNullException(nameof(eligible));
        Description = $"return {noun} you control to its owner's hand";
    }

    public string Description { get; }
    public Permanent? Returned { get; private set; }

    public int CardCount => 1;
    public BotIntent ChoiceIntent => BotIntent.None;
    public IReadOnlyList<ICard>? ChosenCards { get; private set; }
    public void ChooseCards(IReadOnlyList<ICard>? chosen) => ChosenCards = chosen;

    public IReadOnlyList<ICard> EligibleCards(Player player) =>
        Players.Agents.SacrificeTradePolicy.LeastValuableFirst(
            Primitives.SacrificeChoice.Controlled(player).Where(_eligible));

    public bool CanPay(Player caster) => caster != null && EligibleCards(caster).Count > 0;

    public bool Pay(Player caster)
    {
        if (!CanPay(caster)) return false;
        var pick = (Permanent)Majik.Core.Costs.ChosenCards.Resolve(this, caster).Single();
        Majik.Core.Primitives.Fx.BounceToHand(pick, Majik.Core.Services.ZoneServiceRegistry.Get(caster));
        Returned = pick;
        return true;
    }
}

/// <summary>"Tap an untapped creature you control", "tap four untapped
/// creatures you control", "tap an untapped artifact you control".</summary>
public sealed class TapUntappedPermanentsAdditionalCost : IAdditionalCost, ITapChoiceCost
{
    private readonly Func<Permanent, bool> _eligible;
    private IReadOnlyList<Permanent>? _chosen;

    public TapUntappedPermanentsAdditionalCost(int count, string noun, Func<Permanent, bool> eligible)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        Count = count;
        _eligible = eligible ?? throw new ArgumentNullException(nameof(eligible));
        Description = $"tap {noun} you control";
    }

    public int Count { get; }
    public string Description { get; }

    private List<Permanent> Eligible(Player caster) =>
        Majik.Core.Primitives.SacrificeChoice.Controlled(caster).OfType<Permanent>()
            .Where(p => p.IsPresentOnBattlefield && !p.IsTapped
                        && ReferenceEquals(p.Controller ?? caster, caster) && _eligible(p))
            .ToList();

    public bool CanPay(Player caster) => caster != null && Eligible(caster).Count >= Count;

    public TapRequirement Requirement => TapRequirement.Exactly(Count);
    public IReadOnlyList<Permanent> EligibleToTap(Player player) => Eligible(player);
    public void ChooseTapped(IReadOnlyList<Permanent>? chosen) => _chosen = chosen?.ToList();

    public bool Pay(Player caster)
    {
        if (!CanPay(caster)) return false;
        var eligible = Eligible(caster);
        var tapped = _chosen is { } c && c.All(eligible.Contains) && Requirement.Refusal(c) is null
            ? c
            : eligible.Take(Count).ToList();
        _chosen = null;
        using (Majik.Core.Primitives.Fx.ChangeTogether(caster))
        {
            foreach (var p in tapped) Majik.Core.Primitives.Fx.Tap(p, caster, asCost: true);
        }
        return true;
    }
}

/// <summary>"Put a -1/-1 counter on a creature you control" (CR 122.1).</summary>
public sealed class MinusCounterOnCreatureAdditionalCost : IAdditionalCost, IChooseCardsCost, ICost
{
    public string Description { get; }
    internal int Count { get; }
    internal bool Blights => Description.StartsWith("blight ", StringComparison.Ordinal);

    public MinusCounterOnCreatureAdditionalCost() : this(1, "put a -1/-1 counter on a creature you control") { }

    internal MinusCounterOnCreatureAdditionalCost(int count, string description)
    {
        Count = count;
        Description = description;
    }

    internal MinusCounterOnCreatureAdditionalCost ForPayment() => new(Count, Description);

    public bool SpendsOtherPermanent(object source) => true;
    public Permanent? Countered { get; private set; }

    public int CardCount => 1;
    public BotIntent ChoiceIntent => BotIntent.None;
    public IReadOnlyList<ICard>? ChosenCards { get; private set; }
    public void ChooseCards(IReadOnlyList<ICard>? chosen) => ChosenCards = chosen;

    public IReadOnlyList<ICard> EligibleCards(Player player)
    {
        var creatures = Keywords.CounterActions.BlightCandidates(player, Count, cost: true);
        return Blights ? [.. creatures.OrderBy(creature => Players.Agents.BotPolicies.CounterActionPolicy.BlightLoss(creature, Count))]
            : Players.Agents.SacrificeTradePolicy.LeastValuableFirst(creatures);
    }

    public bool CanPay(Player caster) => caster != null && EligibleCards(caster).Count > 0;

    public bool Pay(Player caster)
    {
        if (!CanPay(caster)) return false;
        var creature = (Permanent)Majik.Core.Costs.ChosenCards.Resolve(this, caster).Single();
        var subject = creature.Ref;
        Services.CountersService.Add(Keywords.CounterActions.BlightPlacement(creature, caster, Count, cost: true), null);
        Countered = creature;
        if (Blights) Keywords.CounterActions.Blighted(caster, Count, creature, subject);
        return true;
    }

    internal async ValueTask<bool> PayOnResolutionAsync(Player payer, ResolutionContext resolution)
    {
        if (!CanPay(payer)) return false;
        var creature = (Permanent)Majik.Core.Costs.ChosenCards.Resolve(this, payer).Single();
        var subject = creature.Ref;
        await Services.CountersService.AddAsync(Keywords.CounterActions.BlightPlacement(creature, payer, Count, cost: true),
            resolution).ConfigureAwait(false);
        Countered = creature;
        Keywords.CounterActions.Blighted(payer, Count, creature, subject);
        return true;
    }

    void ICost.Pay(Player player)
    {
        if (!Pay(player)) throw new InvalidOperationException($"Cannot pay {Description}.");
    }
}

/// <summary>
/// CR 601.2f — an additional cost one of whose options is mana ("or pay {2}").
/// When that option is the one paid, its mana joins the total cost the mana
/// payment pays (<c>CostReduction.TotalCost</c>),
/// so untapped lands pay it, not only mana already in the pool.
/// </summary>
public interface IAddsManaToTotalCost : IAdditionalCost
{
    /// <summary>The mana this cost adds to the total while
    /// <paramref name="spell"/> is cast, or null when it is paid another way.</summary>
    ManaCost? ManaAddedToTotal(Player caster, ICard? spell);
}

/// <summary>
/// "A, B, or C" — one of several costs ("pay 5 life or sacrifice a creature or
/// enchantment", "discard a card or pay {2}", "behold an Elf or pay {2}").
/// The first option that can be paid is paid; a mana option
/// (<see cref="ManaOption"/>) is paid only when no other can, and then joins
/// the total cost (<see cref="IAddsManaToTotalCost"/>).
/// </summary>
public sealed class OneOfAdditionalCost : IAddsManaToTotalCost, IChooseCostOption, IRemovesPermanentCost
{
    public OneOfAdditionalCost(IReadOnlyList<IAdditionalCost> options, ManaCost? manaOption)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.Count == 0 && manaOption is null) throw new ArgumentException("no options", nameof(options));
        ManaOption = manaOption;
        var parts = options.Select(o => o.Description).ToList();
        if (manaOption is not null) parts.Add($"pay {manaOption}");
        Description = string.Join(" or ", parts);
        CostOptions = options.Select((o, i) => new CostOption(i, o.Description))
            .Concat(manaOption is null ? Array.Empty<CostOption>() : new[] { new CostOption(options.Count, $"pay {manaOption.ToBraceString()}", IsMana: true) })
            .ToList();
    }

    /// <summary>CR 601.2b — the options in printed order, a mana option last;
    /// the player chooses which is paid, then what that option uses
    /// (<see cref="ChosenCost"/> is asked like any other cost).</summary>
    public IReadOnlyList<CostOption> CostOptions { get; }

    /// <inheritdoc/>
    public int? ChosenOption { get; private set; }

    /// <inheritdoc/>
    public void ChooseOption(int? index) => ChosenOption = index;

    /// <inheritdoc/>
    public bool CanPayOption(Player caster, ICard? spell, int index) =>
        caster != null && (index < Options.Count ? Options[index].CanPayToCast(caster, spell) : ManaOption is not null);

    /// <summary>The non-mana option chosen, or null (none chosen, or the mana).</summary>
    public IAdditionalCost? ChosenCost => ChosenOption is int i && i < Options.Count ? Options[i] : null;

    private bool ManaChosen => ChosenOption is int i && i >= Options.Count;

    public IReadOnlyList<IAdditionalCost> Options { get; }
    public ManaCost? ManaOption { get; }
    public string Description { get; }

    /// <summary>The option paid; null when the mana was.</summary>
    public IAdditionalCost? Paid { get; private set; }
    public bool PaidMana { get; private set; }

    private IAdditionalCost? Payable(Player caster, ICard? spell) =>
        ChosenOption is null
            ? Options.FirstOrDefault(o => o.CanPayToCast(caster, spell))
            : ChosenCost is { } chosen && chosen.CanPayToCast(caster, spell) ? chosen : null;

    public bool CanPay(Player caster) => CanPayToCast(caster, null);

    public bool CanPayToCast(Player caster, ICard? spell) =>
        caster != null && (ManaOption is not null || Payable(caster, spell) is not null);

    public ManaCost? ManaAddedToTotal(Player caster, ICard? spell) =>
        ManaOption is not null && caster != null && (ManaChosen || (ChosenOption is null && Payable(caster, spell) is null))
            ? ManaOption : null;

    // "Discard a card or pay {2}" has the ordering shape above and takes no permanent.
    public bool SpendsOtherPermanent(object source) => Options.Any(o => o.SpendsOtherPermanent(source));

    public bool Pay(Player caster)
    {
        if (caster == null) return false;
        if (Payable(caster, null) is { } option)
        {
            if (!option.Pay(caster)) return false;
            Paid = option;
            return true;
        }
        if (ChosenCost is not null) return false; // the chosen option can no longer be paid
        // The mana was added to the total cost and is paid with it.
        PaidMana = ManaOption is not null;
        return PaidMana;
    }
}
