using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class CostedManaLineTests
{
    [Theory]
    [InlineData("W", false)]
    [InlineData("U", false)]
    [InlineData("B", true)]
    [InlineData("R", false)]
    [InlineData("G", false)]
    [Validates("Lotus Bloom", 2)]
    public async Task ACopyOfLotusBloom_SacrificesForThreeOfOneColor(string color, bool exile)
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Bob, "Lotus Bloom");
        if (exile)
        {
            await game.EnterAsync(game.Carol, "Rest in Peace");
            await game.ResolveAsync();
        }
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        original.ChangeController(game.Alice);
        var expectedChoices = "WUBRG".Select(c => ManaCost.Parse(new string(c, 3))).ToArray();
        var events = game.Record<ManaAbilityActivatedEvent>();

        foreach (var source in new[] { copy, original })
        {
            var abilities = source.Abilities.OfType<ManaAbility>().ToArray();
            Assert.Equal(expectedChoices, abilities.Select(a => a.ManaGenerated));
            Assert.All(abilities, a => Assert.True(a.TapsAsCost && a.CostSacrificesOnlyItsSource));
            var expected = ManaCost.Parse(new string(color[0], 3));
            var ability = Assert.Single(abilities, a => a.ManaGenerated == expected);
            var action = new PriorityAction.ActivateManaAbility(source, ability);
            await game.ActAsync(game.Alice, action);

            Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, source.Zone);
            Assert.Contains(source, source.Owner!.Zones.GetZone(source.Zone).GetCards());
            Assert.Equal(ManaCounts.Of(expected), game.Alice.ManaPool.Counts);
            Assert.Same(game.Alice, Assert.Single(events).Player);
            Assert.Empty(game.Services.Stack.GetAll());
            Assert.True(game.Bob.ManaPool.IsEmpty);
            Assert.All(abilities, a => Assert.False(a.CanActivate()));
            await game.ActAsync(game.Alice, action);
            Assert.Single(events);
            Assert.Equal(ManaCounts.Of(expected), game.Alice.ManaPool.Counts);
            game.Alice.EmptyManaPool();
            events.Clear();
        }
    }

    [Theory]
    [InlineData("WU")]
    [InlineData("WW")]
    public async Task Terrarion_HasFifteenCombinations_AndPaysTwoBeforeSacrificing(string colors)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, "Terrarion");
        var abilities = source.Abilities.OfType<ManaAbility>().ToArray();
        Assert.Equal(15, abilities.Select(a => a.ManaGenerated).Distinct().Count());
        var expected = ManaCost.Parse(colors);
        var ability = Assert.Single(abilities, a => a.ManaGenerated == expected);
        var action = new PriorityAction.ActivateManaAbility(source, ability);
        game.AddMana(game.Alice, "C");
        await game.ActAsync(game.Alice, action);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.False(source.IsTapped);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("C")), game.Alice.ManaPool.Counts);

        game.AddMana(game.Alice, "C");
        await game.ActAsync(game.Alice, action);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ManaCounts.Of(expected), game.Alice.ManaPool.Counts);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData("WW")]
    [InlineData("WU")]
    [InlineData("WB")]
    [InlineData("WR")]
    [InlineData("WG")]
    [InlineData("UU")]
    [InlineData("UB")]
    [InlineData("UR")]
    [InlineData("UG")]
    [InlineData("BB")]
    [InlineData("BR")]
    [InlineData("BG")]
    [InlineData("RR")]
    [InlineData("RG")]
    [InlineData("GG")]
    public async Task Terrarion_PaymentFollowsAControlChange(string colors)
    {
        using var game = new TestGame(new(Deck: ["Island"]), new(Deck: ["Swamp"]), carol: new());
        var source = (Permanent)game.Place(game.Bob, "Terrarion");
        source.ChangeController(game.Alice);
        game.AddMana(game.Alice, "CC");
        var expected = ManaCost.Parse(colors);
        var ability = Assert.Single(source.Abilities.OfType<ManaAbility>(), a => a.ManaGenerated == expected);
        Assert.True(ability.CanActivate());
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ManaCounts.Of(expected), game.Alice.ManaPool.Counts);
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.True(game.Carol.ManaPool.IsEmpty);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
        await game.ResolveAsync();
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Hand.GetCards()).Name);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UnresolvedModes_AppearInTheBuiltCardAndDeckVerdicts(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        var cataracts = (Permanent)game.Place(game.Alice, "Cascading Cataracts");
        var beacon = (Permanent)game.Place(game.Alice, "Interplanar Beacon");
        var network = (Permanent)game.Place(game.Alice, "Mage-Ring Network");
        var slobad = game.Place(game.Alice, "Slobad, Iron Goblin");
        var artifacts = new[] { game.Place(game.Alice, "Memnite"), game.Place(game.Alice, "Sol Ring") };
        var storage = new CounterType("Storage");
        network.Counters.Add(storage, 3);
        game.AddMana(game.Alice, "CCCCC");

        // Free siblings remain available. They cannot stand in for paid or restricted choices.
        foreach (var source in new[] { cataracts, beacon, network })
        {
            var free = Assert.Single(source.Abilities.OfType<ManaAbility>());
            Assert.Null(free.ExtraCost);
            Assert.Equal(ManaCost.Parse("C"), free.ManaGenerated);
            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, free));
        }
        Assert.Equal(3, network.Counters.Count(storage));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("CCCCCCCC")), game.Alice.ManaPool.Counts);
        Assert.Empty(slobad.Abilities.OfType<ManaAbility>());
        Assert.All(artifacts, artifact => Assert.Equal(ZoneType.Battlefield, artifact.Zone));

        var sources = new[] { (Card)cataracts, beacon, network, slobad };
        var refused = CardPlayability.RefusedIn(sources.Select(c => c.Name), repo, seats)
            .ToDictionary(r => r.Name, StringComparer.Ordinal);
        var deck = DeckCheck.Problems(sources.Select(c => new DeckListEntry(c.Name, 1)).ToArray(), [],
            GameFormat.Vintage, repo, seats);
        foreach (var source in sources)
        {
            var verdict = CardPlayability.Of(source);
            Assert.False(verdict.IsPlayable);
            Assert.Contains("mana ability", verdict.Summary);
            Assert.Equal(verdict.Reason, refused[source.Name].Reason);
            Assert.Equal(verdict.Summary, refused[source.Name].Summary);
            var expectedKind = repo.IsImplemented(source.Name) ? DeckProblemKind.NotPlayable : DeckProblemKind.NotImplemented;
            var problem = Assert.Single(deck, p => p.CardName == source.Name && p.Kind == expectedKind);
            Assert.Contains(verdict.Reason!, problem.Message);
        }
        Assert.Contains("different colors", refused[beacon.Name].Reason);
        Assert.Contains("storage counters", refused[network.Name].Reason);
        Assert.Contains("mana value", refused[slobad.Name].Reason);

        using var proving = new TestGame();
        var provingCopy = proving.Game.CreateCard(proving.Alice, cataracts.Name);
        Assert.True(CardPlayability.Of(provingCopy).IsPlayable);
        Assert.False(CardPlayability.Of(cataracts).IsPlayable);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AStrongerRefusalStillTakesPrecedence(int seats)
    {
        const string name = "Baxter Building";
        using var game = new TestGame(playersGame: true);
        var card = game.Game.CreateCard(game.Alice, name);
        var verdict = CardPlayability.Of(card);
        Assert.Equal("This card is new and not supported yet.", verdict.Summary);
        var repo = EmbeddedCardRepository.Shared;
        Assert.Equal(verdict.Summary, Assert.Single(CardPlayability.RefusedIn([name], repo, seats)).Summary);
        var problem = Assert.Single(DeckCheck.Problems([new(name, 1)], [], GameFormat.Vintage, repo, seats),
            problem => problem.CardName == name && problem.Kind == DeckProblemKind.NotImplemented);
        Assert.StartsWith(verdict.Reason!, problem.Message, StringComparison.Ordinal);
        Assert.Contains("splitting four mana", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AModalBackFaceUsesItsPrintedCardsManaReason()
    {
        using var game = new TestGame(playersGame: true);
        var card = game.Game.CreateCard(game.Alice, "Beyeen Veil");
        Assert.False(CardImplementation.IsLandPlayable(card, out var reason));
        Assert.Contains("{T}: Add {U}.", reason);
        Assert.Equal(CardPlayability.Of(card).Reason, reason);
    }

    [Theory]
    [InlineData("Command Tower")]
    [InlineData("Lotus Petal")]
    public void AnExistingWholeLineProofResolvesAnInconclusiveInventoryCheck(string name)
    {
        using var game = new TestGame(playersGame: true);
        var card = game.Game.CreateCard(game.Alice, name);
        Assert.True(CardPlayability.Of(card).IsPlayable);
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats: 4));
    }
}
