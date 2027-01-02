using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Spells;

/// <summary>The selected printed program, independent of the caster, targets and game services.
/// Legacy binds retain the printing and resolver route selected at announcement.</summary>
internal readonly record struct SpellProgramOrigin(
    FaceDef? Face = null, string? LookupName = null, string? PrintingId = null,
    ScryfallCardFactory.SpellDefinitionSource Route = ScryfallCardFactory.SpellDefinitionSource.None,
    bool SharedTemplate = false, SpellProgramForm Form = SpellProgramForm.Printed, FaceDef? RightFace = null);

internal enum SpellProgramForm { Printed, Permanent, Adventure, ModalBack, SplitLeft, SplitRight, Fused }

/// <summary>CR 601.2 and 608.2: the announced inputs for one spell. The stack retains the entry
/// ID and the spell retains its held operands. This record retains only cast values and the
/// originating definition, never the bound definition or its game-local effect factory.</summary>
internal sealed record SpellProgram(
    SpellProgramOrigin Origin, ZoneType CastFrom, bool WhileResolving, bool WithoutPayingManaCost,
    ImmutableArray<int> Modes, PaymentPlan Mana, ImmutableArray<SpellProgram.PaidChoice> Additional, SpellProgram.AlternativeChoice Alternative)
{
    private TargetCeilings? AnnouncedTargetCeilings { get; init; }

    internal int TimesPaid(OptionalPriceKind kind)
    {
        foreach (var choice in Additional)
            if (choice.Linked is { Times: > 0 } linked && linked.Kind == kind) return linked.Times;
        return 0;
    }

    internal bool Paid(OptionalPriceKind kind) => TimesPaid(kind) > 0;

    internal SpellProgram InFork(IReadOnlyDictionary<Player, Player> players) =>
        Alternative.SneakTarget is null ? this : this with { Alternative = Alternative.InFork(players) };

    internal static SpellProgram? Capture(CastProposal proposal)
    {
        if (OriginOf(proposal) is not { } origin) return null;

        var alternative = AlternativeChoice.Capture(proposal.Alternative);
        if (alternative is null) return null;

        var additional = ImmutableArray<PaidChoice>.Empty;
        if (proposal.Additional.Count > 0)
        {
            var printed = proposal.Definition.AdditionalCostsOrEmpty;
            var graveyardParts = proposal.Permission?.PrintedWay?.AdditionalCount ?? 0;
            var paid = ImmutableArray.CreateBuilder<PaidChoice>(proposal.Additional.Count - graveyardParts);
            var optionalParts = 0;
            var nextOptionalPart = 0;
            var optionalWidth = 0;
            KickerDef? kickerParts = null;
            for (var index = 0; index < proposal.Additional.Count; index++)
            {
                // CR 707.10: graveyard permission payments have already moved the paid objects.
                // The spell keeps those receipts and the permission adds no resolution instruction.
                if (index >= printed.Count && index < printed.Count + graveyardParts) continue;
                var cost = proposal.Additional[index];
                if (optionalParts > 0)
                {
                    paid.Add(new PaidChoice(cost.GetType(), null, (cost as IChooseCostOption)?.ChosenOption, null, 0,
                        OptionalPart: nextOptionalPart++ % optionalWidth, Kicker: kickerParts,
                        NestedOption: (cost as OneOfAdditionalCost)?.ChosenBranch is IChooseCostOption inner
                            ? inner.ChosenOption : null));
                    optionalParts--;
                    continue;
                }
                var choice = PaidChoice.Capture(cost, index < printed.Count && ReferenceEquals(cost, printed[index]) ? index : null);
                if (choice is null) return null;
                paid.Add(choice.Value with { Linked = LinkedCastChoice.Of(cost) });
                if (cost is OptionalCastPayment marker && marker.Price.Costs is not [CostDef.Mana])
                {
                    optionalWidth = marker.Price.Costs.Count(part => part is not CostDef.Mana);
                    optionalParts = optionalWidth * marker.Times;
                    nextOptionalPart = 0;
                    kickerParts = null;
                }
                if (cost is KickerPayment kicker)
                {
                    optionalWidth = kicker.Price.Costs.Count(part => part is not CostDef.Mana);
                    optionalParts = optionalWidth;
                    nextOptionalPart = 0;
                    kickerParts = kicker.Price;
                }
            }
            additional = paid.MoveToImmutable();
        }

        return new SpellProgram(origin, proposal.From, proposal.WhileResolving, proposal.WithoutPayingManaCost,
            proposal.Modes.ToImmutableArray(), PaidMana(proposal.Plan), additional, alternative.Value)
        {
            AnnouncedTargetCeilings = proposal.TargetCeilings,
        };
    }

    // CR 709.3, 712.3 and 716.3: record the way the spell was cast while its
    // selected face is known. Binding a rules copy must work after the card leaves.
    private static SpellProgramOrigin? OriginOf(CastProposal proposal) => proposal.Alternative switch
    {
        // A definition's inset is rebound from its face, as any printed face is.
        AdventureAlternativeCost when proposal.Card is Card { AdventureSpec: { } adventure }
            => adventure.Face is { } inset ? new(Face: inset) : new(Form: SpellProgramForm.Adventure),
        CastTransformedCost transformed => transformed.Print.Faces[1] is { Spell: not null } face
            ? new(Face: face) : new(Form: SpellProgramForm.Permanent),
        CastConvertedCost or RoomDoorCastCost or FaceDownCastCost => new(Form: SpellProgramForm.Permanent),
        _ when proposal.Card is Card { BackFaceOf.MdfcState.CastableBackFace: not null }
            => new(Form: SpellProgramForm.ModalBack),
        _ => proposal.Definition.ProgramOrigin,
    };

    internal bool Restore(Spell spell, GameServices services)
    {
        // The same read-only seed and full service set select the same complete template.
        // Wait until the occurrence is queried or resolves to allocate its local requests
        // and builder. Other repositories and costs must be checked before permitting play.
        if (Origin.SharedTemplate && Additional.IsEmpty
            && services.SpellProgramCards is EmbeddedCardRepository { UsesSharedSeed: true })
        {
            spell.DeferCastEffects(services);
            return true;
        }
        return Bind(spell, services);
    }

    internal bool Bind(Spell spell, GameServices services)
    {
        if (SpellDefinitionResolverFactory.Rebuild(Origin, spell.Card, spell.Controller, services) is not { } definition)
            return false;

        IReadOnlyList<IAdditionalCost> additional = [];
        if (!Additional.IsEmpty)
        {
            var bound = new IAdditionalCost[Additional.Length];
            for (var index = 0; index < bound.Length; index++)
            {
                if (Additional[index].Bind(definition, spell) is not { } cost) return false;
                bound[index] = cost;
            }
            additional = bound;
        }
        // The printed index of a paid cost belongs to the printed definition; the announced spell comes after (CR 702.33g).
        var alternative = Alternative.Bind(services, spell.Card);
        definition = definition.AsAnnounced(additional, alternative);

        if (definition.TargetRequests.Count > 0)
            spell.RetargetRequests = RequestsByPosition(definition, Modes, AnnouncedTargetCeilings, spell.TargetSeats);

        var players = services.Players();
        // Keep the paid mana within the immutable program's ownership. Capturing it separately
        // would make the restored closure another path to the same payment in both games.
        spell.RestoreCastEffects((owner, slots) => EffectsFor(owner, slots, definition, Modes, Mana, players,
            additional, alternative));
        return true;
    }

    // The choices and provenance of spent mana are values. Planner witnesses and spend-time
    // callbacks have already done their work (CR 106.6, 601.2h).
    private static PaymentPlan PaidMana(PaymentPlan plan)
    {
        if (plan.Activations.IsEmpty && plan.Assignments.IsEmpty && plan.Other.IsEmpty)
            return PaymentPlan.Empty;
        return new PaymentPlan(
            [.. plan.Activations.Select(use => new ManaAbilityUse(use.Source, use.Ability) { Output = use.Output })],
            [.. plan.Assignments.Select(part => new UnitAssignment(
                part.Unit with { Rider = null, Restriction = null }, part.Pays))],
            [.. plan.Other.OfType<PhyrexianLife>().Select(life => new PhyrexianLife(life.Pip))]);
    }

    // CR 115.7 / 608.2b / 707.10: the same parameters serve the live spell, a
    // live redirect or rules copy, and an occurrence restored in another game.
    internal static SpellEffectBuilder BuildEffects(SpellDefinition definition, IReadOnlyList<int> modes,
        PaymentPlan plan, IReadOnlyList<Player> players, IReadOnlyList<IAdditionalCost> additional,
        IAlternativeCost? alternative) => (owner, slots) =>
        EffectsFor(owner, slots, definition, modes, plan, players, additional, alternative);

    private static IReadOnlyList<IEffect> EffectsFor(Spell owner, IReadOnlyList<IReadOnlyList<object>> slots,
        SpellDefinition definition, IReadOnlyList<int> modes, PaymentPlan plan, IReadOnlyList<Player> players,
        IReadOnlyList<IAdditionalCost> additional, IAlternativeCost? alternative)
    {
        var chosen = new ChosenSpellParams(modes.Count > 0 ? modes[0] : null, owner.ChosenX, slots, plan, players,
            ModeIndexes: definition.IsMultiMode && modes.Count > 0 ? modes : null,
            AdditionalCostPayments: additional.Count > 0 ? additional : null,
            DamageDivision: owner.ChosenDamageDivision, Caster: owner.Controller)
        { PaidObjects = owner.PaidObjects, IsCopy = owner.IsCopy };
        var effects = ApplySpliceRiders(definition.EffectFactory(chosen), additional, owner.Controller);
        return owner.IsCopy ? effects : AppendCleanupEffects(effects, owner, alternative);
    }

    internal readonly record struct PaidChoice(Type Kind, int? PrintedIndex, int? Option, ManaCost? Mana, int Times,
        OffspringPayment? Offspring = null, SquadPayment? Squad = null, int? OptionalPart = null, int? NestedOption = null,
        KickerDef? Kicker = null, int KickerIndex = 0, LinkedCastChoice? Linked = null)
    {
        internal static PaidChoice? Capture(IAdditionalCost cost, int? printedIndex)
        {
            var option = (cost as IChooseCostOption)?.ChosenOption;
            return cost switch
            {
                SpliceOntoArcaneCost => null,
                BuybackAdditionalCost buyback => new(cost.GetType(), null, option, buyback.Cost, 1),
                OptionalCastPayment paid => new(cost.GetType(), null, option, null, paid.Times),
                KickerPayment kicker => new(cost.GetType(), null, option, null, kicker.Times,
                    Kicker: kicker.Price, KickerIndex: kicker.Index),
                KickerAdditionalCost kicker => new(cost.GetType(), null, option, kicker.KickerCost, 1),
                MultikickerAdditionalCost multi => new(cost.GetType(), null, option, multi.PerKickCost, multi.Times),
                SquadAdditionalCost squad => new(cost.GetType(), null, option, null, 0, Squad: squad.Payment),
                OffspringAdditionalCost offspring => new(cost.GetType(), printedIndex, option, null, 0, offspring.Payment),
                EscalateManaAdditionalCost escalate => new(cost.GetType(), null, option, escalate.EscalateCost, 0),
                EscalateDiscardAdditionalCost => new(cost.GetType(), null, option, null, 0),
                // The creature was tapped as the spell was cast; nothing reads it later.
                HarmonizeTapCost => new(cost.GetType(), null, option, null, 0),
                PayLifeAdditionalCost life when printedIndex is null => new(cost.GetType(), null, option, null, life.Amount),
                _ when printedIndex is not null => new(cost.GetType(), printedIndex, option, null, 0,
                    NestedOption: (cost as OneOfAdditionalCost)?.ChosenBranch is IChooseCostOption inner ? inner.ChosenOption : null),
                _ => null,
            };
        }

        internal IAdditionalCost? Bind(SpellDefinition definition, Spell spell)
        {
            IAdditionalCost? cost = null;
            if (Kind == typeof(KickerPayment) && Kicker is { } kicker && spell.Card is Card sourceCard)
                cost = new KickerPayment(sourceCard.Ref, KickerIndex, kicker, Times);
            else if (Kind == typeof(KickerAdditionalCost))
                cost = new KickerAdditionalCost(spell.Card, Mana!);
            else if (Kind == typeof(MultikickerAdditionalCost))
                cost = new MultikickerAdditionalCost(spell.Card, Mana!, Times);
            else if (Squad is { } squad)
                cost = new SquadAdditionalCost(squad);
            else if (Offspring is { } offspring)
                cost = new OffspringAdditionalCost(spell.Card, offspring);
            else if (Kind == typeof(BuybackAdditionalCost))
                cost = new BuybackAdditionalCost(spell.Card, Mana!);
            else if (Kind == typeof(OptionalCastPayment) && definition.OptionalPrice is { } price
                && Linked?.Kind == price.Kind && spell.Card is Card source)
                cost = new OptionalCastPayment(source.Ref, price, Times);
            else if (Kind == typeof(EscalateManaAdditionalCost))
                cost = new EscalateManaAdditionalCost(Mana!);
            else if (Kind == typeof(EscalateDiscardAdditionalCost))
                cost = new EscalateDiscardAdditionalCost(spell.Card);
            else if (Kind == typeof(HarmonizeTapCost))
                cost = new HarmonizeTapCost(spell.Card, creature: null);
            else if (OptionalPart is { } part)
                cost = Kicker is { } priceOfKicker
                    ? priceOfKicker.Costs.Where(c => c is not CostDef.Mana).ElementAt(part).AsAdditionalCost()
                    : definition.OptionalPrice?.Costs.Where(c => c is not CostDef.Mana).ElementAtOrDefault(part)?.AsAdditionalCost();
            else if (Kind == typeof(PayLifeAdditionalCost) && PrintedIndex is null)
                cost = new PayLifeAdditionalCost(Times);
            else if (PrintedIndex is { } index && index < definition.AdditionalCostsOrEmpty.Count)
                cost = definition.AdditionalCostsOrEmpty[index];

            if (cost?.GetType() != Kind) return null;
            if (cost is IChooseCostOption option) option.ChooseOption(Option);
            if (cost is OneOfAdditionalCost { ChosenBranch: IChooseCostOption inner }) inner.ChooseOption(NestedOption);
            if (cost is IVariableXAdditionalCost variable) variable.SetX(spell.ChosenX ?? 0);
            return cost;
        }
    }

    internal enum StackCleanup { Default, Flashback, Surge, Miracle, Overload, Adventure, Harmonize }

    internal readonly record struct AlternativeChoice(Type? Kind, ManaCost? Mana, StackCleanup Cleanup,
        AlternativePriceKeyword? TurnKeyword = null, Combat.AttackTarget? SneakTarget = null)
    {
        // A copied game has players of its own, so sneak's defender is named anew there.
        internal AlternativeChoice InFork(IReadOnlyDictionary<Player, Player> players)
        {
            if (SneakTarget is not { } target) return this;
            foreach (var (original, copy) in players)
                if (original.Id == target.DefendingPlayer)
                    return this with { SneakTarget = target with { DefendingPlayer = copy.Id } };
            return this;
        }

        internal static AlternativeChoice? Capture(IAlternativeCost? cost) => cost switch
        {
            null => new(null, null, StackCleanup.Default),
            AdventureAlternativeCost => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Adventure),
            CastTransformedCost or CastConvertedCost or RoomDoorCastCost or SplitCardCastCost or FaceDownCastCost
                => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Default),
            FlashbackAlternativeCost => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Flashback),
            HarmonizeAlternativeCost => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Harmonize),
            SurgeAlternativeCost => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Surge, AlternativePriceKeyword.Surge),
            PrintedAlternativeCost { Spec.Keyword: { } keyword } turn when TurnCastPrice.Of(keyword) is not null
                => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Default, keyword, turn.ReturnedAttackTarget),
            MiracleAlternativeCost => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Miracle),
            OverloadAlternativeCost => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Overload),
            CastFromExileAlternativeCost or ExileCastAlternativeCost or EscapeAlternativeCost
                or GraveyardCastAlternativeCost or GraveyardNonOwnerCastAlternativeCost
                or ConvokeAlternativeCost or DelveAlternativeCost or MadnessAlternativeCost or MayhemAlternativeCost
                or FlashAlternativeCost or DiscardedThisTurnAlternativeCost
                or PrintedAlternativeCost
                or ExileColoredCardAlternativeCost or ExileTwoColoredCardsAlternativeCost
                or ExileGreenMVXAlternativeCost
                or EnergyAlternativeCost or SacrificeRatherThanPayAlternativeCost
                or PayLifeEqualToManaValueAlternativeCost
                or PayManaIfThirteenCreaturesAlternativeCost
                => new(cost.GetType(), cost.AlternativeManaCost, StackCleanup.Default),
            _ => null,
        };

        internal IAlternativeCost? Bind(GameServices services, ICard card) => Cleanup switch
        {
            // CR 716.3d: grant the caster permission to play the card from exile.
            StackCleanup.Adventure when card is Card { AdventureSpec: { } adventure } => new AdventureAlternativeCost(adventure),
            StackCleanup.Flashback => new FlashbackAlternativeCost(Mana!),
            StackCleanup.Harmonize => new HarmonizeAlternativeCost(Mana!),
            StackCleanup.Surge => new SurgeAlternativeCost(Mana!, services.TurnState),
            StackCleanup.Miracle => new MiracleAlternativeCost(Mana!),
            StackCleanup.Overload => new OverloadAlternativeCost(Mana!),
            _ => null,
        };
    }

    // CR 115.8, 700.2d. Keep requests in the same layout as the cast's
    // announced slots, including the empty slots of modes with no targets.
    internal static IReadOnlyList<TargetRequest?> RequestsByPosition(SpellDefinition definition, IReadOnlyList<int> modes,
        TargetCeilings? ceilings = null, TargetSeatLayout? seats = null)
    {
        var requests = definition.TargetRequests;
        if (seats is not null)
        {
            var (chosen, _) = ModalTargetLayout.ChosenRequirements(definition.Modes.Count, requests, modes);
            var expanded = seats.Expand(chosen);
            return ceilings?.Apply(expanded) ?? expanded;
        }
        if (modes.Count == 0 || definition.Modes.Count == 0 || !requests.All(request => request.ModeIndex.HasValue))
            return ceilings?.Apply(requests) ?? requests.ToArray();

        var next = ModalTargetLayout.Offsets(definition.Modes.Count, requests, out var count);
        var layout = new TargetRequest?[count];
        foreach (var request in requests)
        {
            var mode = request.ModeIndex!.Value;
            if ((uint)mode >= (uint)next.Length) continue;
            var slot = next[mode]++;
            if (modes.Contains(mode))
                layout[slot] = request.AsChosenMode();
        }
        return ceilings?.Apply(layout) ?? layout;
    }

    /// <summary>CR 702.46 — Splice onto Arcane: spliced riders' effects
    /// concatenate after the printed body in announcement order
    /// (CR 702.46b).</summary>
    private static IReadOnlyList<IEffect> ApplySpliceRiders(
        IReadOnlyList<IEffect> effects, IReadOnlyList<IAdditionalCost> mergedAdditional, Player caster)
    {
        var spliceRiders = mergedAdditional.OfType<SpliceOntoArcaneCost>().ToList();
        if (spliceRiders.Count == 0) return effects;
        var combined = effects.ToList();
        foreach (var rider in spliceRiders)
        {
            combined.AddRange(rider.BuildSplicedEffects(caster));
        }
        return combined;
    }

    // CR 608.2n: buyback and competing stack exits are handled by the zone move.
    private static IReadOnlyList<IEffect> AppendCleanupEffects(
        IReadOnlyList<IEffect> effects, Spell spell, IAlternativeCost? alternative)
    {
        if (alternative is null || spell.ReturnToHandOnResolution
            && alternative.PermissionCost is FlashbackAlternativeCost or HarmonizeAlternativeCost) return effects;
        return [.. effects, Effect.WithContext($"{alternative.Description} cleanup",
            rc => alternative.OnResolved(spell.Card, rc.YouOf(spell.Controller)))];
    }
}
