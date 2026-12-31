using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Exercises each live grant after the granter changes controller, with the grant in use at two and four seats.")]
[Trait("NotAGuard", "Plays the release list from this slice under different controllers.")]
public sealed class QuotedLiveInAGameTests
{
    public static TheoryData<string, int> ReleasedGrants()
    {
        var data = new TheoryData<string, int>();
        foreach (var row in Ratchet.Rows(Ratchet.Working.Read(
                     "Majik.Core.Api.Tests/Definitions/released-cards/quoted-live-grants.txt")))
        {
            data.Add(row[0], 2);
            data.Add(row[0], 4);
        }
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ReleasedGrants))]
    public async Task TheReleasedGrantWorksForTheBearer(string name, int seats)
    {
        using var seatFloor = Table.SeatAtLeast(seats);
        var entity = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new StaticGrantFamily();
        foreach (var line in PrintedLines.Of(entity))
            if (family.Read(entity, line) is { } reading)
            {
                var parts = StaticGrantFamily.Parse(reading.Parameters)!;
                await QuotedLiveGrantGames.PlayCard(name, Variant.Plain, parts);
                await QuotedLiveGrantGames.PlayCard(name, Variant.ControlChange, parts);
            }
        var conditional = ConditionalSelfStaticLinesInAGameTests.Family.LinesOf(name).ToArray();
        if (conditional.Length > 0)
            await ConditionalSelfStaticLinesInAGameTests.LineGame.Play(name, conditional);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABackgroundGrantsToOwnedCommandersUnderEitherController(int seats)
    {
        const string background = "Agent of the Iron Throne";
        var row = EmbeddedCardRepository.Shared.GetByName(background)!;
        var definition = DefinitionGenerator.Generate(row).Card?.Definition
            ?? CardDefinition.Enchantment(background, "{2}{B}").Build();
        var extra = seats == 4 ? new TestSeat(Commanders: ["Isamaru, Hound of Konda"]) : null;
        using var game = new TestGame(
            alice: new(Commanders: ["Yoshimaru, Ever Faithful", "Rograkh, Son of Rohgahh"]),
            bob: new(Commanders: ["Norin the Wary"]),
            carol: extra, dave: extra, format: GameFormat.Commander,
            definitions: new Dictionary<string, CardDefinition> { [background] = definition });

        var alice = game.Alice;
        var bob = game.Bob;
        var commanders = game.CommandersOf(alice);
        game.Place(alice, commanders[0]);
        var stolen = (Permanent)game.Place(alice, commanders[1]);
        stolen.ChangeController(bob);
        var opposing = (Permanent)game.Place(bob, Assert.Single(game.CommandersOf(bob)));
        opposing.ChangeController(alice);
        game.Place(alice, "Hill Giant");
        var granter = game.Place(alice, background);

        var first = game.Place(alice, "Darksteel Ingot");
        game.Leave(first, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(40, alice.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(39, opponent.LifeTotal));

        var second = game.Place(bob, "Darksteel Ingot");
        game.Leave(second, ZoneType.Graveyard);
        game.Leave(granter, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(39, alice.LifeTotal);
        Assert.Equal(39, bob.LifeTotal);
        Assert.All(game.Players.Skip(2), opponent => Assert.Equal(38, opponent.LifeTotal));

        game.Leave(game.Place(bob, "Darksteel Ingot"), ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(39, alice.LifeTotal);
    }
}
