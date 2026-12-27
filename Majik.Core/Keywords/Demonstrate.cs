using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 702.144a. Copies go onto the stack in order, each with its own controller and target choices.</summary>
internal static class Demonstrate
{
    internal const string Keyword = "Demonstrate";

    internal static TriggeredAbility Build(ICard card, Player controller, TriggerIdentity? restored = null) =>
        new(restored, source: card, controller: controller, condition: new ThisSpellCast(retainCopiableValues: true),
            effects: [new Effect("Demonstrate — copy this spell and choose an opponent to copy it", CopyAsync)],
            activeZones: [ZoneType.Stack]) { KeywordName = Keyword, Program = TriggerProgram.OfKeyword(Keyword) };

    private static async ValueTask CopyAsync(ResolutionContext ctx)
    {
        if (ctx.TriggeringCastSpell is not Spells.Spell { CannotBeCopied: false } spell
            || ctx.Game is not { } game)
            return;

        var controller = ctx.Controller;
        var decisions = ctx.Decisions;
        var view = game.AsSeenBy(controller);
        var accept = new YesNo(controller, new DecisionContext(DecisionReason.May,
            "Demonstrate — copy this spell and give an opponent a copy?")
        {
            View = view,
            Source = spell.Card,
        })
        {
            Via = PromptMethod.ChooseYesNoNamed,
            RetryAt = DepartureBoundary.ResolutionChoice,
        };
        if (!await AskWhileInGameAsync<bool>(ctx, decisions, () => accept).ConfigureAwait(false)
            || !await SpellCopier.TryPushCopyAsync(ctx, game.Stack, spell, SpellCopyTargetPolicy.MayChooseNew, controller)
                .ConfigureAwait(false))
            return;

        // CR 115.10, 707.10c. The choice uses live opponents. Each copy takes the original's choices
        // (CR 608.2h if it left the stack), including when the first copy changed targets.
        var opponent = await AskWhileInGameAsync<Player?>(ctx, decisions, () =>
        {
            var opponents = view.Opponents;
            return opponents.Count == 0 ? null : new ChooseOne<Player>(controller,
                new DecisionContext(DecisionReason.Player, "Demonstrate — choose an opponent to copy the spell")
                {
                    View = view,
                }, opponents) { RetryAt = DepartureBoundary.ResolutionChoice };
        }).ConfigureAwait(false);
        if (opponent is not null)
            await SpellCopier.PushCopyAsync(ctx, game.Stack, spell, SpellCopyTargetPolicy.MayChooseNew, opponent)
                .ConfigureAwait(false);
    }

    // CR 800.4a. A player may leave during either offer. Refresh the live pool after an interruption
    // and stop if the ability's controller left. The spell copier owns interruptions during retargeting.
    private static async ValueTask<T> AskWhileInGameAsync<T>(ResolutionContext ctx, IDecisions decisions,
        Func<Decision<T>?> offer)
    {
        while (ctx.Controller.IsInGame && offer() is { } choice)
        {
            try
            {
                return await decisions.Ask(choice, ctx.Ct).ConfigureAwait(false);
            }
            catch (DecisionInterrupted) when (ctx.Controller.Game is { } live)
            {
                await live.TakeUpConcessionsAsync(DepartureBoundary.ResolutionChoice, ctx.Ct).ConfigureAwait(false);
            }
        }
        return default!;
    }
}
