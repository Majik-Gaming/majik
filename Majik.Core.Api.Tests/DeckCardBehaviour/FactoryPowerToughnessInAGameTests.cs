using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.LayerMatrix;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class FactoryPowerToughnessInAGameTests
{
    [Fact]
    [Validates("Court Homunculus", 1)]
    public Task HomunculusCountsOnlyOtherArtifacts() =>
        CastAndChangeControl("Court Homunculus", (1, 1), (2, 2), ["Ornithopter"]);

    [Fact]
    [Validates("Elvish Reclaimer", 1)]
    public Task ReclaimerCountsLandsInItsControllersGraveyard() =>
        CastAndChangeControl("Elvish Reclaimer", (1, 2), (3, 4),
            graveyard: ["Forest", "Mountain", "Island"]);

    [Fact]
    [Validates("Flinthoof Boar", 1)]
    public Task BoarChecksForAMountain() =>
        CastAndChangeControl("Flinthoof Boar", (2, 2), (3, 3), ["Mountain"]);

    [Fact]
    [Validates("Ghitu Lavarunner", 1)]
    public Task LavarunnerCountsInstantsAndSorceriesAndGainsHaste() =>
        CastAndChangeControl("Ghitu Lavarunner", (1, 2), (2, 2),
            graveyard: ["Lightning Bolt", "Divination"], conditionalKeyword: "Haste");

    [Fact]
    [Validates("Goblin Tomb Raider", 1)]
    public Task RaiderChecksForAnArtifactAndGainsHaste() =>
        CastAndChangeControl("Goblin Tomb Raider", (1, 2), (2, 2), ["Ornithopter"],
            conditionalKeyword: "Haste");

    [Fact]
    [Validates("Grim Flayer", 3)]
    public Task FlayerCountsDistinctGraveyardTypes() =>
        CastAndChangeControl("Grim Flayer", (2, 2), (4, 4), graveyard: Delirium);

    [Fact]
    [Validates("Magmatic Channeler", 1)]
    public Task ChannelerCountsInstantsAndSorceries() =>
        CastAndChangeControl("Magmatic Channeler", (1, 3), (4, 4),
            graveyard: ["Lightning Bolt", "Opt", "Divination", "Lava Spike"]);

    [Fact]
    [Validates("Mind Drill Assailant", 1)]
    public Task AssailantChecksGraveyardSize() =>
        CastAndChangeControl("Mind Drill Assailant", (2, 5), (5, 5),
            graveyard: ["Forest", "Island", "Swamp", "Mountain", "Plains", "Opt", "Lightning Bolt"]);

    [Fact]
    [Validates("Serra Ascendant", 2)]
    public Task AscendantChecksLifeTotalAndGainsFlying() =>
        CastAndChangeControl("Serra Ascendant", (1, 1), (6, 6), conditionalKeyword: "Flying", lifeGain: 10);

    [Fact]
    [Validates("Spineseeker Centipede", 2)]
    public Task CentipedeCountsDistinctGraveyardTypesAndGainsVigilance() =>
        CastAndChangeControl("Spineseeker Centipede", (2, 1), (3, 3), graveyard: Delirium,
            conditionalKeyword: "Vigilance");

    [Fact]
    [Validates("Wildfire Wickerfolk", 1)]
    [Validates("Wildfire Wickerfolk", 2)]
    public Task WickerfolkKeepsHasteAndGainsTrampleWithDelirium() =>
        CastAndChangeControl("Wildfire Wickerfolk", (3, 2), (4, 3), graveyard: Delirium,
            conditionalKeyword: "Trample", printedKeyword: "Haste");

    private static string[] Delirium => ["Ornithopter", "Forest", "Lightning Bolt"];

    // CR 109.5, 113.6, 613.1f and 613.4c.
    private static async Task CastAndChangeControl(string name, (int, int) printed, (int, int) boosted,
        string[]? battlefield = null, string[]? graveyard = null, string? conditionalKeyword = null,
        string? printedKeyword = null, int lifeGain = 0)
    {
        var t = LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Forest", "Island", "Swamp", "Copperline Gorge", "Plains"]),
            new Seat(Battlefield: battlefield, Graveyard: graveyard), new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Hand, name);
        if (lifeGain > 0) t.Bob.GainLife(lifeGain);
        await t.RunAsync(t.InMain(() =>
        {
            AssertSize(source, printed);
            return LiveTable.Cast(source);
        }, () =>
        {
            source.Zone.Should().Be(ZoneType.Battlefield);
            AssertCharacteristics(printed, false);
            var effects = t.Facade.Game.Services.Effects;
            var control = ControlEffects.Gain(source, t.Bob);
            effects.Register(control);
            source.Controller.Should().BeSameAs(t.Bob);
            AssertCharacteristics(boosted, true);
            effects.Unregister(control);
            source.Controller.Should().BeSameAs(t.Alice);
            AssertCharacteristics(printed, false);
            return null;
        }), maxTurns: 1);
        t.Problems.Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Battlefield);

        void AssertCharacteristics((int, int) size, bool conditionMet)
        {
            AssertSize(source, size);
            if (conditionalKeyword is not null)
                source.HasEffectiveKeyword(conditionalKeyword).Should().Be(conditionMet);
            if (printedKeyword is not null)
                source.HasEffectiveKeyword(printedKeyword).Should().BeTrue();
        }
    }

    [Fact]
    [Validates("Outcaster Greenblade", 2)]
    public async Task GreenbladeCountsCurrentControllersDesertsInLayer7c()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Outcaster Greenblade"],
            Battlefield: ["Forest", "Wastes", "Wastes", "Desert", "Hashep Oasis"]), new Seat(), new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Hand, "Outcaster Greenblade");
        var desert = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Desert");

        await t.RunAsync(t.InMain(() =>
        {
            AssertSize(source, (1, 2));
            return LiveTable.Cast(source);
        }, () =>
        {
            var services = t.Facade.Game.Services;
            AssertSize(source, (3, 4));
            var set = PtEffects.BecomesPt(source, 4, 5);
            services.Effects.Register(set);
            AssertSize(source, (6, 7));
            services.Effects.Unregister(set);
            var mountain = TypeEffects.SetLandTypes(desert, Selector.Source, [CardSubtype.Mountain]);
            services.Effects.Register(mountain);
            AssertSize(source, (2, 3));
            services.Effects.Unregister(mountain);
            AssertSize(source, (3, 4));
            services.Zones.MoveCard(desert, ZoneType.Battlefield, ZoneType.Graveyard);
            AssertSize(source, (2, 3));
            services.Effects.Register(ControlEffects.Gain(source, t.Carol));
            AssertSize(source, (1, 2));
            return null;
        }), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        source.Controller.Should().BeSameAs(t.Carol);
    }

    [Fact]
    [Validates("Outcaster Greenblade", 1)]
    [Validates("Spineseeker Centipede", 1)]
    public async Task EnteringSearchRevealsBeforePuttingTheCardInHandAndShufflesOnce()
    {
        await EnteringSearch("Outcaster Greenblade", "Desert", "Forest");
        await EnteringSearch("Outcaster Greenblade", "Forest", "Desert");
        await EnteringSearch("Spineseeker Centipede", "Forest", "Desert");
    }

    private static async Task EnteringSearch(string name, string found, string other)
    {
        using var game = new TestGame(alice: new(Deck: [other, "Lightning Bolt", found]), carol: new());
        var source = game.Place(game.Alice, name, ZoneType.Hand);
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        var pick = library.Single(card => card.Name == found);
        game.Script(game.Alice).QueueLibraryPick(candidates =>
        {
            candidates.Select(c => c.Name).Should().BeEquivalentTo(
                name == "Outcaster Greenblade" ? new[] { found, other } : [found]);
            return pick;
        });
        var trace = new List<string>();
        ZoneType? atReveal = null;
        IReadOnlyList<Majik.Core.Players.Player>? viewers = null;
        var bus = game.Services.EventBus;
        bus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.Card.InstanceId != pick.InstanceId) return;
            atReveal = e.Card.Zone;
            viewers = e.Viewers;
            trace.Add("reveal");
        });
        bus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card.InstanceId == pick.InstanceId && e.ToZone == ZoneType.Hand) trace.Add("move");
        });
        bus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (e.Player == game.Alice) trace.Add("shuffle");
        });
        game.AddMana(game.Alice, "2G");

        (await game.CastAsync(game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();

        pick.Zone.Should().Be(ZoneType.Hand);
        atReveal.Should().Be(ZoneType.Library);
        viewers.Should().BeNull("the reveal is public");
        trace.Should().Equal("reveal", "move", "shuffle");
    }

    [Fact]
    public async Task GreenbladeSearchSurvivesTheSourceLeaving()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Outcaster Greenblade"],
            Battlefield: ["Forest", "Wastes", "Wastes"], Library: ["Desert"]), new Seat(), new Seat());
        var source = t.In(t.Alice, ZoneType.Hand, "Outcaster Greenblade");
        var picked = t.In(t.Alice, ZoneType.Library, "Desert");
        t.PreferTargets.Add(picked.InstanceId);
        t.Observe = prompt =>
        {
            if (source.Zone == ZoneType.Battlefield && t.StackCount == 1
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                t.Facade.Game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
        };

        await t.RunAsync(t.InMain(() => LiveTable.Cast(source)), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Exile);
        picked.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task GreenbladeCopyKeepsTheAbilityAfterTheOriginalLeavesAndReturns()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Cackling Counterpart"],
            Battlefield: ["Outcaster Greenblade", "Desert", "Island", "Island", "Island"]), new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Outcaster Greenblade");
        var spell = t.In(t.Alice, ZoneType.Hand, "Cackling Counterpart");
        t.PreferTargets.Add(source.InstanceId);
        await t.RunAsync(t.InMain(() => LiveTable.Cast(spell), () =>
        {
            var copy = t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Single(card => card.IsToken && card.Name == source.Name);
            var zones = t.Facade.Game.Services.Zones;
            zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
            AssertSize(source, (1, 2));
            AssertSize(copy, (2, 3));
            zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, t.Alice);
            AssertSize(source, (2, 3));
            AssertSize(copy, (2, 3));
            return null;
        }), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        source.ZoneChangeCount.Should().BeGreaterThan(1);
    }

    [Theory]
    [InlineData("Outcaster Greenblade", "Desert", 2, 3, null)]
    [InlineData("Goblin Tomb Raider", "Ornithopter", 2, 2, "Haste")]
    public void ForkUsesItsOwnBattlefieldForTheModifierAndKeyword(
        string name, string enablingCard, int power, int toughness, string? keyword)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var enabler = game.Place(game.Alice, enablingCard);
        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkSource = (Permanent)fork.CardMap[source.InstanceId];
        using (forkGame.EnterScope())
        {
            AssertSize(forkSource, (power, toughness));
            if (keyword is not null) forkSource.HasEffectiveKeyword(keyword).Should().BeTrue();
            forkGame.Services.Zones.MoveCard(fork.CardMap[enabler.InstanceId], ZoneType.Battlefield, ZoneType.Exile);
            AssertSize(forkSource, (1, 2));
            if (keyword is not null) forkSource.HasEffectiveKeyword(keyword).Should().BeFalse();
            forkGame.Services.Zones.MoveCard(forkSource, ZoneType.Battlefield, ZoneType.Exile);
            forkGame.Services.Zones.MoveCard(forkSource, ZoneType.Exile, ZoneType.Battlefield, fork.Players[0]);
            AssertSize(forkSource, (1, 2));
            if (keyword is not null) forkSource.HasEffectiveKeyword(keyword).Should().BeFalse();
        }
        AssertSize(source, (power, toughness));
        if (keyword is not null) source.HasEffectiveKeyword(keyword).Should().BeTrue();
    }

    [Fact]
    [Validates("Elvish Reclaimer", 2)]
    public async Task ReclaimerSacrificesALandAndFetchesAnotherTapped()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Elvish Reclaimer", "Forest", "Wastes", "Wastes"], Library: ["City of Brass"]),
            new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Elvish Reclaimer");
        var sacrificed = t.In(t.Alice, ZoneType.Battlefield, "Forest");
        var fetched = (Permanent)t.In(t.Alice, ZoneType.Library, "City of Brass");
        t.PreferTargets.AddRange([sacrificed.InstanceId, fetched.InstanceId]);
        var shuffles = new List<LibraryShuffledEvent>();
        t.Facade.EventBus.Subscribe<LibraryShuffledEvent>(shuffles.Add);

        await t.RunAsync(t.InMain(() => Activate(source)), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        sacrificed.Zone.Should().Be(ZoneType.Graveyard);
        source.IsTapped.Should().BeTrue();
        fetched.Zone.Should().Be(ZoneType.Battlefield);
        fetched.IsTapped.Should().BeTrue();
        shuffles.Should().ContainSingle(e => e.Player == t.Alice && e.Reason == "elvish-reclaimer");
        t.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [Validates("Flinthoof Boar", 2)]
    public async Task BoarCanAttackTheTurnItEntersAfterPayingForHaste()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Flinthoof Boar"],
            Battlefield: ["Forest", "Forest", "Mountain"]), new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Hand, "Flinthoof Boar");
        t.Attack.Add(source.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(source), () =>
        {
            source.HasEffectiveKeyword("Haste").Should().BeFalse();
            return Activate(source);
        }), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        t.Bob.LifeTotal.Should().Be(17);
        source.HasEffectiveKeyword("Haste").Should().BeFalse("the grant expires in cleanup");
    }

    [Fact]
    public async Task BoarReturningBeforeItsActivationResolvesDoesNotGainHaste()
    {
        using var game = new TestGame();
        var boar = (Permanent)game.Place(game.Alice, "Flinthoof Boar");
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, boar.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        game.Services.Zones.MoveCard(boar, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(boar, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        await game.ResolveAsync();

        boar.Zone.Should().Be(ZoneType.Battlefield);
        boar.HasEffectiveKeyword("Haste").Should().BeFalse("CR 400.7 makes the returning Boar a new object");
    }

    [Fact]
    [Validates("Grim Flayer", 1)]
    [Validates("Grim Flayer", 2)]
    public async Task FlayerTramplesOverABlockerAndSurveilsOnlyAfterHittingThePlayer()
    {
        await Attack("Grizzly Bears", 2);
        await Attack("Wall of Omens", 0);

        static async Task Attack(string blockerName, int playerDamage)
        {
            var t = LiveTable.Create(new Seat(Battlefield: ["Grim Flayer"], Graveyard: Delirium,
                Library: ["Opt", "Mountain", "Plains"]), new Seat(Battlefield: [blockerName]));
            var source = t.In(t.Alice, ZoneType.Battlefield, "Grim Flayer");
            var blocker = t.In(t.Bob, ZoneType.Battlefield, blockerName);
            var top = new[] { "Opt", "Mountain", "Plains" }
                .Select(name => t.In(t.Alice, ZoneType.Library, name)).ToArray();
            t.Attack.Add(source.InstanceId);
            t.Blocks.Add((blocker.InstanceId, source.InstanceId));
            t.SurveilToGraveyard = true;
            if (playerDamage > 0)
                t.DivisionAnswer = p => p.DamageDivisionView is { Combat: true, SourceCardName: "Grim Flayer" }
                    ? new ChooseDamageDivisionCommand([new(blocker.InstanceId, 2), new(t.Bob.Id, playerDamage)])
                    : null;

            await t.RunAsync(t.InMain(() =>
            {
                foreach (var card in top.Reverse()) BoardMoves.PutOnTopOfLibrary(t, t.Alice, card.Name);
                return null;
            }), maxTurns: 1);

            t.Problems.Should().BeEmpty();
            t.Bob.LifeTotal.Should().Be(20 - playerDamage);
            top.Should().OnlyContain(c => c.Zone == (playerDamage == 0 ? ZoneType.Library : ZoneType.Graveyard));
        }
    }

    [Fact]
    [Validates("Magmatic Channeler", 2)]
    public async Task ChannelerDiscardsAndExilesTwoCardsThenLetsYouPlayTheChosenLand()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Magmatic Channeler"],
            Library: ["Island", "Opt"]), new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Magmatic Channeler");
        var discard = t.In(t.Alice, ZoneType.Hand, "Grizzly Bears");
        var chosen = t.In(t.Alice, ZoneType.Library, "Island");
        var other = (Card)t.In(t.Alice, ZoneType.Library, "Opt");
        t.PreferTargets.Add(discard.InstanceId);
        t.RevealAnswer = p => p.RevealView?.EligibleInstanceIds.Contains(chosen.InstanceId) == true
            ? new ChooseFromRevealedCommand(chosen.InstanceId) : null;
        var checkedExile = false;
        await t.RunAsync(t.InMain(() =>
        {
            BoardMoves.PutOnTopOfLibrary(t, t.Alice, other.Name);
            BoardMoves.PutOnTopOfLibrary(t, t.Alice, chosen.Name);
            return Activate(source);
        }, () =>
        {
            chosen.Zone.Should().Be(ZoneType.Exile);
            other.Zone.Should().Be(ZoneType.Exile);
            other.RuntimeExileCastAllowedCaster.Should().BeNull();
            checkedExile = true;
            return new PlayLandCommand(chosen.InstanceId);
        }), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        checkedExile.Should().BeTrue();
        discard.Zone.Should().Be(ZoneType.Graveyard);
        source.IsTapped.Should().BeTrue();
        chosen.Zone.Should().Be(ZoneType.Battlefield);
        other.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    [Validates("Mind Drill Assailant", 2)]
    public async Task AssailantPaysForSurveilAndReachesThreshold()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Mind Drill Assailant", "Swamp", "Wastes", "Wastes"],
            Graveyard: ["Forest", "Island", "Swamp", "Mountain", "Plains", "Opt"], Library: ["Lightning Bolt"]),
            new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Mind Drill Assailant");
        var top = t.In(t.Alice, ZoneType.Library, "Lightning Bolt");
        t.SurveilToGraveyard = true;
        await t.RunAsync(t.InMain(() =>
        {
            AssertSize(source, (2, 5));
            BoardMoves.PutOnTopOfLibrary(t, t.Alice, top.Name);
            return Activate(source);
        }), maxTurns: 1);
        t.Problems.Should().BeEmpty();
        top.Zone.Should().Be(ZoneType.Graveyard);
        AssertSize(source, (5, 5));
    }

    [Fact]
    [Validates("Serra Ascendant", 1)]
    public async Task AscendantGainsLifeFromCombatBelowTheFlyingThreshold()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Serra Ascendant"]), new Seat());
        var source = t.In(t.Alice, ZoneType.Battlefield, "Serra Ascendant");
        t.Attack.Add(source.InstanceId);
        await t.RunAsync(_ => null, maxTurns: 1);
        t.Problems.Should().BeEmpty();
        t.Alice.LifeTotal.Should().Be(21);
        t.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task GreenbladeCastsInAPlayersGame()
    {
        using var game = new TestGame(alice: new(Deck: ["Desert"]), carol: new(), playersGame: true);
        var card = game.Place(game.Alice, "Outcaster Greenblade", ZoneType.Hand);
        var found = game.Alice.Zones.Library.GetCards().Single();
        game.AddMana(game.Alice, "2G");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        found.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public void CopiedRaiderHasHasteOnlyWhileItsOwnControllerHasAnArtifact()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Goblin Tomb Raider");
        var copy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Ornithopter");
        var artifact = game.Place(game.Carol, "Mishra's Bauble");
        var effects = game.Services.Effects;
        CopyEffects.RegisterCopy(effects, copy, source);

        AssertSize(copy, (1, 2));
        copy.HasEffectiveKeyword("Haste").Should().BeFalse();
        effects.Register(ControlEffects.Gain(copy, game.Carol));
        game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
        AssertSize(copy, (2, 2));
        copy.HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Services.Zones.MoveCard(artifact, ZoneType.Battlefield, ZoneType.Exile);
        AssertSize(copy, (1, 2));
        copy.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void LeavingTheBattlefieldRetiresEachConditionalGrant(int copies)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Ornithopter");
        var effects = game.Services.Effects;
        var handlers = ((EventBus)game.Services.EventBus).HandlerCount;
        var count = effects.EffectCount;
        var cards = Enumerable.Range(0, copies).Select(_ => game.Enter(game.Alice, "Goblin Tomb Raider")).ToArray();
        effects.EffectCount.Should().Be(count + copies);
        ((EventBus)game.Services.EventBus).HandlerCount.Should().Be(handlers);

        foreach (var card in cards)
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);

        effects.EffectCount.Should().Be(count);
        ((EventBus)game.Services.EventBus).HandlerCount.Should().Be(handlers);
    }

    [Fact]
    public async Task BrawlerAppliesDomainBeforeTheBaseSetAndThePump()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Nishoba Brawler", "Mutagenic Growth"],
            Battlefield: ["Forest", "Mountain", "Forest"]), new Seat());
        var brawler = (Permanent)t.In(t.Alice, ZoneType.Hand, "Nishoba Brawler");
        var growth = t.In(t.Alice, ZoneType.Hand, "Mutagenic Growth");
        t.PreferTargets.Add(brawler.InstanceId);

        var checkedPump = false;
        await t.RunAsync(t.InMain(() => LiveTable.Cast(brawler), () =>
        {
            AssertSize(brawler, (2, 3));
            t.Facade.Game.Services.Effects.Register(PtEffects.BecomesPt(brawler, 5, 6));
            AssertSize(brawler, (5, 6));
            return LiveTable.Cast(growth);
        }, () =>
        {
            AssertSize(brawler, (7, 8));
            checkedPump = true;
            return null;
        }), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        checkedPump.Should().BeTrue();
    }

    [Fact]
    public async Task RiderCastForItsAlternativeCostGrowsAfterALandPlay()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Allosaurus Rider", "Giant Growth", "Llanowar Elves", "Forest"]),
            new Seat());
        var rider = (Permanent)t.In(t.Alice, ZoneType.Hand, "Allosaurus Rider");
        var land = t.In(t.Alice, ZoneType.Hand, "Forest");
        var played = false;
        await t.RunAsync(prompt =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount != 0) return null;
            if (rider.Zone == ZoneType.Hand)
            {
                var option = prompt.LegalActions?.CastOptions?.SingleOrDefault(o =>
                    o.CardInstanceId == rider.InstanceId && o.Kind == "Alternative");
                return option is null ? null : new CastSpellCommand(rider.InstanceId, [], null, null, option.Id);
            }
            if (rider.Zone != ZoneType.Battlefield || played) return null;
            AssertSize(rider, (1, 1));
            played = true;
            return new PlayLandCommand(land.InstanceId);
        }, maxTurns: 1);
        t.Problems.Should().BeEmpty();
        land.Zone.Should().Be(ZoneType.Battlefield);
        AssertSize(rider, (2, 2));
    }

    [Fact]
    public async Task KavuHasDomainSizeWhileItsAttackModeStillBlocksCasting()
    {
        using var game = new TestGame();
        foreach (var land in new[] { "Forest", "Mountain", "Plains" }) game.Place(game.Alice, land);
        var kavu = (Permanent)game.Place(game.Alice, "Territorial Kavu", ZoneType.Hand);
        game.AddMana(game.Alice, "RG");

        (await game.CastAsync(game.Alice, kavu)).Should().BeFalse();
        CardImplementation.RefusalOf(kavu.Name)!.Reason.Should().Contain("#4353");
        game.Services.Zones.MoveCard(kavu, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        AssertSize(kavu, (3, 3));
    }

    private static ActivateAbilityCommand Activate(Permanent source) =>
        new(source.InstanceId, source.Abilities.OfType<ActivatedAbility>().Single().Id);

    private static void AssertSize(Permanent card, (int Power, int Toughness) size)
    {
        card.GetEffectivePower().Should().Be(size.Power);
        card.GetEffectiveToughness().Should().Be(size.Toughness);
    }
}
