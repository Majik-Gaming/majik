using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Sacrifice an artifact", "Sacrifice another creature you control": sacrifice
    /// permanents you control that the filter matches (CR 701.21a). "Another" is the
    /// filter's other-than-source term. <see cref="Noun"/> is the printed phrase after
    /// "sacrifice" ("an artifact").</summary>
    public sealed record Sacrifice : CostDef
    {
        public Sacrifice(ObjectFilter filter, int count, string noun, ObjectCostGroup? group = null)
        {
            ArgumentNullException.ThrowIfNull(filter);
            ArgumentException.ThrowIfNullOrWhiteSpace(noun);
            ArgumentOutOfRangeException.ThrowIfLessThan(count, group?.Range is null ? 1 : 0);
            Filter = filter;
            Count = count;
            Noun = noun;
            Group = group is { Slots.IsDefault: true } ? group with { Slots = [] } : group;
        }

        public ObjectFilter Filter { get; }

        public int Count { get; }

        public string Noun { get; }

        public ObjectCostGroup? Group { get; }

        internal override bool ShouldPayToKeep(Cards.Permanent entrant, Players.Player payer) =>
            Players.Agents.SacrificeTradePolicy.KeepsPermanent(payer, entrant,
                (SacrificeFilteredCost)Bind(new CostContext(entrant, payer) { Resolving = true }));

        internal override (bool Supported, ValueObjects.ManaCost? Mana) ResolutionPrice() =>
            (Group is null || Count == 0 && Group is
                { Slots.IsDefaultOrEmpty: true, Names: CostNames.Unrestricted, MinimumTotalPower: > 0, Range.Maximum: null },
                null);

        internal override ICost Bind(CostContext context) =>
            new SacrificeFilteredCost(Filter, Count, $"sacrifice {Noun}", context.Card, Group)
            {
                Resolving = context.Resolving,
                SourceHasLeft = context.SourceHasLeft,
            };

        internal override bool CanRepeatForUpkeep => Group is null;

        internal override (ValueObjects.ManaCost? Mana, ICost? Other) BindRepeatedUpkeep(CostContext context, int count)
        {
            var total = checked(Count * count);
            var noun = count == 1 ? Noun : Noun switch
            {
                "a land" => $"{total} lands",
                "a creature" => $"{total} creatures",
                _ => $"{total} permanents matching “{Noun}”",
            };
            return (null, new Sacrifice(Filter, total, noun).Bind(context));
        }

        internal ICost BindForReturn(CostContext context, ReturnedUnder under) =>
            new SacrificeFilteredCost(Filter, Count, $"sacrifice {Noun}", context.Card, Group, under) { Resolving = true };

        internal override string? RequiredCastWords() => Group is null ? $"sacrifice {Noun}" : null;

        internal override IAdditionalCost BindLegacyAdditionalCost(Events.IEventBus? bus) => Noun switch
        {
            "a creature" => new SacrificeACreatureAdditionalCost(bus),
            "an artifact" => new SacrificeAnArtifactAdditionalCost(bus),
            "a land" => new SacrificeALandAdditionalCost(bus),
            "a Goblin" or "a goblin" => new SacrificeAGoblinAdditionalCost(bus),
            "an artifact or creature" => new SacrificeAnArtifactOrCreatureAdditionalCost(bus),
            _ => AsAdditionalCost(),
        };

        // A land beyond the sixth is spare; one of the first four is never given up for an optional price.
        internal override int? OptionalPaymentPoints(Players.Player payer, int times) =>
            (payer.Zones.Battlefield.CardsView.Count(card => card.IsPresentOnBattlefield
                && CurrentCharacteristics.HasType(card, Cards.Types.CardType.Land)) - Count * times) switch
            {
                >= 6 => Count * times,
                >= 4 => Count * times * 3,
                _ => null,
            };

        internal override int KickerPaymentPoints(Players.Player payer, int times) =>
            Group is null && AsAdditionalCost() is SacrificeFilteredCost cost
                ? Players.Agents.SacrificeTradePolicy.LeastValuableFirst(cost.EligiblePermanents(payer))
                    .Take(Count * times).Sum(Players.Agents.SacrificeTradePolicy.CostOfGivingUp)
                : base.KickerPaymentPoints(payer, times);

        internal override IAdditionalCost AsAdditionalCost() =>
            Group is null ? new SacrificeFilteredCost(Filter, Count, $"sacrifice {Noun}") : base.AsAdditionalCost();
    }
}
