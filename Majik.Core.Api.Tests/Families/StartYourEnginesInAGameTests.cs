using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily("start-your-engines")]
public sealed class StartYourEnginesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2));

    public static TheoryData<string, int> CardsAtTwoAndFourSeats()
    {
        var cards = new TheoryData<string, int>();
        foreach (var name in FamilyRegistry.LineFamily("start-your-engines").PlayedCards())
        {
            cards.Add(name, 2);
            cards.Add(name, 4);
        }
        return cards;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CardsAtTwoAndFourSeats))]
    public Task ThePrintedStarterGivesItsControllerSpeed(string name, int seats) => Play(name, seats);

    private static async Task Play(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var source = game.Place(game.Bob, name, ZoneType.Hand);
        // The starter's state-based action and the player's speed trigger use no ability of this source.
        game.Services.Triggers.AddAbilitySuppression(source, ability => ReferenceEquals(ability.Source, source));
        game.CheckStateBasedActions();
        game.Players.Select(player => player.Speed).Should().OnlyContain(speed => speed == 0);

        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(1);
        game.Players.Skip(1).Select(player => player.Speed).Should().OnlyContain(speed => speed == 0);

        game.Leave(source, ZoneType.Graveyard);
        game.Bob.LoseLife(1);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(2);
    }
}
