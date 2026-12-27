using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2d, 903.3. Choose up to one owned commander in the command zone.
    /// That object enters with a haste grant and returns at the next actual end step.</summary>
    public sealed record MayPutOwnedCommander : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CheatIntoPlay;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.MayPutOwnedCommander()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var you = context.Controller;
            if (you.HasLost || resolution.Game is not { } view || you.Game is not { } game
                || context.SourceCard is not { } source) return;

            var command = you.Zones.Command.CardsView;
            bool IsOwnedCommander(Card card) => !card.HasLeftTheGame && card.Zone == ZoneType.Command
                && card.Owner == you && game.Commanders.Of(card)?.Owner == you.Id;
            var offered = command.OfType<Card>().Where(IsOwnedCommander).ToDictionary(card => card, card => card.Ref);
            if (offered.Count == 0) return;

            var choice = resolution.ForObject(new DecisionContext(DecisionReason.FromPile, "Choose a commander to put onto the battlefield")
            {
                View = view,
                Intent = Intent,
            });
            var answer = await resolution.Decisions.Ask(new ChooseOne<ICard>(you, choice, [.. offered.Keys], Optional: true)
            {
                RebuildAfterDeparture = original =>
                {
                    if (you.HasLost) return null;
                    var available = command.OfType<Card>().Where(card => IsOwnedCommander(card)
                        && offered.TryGetValue(card, out var reference) && card.Ref == reference).ToArray();
                    return available.Length == 0 ? null : (ChooseOne<ICard>)original with { Options = available };
                },
            }, resolution.Ct).ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !offered.TryGetValue(chosen, out var offeredRef)
                || chosen.Ref != offeredRef || !IsOwnedCommander(chosen) || !command.Contains(chosen)) return;

            var moved = await game.Services.Zones.MoveCardsReportingAsync(
                [new ZoneMove(chosen, ZoneType.Battlefield, you) { ExpectedObject = offeredRef }], resolution)
                .ConfigureAwait(false);
            if (you.HasLost || !moved.Any(move => move.Original == offeredRef && move is { From: ZoneType.Command, To: ZoneType.Battlefield })) return;

            // CR 400.7, 614.6. Notifications may already have moved the permanent again.
            // The grant and delayed trigger refer only to the object that actually entered.
            var entered = new TriggeringObject(chosen, offeredRef with { Incarnation = offeredRef.Incarnation + 1 });
            if (chosen is Permanent permanent && entered.HasStayedIn(ZoneType.Battlefield))
                game.Services.Effects.Register(AbilityEffects.Grant(permanent, "Haste"));
            NextEndStep.ReturnToCommand(resolution, source, entered);
        }
    }
}
