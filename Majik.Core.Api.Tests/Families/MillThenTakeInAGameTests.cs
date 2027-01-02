using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Compares optional and required mill choices with replacement effects, fallback rewards and source changes.")]
public sealed class MillThenTakeInAGameTests
{
    public static TheoryData<string> Candidates => new()
    {
        "Wasteful Harvest", "Midnight Tilling", "Rapid Rescue", "Seed of Hope", "Something Worth Saving",
        "Eerie Gravestone", "Rick Jones, Destined Sidekick", "Szarekh, the Silent King", "Ainok Wayfarer",
        "Blanchwood Prowler", "Ostrich-Horse", "Airlift Chaplain", "Fallaji Archaeologist", "Ravenous Gigamole",
        "Tomakul Scrapsmith", "Patient Naturalist", "Corpse Churn", "Grapple with the Past", "Acolyte of Affliction",
        "Eccentric Farmer", "Pothole Mole", "Carrion Cruiser", "Inspiration from Beyond", "Roots of Wisdom",
        "Temporal Conqueror", "Sudden Reclamation", "Unseal the Necropolis", "Fell Gravship", "Dogmeat, Ever Loyal",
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
    [InlineData(2)]
    [InlineData(4)]
    public async Task AOneUseCompetingReplacementChangesOnlyOneCardInThePublicMillBatch(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Grizzly Bears", "Grizzly Bears", "Hill Giant");
        var alice = game.Alice;
        var batch = alice.Zones.Library.CardsView.ToArray();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard,
            (_, _) => null, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Script(alice).QueueReplacementOrder(0);
        game.Script(alice).QueueFromRevealed((shown, eligible) =>
        {
            var stayed = Assert.Single(alice.Zones.Library.CardsView);
            Assert.DoesNotContain(stayed, shown);
            Assert.Equal(batch.Where(card => card != stayed), shown);
            Assert.All(shown, card => Assert.Equal(ZoneType.Exile, card.Zone));
            return eligible[0];
        });

        await CastFixture(game, "Wasteful Harvest", "2G");
        await game.ResolveAsync();

        Assert.Single(alice.Zones.Library.CardsView);
        Assert.Single(alice.Zones.Exile.CardsView);
        Assert.Single(alice.Zones.Hand.CardsView);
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
        var fromMilledBatch = name == "Patient Naturalist";
        if (fromMilledBatch)
            game.Script(alice).QueueFromRevealed((shown, eligible) =>
            {
                offered = true;
                Assert.Same(candidate, Assert.Single(shown));
                if (land) return Assert.Single(eligible);
                Assert.Empty(eligible);
                return null;
            });
        else
            game.Script(alice).QueueFromPile(Answer);
        await game.EnterAsync(alice, Fixture(game, name));
        await game.ResolveAsync();

        Assert.Equal(land || fromMilledBatch, offered);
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

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task RootsOfWisdomDrawsOnlyWhenNeitherKindCanReturn(int seats, bool eligible)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Lightning Bolt", "Lightning Bolt", "Lightning Bolt", "Hill Giant");
        var alice = game.Alice;
        var old = game.Place(alice, eligible ? "Forest" : "Grizzly Bears", ZoneType.Graveyard);
        var drawn = alice.Zones.Library.CardsView[^1];
        var note = game.Record<CardDrawnEvent>();
        game.Script(alice).QueueFromPile(options => Assert.Single(options));
        await CastFixture(game, "Roots of Wisdom", "1G");
        await game.ResolveAsync();

        if (eligible)
        {
            Assert.Empty(note);
            Assert.Same(old, Assert.Single(alice.Zones.Hand.CardsView));
            Assert.Equal(ZoneType.Library, drawn.Zone);
        }
        else
        {
            Assert.Single(note);
            Assert.Same(drawn, Assert.Single(alice.Zones.Hand.CardsView));
            Assert.Equal(ZoneType.Graveyard, old.Zone);
        }
    }

    [Theory]
    [InlineData(2, "Dryad Arbor")]
    [InlineData(4, "Forest")]
    [InlineData(4, "Grizzly Bears")]
    public async Task SuddenReclamationReturnsOneWhenOnlyOneCardCanFillItsRequirements(int seats, string name)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Lightning Bolt");
        var only = game.Place(game.Alice, name, ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(eligible => Assert.Single(eligible));
        game.Script(game.Alice).QueueFromPile(eligible =>
        {
            Assert.Empty(eligible);
            return null;
        });
        await CastFixture(game, "Sudden Reclamation", "3G");
        await game.ResolveAsync();

        Assert.Same(only, Assert.Single(game.Alice.Zones.Hand.CardsView));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public async Task UnsealMillsEverySeatBeforeTheControllerChooses(int seats, int take)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        foreach (var player in game.Players)
        {
            game.Place(player, "Grizzly Bears", ZoneType.Library);
            game.Place(player, "Hill Giant", ZoneType.Library);
            if (player != game.Bob) game.Place(player, "Forest", ZoneType.Library);
        }
        var alice = game.Alice;
        var batches = game.Players.Select(player => player.Zones.Library.CardsView.Take(3).ToArray()).ToArray();
        var choices = 0;
        game.Script(alice).QueueChoice(options =>
        {
            choices++;
            Assert.All(batches.SelectMany(batch => batch), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
            Assert.All(options.OfType<ICard>(), card => Assert.Contains(card, alice.Zones.Graveyard.CardsView));
            return options.Take(take).ToArray();
        });

        var oldest = game.Place(alice, "Memnite", ZoneType.Graveyard);
        await CastFixture(game, "Unseal the Necropolis", "2B");
        await game.ResolveAsync();

        Assert.Equal(1, choices);
        Assert.Equal(take, alice.Zones.Hand.CardsView.Count);
        Assert.All(game.Players.Skip(1), player => Assert.Empty(player.Zones.Hand.CardsView));
        Assert.True(oldest.Zone is ZoneType.Hand or ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, "gone", 0)]
    [InlineData(4, "blinked", 1)]
    [InlineData(4, "stolen", 1)]
    public async Task TheOriginalTriggerKeepsItsControllerAndFollowsItsSourceOnlyWhileItExists(
        int seats, string change, int counters)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Lightning Bolt");
        var alice = game.Alice;
        var mill = game.Record<KeywordActionEvent>();
        var source = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(alice, Fixture(game, "Ravenous Gigamole")));
        var first = source.Ref;
        game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (change == "stolen") source.ChangeController(game.Bob);
            else
            {
                game.Leave(source, ZoneType.Exile);
                if (change == "blinked") game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);
            }
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        Assert.All(mill, action => Assert.Same(alice, action.Player));
        Assert.Equal(change == "blinked" ? 2 : 1, mill.Count);
        if (change == "blinked") Assert.NotEqual(first, source.Ref);
        Assert.Equal(counters, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2, "Patient Naturalist")]
    [InlineData(4, "Temporal Conqueror")]
    [InlineData(4, "Blanchwood Prowler")]
    public async Task AReplacementOfTheAcceptedMoveDoesNotGiveTheFallback(int seats, string name)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Forest");
        var alice = game.Alice;
        var land = Assert.Single(alice.Zones.Library.CardsView);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == land && move.ToZone == ZoneType.Hand,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        if (name == "Temporal Conqueror") game.Script(alice).QueueFromPile(options => Assert.Single(options));
        else game.Script(alice).QueueFromRevealed((_, options) => Assert.Single(options));
        var source = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(alice, Fixture(game, name)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, land.Zone);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.DoesNotContain(alice.Zones.Battlefield.CardsView, card => card.Name == "Treasure Token");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FellGravshipReturnsASpacecraftThenStations(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Grizzly Bears", "Lightning Bolt", "Forest");
        var alice = game.Alice;
        var old = game.Place(alice, "Rescue Skiff", ZoneType.Graveyard);
        game.Script(alice).QueueFromPile(options =>
        {
            Assert.Equal(2, options.Count);
            Assert.Contains(old, options);
            Assert.Contains(options, card => card.Name == "Grizzly Bears");
            return old;
        });

        var ship = (Permanent)await game.EnterAsync(alice, "Fell Gravship");
        await game.ResolveAsync();
        Assert.Same(old, Assert.Single(alice.Zones.Hand.CardsView));
        Assert.Empty(alice.Zones.Library.CardsView);
        var pilot = (Permanent)game.Place(alice, "Hill Giant");
        ship.Counters.Add(CounterType.Charge, 5);
        Assert.False(ship.IsEffectivelyCreature());
        Assert.True(await game.ActivateAsync(alice, Assert.Single(ship.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(pilot.IsTapped);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.Equal((3, 2), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.True(ship.HasEffectiveKeyword("Lifelink"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task InspirationCannotReturnItselfOnFlashback(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Opt", "Forest", "Memnite");
        var alice = game.Alice;
        var spell = game.Place(alice, "Inspiration from Beyond", ZoneType.Graveyard);
        game.Script(alice).QueueFromPile(options =>
        {
            Assert.Equal(ZoneType.Stack, spell.Zone);
            return Assert.Single(options);
        });
        game.AddMana(alice, "5UU");
        Assert.True(await game.ActAsync(alice, new PriorityAction.CastSpell(spell, [],
            AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("{5}{U}{U}")))));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal("Opt", Assert.Single(alice.Zones.Hand.CardsView).Name);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task GrappleCanDeclineAnOldLandAndANewCreature(int seats, bool take)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Grizzly Bears", "Lightning Bolt");
        var alice = game.Alice;
        var land = game.Place(alice, "Forest", ZoneType.Graveyard);
        var creature = alice.Zones.Library.CardsView[0];
        var asked = false;
        game.Script(alice).QueueFromPile(options =>
        {
            asked = true;
            Assert.Equal(2, options.Count);
            Assert.Contains(land, options);
            Assert.Contains(creature, options);
            return take ? land : null;
        });
        await CastFixture(game, "Grapple with the Past", "1G");
        await game.ResolveAsync();
        Assert.True(asked);
        Assert.Equal(take ? ZoneType.Hand : ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Empty(alice.Zones.Library.CardsView);
        Assert.False(alice.HasLost);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task NaturalistTakesANonbasicOrMakesTreasureFromAnEmptyLibrary(int seats, bool land)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = land ? WithDeck("Evolving Wilds", "Lightning Bolt", "Forest", "Plains") : WithDeck();
        var alice = game.Alice;
        if (land) game.Script(alice).QueueFromRevealed((shown, eligible) =>
        {
            Assert.Equal(3, shown.Count);
            Assert.Equal(2, eligible.Count);
            return eligible.Single(card => card.Name == "Evolving Wilds");
        });
        await game.EnterAsync(alice, "Patient Naturalist");
        await game.ResolveAsync();
        if (land)
        {
            Assert.Equal("Evolving Wilds", Assert.Single(alice.Zones.Hand.CardsView).Name);
            Assert.Equal("Plains", Assert.Single(alice.Zones.Library.CardsView).Name);
        }
        Assert.Equal(land ? 0 : 1, alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token"));
        Assert.False(alice.HasLost);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FallajiExcludesArtifactCreaturesAndCreatureLands(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Memnite", "Dryad Arbor", "Opt");
        game.Script(game.Alice).QueueFromRevealed((_, eligible) => Assert.Single(eligible));
        await game.EnterAsync(game.Alice, "Fallaji Archaeologist");
        await game.ResolveAsync();
        Assert.Equal("Opt", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChaplainUsesTheFrontFaceAndZeroForXInTheGraveyard(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Delver of Secrets", "Stonecoil Serpent", "Fire // Ice");
        game.Script(game.Alice).QueueFromRevealed((shown, eligible) =>
        {
            Assert.Equal(4, CurrentCharacteristics.ManaValue(shown[2]));
            Assert.Equal(0, CurrentCharacteristics.ManaValue(shown[1]));
            Assert.Equal(1, CurrentCharacteristics.ManaValue(shown[0]));
            Assert.Equal(shown.Take(2), eligible);
            return eligible[1];
        });
        var chaplain = (Permanent)await game.EnterAsync(game.Alice, "Airlift Chaplain");
        await game.ResolveAsync();
        Assert.True(chaplain.HasEffectiveKeyword("Flying"));
        Assert.Equal("Stonecoil Serpent", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SuddenReclamationCanUseArborAsTheCreature(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Dryad Arbor", "Forest");
        var alice = game.Alice;
        game.Script(alice).QueueFromPile(options => Assert.Single(options));
        game.Script(alice).QueueFromPile(options => Assert.Single(options));
        await CastFixture(game, "Sudden Reclamation", "3G");
        await game.ResolveAsync();
        Assert.Equal(2, alice.Zones.Hand.Count);
        Assert.Empty(alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DogmeatCanReturnAnOldAuraAndMakesJunkForEachQualifyingAttacker(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = WithDeck("Bonesplitter", "Forest", "Opt", "Memnite", "Forest", "Plains");
        var alice = game.Alice;
        var aura = game.Place(alice, "Rancor", ZoneType.Graveyard);
        var equipment = alice.Zones.Library.CardsView[0];
        game.Script(alice).QueueFromPile(options =>
        {
            Assert.Equal(2, options.Count);
            Assert.Contains(aura, options);
            Assert.Contains(equipment, options);
            return aura;
        });
        await game.EnterAsync(alice, "Dogmeat, Ever Loyal");
        await game.ResolveAsync();
        Assert.Same(aura, Assert.Single(alice.Zones.Hand.CardsView));
        Assert.Equal("Plains", Assert.Single(alice.Zones.Library.CardsView).Name);

        var enchanted = (Permanent)game.Place(alice, "Grizzly Bears");
        var equipped = (Permanent)game.Place(alice, "Hill Giant");
        var plain = (Permanent)game.Place(alice, "Memnite");
        ((Permanent)game.Place(alice, "Rancor")).AttachAura(enchanted);
        ((Permanent)game.Place(alice, "Bonesplitter")).AttachTo(equipped);
        foreach (var attacker in new[] { enchanted, equipped, plain }) attacker.ClearSummoningSickness();
        game.SetTurn(alice, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, alice, (enchanted, game.Bob), (equipped, game.Bob), (plain, game.Bob));
        await DefendingPlayerDamageInAGameTests.Announce(game, alice);
        await game.ResolveAsync();
        Assert.Equal(2, alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(Majik.Core.Cards.Types.CardSubtype.Junk)));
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
