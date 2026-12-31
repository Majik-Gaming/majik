using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays full four-seat games with both bots.")]
[OwnCardRows("Checks that both bots finish four-seat games with the printed combat and targeting keywords in play.")]
public sealed class CombatKeywordBotsInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Frost Giant", 23)]
    [InlineData("Benalish Cavalry", 25)]
    [InlineData("Humble Budoka", 18)]
    [InlineData("Bristlepack Sentry", 41)]
    [InlineData("Goblin Goon", 43)]
    [InlineData("Neurok Spy", 48)]
    public async Task ASeededFourSeatGameFinishesWithBothBots(string name, int seed)
    {
        var seat = new TestSeat(Deck: ["Wastes"], Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        var attacker = (Permanent)game.Place(game.Alice, name);
        Assert.True(CardImplementation.IsPlayable(attacker, out var reason), reason);
        attacker.ClearSummoningSickness();
        switch (name)
        {
            case "Bristlepack Sentry":
                game.Services.Effects.Register(PtEffects.BecomesPt(attacker, 4, 5));
                break;
            case "Goblin Goon":
                game.Place(game.Bob, "Grizzly Bears");
                break;
            case "Neurok Spy":
                game.Place(game.Bob, "Grizzly Bears");
                game.Place(game.Bob, "Mind Stone");
                break;
        }
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, Bot(player, client: (seed + i) % 2 != 0, seed + i));
        }
        var attacks = game.Record<CreatureAttacksEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(attacks, attack => attack.Attacker == attacker);
        Assert.Single(game.Players, player => !player.HasLost);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsKeepBlockersThatWouldDieWithoutTrading(bool client, bool rampage)
    {
        var seat = new TestSeat(Deck: ["Wastes"]);
        using var game = new TestGame(seat, seat);
        var attacker = (Permanent)game.Place(game.Alice, rampage ? "Frost Giant" : "Benalish Cavalry");
        attacker.ClearSummoningSickness();
        game.Place(game.Bob, rampage ? "Grizzly Bears" : "Typhoid Rats");
        if (rampage) game.Place(game.Bob, "Runeclaw Bear");
        game.SetAgent(game.Bob, Bot(game.Bob, client, 23));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        var blocks = game.Record<CreatureBlocksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(blocks);
        Assert.Equal(20 - attacker.GetEffectivePower(), game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimRemovalAtTheLegalCreature(bool client)
    {
        using var game = new TestGame();
        var protectedCreature = game.Place(game.Bob, "Humble Budoka");
        var other = game.Place(game.Bob, "Grizzly Bears");
        var removal = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, client, 18));
        game.AddMana(game.Alice, "1BB");
        Assert.True(await game.CastAsync(game.Alice, removal));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, protectedCreature.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) =>
        client ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
}
