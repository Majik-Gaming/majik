using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2 — a spell a player proposes to cast, with what each lettered step
/// has filled in. A stage takes the proposal and returns it with its own step's
/// choices.
/// </summary>
internal sealed record CastProposal : Proposals.IPayingProposal
{
    // ── What is proposed ────────────────────────────────────────────────

    public required Player Caster { get; init; }
    Player Proposals.IPayingProposal.PayingPlayer => Caster;

    public required ICard Card { get; init; }
    ICard Proposals.IPayingProposal.Source => Card;

    public required SpellDefinition Definition { get; init; }

    /// <summary>The alternative cost paid rather than the mana cost (CR 118.9); null: the mana cost.</summary>
    public IAlternativeCost? Alternative { get; init; }

    internal bool? LibraryHaste { get; init; }
    internal bool LibraryHasteGranted => Permission?.GrantsCastHaste == true;
    internal string? ZonePermissionId { get; init; }
    internal ObjectRef? RevealedLibraryObject { get; init; }

    /// <summary>The additional costs the cast was proposed with (a kicker,
    /// buyback). The ones the spell itself prints join them at CR 601.2b.</summary>
    public IReadOnlyList<IAdditionalCost> Offered { get; init; } = Array.Empty<IAdditionalCost>();

    /// <summary>How it is paid; null: a harness's cast, which is asked and charged no mana.</summary>
    public CastPayment? Payment { get; init; }

    /// <summary>CR 117.1a — a player with priority casts it, so it keeps the
    /// card's timing. False for a spell an effect lets be cast while it
    /// resolves (cascade, suspend; CR 608.2g), which its dispatcher says
    /// explicitly (<c>SpellCastFlow.CastAsync(byEffect:)</c>); never
    /// inferred from the payment (#5142).</summary>
    public bool WithPriority { get; init; }

    /// <summary>CR 608.2g — an effect makes this cast while it resolves: the
    /// card's timing does not apply.</summary>
    public bool WhileResolving { get; init; }

    /// <summary>CR 118.9a — that effect casts it without paying its mana cost,
    /// so no other alternative cost can be paid.</summary>
    public bool WithoutPayingManaCost { get; init; }

    /// <summary>CR 118.9 — the alternative cost the resolving effect that casts
    /// the card offers (madness, CR 702.35a).</summary>
    public Costs.IAlternativeCost? PriceFromEffect { get; init; }

    /// <summary>An X the effect that casts the spell fixes (CR 107.3b: 0 for a free cast).</summary>
    public int? FixedX { get; init; }

    // ── CR 601.2a ───────────────────────────────────────────────────────

    /// <summary>The zone the card is cast from.</summary>
    public ZoneType From { get; init; }

    /// <summary>The source of the offer while it still refers to the card before the cast (CR 400.7, 601.2a).</summary>
    internal ObjectRef? BeforeCast { get; init; }

    /// <summary>CR 601.2a — the permission chosen before the card leaves its source zone.</summary>
    internal Rules.PermittedCast? Permission { get; init; }

    internal GraveyardCastAlternativeCost? GraveyardTerms =>
        Alternative?.PermissionCost is GraveyardCastAlternativeCost ? null : Permission?.GraveyardTerms;

    // ── CR 601.2b ───────────────────────────────────────────────────────

    /// <summary>Every additional cost of the cast. The one list each later
    /// total and the payment read.</summary>
    public ImmutableList<IAdditionalCost> Additional { get; init; } = ImmutableList<IAdditionalCost>.Empty;

    /// <summary>The opponent promised the gift (CR 702.174); null: none.</summary>
    public Player? GiftRecipient { get; init; }

    public IReadOnlyList<int> Modes { get; init; } = Array.Empty<int>();

    public int? X { get; init; }

    /// <summary>The announced hybrid and Phyrexian symbols (CR 601.2b), where
    /// convoke meets such a cost; null: none announced, and the payment
    /// decides them.</summary>
    public AnnouncedSymbols? Announced { get; init; }

    // ── CR 601.2c-d ─────────────────────────────────────────────────────

    public IReadOnlyList<IReadOnlyList<object>> Targets { get; init; } = Array.Empty<IReadOnlyList<object>>();

    public Targeting.TargetCeilings? TargetCeilings { get; init; }
    public Targeting.TargetSeatLayout? TargetSeats { get; init; }

    public IReadOnlyList<DamageAllocation>? Division { get; init; }

    internal Domain.DomainEvents.TargetsChosenEvent? Targeting { get; init; }

    // ── CR 601.2f ───────────────────────────────────────────────────────

    /// <summary>The total cost, locked in.</summary>
    public TotalCost? Total { get; init; }

    internal ManaCost? PayableOfferPrice { get; init; }

    // ── CR 601.2g ───────────────────────────────────────────────────────

    public PaymentContext? Context { get; init; }

    /// <summary>The cost as it is paid: <see cref="Total"/>, or its components
    /// alone for a harness's cast.</summary>
    public TotalCost? ToPay { get; init; }

    internal Assist.Helper? Assisting { get; init; }

    internal ValueObjects.ManaCost? BeforeAssist { get; init; }

    internal PaymentReceipt? Assistance { get; init; }

    public PaymentPlan Plan { get; init; } = PaymentPlan.Empty;

    internal IReadOnlySet<ObjectRef>? GraveyardBeforeMana { get; init; }

    /// <summary>The mana abilities activated for it.</summary>
    public ProducedMana? Mana { get; init; }

    public ImmutableArray<PaidObjectCost> PaidObjects { get; init; } = [];

    /// <summary>The mana the payment spent (CR 601.2h), built once from
    /// the payment's receipt; empty until paid and for a cast that spends none.</summary>
    public Majik.Core.Mana.ManaSpent Spent { get; init; } = Majik.Core.Mana.ManaSpent.None;

    public List<TriggerMatch>? SpendTriggers { get; init; }

    /// <summary>The riders that modify the spell or trigger at committed cast (CR 106.6, 601.2i), one for each unit the payment
    /// spent that carries one. This is not a second record of the mana spent (<see cref="Spent"/> is that, and holds
    /// no rider): it is what is still to happen. It goes with the proposal, so a reversed cast leaves nothing behind
    /// and the mana is refunded with its rider (CR 734.1).</summary>
    public ImmutableArray<Majik.Core.Mana.ManaRider> CastRiders { get; init; } = [];

    // ── CR 601.2i ───────────────────────────────────────────────────────

    public Spells.Spell? Spell { get; init; }
}
