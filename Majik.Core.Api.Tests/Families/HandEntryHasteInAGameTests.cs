using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryHasteInAGameTests
{
    private const string Entry = "You may put a creature card from your hand onto the battlefield";
    private const string Watch = "Landfall — Whenever a land you control enters, ";
    private const string Haste = ". That creature gains haste";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LandEntryGivesHasteOnlyAfterTheChosenCreatureEnters(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game, Haste);
        var chosen = (Permanent)game.Place(you, "Llanowar Elves", ZoneType.Hand);
        var other = (Permanent)game.Place(you, "Grizzly Bears");
        bool? hasteOnArrival = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == chosen) hasteOnArrival = chosen.HasEffectiveKeyword("Haste");
        });
        game.Script(you).QueueFromHand(chosen);
        game.Enter(you, "Forest");
        await game.ResolveAsync();

        Assert.False(hasteOnArrival);
        Assert.True(chosen.IsPresentOnBattlefield);
        Assert.True(chosen.HasEffectiveKeyword("Haste"));
        Assert.False(other.HasEffectiveKeyword("Haste"));
    }

    private static TestGame Open(int seats)
    {
        var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent PlaceWatcher(TestGame game, string rider)
    {
        var text = Watch + char.ToLowerInvariant(Entry[0]) + Entry[1..] + rider + ".";
        var card = new CardEntity { Name = "Landfall Fixture", TypeLine = "Enchantment", OracleText = text };
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, text));
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
        var definition = CardDefinition.Enchantment(card.Name, "").WithAbility(frame).Build();
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
    }
}
