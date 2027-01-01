using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2b — the costs a player may announce for this cast: the one judge of
/// them (#5147). An alternative cost (CR 118.9: one at most, given
/// by a rule or effect) must be one the card has, or the price a permission
/// names (<see cref="PlayPermissions.Casts"/>), at that price. A proposed
/// additional cost (CR 118.8) must be an optional one the card has (kicker,
/// CR 702.33a). A cost the chosen way of casting requires (a flashback's
/// sacrifice, CR 702.34a) is added here, whatever the proposal carried.
/// <para>A proposed cost object is a claim: its price, and a condition it was
/// built with, count only when the card or the game says the same. A kind
/// of cost no case here names is refused.</para>
/// <para>Asked by <see cref="AnnounceChoices"/>, so by the dry run and by every
/// proposed cast alike, one an effect makes while it resolves included
/// (CR 608.2g, #5211). A permission is a way for a player with priority, and a
/// cast without paying the mana cost takes no other alternative cost
/// (CR 118.9a): only the choice of face.</para>
/// </summary>
internal static class CastCosts
{
    /// <summary>Why the proposed costs are not ones this cast may be announced
    /// with, or null.</summary>
    /// <param name="announced">The additional costs of the cast beyond the ones
    /// the spell prints: those its way of casting requires, then the optional
    /// ones proposed.</param>
    public static string? WhyNot(
        CastProposal proposal, GameContext game, out IReadOnlyList<IAdditionalCost> announced)
    {
        announced = proposal.Offered;
        if (proposal.Alternative is FaceDownCastCost && proposal.Offered.Count != 0)
            return "A face-down spell has no printed additional costs to announce (CR 708.2).";
        if (announced.Count > 0 && (proposal.BeforeCast ?? (proposal.Card as Card)?.Ref) is { } before
            && announced.Any(cost => cost is OptionalCastPayment payment && payment.Source != before
                || cost is KickerPayment kicker && kicker.Source != before))
            return "The paid option names a previous object (CR 400.7).";
        if (!proposal.WithPriority && !proposal.WhileResolving) return null;
        var (card, caster, alternative) = (proposal.Card, proposal.Caster, proposal.Alternative);

        if (proposal.WithoutPayingManaCost)
        {
            if (!IsWithoutPaying(alternative, card))
            {
                return $"Cannot cast {card.Name}: it is cast without paying its mana cost, so no other "
                    + "alternative cost can be paid (CR 118.9a).";
            }
        }
        else if (alternative is not null && !IsGiven(alternative, proposal, game))
        {
            return $"Cannot cast {card.Name}: nothing gives it the cost \"{alternative.Description}\" (CR 118.9, 601.2b).";
        }

        var required = new List<IAdditionalCost>();
        required.AddRange(FlashbackParts(alternative, card));

        // CR 118.8 — a graveyard permission can add costs to whatever price the caster chose.
        var terms = proposal.GraveyardTerms ?? alternative?.PermissionCost as GraveyardCastAlternativeCost;
        if (proposal.GraveyardTerms is { LifeCost: > 0 } life)
            required.Add(new PayLifeAdditionalCost(life.LifeCost));

        // CR 118.8 — the card's own "cast from your graveyard by …".
        if (proposal.Permission?.PrintedWay is { } way)
            required.AddRange(way.Additions().Select(cost => cost.AsAdditionalCost()));
        else if (terms is { PaysPrintedCost: true } && card is Card { PrintedGraveyardCastCost: { } clause }
            && AdditionalCostSentence.Parse(clause, caster.Game?.Services.EventBus) is { } printedCosts)
            required.AddRange(printedCosts);

        // CR 118.8, 702.81a — what the permission itself adds to the cast.
        if (terms?.AdditionalCost is { } added)
            required.Add(added());

        var optional = proposal.Offered.ToList();
        // A proposal may name a required cost itself: it is that one, paid once.
        foreach (var cost in required)
        {
            var at = optional.FindIndex(o => IsSameRequiredCost(cost, o));
            if (at < 0) continue;
            if (cost is SacrificeFilteredCost sacrifice && Chosen(optional[at]) is { Count: > 0 } named)
                sacrifice.ChoosePermanents(named);
            optional.RemoveAt(at);
        }

        // Each is announced once; splice once for each card spliced (CR 702.47a).
        var taken = new HashSet<object>(ReferenceEqualityComparer.Instance);
        HashSet<OffspringPayment>? offspringTaken = null;
        var kickersTaken = 0;
        for (var i = 0; i < optional.Count; i++)
        {
            var proposed = optional[i];
            var own = proposed is SpliceOntoArcaneCost splice
                ? SpliceOf(splice, card, caster)
                : IsOptionalCostOf(proposed, card, caster, alternative, proposal.Definition) ? proposed : null;
            var duplicate = own switch
            {
                null => true,
                KickerPayment kicker => AlreadyTookKicker(kicker.Index),
                KickerAdditionalCost or MultikickerAdditionalCost => AlreadyTookKicker(0),
                OffspringAdditionalCost offspring => !(offspringTaken ??= []).Add(offspring.Payment),
                SpliceOntoArcaneCost s => !taken.Add(s.SplicedCard),
                _ => !taken.Add(own.GetType()),
            };
            if (duplicate)
            {
                return $"Cannot cast {card.Name}: it has no additional cost \"{proposed.Description}\" to pay (CR 118.8, 601.2b).";
            }
            optional[i] = own!;
        }

        announced = [.. required, .. optional];
        return null;

        bool AlreadyTookKicker(int index)
        {
            var bit = 1 << index;
            var duplicate = (kickersTaken & bit) != 0;
            kickersTaken |= bit;
            return duplicate;
        }
    }

