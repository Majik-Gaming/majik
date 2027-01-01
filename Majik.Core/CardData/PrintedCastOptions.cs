using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Cards.Types;

namespace Majik.Core.CardData;

/// <summary>
/// Records on a deck card the casting costs its text prints, so the priority
/// prompt can offer them (<c>CastOptions</c>).
/// </summary>
internal static class PrintedCastOptions
{
    private static readonly Regex ReminderText = new(@"\s*\([^)]*\)");

    private static readonly Regex PrintedFlashbackLine = new(
        @"^Flashback(?:[ —\-–]).*$", RegexOptions.Multiline);

    /// <param name="built">The card.</param>
    /// <param name="printedName">The name its card data is filed under.</param>
    /// <param name="cardRepo">The card data; nothing is recorded without it.</param>
    public static void Record(ICard built, string printedName, ICardRepository? cardRepo, TriggerManager? triggers = null)
        => Record(built, cardRepo?.GetByName(printedName), triggers);

    internal static void Record(ICard built, CardEntity? entity, TriggerManager? triggers)
    {
        Majik.Core.Definitions.DefinitionRoute.Refuse(built, "the printed casting options");
        // CR 702.34a — record printed flashback so the priority prompt can
        // offer a cast from the graveyard. Only a keyword line
        // ("Flashback {2}{R}") on an instant or sorcery counts; text that
        // grants flashback to other cards (Snapcaster Mage) does not.
        if (built is Card concrete
            && (CurrentCharacteristics.HasType(built, CardType.Instant) || CurrentCharacteristics.HasType(built, CardType.Sorcery))
            && entity?.OracleText is { } oracle
            && PrintedFlashbackLine.Match(oracle) is { Success: true } line
            // Reminder text ("(You may cast this card from your graveyard
            // ...)") is not part of the cost.
            && FlashbackOracleParser.TryParse(ReminderText.Replace(line.Value, "")) is { } flashback)
        {
            concrete.SetPrintedFlashback(flashback);
            if (flashback.UnsupportedCost is { } unsupported)
            {
                // Never silent: the card keeps its flashback text, but no
                // cast option is offered for a cost the engine cannot charge.
                Majik.Core.Game.EngineDiagnostics.Report(
                    new NotSupportedException($"Flashback cost part not supported: {unsupported}"),
                    $"{concrete.Name}: flashback is not offered; its cost \"{flashback.RawCostText}\" has a part the engine cannot pay ({unsupported})");
            }
        }
        // CR 702.180a — record printed harmonize, on an instant or sorcery.
        if (built is Card harmonizing
            && (CurrentCharacteristics.HasType(built, CardType.Instant) || CurrentCharacteristics.HasType(built, CardType.Sorcery))
            && PrintedCastCostParser.Harmonize(entity?.OracleText) is { } harmonize)
        {
            harmonizing.PrintedHarmonize = harmonize;
        }

        // CR 702.62a — record printed suspend ("Suspend 3—{2}{B}{B}") so the
        // priority prompt can offer suspending the card from hand.
        if (built is Card suspendable)
        {
            if (suspendable.PrintedSuspend is null
                && entity?.OracleText is { } suspendOracle
                && SuspendOracleParser.TryParse(suspendOracle) is { } suspend)
                suspendable.SetPrintedSuspend(suspend);
            if (suspendable.PrintedSuspend is not null && suspendable.Owner is { } owner)
                SuspendAbility.Attach(suspendable, owner);
        }

        // CR 702.157a. The printed mana payments are independent of the entry trigger. The rule names
        // creatures, but an enchantment prints squad too (Endless Foot Assault) and means the same by it.
        if (built is Permanent squad) RecordSquad(squad, entity?.OracleText);

        // CR 702.175b. The same attachment registers the linked trigger and its
        // additional cost. Named factories may already have attached that instance.
        if (built is Permanent offspring && entity?.OracleText is { } text
            && text.Contains(OffspringAbility.Keyword, StringComparison.OrdinalIgnoreCase))
        {
            var instance = 0;
            foreach (var keyword in PrintedKeywordLines.Parse(text))
            {
                if (keyword.Name != OffspringAbility.Keyword) continue;
                if (PrintedCastCostParser.Offspring(keyword.Parameter) is { } cost
                    && !offspring.PrintedOffspring.Contains(new Costs.OffspringPayment(offspring.PrintedName, instance, cost)))
                {
                    OffspringAbility.Attach(offspring, triggers, cost, instance);
                }
                instance++;
            }
        }

        // CR 702.33a — record printed kicker so the priority prompt can offer a
        // kicked cast.
        if (built is Card withCosts && entity?.OracleText is { } costText)
        {
            if (withCosts.PrintedKickers.IsEmpty)
                foreach (var kicker in PrintedCastCosts.OracleKickers(entity))
                    withCosts.AddPrintedKicker(kicker);
            withCosts.SetPrintedCastCosts(
                kicker: null,
                // CR 702.137a — spectacle, on any card type that prints it.
                PrintedCastCostParser.Spectacle(costText),
                // CR 702.138a — escape, on any card type that prints it.
                PrintedCastCostParser.Escape(costText));
            // CR 702.74a, 702.109a, 702.152a, 702.185a — the price of a permanent spell, for a card built by its own
            // factory; a definition carries it as data.
            if (withCosts is Permanent && withCosts.PrintedTurnPrice is null
                && Costs.TurnCastPrice.PermanentPriceOf(costText) is { } permanentPrice)
                withCosts.SetPrintedTurnPrice(permanentPrice);
            var maxSpeedCast = Keywords.SpeedRules.MaxSpeedPrefix + Majik.Core.Definitions.GraveyardCastPermissionDef.Wording;
            if (costText.Contains(maxSpeedCast, StringComparison.Ordinal)
                && costText.Split('\n').Any(line => line.Trim() == maxSpeedCast)
                && !withCosts.Abilities.OfType<Effects.ConditionalSelfGrant>()
                    .Any(a => a.Ability is Majik.Core.Definitions.GraveyardCastPermissionDef.GraveyardCastPermission))
            {
                var ability = new Majik.Core.Definitions.GraveyardCastPermissionDef.GraveyardCastPermission();
                withCosts.AddAbility(Keywords.SpeedRules.Grant(ability));
            }
            // CR 601.3, 118.8 — "You may cast this card from your graveyard
            // by [cost] in addition to paying its other costs".
            withCosts.PrintedGraveyardCastCost = Majik.Core.Costs.AdditionalCostSentence.FindGraveyardCast(costText);
            // CR 118.9 — "You may [cost] rather than pay this spell's mana
            // cost", on any card type that prints it.
            // A line the grammar does not read whole is recorded as unread:
            // the card is refused, never offered in part (#4877).
            withCosts.SetPrintedAlternativeCost(
                Majik.Core.Costs.PrintedAlternativeCostParser.TryParse(costText),
                Majik.Core.Costs.PrintedAlternativeCostParser.LineOf(costText));
        }
    }

    // Each printed squad is numbered in the order it is printed, a cost the engine can't read included.
    private static void RecordSquad(Permanent card, string? text)
    {
        const string squad = Majik.Core.Definitions.PrintedSquadDef.NameOfKeyword;
        if (text is null || !text.Contains(squad, StringComparison.OrdinalIgnoreCase)) return;
        var ordinal = 0;
        foreach (var keyword in PrintedKeywordLines.Parse(text))
        {
            if (keyword.Name != squad) continue;
            if (Majik.Core.Definitions.PrintedSquadDef.ReadPrice(keyword.Parameter) is { } price)
                card.AddPrintedSquad(price, ordinal);
            else card.UnreadSquadCost ??= keyword.Printed;
            ordinal++;
        }
    }
}
