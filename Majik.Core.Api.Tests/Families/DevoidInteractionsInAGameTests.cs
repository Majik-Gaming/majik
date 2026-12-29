using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DevoidInteractionsInAGameTests
{
    private const string Vestige = "Vestige of Emrakul";

    [Fact]
    public async Task CastTriggersSeeColorlessnessInsteadOfTheManaPaid()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var listener = CardDefinition.Creature("Colorless cast listener", "{1}", 1, 4)
            .WithAbility(TriggerProductGame.Frame("Whenever you cast a colorless spell", "you gain 1 life"))
            .WithAbility(TriggerProductGame.Frame("Whenever you cast a red spell", "you gain 2 life"))
            .Build();
        game.Place(you, DefinitionBuild.Build(listener, you));
        var vestige = game.Place(you, Vestige, ZoneType.Hand);
        var red = game.Place(you, "Hill Giant", ZoneType.Hand);
        game.AddMana(you, "6RR");

        Assert.True(await game.CastAsync(you, vestige));
        await game.ResolveAsync();
        Assert.Equal(21, you.LifeTotal);
        Assert.True(await game.CastAsync(you, red));
        await game.ResolveAsync();
        Assert.Equal(23, you.LifeTotal);
    }

    [Fact]
    public void AColorChangeInAForkDoesNotChangeTheOriginal()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Vestige);
        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent(),
            game.Services.Stack, game.Services.TurnState);
        using (fork.Driver.Open())
        {
            var copied = Assert.IsAssignableFrom<Permanent>(
                Assert.Single(fork.Game.Players[0].Zones.Battlefield.GetCards()));
            Assert.Empty(CurrentCharacteristics.Colors(copied));
            Assert.True(copied.HasEffectiveKeyword("Devoid"));
            fork.Game.Services.Effects.Register(ColorEffects.BecomesColors(copied, [ManaColor.Blue]));
            Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(copied));
        }
        Assert.Empty(CurrentCharacteristics.Colors(card));
    }

    [Theory]
    [InlineData(19, "Havoc Sower", "Swamp", false)]
    [InlineData(73, "Maw of Kozilek", "Mountain", true)]
    public async Task ASeededFourSeatBotGameCastsTheColoredCostAndRunsCombat(
        int seed, string companion, string offColorLand, bool clientCasts)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat);
        game.Place(game.Alice, Vestige, ZoneType.Hand);
        game.Place(game.Alice, companion, ZoneType.Hand);
        var dave = game.Players[3];
        game.Place(dave, "Silver Knight");
        game.Place(game.Alice, offColorLand);
        foreach (var player in game.Players)
        {
            game.SetAgent(player, (player == game.Alice) == clientCasts
                ? BotSeat.Create(player, "Default", seed: seed, strategy: "heuristic")
                : new HeuristicBotAgent());
            for (var i = 0; i < 4; i++) game.Place(player, "Mountain");
        }
        game.AddMana(game.Alice, "6RR" + (offColorLand == "Swamp" ? "B" : ""));
        var casts = game.Record<SpellCastEvent>();
        var combat = game.Record<CombatDamageDealtEvent>();
        var result = await game.PlayOnAsync(game.Alice, 1, 6);

        Assert.True(result.TurnsPlayed > 1);
        Assert.Contains(casts, evt => evt.Spell.Card.Name == Vestige);
        Assert.Contains(casts, evt => evt.Spell.Card.Name == companion);
        Assert.Contains(combat, evt => evt.SourceCard?.Name == Vestige || evt.SourceCard?.Name == companion);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheReaderOnlyExaminesMatchingPrintedLines(int count)
    {
        var family = new DevoidFamily();
        var row = EmbeddedCardRepository.Shared.GetByName(Vestige)!;
        var ordinaryLine = PrintedLines.Of(row).Single(line => line.Text == "Trample");
        var devoidLine = PrintedLines.Of(row).Single(line => line.Text == "Devoid");
        var reads = 0;

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++)
                if (family.Read(row, ordinaryLine) is not null) reads++;
        }).AtMost(0);
        Assert.Equal(0, reads);
        for (var i = 0; i < count; i++)
            if (family.Read(row, devoidLine) is not null) reads++;
        Assert.Equal(count, reads);
    }
}
