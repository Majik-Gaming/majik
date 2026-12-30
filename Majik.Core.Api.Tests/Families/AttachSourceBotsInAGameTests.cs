using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachSourceBotsInAGameTests
{
    [Theory]
    [InlineData(false, "Forest")]
    [InlineData(false, "Naturalize")]
    [InlineData(true, "Forest")]
    [InlineData(true, "Naturalize")]
    public async Task TheBotChoosesTheStrongerBearerAndDeclinesADowngrade(bool desktop, string hidden)
    {
        using var game = TableWithAttachments();
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 37, Strategy: "heuristic"))
            : new HeuristicBotAgent());
        game.Place(game.Bob, hidden, ZoneType.Hand);

        var small = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var large = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var bat = (Permanent)await game.EnterAsync(game.Alice, "Baseball Bat");
        await game.ResolveAsync();
        Assert.Same(large, bat.AttachedTo);
        Assert.Empty(small.Attachments);

        var blade = (Permanent)game.Place(game.Alice, "Hero's Blade");
        blade.AttachTo(large);
        var stamp = blade.Timestamp;
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Isamaru, Hound of Konda");
        await game.ResolveAsync();

        Assert.Same(large, blade.AttachedTo);
        Assert.Equal(stamp, blade.Timestamp);
        Assert.Empty(entrant.Attachments);
    }

    [Fact]
    public async Task ThreeAttachmentsAreCastInASeededFourSeatGame()
    {
        const int seed = 37;
        var lands = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        using var game = new TestGame(lands, lands, lands, seed, dave: lands, playersGame: true);
        var cards = new[]
        {
            game.Place(game.Alice, "Baseball Bat", ZoneType.Hand),
            game.Place(game.Bob, "Bramble Armor", ZoneType.Hand),
            game.Place(game.Carol, "Hero's Blade", ZoneType.Hand),
        };
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Forest", "Forest", "Plains", "Plains" }) game.Place(seat, land);
            game.Place(seat, "Grizzly Bears");
        }

        using var faults = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        var gameEnd = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Equal(4, gameEnd.Standing.Rows.Count);
        Assert.Empty(faults.Faults);
    }

    private static TestGame TableWithAttachments()
    {
        var definitions = new[] { "Baseball Bat", "Hero's Blade" }.ToDictionary(name => name, name =>
            DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!).Card!.Definition);
        return new TestGame(carol: new(), dave: new(), seed: 37, definitions: definitions);
    }
}
