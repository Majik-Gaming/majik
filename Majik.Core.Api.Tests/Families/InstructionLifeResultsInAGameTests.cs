using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class InstructionLifeResultsInAGameTests
{
    // CR 119.3, 119.8, 608.2c: only the losses that happened in this instruction count.
    [Fact]
    public async Task BloodTitheGainsOnceForTheTwoOpponentsWhoLoseLife()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        game.Services.Replacements.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => loss.Target == game.Bob, (_, _) => null, prohibition: true));
        var changes = game.Record<LifeChangedEvent>();
        var spell = game.Place(game.Alice, "Blood Tithe", ZoneType.Hand);
        game.AddMana(game.Alice, "BBBB");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.All(game.Players.Skip(2), player => Assert.Equal(17, player.LifeTotal));
        var gain = Assert.Single(changes.Where(change => change.Player == game.Alice));
        Assert.Equal(6, gain.NewLife - gain.PreviousLife);
    }

    [Fact]
    public async Task DebtCountsLossBelowZeroAndIgnoresAnUnrelatedLossDuringAnnouncement()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var fourth = game.Players[3];
        game.Bob.LifeTotal = 3;
        game.Players[2].LifeTotal = 10;
        game.Services.Replacements.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => loss.Target == fourth, (loss, _) => loss with { Amount = 1 }));
        var changes = game.Record<LifeChangedEvent>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
        {
            if (change.Player != game.Bob) return;
            Assert.False(game.Bob.HasLost);
            Assert.Equal(6, game.Players[2].LifeTotal);
            Assert.Equal(19, fourth.LifeTotal);
            Fx.LoseLife(fourth, 1);
        });
        var spell = game.Place(game.Alice, "Debt to the Deathless", ZoneType.Hand);
        game.AddMana(game.Alice, "2WWBB");
        game.Script(game.Alice).QueueX(2);

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(-1, game.Bob.LifeTotal);
        Assert.Equal(18, fourth.LifeTotal);
        var gain = Assert.Single(changes.Where(change => change.Player == game.Alice));
        Assert.Equal(9, gain.NewLife - gain.PreviousLife);
    }

    [Theory]
    [InlineData("Each opponent loses 3 life. Target player gains life equal to the life lost this way.")]
    [InlineData("Each opponent loses 3 life. You gain life equal to the damage dealt this way.")]
    [InlineData("Each opponent loses 3 life. Draw a card. You gain life equal to the life lost this way.")]
    [InlineData("You gain life equal to the life lost this way. Each opponent loses 3 life.")]
    [InlineData("Each opponent loses 3 life. You gain life equal to the life lost this way and draw a card.")]
    public void TheResultNeedsAnImmediateLossAndThePrintedConsumer(string changed)
    {
        var family = FamilyRegistry.Reader<OrderedStepsSpellFamily>();
        const string valid = "Each opponent loses 3 life. You gain life equal to the life lost this way.";
        Assert.NotNull(Read(valid));
        Assert.Null(Read(changed));

        LineReading? Read(string words)
        {
            var card = new CardEntity { Name = "Sample Drain", TypeLine = "Sorcery", ManaCost = "{3}{B}", OracleText = words };
            return family.Read(card, PrintedLines.Of(card).Single(line => line.Number > 0));
        }
    }
}
