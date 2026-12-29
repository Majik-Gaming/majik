using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MaterialManaBotsInAGameTests
{
    [Fact]
    public async Task FourBotsPlayWithMaterialManaSources()
    {
        const int seed = 359227232;
        var seat = new TestSeat(Deck: ["Forest", "Mountain", "Grizzly Bears", "Ornithopter"]);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat);
        foreach (var player in game.Players)
        {
            game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Burn", RandomSeed: seed, Strategy: "heuristic")));
            game.Place(player, "Ornithopter");
        }
        game.Place(game.Alice, "Springleaf Drum");
        game.Place(game.Alice, "Kird Ape", ZoneType.Hand);
        game.Place(game.Bob, "Holdout Settlement");
        game.Place(game.Bob, "Phyrexian Altar");
        game.Place(game.Bob, "Kird Ape", ZoneType.Hand);
        game.Place(game.Players[2], "Phyrexian Tower");
        game.Place(game.Players[2], "Typhoid Rats", ZoneType.Hand);
        game.Place(game.Players[3], "Skirk Prospector");
        game.Place(game.Players[3], "Mogg Fanatic");
        game.Place(game.Players[3], "Kird Ape", ZoneType.Hand);

        var used = new List<string>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(activation =>
        {
            if (activation is { Ability: ManaAbility { HasAdditionalCost: true }, Source: Permanent source })
                used.Add(source.Name);
        });

        using var faults = EngineDiagnostics.Collect();
        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 30);

        Assert.Empty(faults.Faults);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.NotNull(result.Winner);
        Assert.Contains("Springleaf Drum", used);
        Assert.Contains("Holdout Settlement", used);
    }
}
