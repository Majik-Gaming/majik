using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a later "If ..." governs, what it may ask, and the board it is asked on (CR 608.2c, 400.7).</summary>
public sealed class ConditionalStepBoundariesInAGameTests
{
    [Theory]
    [InlineData("Sorcery", "Draw a card. If you control an Angel, you gain 3 life.", true)]
    [InlineData("Sorcery", "Draw a card. If you control an Angel, you gain 3 life. Draw a card.", true)]
    // The condition governs its whole sentence: no part of it is read as unconditional.
    [InlineData("Sorcery", "Draw a card. If you control an Angel, you gain 3 life and draw a card.", false)]
    [InlineData("Sorcery", "Draw a card. If you control an Angel, you gain 3 life, then draw a card.", false)]
    [InlineData("Sorcery", "Draw a card. If you control an Angel, you gain 3 life instead.", false)]
    // A target of the later step is chosen whatever the condition will say (CR 601.2c, 603.3d).
    [InlineData("Sorcery", "Draw a card. If you control an Angel, tap target creature.", false)]
    [InlineData("Creature — Human", "When this creature enters, draw a card. If you control an Angel, tap target creature.", false)]
    // Facts of the event, not of the game when the step is reached.
    [InlineData("Creature — Human", "When this creature enters, draw a card. If you cast it, you gain 3 life.", false)]
    [InlineData("Creature — Human", "When this creature enters, draw a card. If it's attacking, you gain 3 life.", false)]
    [InlineData("Creature — Human", "When this creature enters, you may draw a card. If you control an Angel, you gain 3 life.", false)]
    [InlineData("Creature — Human", "{2}, Sacrifice this creature: Draw a card. Then if you have no cards in hand, you gain 3 life.", true)]
    [InlineData("Creature — Human", "{2}, Sacrifice this creature: Draw a card. If you control an Angel, you gain 3 life and draw a card.", false)]
    public void ALaterConditionGovernsItsWholeSentence(string type, string text, bool read)
    {
        var card = new CardEntity { Name = "Fixture Source", TypeLine = type, OracleText = text, ManaCost = "{1}{W}", Power = "2", Toughness = "2" };
        var line = PrintedLines.Of(card).Single(printed => printed.Number == 1);
        Assert.Equal(read, DefinitionGenerator.Readers.Any(family => family.Read(card, line) is not null));
    }

    [Theory]
    [InlineData(2, "stays", 0)]
    [InlineData(4, "blinked", 2)]
    [InlineData(4, "exiled", 0)]
    public async Task AnotherHeroIsAnotherObject(int seats, string change, int gain)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        for (var i = 0; i < 4; i++) game.Place(you, "Island", ZoneType.Library);
        game.SetTurn(you);
        var hero = (Permanent)await game.EnterAsync(you, "Hero in Training");
        var life = you.LifeTotal;
        if (change != "stays") game.Leave(hero, ZoneType.Exile);
        if (change == "blinked") game.MoveOntoBattlefield(you, hero);

        await game.ResolveAsync();

        Assert.Equal(life + gain, you.LifeTotal);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task TheBoardIsReadAfterTheFirstInstruction(int seats, bool returnsOnlyArtifact)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Island", ZoneType.Library);
        game.SetTurn(you);
        var target = game.Place(returnsOnlyArtifact ? you : game.Bob, "Ornithopter");
        if (!returnsOnlyArtifact) game.Place(you, "Sol Ring");
        game.AddMana(you, "UUU");
        var spell = game.Place(you, "Temporal Machinations", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, spell, [target]));

        await game.ResolveAsync();

        // Its own Ornithopter came back to the hand and no card was drawn; or a card was drawn.
        Assert.Equal(returnsOnlyArtifact, you.Zones.Hand.CardsView.Contains(target));
        Assert.Single(you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public void AtEqualHandsTheBotTakesTheFirstEndStepCard(int seats, bool ownTurn)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        foreach (var player in game.Players)
        {
            for (var i = 0; i < 2; i++) game.Place(player, "Island", ZoneType.Hand);
            for (var i = 0; i < 9; i++) game.Place(player, "Island", ZoneType.Library);
        }
        var visions = game.Place(you, "Fevered Visions", ZoneType.Hand);
        game.SetTurn(ownTurn ? you : game.Bob);
        Assert.Equal(ownTurn, CastJudge.RecurringDrawHasAim(game.Context(you), visions, free: false));
    }
}
