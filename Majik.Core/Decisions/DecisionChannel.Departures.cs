using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Decisions;

public sealed partial class DecisionChannel
{
    private async Task<T> AskWithDeparturesAsync<T>(Game.Game game,
        (IDecider Decider, SeatKind Kind)? firstSeat, Decision<T> original, CancellationToken ct)
    {
        var question = original;
        var subject = original.For;
        var context = original.Context;
        var effective = EffectiveFor(subject);
        var refresh = subject.HasLost;
        Player? delegateSeat = null;
        while (true)
        {
            if (refresh)
            {
                if (game.NextInTurnOrder(subject) is not { } survivor
                    || (subject.HasLost && game.NextInTurnOrder(survivor) is null))
                    return default!;
                if (original.RebuildAfterDeparture is { } rebuild)
                {
                    if (rebuild(original) is not { } current) return default!;
                    question = current.Context.Origin == ChoiceOrigin.Unclassified
                        ? current with { Context = current.Context with { Origin = context.Origin } }
                        : current;
                }
                var liveDecider = EffectiveFor(subject);
                if (liveDecider != effective)
                {
                    effective = liveDecider;
                    firstSeat = SeatFor(subject);
                }
            }

            try
            {
                if (!subject.HasLost)
                    return await AskOnce(firstSeat, question, ct).ConfigureAwait(false);

                // CR 800.4f and 101.4. A skipped participant does not answer,
                // and a departed payer pays nothing, including a cost of zero.
                if (context.Origin is ChoiceOrigin.Cost or ChoiceOrigin.EachPlayer) return default!;
                if (game.NextInTurnOrder(subject) is not { } next || game.NextInTurnOrder(next) is null)
                    return default!;

                // CR 800.4gÃ¢â‚¬â€œh. The original subject still supplies any
                // information the effect asks for (CR 800.4i).
                if (context.Origin == ChoiceOrigin.Rule)
                    delegateSeat = next;
                else if (delegateSeat is null || delegateSeat.HasLost)
                    delegateSeat = await ChooseDelegateAsync(game, subject, context, ct).ConfigureAwait(false);
                if (delegateSeat is null) return default!;

                var delegated = question with
                {
                    For = delegateSeat,
                    Context = question.Context with
                    {
                        Chooser = question.Context.Chooser ?? subject,
                        View = question.Context.View?.AsSeenBy(delegateSeat),
                    },
                    RetryAt = DepartureBoundary.ResolutionChoice,
                };
                return await AskOnce(SeatFor(delegateSeat), delegated, ct).ConfigureAwait(false);
            }
            catch (DecisionInterrupted)
            {
                await game.TakeUpConcessionsAsync(DepartureBoundary.ResolutionChoice, ct).ConfigureAwait(false);
                refresh = true;
            }
        }
    }

    private Task<Player?> ChooseDelegateAsync(Game.Game game, Player subject, DecisionContext context, CancellationToken ct)
    {
        var controller = context.ObjectController!;
        var chooser = controller.HasLost ? game.NextInTurnOrder(controller)! : controller;
        var candidates = game.PlayersInGame.Where(p => p != chooser).ToList();
        if (context.OpponentChooses)
        {
            var opponents = candidates.Where(p => p != controller).ToList();
            if (opponents.Count != 0) candidates = opponents;
        }

        if (candidates.Count <= 1) return Task.FromResult(candidates.Count == 1 ? candidates[0] : null);
        var selection = new ChooseOne<Player>(chooser,
            new DecisionContext(DecisionReason.Player, $"Choose a player to make {subject.Name}'s choice")
            {
                View = context.View?.AsSeenBy(chooser),
                SourceName = context.SourceName,
                Origin = ChoiceOrigin.Rule,
            }, candidates)
        {
            RetryAt = DepartureBoundary.ResolutionChoice,
        };
        return AskOnce(SeatFor(chooser), selection, ct);
    }
}
