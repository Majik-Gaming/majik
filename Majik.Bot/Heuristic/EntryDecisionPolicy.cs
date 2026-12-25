using System.Diagnostics;
using Majik.Core.Rules;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Heuristic;

internal static class EntryDecisionPolicy
{
    /// <summary>Starts the warning for a question no policy here answers. The Bot tests fail on it.</summary>
    internal const string NoPolicyMarker = "[bot-no-policy]";

    public static async Task<T> AnswerAsync<T>(IPlayerAgent agent, Decision<T> decision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var view = decision.Context.View;
        object? answer = (Decision)decision switch
        {
            ChooseName name => CardNameChoice.WorthNaming(name.Suggested).FirstOrDefault()
                ?? (name.BotDefault.Length > 0 ? name.BotDefault : name.Default),
            ChooseNumber number => number.Suggested ?? number.Max ?? number.Min,
            ChooseOne<ManaColor> color => ChooseColor(color),
            ChooseOne<ICard> { Context.Reason: DecisionReason.RevealFromHand } reveal =>
                reveal.Options.OrderBy(SpellManaValue.Of).FirstOrDefault(),
            ChooseOne<ICard> { Context.CastsNow: true } cast when view is not null =>
                await ChooseCastAsync(agent, cast, view, ct).ConfigureAwait(false),
            ChooseOne<ICard> card => ChooseCard(card),
            ChooseOne<Player> player => ChoosePlayer(player),
            YesNo { Offer: { } offer } => await agent.ChooseToPayAsync(view, offer, ct).ConfigureAwait(false),
            YesNo yes => YesNoPolicy.Accepts(yes.For, view, yes.Context.Prompt, yes.Context.Intent, yes.Context.SourceName),
            ChooseOption { Context.Reason: DecisionReason.ReadAhead } chapter => new[] { chapter.Options.Count - 1 },
            ChooseOption { Context.Reason: DecisionReason.ReplacementOrder } order => OrderReplacements(order),
            DeclarativeChoice choice => ChooseDeclared(choice) ?? Unpoliced(choice),
            _ => Unpoliced(decision),
        };
        return (T)answer!;
    }

    private static ManaColor ChooseColor(ChooseOne<ManaColor> choice)
    {
        var costs = choice.For.Zones.Hand.CardsView.Select(card => ManaCost.Parse(card.ManaCost)).ToArray();
        return choice.Options.MaxBy(color => (costs.Sum(cost => color switch
        {
            ManaColor.White => cost.White,
            ManaColor.Blue => cost.Blue,
            ManaColor.Black => cost.Black,
            ManaColor.Red => cost.Red,
            ManaColor.Green => cost.Green,
            ManaColor.Colorless => cost.Colorless,
            _ => 0,
        }), choice.HasSuggestion && color == choice.Suggested));
    }

    private static Player? ChoosePlayer(ChooseOne<Player> choice)
    {
        Player? best = null;
        var highest = double.NegativeInfinity;
        foreach (var candidate in choice.Options)
        {
            var score = candidate == choice.For ? 0 : OpponentThreat.Score(choice.For, candidate);
            if (score <= highest) continue;
            best = candidate;
            highest = score;
        }
        return best;
    }

    // A cast offered as something resolves (CR 608.2g): the bot's own pick of a card of its hand, from those
    // that could aim at more than what is resolving.
    private static async Task<ICard?> ChooseCastAsync(
        IPlayerAgent agent, ChooseOne<ICard> offer, GameContext view, CancellationToken ct)
    {
        var seen = view.AsSeenBy(offer.For);
        var worth = offer.Options.Where(card => view.SpellDefinitions?.Invoke(card, offer.For) is not { } definition
            || !TargetPoolDefaults.AimsOnlyAtResolving(definition, seen)).ToList();
        return worth.Count == 0 ? null
            : await agent.ChooseFromHandAsync(offer.For, worth, offer.Optional, offer.Context.Intent, ct).ConfigureAwait(false);
    }

