using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class TriggeringCastPaymentForecastTests
{
    [Theory]
    [InlineData(0, 5, false)]
    [InlineData(2, 3, true)]
    public async Task WaitingDrawAndDamageUsePaidManaInBothBotForecasts(int discounts, int paid, bool canPayLife)
    {
        var seat = new TestSeat(Deck: ["Forest", "Swamp", "Island", "Mountain", "Plains", "Wastes"]);
        using var game = new TestGame(alice: seat, bob: seat);
        var actor = game.Alice;
        game.SetTurn(actor);
        actor.LifeTotal = 5;

        var amount = new QuantityDef.TriggeringCastManaSpent();
        var watcher = CardDefinition.Creature("Fixture Forecast Watcher", "", 2, 2).WithAbility(
            new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
                new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(amount),
                    new EffectDef.DealDamage(DamagedPlayers.You, amount))))).Build();
        game.Place(actor, DefinitionBuild.Build(watcher, actor));
        for (var i = 0; i < discounts; i++) game.Place(actor, "Goblin Electromancer");
        var cast = CardDefinition.Instant("Fixture Forecast Cast", "{4}{R}")
            .Spell(static _ => { }, new EffectDef.Draw(QuantityDef.Of(0))).Build();
        var spell = game.Place(actor, DefinitionBuild.Build(cast, actor), ZoneType.Hand);
        game.AddMana(actor, $"{paid - 1}R");
        Assert.True(await game.CastAsync(actor, spell));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(actor);

        var context = game.Context(actor);
        Assert.Equal(6 - paid - 1, DrawRule.Spare(context, actor));
        var candidate = game.Place(actor, "Shock", ZoneType.Hand);
        var loss = new SpellDef(default, new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(1)))
            .ToSpellDefinition(candidate, candidate.Name, candidate.ManaCost);
        Assert.Equal(!canPayLife, LifeLossRule.RefusesCast(context, actor, candidate, loss, free: false));
    }
}