    /// <summary>CR 702.34a / 702.138a / 702.180a — whether <paramref name="alternative"/>
    /// is the card's own flashback, escape or harmonize, printed or given to it,
    /// for a card in its caster's graveyard.</summary>
    public static bool IsOwnGraveyardWay(ICard card, Player caster, IAlternativeCost? alternative, bool forecastOwnManaGrant = false)
    {
        if (card is not Card concrete || !ReferenceEquals(concrete.HeldBy, caster.Zones.Graveyard))
        {
            return false;
        }
        return alternative switch
        {
            // CR 702.34a — only if the resulting spell is an instant or sorcery.
            FlashbackAlternativeCost flashback =>
                (CurrentCharacteristics.HasType(concrete, CardType.Instant) || CurrentCharacteristics.HasType(concrete, CardType.Sorcery))
                && AllowsFlashback(concrete, caster, flashback, forecastOwnManaGrant),
            HarmonizeAlternativeCost harmonize =>
                harmonize.AlternativeManaCost.Equals(PrintedCastCosts.Harmonize(concrete)),
            EscapeAlternativeCost escape => PrintedCastCosts.Escapes(concrete).Any(e =>
                e.Cost.ExileFromGraveyardCount == escape.ExileFromGraveyardCount
                && e.Cost.AlternativeManaCost.Equals(escape.AlternativeManaCost)),
            _ => false,
        };
    }

    private static bool AllowsFlashback(Card card, Player caster, FlashbackAlternativeCost flashback, bool forecastOwnManaGrant)
    {
        var mana = flashback.AlternativeManaCost;
        return flashback.Origin switch
        {
            FlashbackOrigin.Printed => mana.Equals(PrintedCastCosts.Flashback(card)?.ManaCost),
            FlashbackOrigin.TemporaryMana => (forecastOwnManaGrant || card.RuntimeFlashbackChargesItsManaCost)
                && mana.Equals(card.ManaCostValue),
            FlashbackOrigin.TemporaryFree => card.RuntimeFreeFlashback && mana.IsZero,
            FlashbackOrigin.Static => mana.Equals(card.ManaCostValue)
                && Effects.ContinuousEffectsService.HasStaticFlashbackProvider(caster),
            _ => card.IsGrantedFlashbackCost(mana) || mana.Equals(PrintedCastCosts.Flashback(card)?.ManaCost),
        };
    }

    /// <summary>A permission's cost is built again at each reading, so it is
    /// matched by what it charges.</summary>
    public static bool SamePrice(IAlternativeCost permitted, IAlternativeCost? proposed) =>
        proposed is not null
        && proposed.GetType() == permitted.GetType()
        && proposed.AlternativeManaCost.Equals(permitted.AlternativeManaCost)
        && (permitted is not PrintedAlternativeCost printed || printed.Spec.Equals(((PrintedAlternativeCost)proposed).Spec))
        && (permitted is not GraveyardCastAlternativeCost graveyard
            || graveyard.SameRidersAs((GraveyardCastAlternativeCost)proposed));