    private static ICard? ChooseCard(ChooseOne<ICard> choice)
    {
        var best = LegendRulePolicy.WorthChoosing(choice.Options, choice.For, choice.Optional, choice.Context.Intent)
            .OrderByDescending(SpellManaValue.Of).FirstOrDefault();
        // A mandatory Aura still attaches to a legal host. For a copy, prefer a
        // useful permanent to a zero-value body unless every offered card is free.
        return choice.Optional && best is Permanent { IsToken: true } && SpellManaValue.Of(best) == 0 ? null : best;
    }

    private static IReadOnlyList<int> OrderReplacements(ChooseOption order) =>
        Enumerable.Range(0, order.Options.Count)
            .OrderBy(i => order.Options[i], StringComparer.Ordinal).Take(order.Min).ToArray();

    // A bot never stops a game over a question it has no policy for: it takes the decision's own
    // legal default and says so.
    private static object? Unpoliced(Decision decision)
    {
        var kind = decision is DeclarativeChoice { Request.Candidates: [var first, ..] } ? first.GetType().Name : decision.GetType().Name;
        Trace.TraceWarning($"{NoPolicyMarker} {decision.Context.Reason} ({kind}): \"{decision.Context.Prompt}\" answered with the default.");
        return decision.FallbackAnswer;
    }

    // What a permanent chooses as it enters (CR 614.12), by what is offered. Null: no policy.
    private static IReadOnlyList<object>? ChooseDeclared(DeclarativeChoice choice)
    {
        if (choice.Request.Candidates is not { Count: > 0 } candidates) return null;
        // The replacement ranks types by the controller's or opponents' board.
        if (candidates.All(candidate => candidate is CreatureTypeOption)) return [candidates[0]];
        if (candidates.All(candidate => candidate is int)) return [candidates.Cast<int>().Max()];
        if (candidates.All(candidate => candidate is EntryAnchor))
            return [ChooseAnchor(choice.For, choice.Context.Entering, candidates.Cast<EntryAnchor>().ToList())];
        if (candidates.All(candidate => candidate is CardType))
            return [ChooseCardType(choice.For, candidates.Cast<CardType>().ToList())];
        // "Choose another creature you control", to protect it: the most expensive one, then the biggest.
        if (choice.Request.Intent.HasAny(BotIntent.Protection) && candidates.All(candidate => candidate is Permanent))
        {
            return [candidates.Cast<Permanent>()
                .OrderByDescending(SpellManaValue.Of)
                .ThenByDescending(permanent => permanent is Creature creature ? creature.Power : 0)
                .First()];
        }
        return null;
    }

    // Anchor words (CR 614.12c). The first printed word is the steady mode of each siege (a card
    // or mana every turn). Dragons only pays off with the permanents its trigger watches, read from
    // the card's definition: two of those it watches enter (more follow), four of those it watches
    // leave. A copy has no anchored definition of its own and takes the first word.
    private static EntryAnchor ChooseAnchor(Player chooser, ICard? entering, IReadOnlyList<EntryAnchor> words)
    {
        if (!words.Contains(EntryAnchor.Dragons)
            || (entering as Card)?.Definition?.Faces[0].Abilities.OfType<LinkedAnchorTriggersDef>().FirstOrDefault()
                is not { } anchored)
        {
            return words[0];
        }
        var (watched, onEntering) = anchored.Watched(EntryAnchor.Dragons, chooser, entering);
        return watched >= (onEntering ? 2 : 4) ? EntryAnchor.Dragons : words[0];
    }

    // The offered card type the chooser owns most of in hand and library, so the most later cards
    // share it; the printed order breaks a tie.
    private static CardType ChooseCardType(Player chooser, IReadOnlyList<CardType> types)
    {
        var owned = chooser.Zones.Hand.GetCards().Concat(chooser.Zones.Library.GetCards()).ToList();
        return types.MaxBy(type => owned.Count(card => card.HasType(type)));
    }
}
