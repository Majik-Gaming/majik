using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using ManaCost = Majik.Core.ValueObjects.ManaCost;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[WholeCards.OwnCardRows("Copied and changed types in battlefield costs, choices, targeting, entry conditions and destruction.")]
public sealed class BattlefieldCurrentTypesInAGameTests
{
    [Theory]
    [SecondEffectCase(SecondEffect.CopyOfManaOperand)]
    [InlineData(SecondEffectAuditTests.Plant, SecondEffectAuditTests.Mine, SecondEffectAuditTests.Tower, 2)]
    [InlineData("Urza's Mine", "Urza's Power Plant", "Urza's Tower", 2)]
    [InlineData("Urza's Tower", "Urza's Mine", "Urza's Power Plant", 3)]
    public Task TronCountsACopyOfTheMissingLand(string source, string copied, string other, int expected) =>
        SecondEffectAuditTests.PlayTron(SecondEffect.CopyOfManaOperand, source, copied, other, expected);

    [Theory]
    [SecondEffectCase(SecondEffect.NewSubtypeOfManaOperand)]
    [InlineData(SecondEffectAuditTests.Plant, SecondEffectAuditTests.Mine, SecondEffectAuditTests.Tower)]
    [InlineData("Urza's Mine", "Urza's Power Plant", "Urza's Tower")]
    [InlineData("Urza's Tower", "Urza's Mine", "Urza's Power Plant")]
    public Task TronDoesNotCountALandMadeIntoAnIsland(string source, string changed, string other) =>
        SecondEffectAuditTests.PlayTron(SecondEffect.NewSubtypeOfManaOperand, source, changed, other, 1);

    [Theory]
    [InlineData("Arena of Glory", "Mountain", 0)]
    [InlineData("Gingerbread Cabin", "Forest", 2)]
    public async Task ConditionalLandEntryCountsACopiedLand(string source, string basic, int others)
    {
        using var game = new TestGame();
        for (var i = 0; i < others; i++) game.Place(game.Alice, basic);
        var model = game.Place(game.Bob, basic);
        await CopyLand(game, model);
        var land = await game.EnterAsync(game.Alice, source);
        ((Permanent)land).IsTapped.Should().BeFalse("the copy has the required subtype (CR 707.2)");
    }

