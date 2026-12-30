using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SacrificeBotTargetContinuityTests
{
    [Theory]
    [InlineData(false, 20, false)]
    [InlineData(true, 20, false)]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 20, true)]
    [InlineData(true, 20, true)]
    public async Task OrdinaryBoltAndPingKeepTheirTargetPreference(bool client, int life, bool ping)
    {
        using var game = new TestGame(bob: new TestSeat(Life: life));
        var you = game.Alice;
        var victim = ping ? (Permanent)game.Place(game.Bob, "Grizzly Bears") : OnePowerToken(game);
        game.SetTurn(you);
        if (ping)
        {
            game.AddMana(you, "R");
            var shock = game.Place(you, "Lava Dart", ZoneType.Hand);
            Assert.True(await game.CastAsync(you, shock, victim));
            await game.ResolveAsync();
            Assert.Equal(1, victim.MarkedDamage);
        }

        game.SetAgent(you, client ? Majik.Bot.BotSeat.Create(you, "Default", 91, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));
        if (ping)
        {
            var pinger = game.Place(you, "Prodigal Pyromancer");
            Assert.True(await game.ActivateAsync(you, Assert.Single(pinger.Abilities.OfType<IActivatedAbility>())));
        }
        else
        {
            game.AddMana(you, "R");
            Assert.True(await game.CastAsync(you, game.Place(you, "Lightning Bolt", ZoneType.Hand)));
        }
        await game.ResolveAsync();

        if (life == 3) Assert.True(game.Bob.HasLost);
        else if (client && ping) Assert.False(victim.IsPresentOnBattlefield);
        else Assert.Equal(life - (ping ? 1 : 3), game.Bob.LifeTotal);
    }

    private static Permanent OnePowerToken(TestGame game)
    {
        var body = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Target fixture", "", 1, 1).Build(), game.Bob);
        return Assert.Single(TokenFactory.CreateCopies(body, game.Bob, zones: game.Services.Zones));
    }
}
