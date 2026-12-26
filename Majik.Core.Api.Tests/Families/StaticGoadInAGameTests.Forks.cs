using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticGoadInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void NestedForksKeepTheBonusAndDesignationWithTheirOwnAttachment(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var first = Ready(game, game.Bob);
        var second = Ready(game, game.Bob);
        var aura = (Permanent)game.Place(game.Alice, "Shiny Impetus");
        aura.AttachTo(first);
        var resolved = game.Players[^1];
        Assert.True(game.Game.Goad(resolved, first));

        var fork = Fork(game.Game);
        Assert.True(fork.State.IsComplete);
        var forkAura = (Permanent)fork.State.CardMap[aura.InstanceId];
        var forkFirst = (Permanent)fork.State.CardMap[first.InstanceId];
        var forkSecond = (Permanent)fork.State.CardMap[second.InstanceId];
        using (fork.Driver.Open())
        {
            forkAura.ChangeController(fork.State.PlayerFor(resolved));
            forkAura.AttachTo(forkSecond);
            Assert.Equal([resolved.Id], fork.Game.GoaderIdsInTurnOrder(forkFirst));
            Assert.Equal([resolved.Id], fork.Game.GoaderIdsInTurnOrder(forkSecond));
            Assert.Equal(2, forkFirst.GetEffectivePower());
            Assert.Equal(4, forkSecond.GetEffectivePower());
        }

        var nested = Fork(fork.Game);
        Assert.True(nested.State.IsComplete);
        using (nested.Driver.Open())
        {
            var nestedAura = (Permanent)nested.State.CardMap[aura.InstanceId];
            var nestedFirst = (Permanent)nested.State.CardMap[first.InstanceId];
            var nestedSecond = (Permanent)nested.State.CardMap[second.InstanceId];
            nested.Game.Services.Zones.MoveCardTo(nestedAura, ZoneType.Exile);
            Assert.Equal([resolved.Id], nested.Game.GoaderIdsInTurnOrder(nestedFirst));
            Assert.Null(nested.Game.GoaderIdsInTurnOrder(nestedSecond));
            Assert.Equal(2, nestedSecond.GetEffectivePower());
        }

        Assert.Equal([resolved.Id], fork.Game.GoaderIdsInTurnOrder(forkSecond));
        Assert.Equal(4, forkSecond.GetEffectivePower());
        Assert.Equal([game.Alice.Id, resolved.Id], game.Game.GoaderIdsInTurnOrder(first));
        Assert.Equal(4, first.GetEffectivePower());
        Assert.Null(game.Game.GoaderIdsInTurnOrder(second));
        Assert.Equal(2, second.GetEffectivePower());

        static SandboxGame Fork(Game.Game table) => SandboxGame.From(table.Players, new GameRandom(352985194),
            _ => new ScriptedAgent { PlainAnswers = true }, table.Services.Stack, table.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task AReturnedSourceStartsAnewAndConcedingEndsOnlyItsStaticEffect()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var creature = Ready(game, game.Bob);
        game.Services.Effects.Register(TypeEffects.AddSubtype(creature, CardSubtype.Tribble));
        var source = (Permanent)game.Place(game.Alice, "Koloth, Tribble Hunter");
        Assert.True(game.Game.Goad(game.Carol, creature));
        Assert.Equal([game.Alice.Id, game.Carol.Id], game.Game.GoaderIdsInTurnOrder(creature));

        var old = source.Ref;
        await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "W", source);
        await game.ResolveAsync();
        var returned = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView));
        Assert.NotEqual(old, returned.Ref);
        Assert.Equal(3, creature.GetEffectivePower());
        Assert.Equal([game.Alice.Id, game.Carol.Id], game.Game.GoaderIdsInTurnOrder(creature));

        var concession = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await concession;

        Assert.True(game.Alice.HasLost);
        Assert.Equal(2, creature.GetEffectivePower());
        Assert.Equal([game.Carol.Id], game.Game.GoaderIdsInTurnOrder(creature));
    }
}
