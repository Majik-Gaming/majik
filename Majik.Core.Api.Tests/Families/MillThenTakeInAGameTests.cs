using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MillThenTakeInAGameTests
{
    public static TheoryData<string> Candidates => new()
    {
        "Wasteful Harvest", "Midnight Tilling", "Rapid Rescue", "Seed of Hope", "Something Worth Saving",
        "Eerie Gravestone", "Rick Jones, Destined Sidekick", "Szarekh, the Silent King", "Ainok Wayfarer",
        "Blanchwood Prowler", "Ostrich-Horse", "Airlift Chaplain", "Fallaji Archaeologist", "Ravenous Gigamole",
        "Tomakul Scrapsmith", "Patient Naturalist", "Corpse Churn", "Grapple with the Past", "Acolyte of Affliction",
        "Eccentric Farmer", "Pothole Mole", "Carrion Cruiser", "Inspiration from Beyond", "Roots of Wisdom",
        "Temporal Conqueror", "Sudden Reclamation", "Unseal the Necropolis",
    };

    [Theory]
    [MemberData(nameof(Candidates))]
    public void TheEntirePrintedCardReads(string name) => Read(name);

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task WastefulHarvestFindsOnlyTheNewBatchInItsPublicDestination(int seats, bool exile)
    {
        const string name = "Wasteful Harvest";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Grizzly Bears", "Lightning Bolt", "Lightning Bolt");
        var old = game.Place(game.Alice, "Memnite", ZoneType.Graveyard);
        var batch = game.Alice.Zones.Library.CardsView.ToArray();
        if (exile) game.Place(game.Bob, "Leyline of the Void");
        var events = game.Record<KeywordActionEvent>();
        var offered = false;
        game.Script(game.Alice).QueueFromRevealed((revealed, eligible) =>
        {
            offered = true;
            Assert.Equal(batch, revealed);
            Assert.Same(batch[0], Assert.Single(eligible));
            Assert.All(batch, card => Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
            return eligible[0];
        });

        await CastFixture(game, name, "2G");
        await game.ResolveAsync();

        Assert.True(offered);
        Assert.Single(events);
        Assert.Equal(ZoneType.Hand, batch[0].Zone);
        Assert.Equal(ZoneType.Graveyard, old.Zone);
        Assert.False(game.Alice.HasLost);
    }

    [Theory]
    [InlineData(2, "Rapid Rescue", "G", 2)]
    [InlineData(4, "Rapid Rescue", "G", 2)]
    [InlineData(2, "Seed of Hope", "G", 2)]
    [InlineData(4, "Seed of Hope", "G", 2)]
    [InlineData(2, "Something Worth Saving", "1G", 1)]
    [InlineData(4, "Something Worth Saving", "1G", 1)]
    public async Task LifeIsGainedWhenThePickIsDeclined(int seats, string name, string mana, int life)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Grizzly Bears", "Lightning Bolt", "Lightning Bolt", "Lightning Bolt");
        var alice = game.Alice;
        var before = alice.LifeTotal;
        var offered = false;
        game.Script(alice).QueueFromRevealed((_, eligible) =>
        {
            offered = true;
            Assert.Equal("Grizzly Bears", Assert.Single(eligible).Name);
            return null;
        });
        await CastFixture(game, name, mana);
        await game.ResolveAsync();

        Assert.True(offered);
        Assert.Equal(before + life, alice.LifeTotal);
        Assert.Empty(alice.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2, "Ainok Wayfarer", "Forest")]
    [InlineData(4, "Ainok Wayfarer", "Forest")]
    [InlineData(2, "Blanchwood Prowler", "Forest")]
    [InlineData(4, "Blanchwood Prowler", "Forest")]
    [InlineData(2, "Ostrich-Horse", "Forest")]
    [InlineData(4, "Ostrich-Horse", "Forest")]
    [InlineData(2, "Fallaji Archaeologist", "Lightning Bolt")]
    [InlineData(4, "Fallaji Archaeologist", "Lightning Bolt")]
    [InlineData(2, "Ravenous Gigamole", "Grizzly Bears")]
    [InlineData(4, "Ravenous Gigamole", "Grizzly Bears")]
    [InlineData(2, "Tomakul Scrapsmith", "Memnite")]
    [InlineData(4, "Tomakul Scrapsmith", "Memnite")]
    public async Task DecliningAValidPickPutsTheCounterOnTheSource(int seats, string name, string valid)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck(valid);
        var offered = false;
        game.Script(game.Alice).QueueFromRevealed((shown, eligible) =>
        {
            offered = true;
            Assert.Same(Assert.Single(shown), Assert.Single(eligible));
            return null;
        });
        var permanent = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(game.Alice, Fixture(game, name)));
        await game.ResolveAsync();

        Assert.True(offered);
        Assert.Equal(1, permanent.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChaplainCapsOnlyTheCreatureAlternative(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Plains", "Grizzly Bears", "Hill Giant");
        game.Script(game.Alice).QueueFromRevealed((shown, eligible) =>
        {
            Assert.Equal(3, shown.Count);
            Assert.Equal(new[] { "Plains", "Grizzly Bears" }, eligible.Select(card => card.Name));
            return eligible[1];
        });
        var chaplain = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(game.Alice, Fixture(game, "Airlift Chaplain")));
        await game.ResolveAsync();

        Assert.Equal("Grizzly Bears", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
        Assert.Equal(0, chaplain.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task CorpseChurnOffersOldCardsButOmitsRedirectedOnes(int seats, bool exile)
    {
        const string name = "Corpse Churn";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Grizzly Bears", "Lightning Bolt");
        var old = game.Place(game.Alice, "Memnite", ZoneType.Graveyard);
        var bears = game.Alice.Zones.Library.CardsView[0];
        if (exile) game.Place(game.Bob, "Leyline of the Void");
        game.Script(game.Alice).QueueFromPile(eligible =>
        {
            Assert.Contains(old, eligible);
            Assert.Equal(!exile, eligible.Contains(bears));
            return old;
        });
        await CastFixture(game, name, "1B");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, old.Zone);
        Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, bears.Zone);
    }

    [Theory]
    [InlineData(2, "Patient Naturalist", true)]
    [InlineData(4, "Patient Naturalist", false)]
    [InlineData(2, "Temporal Conqueror", true)]
    [InlineData(4, "Temporal Conqueror", false)]
    public async Task RequiredLandOrTreasure(int seats, string name, bool land)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck(land ? "Forest" : "Lightning Bolt");
        var alice = game.Alice;
        var candidate = Assert.Single(alice.Zones.Library.CardsView);
        var offered = false;
        ICard Answer(IReadOnlyList<ICard> eligible)
        {
            offered = true;
            return Assert.Single(eligible);
        }
        if (name == "Patient Naturalist") game.Script(alice).QueueFromRevealed((_, eligible) => Answer(eligible));
        else game.Script(alice).QueueFromPile(Answer);
        await game.EnterAsync(alice, Fixture(game, name));
        await game.ResolveAsync();

        Assert.Equal(land, offered);
        Assert.Equal(land ? ZoneType.Hand : ZoneType.Graveyard, candidate.Zone);
        Assert.Equal(!land, alice.Zones.Battlefield.CardsView.Any(card => card.Name == "Treasure Token"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SuddenReclamationReservesTheFlexibleCardAndReturnsTwo(int seats)
    {
        const string name = "Sudden Reclamation";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Lightning Bolt");
        var flexible = game.Place(game.Alice, "Dryad Arbor", ZoneType.Graveyard);
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(eligible =>
        {
            Assert.Same(creature, Assert.Single(eligible));
            return creature;
        });
        game.Script(game.Alice).QueueFromPile(eligible =>
        {
            Assert.Same(flexible, Assert.Single(eligible));
            return flexible;
        });
        await CastFixture(game, name, "3G");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, flexible.Zone);
        Assert.Equal(ZoneType.Hand, creature.Zone);
    }

    private static CardDefinition Read(string name)
    {
        var entity = EmbeddedCardRepository.Shared.GetByName(name);
        Assert.NotNull(entity);
        var reading = DefinitionGenerator.GenerateReplacing(entity);
        Assert.True(reading.Card is not null, string.Join("; ", reading.Refusals));
        return reading.Card!.Definition;
    }

    private static Card Fixture(TestGame game, string name) =>
        (Card)DefinitionBuild.Build(ScenarioKit.WithFixtureName(Read(name), $"Test {name}"), game.Alice);

    private static async Task CastFixture(TestGame game, string name, string mana)
    {
        var card = game.Place(game.Alice, Fixture(game, name), ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, card));
    }

    private static TestGame WithDeck(params string[] deck) => new(alice: new(Deck: deck));
}