    [Theory]
    [InlineData("Arena of Glory", "Mountain", 0)]
    [InlineData("Gingerbread Cabin", "Forest", 2)]
    public async Task ConditionalLandEntryDoesNotCountALandMadeIntoAnIsland(string source, string basic, int others)
    {
        using var game = new TestGame();
        for (var i = 0; i < others; i++) game.Place(game.Alice, basic);
        var changed = game.Place(game.Alice, basic);
        await MakeIsland(game, changed);
        game.SetTurn(game.Alice, turn: 2);
        var land = game.Place(game.Alice, source, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        ((Permanent)land).IsTapped.Should().BeTrue("the last required subtype was replaced (CR 305.7)");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TempleChecksTheDragonsCurrentlyControlled(bool copy)
    {
        using var game = new TestGame();
        var dragon = game.Place(copy ? game.Bob : game.Alice, "Shivan Dragon");
        if (copy)
        {
            var clone = game.Place(game.Alice, "Clone", ZoneType.Hand);
            game.Script(game.Alice).QueueFromPile(dragon);
            game.AddMana(game.Alice, "3U");
            (await game.CastAsync(game.Alice, clone)).Should().BeTrue();
            await game.ResolveAsync();
            CurrentCharacteristics.HasSubtype(clone, CardSubtype.Dragon).Should().BeTrue();
        }
        else
        {
            await CastAndResolve(game, game.Bob, "Nameless Inversion", "1B", dragon);
            dragon.Zone.Should().Be(ZoneType.Battlefield);
            CurrentCharacteristics.HasSubtype(dragon, CardSubtype.Dragon).Should().BeFalse();
        }

        var temple = game.Place(game.Alice, "Temple of the Dragon Queen", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(temple))).Should().BeTrue();
        ((Permanent)temple).IsTapped.Should().Be(!copy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GristCanDestroyACurrentCreature(bool copy)
    {
        using var game = new TestGame();
        var grist = game.Place(game.Alice, "Grist, the Hunger Tide");
        var sacrifice = game.Place(game.Alice, "Memnite");
        var target = await MakeCreature(game, game.Bob, copy);

        game.SetTurn(game.Alice, turn: 2);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromBattlefield(sacrifice);
        game.Script(game.Alice).QueueTargets([target]);
        var minusTwo = grist.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -2);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(minusTwo, []))).Should().BeTrue();
        await game.ResolveAsync();

        sacrifice.Zone.Should().Be(ZoneType.Graveyard);
        target.Zone.Should().Be(ZoneType.Graveyard, "Grist can target a creature after the copy and type layers (CR 613.1a, 613.1d)");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SkirkProspectorCanSacrificeACurrentGoblin(bool copy)
    {
        using var game = new TestGame();
        var prospector = game.Place(game.Alice, "Skirk Prospector");
        var goblin = await MakeCreature(game, game.Alice, copy, "Raging Goblin");
        CurrentCharacteristics.HasSubtype(goblin, CardSubtype.Goblin).Should().BeTrue();
        game.Script(game.Alice).QueueChoice(candidates => [candidates.Single(c => ReferenceEquals(c, goblin))]);

        await ActivateMana(game, prospector);

        goblin.Zone.Should().Be(ZoneType.Graveyard);
        prospector.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Red.Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BakeIntoAPieDestroysACurrentCreature(bool copy)
    {
        using var game = new TestGame();
        var target = await MakeCreature(game, game.Bob, copy);
        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Bake into a Pie", "2BB", target);
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("All That Glitters", "1W")]
    [InlineData("Cartouche of Solidarity", "W")]
    [InlineData("Crippling Blight", "B")]
    [InlineData("Curiosity", "U")]
    [InlineData("Ethereal Armor", "W")]
    [InlineData("Pacifism", "1W")]
    [InlineData("Rancor", "G")]
    [InlineData("Sheltered by Ghosts", "1W")]
    [InlineData("Spirit Mantle", "1W")]
    public async Task CreatureAurasCanEnchantACopyAndAnAnimatedLand(string name, string mana)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var target = await MakeCreature(game, game.Alice, copy);
            var aura = await CastAndResolve(game, game.Alice, name, mana, target);
            ((Permanent)aura).AttachedTo.Should().BeSameAs(target);
            aura.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    [Theory]
    [InlineData("Nature's Claim", "G")]
    [InlineData("Smash to Smithereens", "1R")]
    public async Task ArtifactRemovalDestroysACopyAndATypeChangedPermanent(string name, string mana)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var target = await MakeArtifact(game, game.Bob, copy);
            game.SetTurn(game.Alice);
            await CastAndResolve(game, game.Alice, name, mana, target);
            target.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData("Azorius Chancery")]
    [InlineData("Boros Garrison")]
    [InlineData("Dimir Aqueduct")]
    [InlineData("Golgari Rot Farm")]
    [InlineData("Gruul Turf")]
    [InlineData("Izzet Boilerworks")]
    [InlineData("Orzhov Basilica")]
    [InlineData("Rakdos Carnarium")]
    [InlineData("Selesnya Sanctuary")]
    [InlineData("Simic Growth Chamber")]
    public async Task BounceLandsCanReturnACopyAndATypeChangedLand(string name)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var target = await MakeLand(game, copy);
            game.Script(game.Alice).QueueFromBattlefield(target);
            var land = game.Place(game.Alice, name, ZoneType.Hand);
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
            await game.ResolveAsync();
            target.Zone.Should().Be(ZoneType.Hand);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BadgermoleCubCanEarthbendACurrentLand(bool copy)
    {
        using var game = new TestGame();
        var target = await MakeLand(game, copy);
        game.Script(game.Alice).QueueTargets([target]);
        await CastAndResolve(game, game.Alice, "Badgermole Cub", "1G");
        CurrentCharacteristics.IsCreatureOnBattlefield(target).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FieldOfTheDeadCountsACurrentLand(bool copy)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Field of the Dead", "Mountain", "Plains", "Swamp", "Forest" })
            game.Place(game.Alice, name);

        await MakeLand(game, copy);
        var land = game.Place(game.Alice, "Island", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Should().Contain(c => c.IsToken && CurrentCharacteristics.HasSubtype(c, CardSubtype.Zombie));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UtopiaSprawlRequiresACurrentForest(bool copy)
    {
        using var game = new TestGame();
        var forest = copy ? await CopyLand(game, game.Place(game.Bob, "Forest")) : game.Place(game.Alice, "Forest");
        var aura = await CastAndResolve(game, game.Alice, "Utopia Sprawl", "G", forest);
        ((Permanent)aura).AttachedTo.Should().BeSameAs(forest);
        aura.Zone.Should().Be(ZoneType.Battlefield);
        if (!copy)
        {
            await MakeIsland(game, forest);
            aura.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WastelandUsesTheCurrentTypeAndSupertype(bool copy)
    {
        using var game = new TestGame();
        var wasteland = game.Place(game.Alice, "Wasteland");
        var ability = wasteland.Abilities.OfType<ActivatedAbility>().Single();
        var tower = game.Place(game.Bob, "Urza's Tower");

        if (copy)
        {
            game.SetTurn(game.Bob);
            var mountain = game.Place(game.Bob, "Mountain");
            var vesuva = game.Place(game.Bob, "Vesuva", ZoneType.Hand);
            game.Script(game.Bob).QueueFromPile(mountain);
            game.Script(game.Bob).QueueYesNo(true);
            (await game.ActAsync(game.Bob, new PriorityAction.PlayLand(vesuva))).Should().BeTrue();
            CurrentCharacteristics.HasSupertype(vesuva, CardSupertype.Basic).Should().BeTrue();
            game.SetTurn(game.Alice);
            var targets = TargetEvaluator.Candidates(ability.TargetRequests.Single().Spec,
                game.Context(), new TargetChooser(game.Alice, wasteland));
            targets.Should().NotContain(vesuva, "the copy is basic (CR 707.2)");
        }
        else
        {
            await MakeIsland(game, tower);
            game.SetTurn(game.Alice);
        }

        (await game.ActivateAsync(game.Alice, ability, tower)).Should().BeTrue();
        await game.ResolveAsync();
        tower.Zone.Should().Be(ZoneType.Graveyard, "a basic land type does not confer the basic supertype (CR 305.7)");
    }

    [Theory]
    [InlineData("Brotherhood's End", "1RR", 1)]
    [InlineData("Pick Your Poison", "G", 0)]
    [InlineData("Heritage Reclamation", "1G", 0)]
    public async Task ArtifactModesReadCurrentArtifacts(string name, string mana, int mode)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var target = await MakeArtifact(game, game.Bob, copy);
            game.SetTurn(game.Alice);
            game.Script(game.Alice).QueueMode(mode);
            game.Script(game.Alice).QueueModes(mode);
            game.Script(game.Bob).QueueFromBattlefield(target);
            game.Script(game.Bob).QueueChoice(_ => [target]);
            var targets = name == "Heritage Reclamation" ? new object[] { target } : [];
            await CastAndResolve(game, game.Alice, name, mana, targets);
            target.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TezzeretsTouchCanEnchantACurrentArtifact(bool copy)
    {
        using var game = new TestGame();
        var target = await MakeArtifact(game, game.Alice, copy);
        var aura = await CastAndResolve(game, game.Alice, "Tezzeret's Touch", "1UB", target);
        ((Permanent)aura).AttachedTo.Should().BeSameAs(target);
    }

    [Theory]
    [InlineData("Giver of Runes")]
    [InlineData("Mother of Runes")]
    public async Task ProtectionAbilityCanTargetACurrentCreature(string name)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var giver = game.Place(game.Alice, name);
            var target = await MakeCreature(game, game.Alice, copy);
            game.Script(game.Alice).QueueChoiceIndex(0);
            (await game.ActivateAsync(game.Alice, giver.Abilities.OfType<IActivatedAbility>().Single(), target)).Should().BeTrue();
            await game.ResolveAsync();

            Majik.Core.Rules.Protection.HasProtectionFromColor(target, ManaColor.White).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InnkeepersTalentCanPutACounterOnACurrentCreature(bool copy)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Innkeeper's Talent");
        var target = await MakeCreature(game, game.Alice, copy);
        game.Script(game.Alice).QueueTargets([target]);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        ((Permanent)target).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KarnCanAnimateACurrentNoncreatureArtifact(bool copy)
    {
        using var game = new TestGame();
        var target = await MakeArtifact(game, game.Bob, copy, noncreature: true);
        var karn = game.Place(game.Alice, "Karn, the Great Creator");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([target]);
        var plusOne = karn.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plusOne, []))).Should().BeTrue();
        await game.ResolveAsync();
        CurrentCharacteristics.IsCreatureOnBattlefield(target).Should().BeTrue();
    }

    [Fact]
    public async Task FieldOfTheDeadCountsOnlyOneLandForASharedCopiedName()
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Field of the Dead", "Mountain", "Plains", "Swamp", "Forest", "Island" })
            game.Place(game.Alice, name);

        await CopyLand(game, game.Place(game.Bob, "Mountain"));
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Should().NotContain(c => c.IsToken && CurrentCharacteristics.HasSubtype(c, CardSubtype.Zombie));
    }

    [Theory]
    [InlineData("Ratchet Bomb", "")]
    [InlineData("Engineered Explosives", "2")]
    public async Task NonlandSweepSpareCopiedAndTypeChangedLands(string name, string cost)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var target = await MakeLand(game, copy);
            var sweeper = (Permanent)game.Place(game.Alice, name);
            if (copy) CountersService.Add(sweeper, CounterType.Charge, 3);
            if (cost.Length > 0) game.AddMana(game.Alice, cost);
            var sweep = sweeper.Abilities.OfType<IActivatedAbility>().Last();
            (await game.ActivateAsync(game.Alice, sweep)).Should().BeTrue();
            await game.ResolveAsync();
            sweeper.Zone.Should().Be(ZoneType.Graveyard);
            target.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EdictPlaneswalkerModeUsesTheCurrentType(bool copy)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var walker = game.Place(game.Bob, "Liliana of the Veil");
        ICard target;
        if (copy)
        {
            game.Script(game.Bob).QueueFromPile(walker);
            target = await CastAndResolve(game, game.Bob, "Spark Double", "3U");
        }
        else
        {
            var permanent = (Permanent)game.Place(game.Bob, "Sol Ring");
            CountersService.Add(permanent, CounterType.Loyalty);
            game.Services.Effects.Register(TypeEffects.AddType(permanent, CardType.Planeswalker));
            target = permanent;
        }

        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueModes(2);
        game.Script(game.Bob).QueueFromBattlefield(target);
        game.Script(game.Bob).QueueChoice(_ => [target]);
        await CastAndResolve(game, game.Alice, "Sheoldred's Edict", "1B");

        target.Zone.Should().Be(ZoneType.Graveyard);
        walker.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Flare of Denial", "Coral Merfolk", "Faerie Conclave", "1U")]
    [InlineData("Flare of Duplication", "Goblin Piker", "Ghitu Encampment", "1R")]
    public async Task FlaresCanSacrificeACopiedAndATypeChangedCreature(string name, string model, string land, string animationCost)
    {
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            ICard permanent;
            if (copy)
            {
                var copied = game.Place(game.Bob, model);
                game.Script(game.Alice).QueueFromPile(copied);
                permanent = await CastAndResolve(game, game.Alice, "Clone", "3U");
            }
            else
            {
                permanent = game.Place(game.Alice, land);
                game.AddMana(game.Alice, animationCost);
                (await game.ActivateAsync(game.Alice, permanent.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
                await game.ResolveAsync();
            }

            var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
            game.AddMana(game.Bob, "R");
            (await game.CastAsync(game.Bob, bolt, game.Bob)).Should().BeTrue();
            var target = game.Services.Stack.Top!;
            var flare = game.Place(game.Alice, name, ZoneType.Hand);
            IAlternativeCostProbe probe = name == "Flare of Denial" ? new FlareOfDenialAltCostProbe() : new FlareOfDuplicationAltCostProbe();
            probe.CandidatesFor(flare, game.Alice, game.Context())
                .OfType<SacrificeRatherThanPayAlternativeCost>()
                .Should().Contain(c => c.Chosen!.Any(p => ReferenceEquals(p, permanent)));
            var cast = OfferedPriorityActions.For(game.Context(), game.Services.Effects)
                .OfType<PriorityAction.CastSpell>().Single(o => ReferenceEquals(o.Card, flare) && o.AlternativeCost != null);
            game.Script(game.Alice).QueueTargets([target]);
            if (name == "Flare of Duplication") game.Script(game.Alice).QueueTargets([game.Bob]);
            (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
            await game.ResolveAsync();
            permanent.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SteelHellkiteSparesACurrentLandOfTheDamagedPlayer(bool copy)
    {
        using var game = new TestGame();
        var land = await MakeLand(game, copy, game.Bob);
        game.Place(game.Alice, "Wastes", ZoneType.Library);
        var hellkite = (Permanent)game.Place(game.Alice, "Steel Hellkite");
        var sweep = hellkite.Abilities.OfType<ActivatedAbility>().Single(a => a.OnceEachTurn);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(hellkite, game.Bob)]));
        script.QueueX(copy ? 3 : 0);
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            if (copy) game.AddMana(game.Alice, "3");
            return new PriorityAction.ActivateAbility(sweep, []);
        });
        var victim = game.Place(game.Bob, copy ? "Centaur Courser" : "Memnite");
        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(15);
        land.Zone.Should().Be(ZoneType.Battlefield);
        victim.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Ratchet Bomb", 0, 2)]
    [InlineData("Ratchet Bomb", 4, 2)]
    [InlineData("Engineered Explosives", 0, 4)]
    [InlineData("Engineered Explosives", 4, 4)]
    public async Task ManaValueSweepsReadTheCopiedManaValue(string name, int counters, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var clone = await MakeArtifact(game, game.Bob, copy: true);
        game.SetTurn(game.Alice);
        var sweeper = (Permanent)game.Place(game.Alice, name);
        if (counters > 0) CountersService.Add(sweeper, CounterType.Charge, counters);
        if (name == "Engineered Explosives") game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, sweeper.Abilities.OfType<IActivatedAbility>().Last())).Should().BeTrue();
        await game.ResolveAsync();
        clone.Zone.Should().Be(counters == 0 ? ZoneType.Graveyard : ZoneType.Battlefield, "a Clone of Memnite has mana value 0 (CR 202.3, 707.2)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task SteelHellkiteReadsTheCopiedManaValue(int x)
    {
        using var game = new TestGame();
        var clone = await MakeArtifact(game, game.Bob, copy: true);
        foreach (var blocker in game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().ToList()) blocker.Tap();
        game.Place(game.Alice, "Wastes", ZoneType.Library);
        var hellkite = (Permanent)game.Place(game.Alice, "Steel Hellkite");
        var sweep = hellkite.Abilities.OfType<ActivatedAbility>().Single(a => a.OnceEachTurn);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(hellkite, game.Bob)]));
        script.QueueX(x);
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            if (x > 0) game.AddMana(game.Alice, "4");
            return new PriorityAction.ActivateAbility(sweep, []);
        });
        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(15);
        clone.Zone.Should().Be(x == 0 ? ZoneType.Graveyard : ZoneType.Battlefield, "a Clone of Memnite has mana value 0 (CR 202.3, 707.2)");
    }

    [Fact]
    public async Task KarnReadsTheCopiedManaValue()
    {
        using var game = new TestGame();
        var target = (Permanent)await MakeArtifact(game, game.Bob, copy: true, noncreature: true);
        game.SetTurn(game.Alice);
        var karn = game.Place(game.Alice, "Karn, the Great Creator");
        game.Script(game.Alice).QueueTargets([target]);
        var plusOne = karn.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plusOne, []))).Should().BeTrue();
        await game.ResolveAsync();
        game.Services.Effects.Compute(target).Should().BeAssignableTo<CreatureCharacteristics>()
            .Which.Power.Should().Be(1, "a copy of Sol Ring has mana value 1 (CR 202.3, 707.2)");
    }

    [Theory]
    [InlineData("Wear", true)]
    [InlineData("Wear", false)]
    [InlineData("Tear", true)]
    public async Task WearAndTearDestroyWhatIsAnArtifactOrEnchantmentNow(string half, bool copy)
    {
        using var game = new TestGame();
        ICard target;
        if (half == "Wear") target = await MakeArtifact(game, game.Bob, copy);
        else
        {
            game.SetTurn(game.Bob);
            target = game.Place(game.Bob, "Mirage Mirror");
            game.AddMana(game.Bob, "2");
            var model = game.Place(game.Bob, "Phyrexian Arena");
            (await game.ActivateAsync(game.Bob, target.Abilities.OfType<IActivatedAbility>().Single(), model)).Should().BeTrue();
            await game.ResolveAsync();
        }

        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        game.AddMana(game.Alice, half == "Wear" ? "1R" : "W");
        game.Script(game.Alice).QueueTargets([target]);
        var cast = OfferedPriorityActions.For(game.Context(), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Single(o => ReferenceEquals(o.Card, spell));
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("All That Glitters", "1W", 2)]
    [InlineData("Cartouche of Solidarity", "W", 4)]
    [InlineData("Crippling Blight", "B", 2)]
    [InlineData("Curiosity", "U", 4)]
    [InlineData("Ethereal Armor", "W", 2)]
    [InlineData("Pacifism", "1W", 4)]
    [InlineData("Rancor", "G", 2)]
    [InlineData("Sheltered by Ghosts", "1W", 4)]
    [InlineData("Spirit Mantle", "1W", 2)]
    public async Task CreatureAurasFallOffALandThatStopsBeingACreature(string name, string mana, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        foreach (var player in game.Game.Players)
            for (var i = 0; i < 2; i++) game.Place(player, "Wastes", ZoneType.Library);
        var land = await MakeCreature(game, game.Alice, copy: false);
        var aura = await CastAndResolve(game, game.Alice, name, mana, land);
        ((Permanent)aura).AttachedTo.Should().BeSameAs(land);

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 2);

        CurrentCharacteristics.IsCreature(land).Should().BeFalse();
        aura.Zone.Should().Be(name == "Rancor" ? ZoneType.Hand : ZoneType.Graveyard, "the land is no longer a legal host (CR 303.4c, 704.5m)");
    }

    [Fact]
    public async Task SkirkProspectorIsNotOfferedAGoblinThatLostItsTypes()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var prospector = game.Place(game.Alice, "Skirk Prospector");
        var goblin = (Permanent)game.Place(game.Alice, "Raging Goblin");
        CountersService.Add(goblin, CounterType.PlusOnePlusOne, 4);
        await CastAndResolve(game, game.Alice, "Nameless Inversion", "1B", goblin);
        CurrentCharacteristics.HasSubtype(goblin, CardSubtype.Goblin).Should().BeFalse();

        await ActivateMana(game, prospector);

        prospector.Zone.Should().Be(ZoneType.Graveyard, "it is the only Goblin left");
        goblin.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Red.Should().Be(1);
    }

    [Fact]
    public async Task WastelandDoesNotDestroyALandThatBecameBasic()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var wasteland = game.Place(game.Alice, "Wasteland");
        var stage = game.Place(game.Bob, "Thespian's Stage");
        var plains = game.Place(game.Bob, "Plains");
        (await game.ActivateAsync(game.Alice, wasteland.Abilities.OfType<ActivatedAbility>().Single(), stage)).Should().BeTrue();
        game.AddMana(game.Bob, "2");
        var copy = stage.Abilities.OfType<IActivatedAbility>().Last(a => a is not IManaAbility);
        (await game.ActivateAsync(game.Bob, copy, plains)).Should().BeTrue();
        await game.ResolveAsync();
        stage.Zone.Should().Be(ZoneType.Battlefield, "the target became basic in response (CR 608.2b, 707.2)");
    }

    [Theory]
    [InlineData("Overabundance", 1, true, 2)]
    [InlineData("Overabundance", 1, true, 4)]
    [InlineData("Overabundance", 1, false, 2)]
    [InlineData("Overabundance", 1, false, 4)]
    [InlineData("Caged Sun", 0, true, 2)]
    [InlineData("Caged Sun", 0, true, 4)]
    [InlineData("Caged Sun", 0, false, 2)]
    [InlineData("Caged Sun", 0, false, 4)]
    public async Task ManaTriggerReadsTheLandThatWasTappedAndSacrificed(string watcher, int damage, bool copy, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var manaTrigger = game.Place(game.Alice, watcher);
        if (watcher == "Caged Sun") ColorChoice.Of(manaTrigger)!.Choose(ManaColor.Green);
        Permanent source;
        if (copy)
        {
            var model = new Land("Land with a tap-and-sacrifice mana ability");
            model.AddAbility(TapAndSacrificeForMana(model, game.Bob));
            game.Place(game.Bob, model);
            source = (Permanent)game.Place(game.Alice, "Mirage Mirror");
            game.AddMana(game.Alice, "2");
            (await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().Single(), model)).Should().BeTrue();
            await game.ResolveAsync();
        }
        else
        {
            source = new Artifact("Artifact with a tap-and-sacrifice mana ability", "1");
            source.AddAbility(TapAndSacrificeForMana(source, game.Alice));
            game.Place(game.Alice, source);
            game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Land));
        }
        CurrentCharacteristics.HasType(source, CardType.Land).Should().BeTrue();
        var life = game.Alice.LifeTotal;

        await ActivateMana(game, source);

        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Green.Should().Be(2, "the trigger reads the land as it last existed (CR 608.2h)");
        game.Alice.LifeTotal.Should().Be(life - damage);
    }

    private static ManaAbility TapAndSacrificeForMana(Permanent source, Player controller) =>
        new(source, controller, ManaCost.OneOf(ManaColor.Green), canActivateCheck: null,
            ManaAbilityCosts.Pays(Majik.Core.Primitives.Costs.SacrificeSelf(source)))
        {
            CostSacrificesOnlyItsSource = true,
            RebuildFor = TapAndSacrificeForMana,
        };

    [Theory]
    [InlineData("Craterize", "3R", 2)]
    [InlineData("Craterize", "3R", 4)]
    [InlineData("Rain of Tears", "1BB", 2)]
    [InlineData("Rain of Tears", "1BB", 4)]
    [InlineData("Volcanic Upheaval", "3R", 2)]
    [InlineData("Volcanic Upheaval", "3R", 4)]
    public async Task DestroyTargetLandReadsTheCurrentType(string name, string mana, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        CardImplementation.IsPlayable(name, out var reason).Should().BeTrue(reason);
        foreach (var copy in new[] { true, false })
        {
            using var game = new TestGame();
            var target = copy ? await MakeLand(game, copy: true, player: game.Bob) : game.Place(game.Bob, "Sol Ring");
            if (!copy)
                game.Services.Effects.Register(TypeEffects.AddType((Permanent)target, CardType.Land));
            CurrentCharacteristics.HasType(target, CardType.Land).Should().BeTrue();

            game.SetTurn(game.Alice);
            await CastAndResolve(game, game.Alice, name, mana, target);
            target.Zone.Should().Be(ZoneType.Graveyard, "the target is a land after the copy or type layer (CR 613.1a, 613.1d)");
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task SacrificeTriggerReadsTheArtifactThatLeft(bool copy, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var novelist = (Permanent)game.Place(game.Alice, "Crime Novelist");
        var artifact = await MakeArtifact(game, game.Alice, copy);
        game.Place(game.Alice, "Swamp", ZoneType.Library);
        game.Place(game.Alice, "Swamp", ZoneType.Library);
        game.Script(game.Alice).QueueFromBattlefield(artifact);
        game.Script(game.Alice).QueueChoice(candidates => [candidates.Single(c => ReferenceEquals(c, artifact))]);
        await CastAndResolve(game, game.Alice, "Village Rites", "B");

        artifact.Zone.Should().Be(ZoneType.Graveyard);
        novelist.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1,
            "the sacrifice looks back at the artifact before it left (CR 603.10a)");
        game.Alice.ManaPool.Red.Should().Be(1);
    }

    [Theory]
    [InlineData("Vengeful Tracker", true)]
    [InlineData("Vengeful Tracker", false)]
    public async Task OpponentSacrificeTriggerReadsTheArtifactThatLeft(string watcher, bool copy)
    {
        using var game = new TestGame();
        game.Place(game.Alice, watcher);
        var artifact = await MakeArtifact(game, game.Bob, copy);
        game.Place(game.Bob, "Swamp", ZoneType.Library);
        game.Place(game.Bob, "Swamp", ZoneType.Library);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueFromBattlefield(artifact);
        game.Script(game.Bob).QueueChoice(candidates => [candidates.Single(c => ReferenceEquals(c, artifact))]);
        var life = game.Bob.LifeTotal;
        await CastAndResolve(game, game.Bob, "Village Rites", "B");

        artifact.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(life - 2, "the sacrifice looks back at the artifact before it left (CR 603.10a)");
    }

    private static async Task<ICard> MakeLand(TestGame game, bool copy, Player? player = null)
    {
        player ??= game.Alice;
        game.SetTurn(player);
        if (!copy)
        {
            var changed = game.Place(player, "Wastes");
            await MakeIsland(game, changed);
            game.SetTurn(player);
            return changed;
        }

        var target = game.Place(player, "Mirage Mirror");
        var model = game.Place(game.Bob, "Wastes");
        game.AddMana(player, "2");
        (await game.ActivateAsync(player, target.Abilities.OfType<IActivatedAbility>().Single(), model)).Should().BeTrue();
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(target, CardType.Land).Should().BeTrue();
        return target;
    }

    private static async Task<ICard> MakeCreature(TestGame game, Player player, bool copy, string modelName = "Grizzly Bears")
    {
        game.SetTurn(player);
        var target = game.Place(player, copy ? "Mirage Mirror" : "Mutavault");
        game.AddMana(player, copy ? "2" : "1");
        var ability = target.Abilities.OfType<IActivatedAbility>().Single();
        if (copy)
        {
            var model = game.Place(player, modelName);
            (await game.ActivateAsync(player, ability, model)).Should().BeTrue();
        }
        else
        {
            (await game.ActivateAsync(player, ability)).Should().BeTrue();
        }
        await game.ResolveAsync();
        CurrentCharacteristics.IsCreatureOnBattlefield(target).Should().BeTrue();
        return target;
    }

    private static async Task<ICard> MakeArtifact(TestGame game, Player player, bool copy, bool noncreature = false)
    {
        game.SetTurn(player);
        if (copy)
        {
            var model = game.Place(player, noncreature ? "Sol Ring" : "Memnite");
            game.Script(player).QueueFromPile(model);
            return await CastAndResolve(game, player, noncreature ? "Clever Impersonator" : "Clone", noncreature ? "2UU" : "3U");
        }

        var coating = game.Place(player, "Liquimetal Coating");
        var target = game.Place(player, noncreature ? "Phyrexian Arena" : "Grizzly Bears");
        (await game.ActivateAsync(player, coating.Abilities.OfType<IActivatedAbility>().Single(), target)).Should().BeTrue();
        await game.ResolveAsync();
        return target;
    }

    private static async Task<ICard> CopyLand(TestGame game, ICard model)
    {
        var copy = game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(model);
        game.Script(game.Alice).QueueYesNo(true);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(copy))).Should().BeTrue();
        ((Permanent)copy).GetEffectiveName().Should().Be(model.Name);
        return copy;
    }

    private static async Task MakeIsland(TestGame game, ICard target)
    {
        game.Place(game.Bob, "Island", ZoneType.Library);
        game.SetTurn(game.Bob);
        await CastAndResolve(game, game.Bob, "Spreading Seas", "1U", target);
        CurrentCharacteristics.Subtypes(target).Should().BeEquivalentTo([CardSubtype.Island]);
    }

    private static async Task ActivateMana(TestGame game, ICard land)
    {
        var mana = land.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
    }

    private static async Task<ICard> CastAndResolve(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        (await game.CastAsync(player, spell, targets)).Should().BeTrue();
        await game.ResolveAsync();
        return spell;
    }
}