    // CR 118.9a — the effect's price of nothing, for the card or one face of it.
    private static bool IsWithoutPaying(IAlternativeCost? proposed, ICard card) => proposed switch
    {
        CastFromExileAlternativeCost free => free.AlternativeManaCost.IsZero,
        CastTransformedCost transformed => transformed.ConditionsHold(card, null!),
        RoomDoorCastCost { WithoutPayingManaCost: true } door => card is Card c && ReferenceEquals(c.PrintedDefinition, door.Print),
        SplitCardCastCost { WithoutPayingManaCost: true } split => IsHalfOf(split, card) && (!split.Fused || split.Spec.Fuse),
        AdventureAlternativeCost { WithoutPayingManaCost: true } adventure => IsAdventureOf(adventure, card),
        _ => false,
    };

    private static bool IsHalfOf(SplitCardCastCost split, ICard card) =>
        SplitCards.For(card) is { } spec && spec.Equals(split.Spec);

    // A face's own cost, for a face the card has (CR 709.3, 716.3).
    private static bool IsSpellCost(IAlternativeCost proposed, ICard card, Player caster) => proposed switch
    {
        RoomDoorCastCost door => !door.WithoutPayingManaCost && door.ConditionsHold(card, caster),
        SplitCardCastCost split => !split.WithoutPayingManaCost && IsHalfOf(split, card)
            && (!split.Fused || split.Spec.Fuse),
        AdventureAlternativeCost adventure => !adventure.WithoutPayingManaCost && IsAdventureOf(adventure, card),
        _ => false,
    };

    private static bool IsAdventureOf(AdventureAlternativeCost adventure, ICard card) =>
        card is Card concrete && adventure.Spec is { } spec && spec.Equals(concrete.AdventureSpec);

    // CR 118.9 — whether a permission or the card itself gives this cost.
    // Where the card may be cast from is CastFrom's question (CR 601.3).
    private static bool IsGiven(IAlternativeCost proposed, CastProposal proposal, GameContext game)
    {
        var (card, caster) = (proposal.Card, proposal.Caster);
        if (ReferenceEquals(proposed, proposal.PriceFromEffect)) return true;
        if (proposal.Permission is { } permission
            && (permission.Cost is { } permitted && SamePrice(permitted, proposed.PermissionCost)
                || CastFrom.MatchesLegacyPrice(permission, proposed.PermissionCost)))
        {
            return true;
        }

        if (card is not Card concrete) return false;
        // A face priced by a permission is that permission's cost alone; a
        // face priced by the card's flashback or escape is that ability's.
        if (!ReferenceEquals(proposed.PermissionCost, proposed))
        {
            return proposed is not SplitCardCastCost { Fused: true } && IsSpellCost(proposed, card, caster)
                && IsOwnGraveyardWay(card, caster, proposed.PermissionCost);
        }
        return proposed switch
        {
            FlashbackAlternativeCost or EscapeAlternativeCost or HarmonizeAlternativeCost
                => IsOwnGraveyardWay(card, caster, proposed),
            // CR 709.3 / 702.102a — a half of the split card, or both with
            // fuse, which is a cast from the hand.
            RoomDoorCastCost or SplitCardCastCost or AdventureAlternativeCost => IsSpellCost(proposed, card, caster),
            CastConvertedCost converted => converted.CanCastFor(card, caster),
            // The keyword was checked before proposal, while the card could still have it.
            FaceDownCastCost => true,
            SpectacleAlternativeCost spectacle => spectacle.Spec.Equals(concrete.PrintedTurnPrice)
                && spectacle.Opponents.All(game.AllPlayers.Contains),
            SurgeAlternativeCost surge => surge.Spec.Equals(concrete.PrintedTurnPrice)
                && surge.IsBoundTo(game.TurnState),
            // CR 702.185a: warp is a price of a cast from the hand alone.
            PrintedAlternativeCost printed => printed.Spec.Equals(
                    printed.Spec.Keyword is null ? concrete.PrintedAlternativeCost : concrete.PrintedTurnPrice)
                && (proposal.From == ZoneType.Hand || TurnCastPrice.Of(printed.Spec.Keyword) is not { HandOnly: true }),
            // CR 702.94a
            MiracleAlternativeCost miracle => miracle.AlternativeManaCost.Equals(concrete.RuntimeMiracleCost),
            EnergyAlternativeCost energy => EnergyAltCostProbe.DefaultLookup(card) == energy.EnergyAmount,
            // CR 702.96a
            OverloadAlternativeCost overload => overload.AlternativeManaCost.Equals(OverloadAltCostProbe.DefaultLookup(card)),
            // The discards are the game's count, not the proposed cost's.
            DiscardedThisTurnAlternativeCost discarded => concrete.PrintedDiscardedThisTurnCost is { } text
                && discarded.AlternativeManaCost.Equals(ManaCost.Parse(text))
                && game.TurnState?.DiscardsByPlayer(caster) > 0,
            _ => false,
        };
    }

