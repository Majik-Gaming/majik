using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CopyExceptionAbilitiesInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheCopiedTargetingTriggerSacrificesItsOwnBearer(int seats, bool token)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => giant);
        var image = await ScenarioKit.Cast(game, game.Alice, "Phantasmal Image", "1U");
        await game.ResolveAsync();
        image.Zone.Should().Be(ZoneType.Battlefield);

        ICard bearer = image;
        if (token)
        {
            using (game.Game.EnterScope())
                bearer = TokenFactory.CreateCopies((Permanent)image, game.Alice).Should().ContainSingle().Subject;
            ScenarioKit.Leave(game, image);
            if (seats == 3)
            {
                game.Services.Effects.Register(ControlEffects.Gain((Permanent)bearer, game.Carol));
                bearer.Controller.Should().BeSameAs(game.Carol);
            }
        }

        await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", bearer);
        await game.ResolveAsync();

        ((Permanent)bearer).IsPresentOnBattlefield.Should().BeFalse("its copied trigger sacrifices the targeted bearer before Giant Growth");
        ((Permanent)giant).IsPresentOnBattlefield.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheQuotedActivationReturnsTheNewBearerToHand(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var giant = game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Mercurial Pretender", "4U");
        await game.ResolveAsync();

        var ability = CopyEffects.RebindablePrintedAbilities(copy).OfType<IActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, "2UU");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();

        copy.Zone.Should().Be(ZoneType.Hand);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheShieldCounterDependsOnWhoControlsTheDonor(int seats, bool own)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var giant = game.Place(own ? game.Alice : game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Undercover Operative", "2UU");
        await game.ResolveAsync();

        copy.GetEffectiveName().Should().Be("Hill Giant");
        copy.Counters.Count(CounterType.Shield).Should().Be(own ? 1 : 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondAcceptedCopySupersedesTheFirstEntryCounters(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        game.Place(game.Alice, "Glorious Anthem");
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => null);
        var clone = await game.EnterAsync(game.Alice, "Clone");
        game.Script(game.Alice).QueueFromPile(clone);
        game.Script(game.Alice).QueueFromPile(giant);
        var ego = (Permanent)game.Place(game.Alice, "Altered Ego", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Alice, ego, 2, "4GU");
        await game.ResolveAsync();

        ego.GetEffectiveName().Should().Be("Hill Giant");
        ego.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADirectEntryOffersOnlyDonorsWithManaValueZero(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateOnBattlefield(new(2, 2, Subtypes: [CardSubtype.Bear]), game.Bob);
        game.Script(game.Alice).QueueFromPile(choices => choices.Should().ContainSingle().Which);

        var copy = (Permanent)await game.EnterAsync(game.Alice, "Mockingbird");

        copy.GetEffectiveName().Should().Be("Bear Token");
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        CurrentCharacteristics.HasSubtype(copy, CardSubtype.Bird).Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MockingbirdCountsTheManaAddedByACostIncrease(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        game.Place(game.Bob, "Sphere of Resistance");
        var courser = game.Place(game.Bob, "Centaur Courser");
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(choices => choices.Should().ContainSingle().Which);
        var bird = (Permanent)game.Place(game.Alice, "Mockingbird", ZoneType.Hand);
        var spell = await ScenarioKit.CastForX(game, game.Alice, bird, 1, "2U");
        spell.TotalManaSpentThisCast.Should().Be(3);
        await game.ResolveAsync();

        bird.GetEffectiveName().Should().Be(courser.Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopycrookConnivesOnItsOwnAttack(int seats)
    {
        using var game = NodePilot.Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Copycrook", "2UU");
        await game.ResolveAsync();
        copy.HasSummoningSickness = false;
        var actions = game.Record<KeywordActionEvent>();
        var discard = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(copy, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        actions.Should().ContainSingle().Which.Objects.Should().ContainSingle().Which.Should().BeSameAs(copy);
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DethroneIsAnAbilityOfTheNewBearer(int seats)
    {
        using var game = NodePilot.Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Dack's Duplicate", "2UR");
        await game.ResolveAsync();
        copy.HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(copy, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        ((Permanent)giant).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAutonCopyAttacksWithMyriad(int seats)
    {
        using var game = NodePilot.Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        for (var i = 2; i < seats; i++) game.Script(game.Alice).QueueYesNo(true);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Auton Soldier", "4UU");
        await game.ResolveAsync();
        copy.HasSummoningSickness = false;
        CurrentCharacteristics.HasType(copy, CardType.Artifact).Should().BeTrue();

        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(copy, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var combat = game.Game.Combat!;
            var tokens = combat.AttackingCreatures().Where(creature => creature.IsToken).ToArray();
            Assert.Equal(seats - 2, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.True(token.IsTapped && combat.AttackOf(token) is { Declared: false });
                Assert.Equal("Hill Giant", token.GetEffectiveName());
            });
            return PriorityAction.Pass;
        });
        var moves = game.Record<CardMovedEvent>();
        await game.RunTurnAsync(game.Alice);

        moves.Count(move => move.ToZone == ZoneType.Exile && move.Card is Permanent { IsToken: true })
            .Should().Be(seats - 2);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SparkDoubleCountsTheEntrantsTypesIncludingItsOwnStaticAbility(int seats, bool ownStatic)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        LayerPart[] animation = [new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
            new LayerPart.PtSet(PtFormula.Of(4, 4))];
        var printed = new PrintedFace("Animated walker", "{2}{W}{W}", ownStatic ? Seq.Of(CardType.Planeswalker, CardType.Creature) : Seq.Of(CardType.Planeswalker),
            Supertypes: Seq.Of(CardSupertype.Legendary), Loyalty: 4, Power: ownStatic ? 4 : null, Toughness: ownStatic ? 4 : null);
        var effect = new ContinuousEffectDef(Selector.Source, [.. animation],
            DurationDef.UntilEndOfTurn);
        var losesCreature = new AbilityDef.Static(new ContinuousEffectDef(Selector.Source,
            [new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature]))], DurationDef.WhileAbilityExists));
        var face = new FaceDef(printed, ownStatic ? Seq.Of<AbilityDef>(losesCreature) : default);
        var definition = new CardDefinition(printed.Name, Layout.Normal, Seq.Of(face), "test:entry-copy-of-walker");
        var walker = (Permanent)DefinitionBuild.Build(definition, game.Alice);
        if (ownStatic) walker.SetTransientLoyalty(4);
        game.Place(game.Alice, walker);
        if (!ownStatic)
            foreach (var layer in (Layer[])[Layer.Type, Layer.PT_SetBase])
                game.Services.Effects.Register(new DefinedEffect(effect, layer, walker));
        walker.IsEffectivelyCreature().Should().Be(!ownStatic);
        game.Script(game.Alice).QueueFromPile(walker);

        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Spark Double", "3U");
        await game.ResolveAsync();

        copy.IsEffectivelyCreature().Should().BeFalse();
        copy.Counters.Count(CounterType.Loyalty).Should().Be(5);
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        copy.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
    }

    /// <summary>CR 616.1c, 616.1e: the copy is made first. What else changes how it enters then sees that it enters tapped.</summary>
    [Fact]
    public async Task ALandThatEntersTappedAsACopyEntersUntappedUnderSpelunking()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Spelunking");
        var forest = game.Place(game.Bob, "Forest");
        game.Script(game.Alice).QueueFromPile(forest);
        var land = (Permanent)game.Place(game.Alice, "Vesuva", ZoneType.Hand);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand((Land)land))).Should().BeTrue();

        land.GetEffectiveName().Should().Be("Forest");
        land.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 707.9e: the counters come from the last copy that was accepted, and Doubling Season doubles them once.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task ACloneOfABareSparkDoubleGetsItsCounterAndStaysNonlegendary(bool doubling, int counters)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Glorious Anthem");
        var spark = await game.EnterAsync(game.Alice, "Spark Double");
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        if (doubling) game.Place(game.Alice, "Doubling Season");
        game.Script(game.Alice).QueueFromPile(spark);
        game.Script(game.Alice).QueueFromPile(legend);

        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();

        clone.GetEffectiveName().Should().Be("Isamaru, Hound of Konda");
        clone.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
        clone.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters);
        legend.IsPresentOnBattlefield.Should().BeTrue();

        // CR 707.9b: a copy of the copy is not legendary either, and has no counter of its own.
        game.Script(game.Alice).QueueFromPile(clone);
        var next = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        next.GetEffectiveName().Should().Be("Isamaru, Hound of Konda");
        next.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
        next.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    /// <summary>CR 707.3, 707.9a: each copy adds its own occurrence, and a token of the last one has them all once.</summary>
    [Fact]
    public async Task ImagesOfImagesKeepEachOccurrenceOnce()
    {
        using var game = new TestGame();
        ICard donor = game.Place(game.Bob, "Hill Giant");
        foreach (var (name, triggers) in new[] { ("Phantasmal Image", 1), ("Phantasmal Image", 2), ("Clone", 2) })
        {
            var chosen = donor;
            game.Script(game.Alice).QueueFromPile(chosen);
            donor = await game.EnterAsync(game.Alice, name);
            Occurrences((Permanent)donor).Should().Be(triggers);
        }

        using (game.Game.EnterScope())
            Occurrences(TokenFactory.CreateCopies((Permanent)donor, game.Bob).Single()).Should().Be(2);
    }

    /// <summary>CR 613.2a: a later copy effect covers the added ability and gives it back once as it ends (CR 514.2).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATemporaryCopyHidesTheAddedAbilityUntilItEnds(bool token)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]), new TestSeat(Deck: ["Island"]));
        var giant = game.Place(game.Bob, "Hill Giant");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(giant);
        var image = (Permanent)await game.EnterAsync(game.Alice, "Phantasmal Image");
        using (game.Game.EnterScope())
        {
            if (token) image = TokenFactory.CreateCopies(image, game.Alice).Single();
            CopyEffects.RegisterCopy(game.Services.Effects, image, bears, expiresAtEndOfTurn: true);
        }

        Occurrences(image).Should().Be(0);
        await game.RunTurnAsync(game.Alice);

        image.GetEffectiveName().Should().Be("Hill Giant");
        Occurrences(image).Should().Be(1);
    }

    /// <summary>CR 205.1a, 707.9a: a token copy has the set type and each mana ability once, also of an Effigy that copied
    /// nothing.</summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData("Hill Giant", 1)]
    [InlineData("Llanowar Elves", 2)]
    public async Task AnEffigyAndItsTokenAreOnlyArtifactsWithTheirMana(string? donor, int abilities)
    {
        using var game = new TestGame();
        if (donor is not null) game.Script(game.Alice).QueueFromPile(game.Place(game.Bob, donor));
        var effigy = (Permanent)await game.EnterAsync(game.Alice, "Machine God's Effigy");
        Permanent token;
        using (game.Game.EnterScope()) token = TokenFactory.CreateCopies(effigy, game.Alice).Single();

        foreach (var permanent in new[] { effigy, token })
        {
            var actual = game.Services.Effects.Compute(permanent);
            actual.Name.Should().Be(donor ?? "Machine God's Effigy");
            actual.Types.Should().BeEquivalentTo([CardType.Artifact]);
            actual.Subtypes.Should().BeEmpty();
            EffectiveManaAbilities.For(permanent, game.Services.Effects, game.Alice).Should().HaveCount(abilities);

            // The copied creature types are gone for good, so they aren't there when it becomes a creature again.
            await ScenarioKit.Cast(game, game.Alice, "Ensoul Artifact", "1U", permanent);
            await game.ResolveAsync();
            actual = game.Services.Effects.Compute(permanent);
            actual.Types.Should().BeEquivalentTo([CardType.Artifact, CardType.Creature]);
            actual.Subtypes.Should().BeEmpty();
        }
    }

    /// <summary>CR 603.3, 608.2b: the sacrifice resolves first, so the spell that caused it has no target left.</summary>
    [Fact]
    public async Task TheImageIsSacrificedWhileTheSpellIsStillOnTheStack()
    {
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var image = (Permanent)await game.EnterAsync(game.Alice, "Phantasmal Image");

        var growth = await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", image);
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, _ => game.Script(game.Alice));
        }

        image.Zone.Should().Be(ZoneType.Graveyard);
        growth.Zone.Should().Be(ZoneType.Stack);
    }

    /// <summary>CR 202.3, 601.2h: all the mana spent counts, and an object that wasn't cast had none spent on it.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(3, 3)]
    public async Task MockingbirdCopiesUpToTheManaSpentOnIt(int x, int offered)
    {
        using var game = new TestGame();
        ICard[] donors = [game.Place(game.Bob, "Llanowar Elves"), game.Place(game.Bob, "Grizzly Bears"), game.Place(game.Bob, "Hill Giant")];
        game.Script(game.Alice).QueueFromPile(choices =>
        {
            choices.Should().BeEquivalentTo(donors[..offered]);
            return donors[0];
        });
        var bird = (Permanent)game.Place(game.Alice, "Mockingbird", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Alice, bird, x, new string('C', x) + "U");
        await game.ResolveAsync();
        bird.GetEffectiveName().Should().Be("Llanowar Elves");

        game.Leave(bird, ZoneType.Exile);
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(bird, ZoneType.Exile, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null), game.Alice);
        bird.GetEffectiveName().Should().Be("Mockingbird");
    }

    /// <summary>CR 707.10: nobody cast the copy of a spell, so no mana was spent on it, whatever the card cost.</summary>
    [Fact]
    public async Task ACopyOfAMockingbirdSpellCopiesOnlyWhatCostsNothing()
    {
        using var game = new TestGame();
        var thopter = game.Place(game.Bob, "Ornithopter");
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueChoice(choices => [choices.OfType<CreatureTypeOption>().Single(option => option.Name == "Bird")]);
        await ScenarioKit.Cast(game, game.Alice, "Reflections of Littjara", "4U");
        await game.ResolveAsync();
        List<IReadOnlyList<ICard>> offered = [];
        foreach (var donor in new[] { thopter, giant })
            game.Script(game.Alice).QueueFromPile(choices =>
            {
                offered.Add(choices);
                return donor;
            });

        var bird = (Permanent)game.Place(game.Alice, "Mockingbird", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Alice, bird, 3, "CCCU");
        await game.ResolveAsync();

        offered.Should().HaveCount(2);
        offered[0].Should().BeEquivalentTo([thopter]);
        offered[1].Should().Contain([thopter, giant]);
        bird.GetEffectiveName().Should().Be("Hill Giant");
    }

    /// <summary>CR 508.1, 508.4: an opponent's attack, or a combat in which nobody was declared, doesn't open the choice.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ARaidCopyAsksForAnAttackYouDeclared(bool yours, bool declared)
    {
        using var game = NodePilot.Table.New(atLeast: 4);
        var attacking = yours ? game.Alice : game.Bob;
        var bears = (Permanent)game.Place(attacking, "Grizzly Bears");
        game.SetTurn(attacking);
        var combat = game.Game.BeginCombat(attacking);
        if (declared) combat.DeclareAttackers([new(bears, yours ? game.Carol : game.Alice)]);
        game.Script(game.Alice).QueueFromPile(bears);

        var raider = (Permanent)await game.EnterAsync(game.Alice, "Protean Raider");

        raider.GetEffectiveName().Should().Be(yours && declared ? "Grizzly Bears" : "Protean Raider");
    }

    /// <summary>A copy of the game at the prompt takes its own answer, with the added ability bound there.</summary>
    [Fact]
    public async Task ForksAtTheCopyPromptAnswerDifferentlyAndLeaveTheGameAlone()
    {
        using var game = new TestGame();
        game.Script(game.Alice).QueueFromPile(game.Place(game.Alice, "Hill Giant"));
        var image = await game.EnterAsync(game.Alice, "Phantasmal Image");
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var spark = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Spark Double", "3U");

        foreach (var (pick, name, triggers) in new[] { ((ICard)image, "Hill Giant", 1), (bears, "Grizzly Bears", 0) })
        {
            var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueFromPile(fork.State.CardMap[pick.InstanceId]);
            using (fork.Game.EnterScope())
                await fork.Game.Services.Resolver.ResolveTopAsync(fork.Game.Services.Stack, _ => agent);

            var there = (Permanent)fork.State.CardMap[spark.InstanceId];
            there.GetEffectiveName().Should().Be(name);
            there.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
            Occurrences(there).Should().Be(triggers);
            spark.Zone.Should().Be(ZoneType.Stack);
            Occurrences((Permanent)image).Should().Be(1);
        }
    }

    private static int Occurrences(Permanent permanent) =>
        CopyEffects.RebindablePrintedAbilities(permanent).OfType<ITriggeredAbility>().Count();
}
