using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers.Legacy;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Tokens;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class LiveAmountGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OpposingGraveyardTypesSetPowerInEveryZone(int seats)
    {
        using var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        var row = EmbeddedCardRepository.Shared.GetByName("Nighthawk Scavenger")!;
        var made = Assert.IsType<GeneratedCard>(DefinitionGenerator.GenerateReplacing(row).Card);
        var card = Assert.IsType<Creature>(DefinitionBuild.Build(made.Definition, game.Alice));
        game.Place(game.Alice, card, ZoneType.Hand);
        game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        var first = game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        Assert.Equal((3, 3), card.CardPowerAndToughness());
        var second = game.Place(seats == 2 ? game.Bob : game.Carol, "Memnite", ZoneType.Graveyard);
        Assert.Equal((3, 3), card.CardPowerAndToughness());

        game.MoveOntoBattlefield(game.Alice, card);
        Assert.Equal(3, card.GetEffectivePower());
        game.Services.Zones.MoveCard(first, ZoneType.Graveyard, ZoneType.Exile);
        Assert.Equal(3, card.GetEffectivePower());
        if (seats == 4) game.Game.Leave(game.Carol, LeaveReason.Conceded);
        else game.Services.Zones.MoveCard(second, ZoneType.Graveyard, ZoneType.Exile);
        Assert.Equal(1, card.GetEffectivePower());

        game.Leave(card, ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Assert.Equal((2, 3), card.CardPowerAndToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void LifeTotalReducesSizeOnlyWhileOnTheBattlefield(int seats)
    {
        using var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        var row = EmbeddedCardRepository.Shared.GetByName("Death's Shadow")!;
        var made = Assert.IsType<GeneratedCard>(DefinitionGenerator.GenerateReplacing(row).Card);
        var card = Assert.IsType<Creature>(DefinitionBuild.Build(made.Definition, game.Alice));
        game.Place(game.Alice, card, ZoneType.Hand);
        game.Alice.SetLifeTotal(10);
        game.Bob.SetLifeTotal(8);
        Assert.Equal((13, 13), card.CardPowerAndToughness());
        game.MoveOntoBattlefield(game.Alice, card);
        Assert.Equal(3, card.GetEffectiveToughness());
        card.ChangeController(game.Bob);
        Assert.Equal(5, card.GetEffectiveToughness());
        game.Bob.SetLifeTotal(-1);
        Assert.Equal(13, card.GetEffectiveToughness()); // CR 107.1b.
        game.Bob.SetLifeTotal(13);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal((13, 13), card.CardPowerAndToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void GreatestManaValueReadsManaEvenWhenTheSourceItselfQualifies(int seats)
    {
        using var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        var gibbon = (Creature)game.Place(game.Alice, "Towering Gibbon", ZoneType.Hand);
        Assert.Equal(0, gibbon.CardPowerAndToughness()?.Power);
        game.MoveOntoBattlefield(game.Alice, gibbon);
        Holds(4);
        var high = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        Holds(6);
        game.Leave(high, ZoneType.Exile);
        Holds(4);
        game.Leave(gibbon, ZoneType.Graveyard);
        Assert.Equal(0, gibbon.CardPowerAndToughness()?.Power);

        void Holds(int expected)
        {
            Assert.Equal(expected, gibbon.GetEffectivePower());
            Assert.Equal(expected, LegacyBoard.Capture(game.Game).Compute()[gibbon.Ref].Power);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AHandCountModifiesEveryCreatureForTheSourcesCurrentController(int seats)
    {
        using var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        var creature = (Creature)game.Place(seats == 2 ? game.Bob : game.Carol, "Hill Giant");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var otherCard = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var enchantment = (Permanent)game.Place(game.Alice, "Meishin, the Mind Cage");
        Assert.Equal((1, 3), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        game.Services.Zones.MoveCard(otherCard, ZoneType.Hand, ZoneType.Graveyard);
        Assert.Equal(2, creature.GetEffectivePower());
        enchantment.ChangeController(game.Bob);
        Assert.Equal(3, creature.GetEffectivePower());
        game.Leave(enchantment, ZoneType.Graveyard);
        Assert.Equal(3, creature.GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void APartyUsesEachCreatureForAtMostOneRole(int seats)
    {
        using var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        var allRoles = (Permanent)game.Place(game.Alice, "Changeling Outcast");
        var rogue = (Permanent)game.Place(game.Alice, "Triton Shorestalker");
        game.Place(game.Bob, "Soul Warden");
        var party = CountNoun.Read("creatures in your party", plural: true)!;
        Holds(2);
        game.Place(game.Alice, "Elite Vanguard");
        Holds(2); // Soldier alone fills no party role.
        game.Place(game.Alice, "Soul Warden");
        Holds(3);
        game.Leave(rogue, ZoneType.Exile);
        Holds(2);

        void Holds(int expected)
        {
            Assert.Equal(expected, LiveDefinition.Evaluate(party, new LiveScope(allRoles, game.Alice, game.Services.Effects)));
            var view = LegacyBoard.Capture(game.Game).Compute();
            Assert.Equal(expected, party.Evaluate(new EffectScope(view, allRoles.Ref, game.Alice.Ref), allRoles.Ref));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OnlyAnAuraControlledByTheBearerCountsButAnyEquipmentCounts(int seats)
    {
        using var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        var watcher = (Creature)game.Place(game.Alice, "Upriser Renegade");
        var bearer = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, "Flight");
        var gear = (Permanent)game.Place(game.Bob, "Bonesplitter");
        aura.AttachTo(bearer);
        Holds(1);
        aura.ChangeController(game.Alice);
        Holds(3);
        gear.AttachTo(bearer);
        Holds(3);
        aura.ChangeController(game.Bob);
        Holds(3);
        game.Leave(gear, ZoneType.Graveyard);
        Holds(1);

        void Holds(int expected)
        {
            Assert.Equal(expected, watcher.GetEffectivePower());
            Assert.Equal(expected, LegacyBoard.Capture(game.Game).Compute()[watcher.Ref].Power);
        }
    }

    [Theory]
    [InlineData("artifacts your opponents control with a shield counter on them", true)]
    [InlineData("other creature you control named Thicket Wolf and attacking", false)]
    [InlineData("cards in your opponents' graveyards or exile", true)]
    [InlineData("color among the creatures that blocked it this turn", false)]
    public void ACountRejectsUnknownRiders(string words, bool plural) =>
        Assert.Null(CountNoun.Read(words, plural));
}

