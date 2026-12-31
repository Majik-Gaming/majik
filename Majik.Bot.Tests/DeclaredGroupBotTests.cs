using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class DeclaredGroupBotTests
{
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task BothBotsCompareOneExaltedAttackerWithTheGroup(int seats, bool desktop, bool exaltation)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 7565);
        var you = game.Alice;
        var stronger = (Permanent)game.Place(you, new Creature("Stronger", "", 3, 3));
        stronger.ClearSummoningSickness();
        var companion = (Permanent)game.Place(you, "Grizzly Bears");
        companion.ClearSummoningSickness();
        var wall = CardDefinition.Creature("Fixture Defender", "", 0, 4).WithKeyword("Defender").Build();
        game.Place(you, DefinitionBuild.Build(wall, you));
        game.Place(you, DefinitionBuild.Build(wall, you));
        if (exaltation) game.Place(you, "Angelic Exaltation");
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(you);

        Assert.Contains(attacks, attack => attack.Attacker == stronger);
        Assert.Equal(exaltation ? 1 : 2, attacks.Count);
        Assert.Equal(exaltation ? 7 : 5, game.Players.Where(player => player != you).Sum(player => 20 - player.LifeTotal));
    }
}