    // CR 118.8 — the optional additional costs a player may announce.
    private static bool IsOptionalCostOf(IAdditionalCost cost, ICard card, Player caster, IAlternativeCost? alternative,
        SpellDefinition definition) => cost switch
    {
        OptionalCastPayment payment => card is Card source && payment.Source.CardId == source.Ref.CardId
            && payment.Price == definition.OptionalPrice && payment.Times > 0
            && (payment.Price.Kind == Definitions.OptionalPriceKind.Escalate
                ? payment.Times < definition.MaxModes : payment.Times == 1),
        // CR 702.33a / 702.33c
        KickerPayment kicker => card is Card kicked && alternative is not IFaceCastCost
            && kicker.Source.CardId == kicked.Ref.CardId
            && kicker.Index >= 0 && kicker.Index < kicked.PrintedKickers.Length
            && kicked.PrintedKickers[kicker.Index] == kicker.Price
            && kicker.Times > 0 && (kicker.Price.Repeatable || kicker.Times == 1),
        KickerAdditionalCost kicker => ReferenceEquals(kicker.Card, card)
            && kicker.KickerCost.Equals(PrintedCastCosts.Kicker(card)?.KickerCost),
        MultikickerAdditionalCost multikicker => ReferenceEquals(multikicker.Card, card)
            && multikicker.PerKickCost.Equals(PrintedCastCosts.Multikicker(card)),
        // CR 702.175b — the printed source, instance and exact mana cost are linked.
        OffspringAdditionalCost offspring => ReferenceEquals(offspring.Card, card)
            && alternative is not IFaceCastCost
            && PrintedCastCosts.Offspring(card).Contains(offspring.Payment),
        // CR 702.51a / 702.126a
        ConvokeAdditionalCost convoke => ReferenceEquals(convoke.Source, card) && HasPaymentKeyword(card, caster, "Convoke"),
        ImproviseAdditionalCost improvise => ReferenceEquals(improvise.Source, card) && HasPaymentKeyword(card, caster, "Improvise"),
        // CR 702.180b — the one creature of a harmonize cast, the caster's own.
        HarmonizeTapCost tap => ReferenceEquals(tap.Source, card)
            && alternative is HarmonizeAlternativeCost && tap.CanPay(caster),
        _ => false,
    };

    // CR 702.47a — splice is the ability of a card in the caster's hand. The
    // cost, and the text it adds to the spell, are read from that card: a
    // proposed splice only says which card.
    private static SpliceOntoArcaneCost? SpliceOf(SpliceOntoArcaneCost proposed, ICard spell, Player caster)
    {
        if (proposed.SplicedCard is not Card { PrintedSplice: { } own } spliced
            || ReferenceEquals(spliced, spell)
            || !ReferenceEquals(proposed.ArcaneTarget, spell)
            || !own.Cost.Equals(proposed.SpliceCost)
            || !caster.Zones.Hand.GetCards().Any(c => ReferenceEquals(c, spliced)))
        {
            return null;
        }
        return new SpliceOntoArcaneCost(spell, spliced, own.Cost, own.Effects);
    }

    private static bool HasPaymentKeyword(ICard card, Player caster, string keyword) =>
        TotalCostPayments.KindsOn(card, caster).Any(k => string.Equals(k.Keyword, keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>CR 702.34a — the parts of the printed flashback cost <paramref name="alternative"/> is that are not
    /// mana, each a new cost to pay. A flashback an effect gives the card has none of them.</summary>
    internal static IEnumerable<IAdditionalCost> FlashbackParts(IAlternativeCost? alternative, ICard card) =>
        alternative?.PermissionCost is FlashbackAlternativeCost flashback && card is Card concrete
            && (flashback.Origin == FlashbackOrigin.Printed
                || flashback.Origin == FlashbackOrigin.Legacy && !concrete.IsGrantedFlashbackCost(flashback.AlternativeManaCost))
            && PrintedCastCosts.Flashback(concrete) is { } printed
            ? printed.Parts.Select(part => part.AsAdditionalCost())
            : [];

    // A proposal that names a required cost is matched by what it charges.
    private static bool IsSameRequiredCost(IAdditionalCost required, IAdditionalCost proposed) =>
        proposed.GetType() == required.GetType() && proposed.Description == required.Description;

    // The permanents a proposal named for the sacrifice, kept as its first answer.
    private static IReadOnlyList<Permanent> Chosen(IAdditionalCost proposed) =>
        proposed is SacrificeFilteredCost { Targets: { } targets } ? targets : [];
}
