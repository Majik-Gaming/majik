using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2d, 903.3. The controller chooses one owned commander as the instruction resolves.
    /// The move uses the normal replacement path, including CR 903.9b for hand moves.</summary>
    public sealed record PutOwnedCommander(ZoneType Destination, bool Optional, bool HasteAndReturn = false) : EffectDef
    {
        public ZoneType Destination { get; } = (Destination, HasteAndReturn) is
            (ZoneType.Hand, false) or (ZoneType.Battlefield, _) ? Destination
            : throw new ArgumentOutOfRangeException(nameof(Destination));

        internal override BotIntent Intent => Destination == ZoneType.Battlefield ? BotIntent.CheatIntoPlay : BotIntent.CommanderToHand;

        internal override Func<GameContext, object, bool>? WouldChangeSource =>
            Destination == ZoneType.Hand ? CommanderToHandPolicy.Worth : null;

        internal static bool CanChoose(Card card, Player player) =>
            card is { HasLeftTheGame: false, Zone: ZoneType.Command }
            && card.Owner == player && player.Game?.Commanders.Of(card)?.Owner == player.Id;

        internal static Dictionary<Card, ObjectRef>? OfferedCommanders(Player player, IReadOnlyList<ICard> command)
        {
            Dictionary<Card, ObjectRef>? offered = null;
            for (var i = 0; i < command.Count; i++)
                if (command[i] is Card candidate && CanChoose(candidate, player))
                    (offered ??= []).Add(candidate, candidate.Ref);
            return offered;
        }

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            writer.Namespaces.Add("Majik.Core.Zones");
            var rider = HasteAndReturn ? ", HasteAndReturn: true" : "";
            return $"new EffectDef.PutOwnedCommander(ZoneType.{Destination}, Optional: {(Optional ? "true" : "false")}{rider})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var you = context.Controller;
            if (you.HasLost || resolution.Game is not { } view || you.Game is not { } game
                || game.Commanders.Commanders.Count == 0) return;

            if (OfferedCommanders(you, you.Zones.Command.CardsView) is not { } offered) return;

            var destination = Destination == ZoneType.Hand ? "into your hand" : "onto the battlefield";
            var choice = resolution.ForObject(new DecisionContext(DecisionReason.FromPile, $"Choose a commander to put {destination}")
            {
                View = view,
                Intent = Intent,
            });
            var answer = await resolution.Decisions.Ask(new ChooseOne<ICard>(you, choice, [.. offered.Keys], Optional)
            {
                RebuildAfterDeparture = original =>
                {
                    if (you.HasLost) return null;
                    var available = offered.Where(pair => pair.Key.Ref == pair.Value && CanChoose(pair.Key, you))
                        .Select(pair => pair.Key).ToArray();
                    return available.Length == 0 ? null : (ChooseOne<ICard>)original with { Options = available };
                },
            }, resolution.Ct).ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !offered.TryGetValue(chosen, out var offeredRef)
                || chosen.Ref != offeredRef || !CanChoose(chosen, you)) return;

            var moved = await game.Services.Zones.MoveCardsReportingAsync(
                [new ZoneMove(chosen, Destination, Destination == ZoneType.Battlefield ? you : null) { ExpectedObject = offeredRef }],
                resolution).ConfigureAwait(false);
            if (you.HasLost || moved is not [var move] || move.From != ZoneType.Command || move.To != Destination
                || move.Result is not { } arrived) return;

            // CR 400.2, 400.7. The move started in public. Keep that identity visible in the
            // hand snapshot until this object leaves the hand.
            if (Destination == ZoneType.Hand && chosen.Zone == ZoneType.Hand && chosen.Ref == arrived)
                HandReveals.KeepRevealed(chosen);
            if (!HasteAndReturn || context.SourceCard is not { } source) return;

            // CR 400.7, 614.6. Notifications may already have moved the permanent again.
            // The grant and delayed trigger refer only to the object that actually entered.
            var entered = new TriggeringObject(chosen, arrived);
            if (chosen is Permanent permanent && entered.HasStayedIn(ZoneType.Battlefield))
                game.Services.Effects.Register(AbilityEffects.Grant(permanent, "Haste"));
            NextEndStep.ReturnToCommand(resolution, source, entered);
        }
    }
}
