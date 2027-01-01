using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class QuotedConditionalGrantGames
{
    internal static bool Plays(TriggeredAbilityDef frame) => frame.Effect is EffectDef.MayPutFromHand
        or EffectDef.PlayerSacrifices { Who: Drawers.TriggeringPlayer }
        || frame is { When: TriggerDef.ObjectLeaves, Effect: EffectDef.Instructions
            { Steps: [EffectDef.LoseLife { Who: LifeLosers.EachOpponent }, EffectDef.GainLife] } };

    internal static async Task PlayCard(string name, CardEntity entity, ConditionalSelfStaticFamily.Parts parts,
        TriggeredAbilityDef frame)
    {
        var condition = ConditionalSelfStaticFamily.ReadCondition(parts.Condition, entity)!;
        var commanders = condition is ConditionDef.YouControlYourCommander
            ? Enumerable.Range(0, Table.MinimumSeats).Select(_ => new[] { "Isamaru, Hound of Konda" }).ToArray()
            : null;
        foreach (var variant in new[] { Variant.Plain, Variant.ControlChange })
        foreach (var enabled in new[] { false, true })
        {
            using var game = Table.New(variant, ScenarioKit.Library, commanders: commanders);
            var table = Table.Of(game);
            var bearer = table.Arrive(name);
            if (condition is ConditionDef.GraveyardCount graveyard)
                GraveyardCountArrangement.PrepareFalse(game, table.You, graveyard);
            if (enabled) ConditionArrangement.Satisfy(game, table.You, bearer, condition.AsFilter());
            Assert.True(await Play(game, table.You, bearer, frame, enabled));
        }
    }

    internal static async Task<bool> Play(TestGame game, Player user, Permanent bearer, TriggeredAbilityDef frame,
        bool enabled = true)
    {
        var foe = game.Players.Last(player => player != user);
        game.SetTurn(foe);
        if (frame.Effect is EffectDef.MayPutFromHand)
        {
            var entrant = game.Place(user, "Hill Giant", ZoneType.Hand);
            var cast = SelfBecomesTargetEventGame.Hold(game, foe, targetSpec: TargetSpec.Permanent());
            game.Script(user).QueueFromHand(entrant);
            Assert.True(await game.CastAsync(foe, cast, bearer));
            await game.ResolveAsync();
            return entrant.Zone == (enabled ? ZoneType.Battlefield : ZoneType.Hand);
        }

        // "That player" is the one the bearer hits; with the condition false the bearer has no such ability (CR 611.3a).
        if (frame.Effect is EffectDef.PlayerSacrifices)
        {
            var fodder = game.Place(foe, "Grizzly Bears");
            DamageFunnel.Deal(foe, 1, bearer, combat: true, events: game.Services.EventBus);
            await game.ResolveAsync();
            return fodder.Zone == (enabled ? ZoneType.Graveyard : ZoneType.Battlefield);
        }

        var oldLife = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        game.Leave(game.Place(user, "Grizzly Bears"), ZoneType.Graveyard);
        await game.ResolveAsync();
        return game.Players.All(player => player.LifeTotal ==
            oldLife[player] + (enabled ? (player == user ? 1 : -1) : 0));
    }
}
