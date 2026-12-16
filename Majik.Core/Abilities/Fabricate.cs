using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.123. Each instance offers its controller one choice as it resolves.</summary>
internal static class Fabricate
{
    internal const string Keyword = "Fabricate";
    private static readonly TokenFactory.TokenSpec Servo = new(
        "Servo Token", 1, 1, Subtypes: [CardSubtype.Servo], Colors: [], ExtraTypes: [CardType.Artifact]);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value) =>
        Build(bearer, controller, value, restored: null);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value, TriggerIdentity? restored) =>
        new(restored, bearer, controller, Triggers.OnEnterBattlefieldSelf(bearer),
            effects: [new Effect($"{bearer.Name}: Fabricate {value}", context => Resolve(context, value))],
            activeZones: [ZoneType.Battlefield])
        {
            KeywordName = Keyword,
            KeywordValue = value,
            Program = TriggerProgram.OfKeyword(Keyword, value),
        };

    private static async ValueTask Resolve(ResolutionContext context, int value)
    {
        var controller = context.Controller;
        if (context.Source is { } bearer && context.SourceIsStillThatPermanent(bearer)
            && CountersService.CanPut(new CounterAddIntent(bearer, CounterType.PlusOnePlusOne, value) { PutBy = controller }))
        {
            var opponentControlsBearer = bearer.Controller is { } holder && holder != controller
                && controller.Game?.AreOpponents(controller.Id, holder.Id) != false;
            var intent = opponentControlsBearer ? BotIntent.BenefitsOpponent : BotIntent.Buff;
            var plural = value == 1 ? "" : "s";
            var question = $"Put {value} +1/+1 counter{plural} on {bearer.Name}? "
                + $"Choose No to create {value} Servo token{plural}.";
            if (await context.Decisions.MayAsync(controller, context.Game, question, intent, bearer.Name, context.Ct)
                .ConfigureAwait(false))
            {
                // CR 118.11 and 614.16: the chosen placement still counts if a replacement changes it.
                CountersService.Add(bearer, CounterType.PlusOnePlusOne, value, byEffect: true, putBy: controller);
                return;
            }
        }

        await TokenFactory.CreateOnBattlefieldAsync(Servo, controller, value, context).ConfigureAwait(false);
    }
}
