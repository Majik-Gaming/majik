using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Part 2 of #6186 — a mana ability is judged by the one activation permission (CR 602.2, 605.3a, 113.6): who
/// may activate it, that its source has it now, and that the source is where it works from. Asked at dispatch,
/// before the player is asked anything, and by the offer through the same answer. A refused action is reported
/// as one that did not happen.
/// </summary>
public sealed class ManaAbilityPermissionInAGameTests(ITestOutputHelper output)
{
    private static IManaAbility ManaOf(ICard card, int index = 0) => card.Abilities.OfType<IManaAbility>().ElementAt(index);

    private static Task<bool> Tap(TestGame game, Player player, ICard source, IManaAbility ability) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability));

    private static bool Offers(TestGame game, Player player, ICard source) =>
        PriorityLegalActions.Build(game.Context(player))
            .ActivatableAbilities.Any(a => a.PermanentInstanceId == source.InstanceId && a.Kind == PriorityLegalActions.ManaKind);

    /// <summary>Nothing paid: pool, life, hand and the source's state are as they were, and nobody was asked.</summary>
    private static async Task Refused(TestGame game, Player player, ICard source, IManaAbility ability)
    {
        var prompts = new List<BotDecisionRecord>();
        game.SetAgent(player, new RecordingPlayerAgent(game.Script(player), record =>
        {
            prompts.Add(record);
            return Task.CompletedTask;
        }));
        State Read() => new(player.ManaPool.Total, player.LifeTotal, player.Zones.Hand.Count, (source as Permanent)?.IsTapped,
            source.Zone, game.Services.Stack.Count);
        var before = Read();
        Assert.False(await Tap(game, player, source, ability));
        Assert.Equal(before, Read());
        Assert.Empty(prompts);
    }

    private sealed record State(int Pool, int Life, int Hand, bool? Tapped, ZoneType Zone, int Stack);

    // CR 602.2, 605.3a — table 23. Only the controller activates; the others are refused before a cost is chosen.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OnlyTheControllerActivatesAManaAbilityAndTheOfferAgrees(int seats)
    {
        using var game = new TestGame(carol: new(), dave: seats == 4 ? new() : null);
        var forest = game.Place(game.Alice, "Forest");
        var signet = game.Place(game.Alice, "Izzet Signet");
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Grizzly Bears");
        ICard[] sources = [forest, signet, altar];

        foreach (var player in game.Players.Where(p => p != game.Alice))
        {
            game.SetTurn(player);
            // A wrong-seat Altar activation would otherwise have no creatures to choose between.
            game.Place(player, "Grizzly Bears");
            game.Place(player, "Hill Giant");
            game.AddMana(player, "1");
            foreach (var source in sources)
            {
                Assert.False(Offers(game, player, source));
                await Refused(game, player, source, ManaOf(source));
            }
        }

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        Assert.All(sources, source => Assert.True(Offers(game, game.Alice, source)));
        Assert.True(await Tap(game, game.Alice, forest, ManaOf(forest)));
        Assert.True(await Tap(game, game.Alice, signet, ManaOf(signet)));
        Assert.True(((Permanent)forest).IsTapped);
        Assert.Equal(3, game.Alice.ManaPool.Total); // {1} and {G}, less the Signet's {1}, plus {U}{R}
    }

    [Fact]
    public async Task AControlChangeMovesTheRightToActivateItsManaAbility()
    {
        using var game = new TestGame(carol: new());
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var ability = ManaOf(forest);
        game.Services.Effects.Register(ControlEffects.Gain(forest, game.Carol));

        Assert.False(Offers(game, game.Alice, forest));
        Assert.True(Offers(game, game.Carol, forest));
        await Refused(game, game.Alice, forest, ability);
        await Refused(game, game.Bob, forest, ability);
        Assert.True(await Tap(game, game.Carol, forest, ability));
        Assert.Equal(1, game.Carol.ManaPool.Green);
    }

    // CR 602.2, 108.4a — no controller recorded: the owner.
    [Fact]
    public async Task AnUncontrolledPermanentsManaAbilityBelongsToItsOwner()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        forest.ChangeController(null);

        await Refused(game, game.Bob, forest, ManaOf(forest));
        Assert.True(await Tap(game, game.Alice, forest, ManaOf(forest)));
    }

    // CR 113.6, 613.1f — table 24. A creature given a mana ability has it while the grant lasts.
    [Fact]
    public async Task AGrantedManaAbilityIsHeldOnlyWhileItIsGiven()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bears.ClearSummoningSickness();
        var granted = new ManaAbility(bears, game.Alice, ManaCost.Parse("G"));
        bears.AddAbility(granted);
        Assert.Null(ActivationPermission.WhyNot(granted, game.Alice));

        bears.RemoveAbility(granted);

        Assert.NotNull(ActivationPermission.WhyNot(granted, game.Alice));
        await Refused(game, game.Alice, bears, granted);
    }

    [Fact]
    public async Task AnEquipmentsGrantEndsWhenTheEquipmentLeaves()
    {
        using var game = new TestGame();
        var mantle = game.Place(game.Alice, ParadiseMantleFactory.Create(game.Alice, game.Services.Effects));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bears.ClearSummoningSickness();
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, mantle.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility), bears));
        await game.ResolveAsync();
        var green = bears.Abilities.OfType<IManaAbility>().Single(a => a.ManaGenerated.Equals(ManaCost.Parse("G")));
        Assert.Null(ActivationPermission.WhyNot(green, game.Alice));

        game.Leave(mantle, ZoneType.Graveyard);

        Assert.NotNull(ActivationPermission.WhyNot(green, game.Alice));
        await Refused(game, game.Alice, bears, green);
    }

    // CR 113.6 — table 25.
    [Theory]
    [InlineData(ZoneType.Library)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Command)]
    public async Task ABattlefieldManaAbilityWorksOnlyOnTheBattlefield(ZoneType zone)
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", zone);

        foreach (var player in game.Players) await Refused(game, player, forest, ManaOf(forest));
        Assert.False(Offers(game, game.Alice, forest));
    }

    // CR 305.6, 305.7 — table 26. The ability a type gives is held while the land has the type.
    [Fact]
    public async Task AnAbilityALandTypeGivesIsHeldOnlyWhileTheLandHasTheType()
    {
        using var game = new TestGame();
        var lands = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Alice, "Wastes")).ToArray();
        var gone = (Permanent)game.Place(game.Alice, "Wastes");
        var leyline = game.Enter(game.Alice, "Leyline of the Guildpact");
        IManaAbility Red(Permanent land) => EffectiveManaAbilities.For(land, game.Services.Effects)
            .Single(a => a.ManaGenerated.Equals(ManaCost.Parse("R")));
        var redOfTheOther = Red(gone);
        Assert.Equal(Cards.Types.CardSubtype.Mountain, CardSubtypeOf(redOfTheOther));

        foreach (var (land, colour) in lands.Zip("WUBRG"))
        {
            var outputMana = ManaCost.Parse(colour.ToString());
            var ability = EffectiveManaAbilities.For(land, game.Services.Effects).Single(a => a.ManaGenerated.Equals(outputMana));
            Assert.True(await Tap(game, game.Alice, land, ability));
        }
        var pool = game.Alice.ManaPool;
        Assert.Equal((1, 1, 1, 1, 1), (pool.White, pool.Blue, pool.Black, pool.Red, pool.Green));

        game.Leave(leyline, ZoneType.Graveyard);

        Assert.NotNull(ActivationPermission.WhyNot(redOfTheOther, game.Alice));
        await Refused(game, game.Alice, gone, redOfTheOther);
    }

    private static Cards.Types.CardSubtype? CardSubtypeOf(IManaAbility ability) => (ability as ManaAbility)?.GivenBy;

    // CR 305.6, 613.1d/f — removing abilities in layer 6 takes even a type's intrinsic ability.
    [Fact]
    public async Task LosingAllAbilitiesSuppressesAnIntrinsicAbilityUntilTheEffectEnds()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Wastes");
        game.Enter(game.Alice, "Leyline of the Guildpact");
        var layers = game.Services.Effects;
        var green = EffectiveManaAbilities.For(land, layers).Single(a => a.ManaGenerated.Green == 1);
        var loss = AbilityEffects.LoseAll(land);
        var activator = new ManaAbilityActivator();

        layers.Register(loss);
        Assert.False(activator.CanActivateManaAbility(green, game.Alice));
        await Refused(game, game.Alice, land, green);
        layers.Unregister(loss);

        Assert.True(activator.CanActivateManaAbility(green, game.Alice));
        Assert.True(await Tap(game, game.Alice, land, green));
        Assert.Equal(1, game.Alice.ManaPool.Green);
    }

    // CR 113.6m, 305.6 — both the hand cost and the type are read in the simulated game.
    [Fact]
    public async Task AGameForkUsesItsOwnHandAndLandTypes()
    {
        using var game = new TestGame();
        var guide = game.Place(game.Alice, "Simian Spirit Guide", ZoneType.Hand);
        var land = (Permanent)game.Place(game.Alice, "Wastes");
        game.Enter(game.Alice, "Leyline of the Guildpact");
        var fork = SandboxGame.From(game.Players, new GameRandom(6186), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var player = fork.State.PlayerFor(game.Alice);
        var driver = fork.Driver;
        using var scope = driver.Open();
        driver.SetPosition(player, 1, StepStateType.PreCombatMain);
        var copy = (Permanent)fork.State.CardMap[land.InstanceId];
        var hand = fork.State.CardMap[guide.InstanceId];
        var red = EffectiveManaAbilities.For(copy, fork.State.Effects).Single(a => a.ManaGenerated.Red == 1);

        Assert.True(await driver.ActAsync(player, new PriorityAction.ActivateManaAbility(hand, ManaOf(hand))));
        Assert.True(await driver.ActAsync(player, new PriorityAction.ActivateManaAbility(copy, red)));
        Assert.Equal(2, player.ManaPool.Red);
        Assert.Equal(ZoneType.Exile, hand.Zone);
        Assert.True(copy.IsTapped);
        Assert.Equal(ZoneType.Hand, guide.Zone);
        Assert.False(land.IsTapped);
        Assert.Equal(0, game.Alice.ManaPool.Total);
    }

    // CR 305.7 — table 27.
    [Fact]
    public async Task UnderBloodMoonTheNewAbilityIsHeldAndThePrintedOneIsNot()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Llanowar Wastes");
        var printed = ManaOf(land);
        Assert.Null(ActivationPermission.WhyNot(printed, game.Alice));
        game.Enter(game.Alice, "Blood Moon");
        var moonRed = Assert.Single(EffectiveManaAbilities.For(land, game.Services.Effects));

        await Refused(game, game.Alice, land, printed);
        Assert.True(await Tap(game, game.Alice, land, moonRed));
        Assert.Equal(1, game.Alice.ManaPool.Red);
    }

    // CR 305.6, 305.7 — a Forest made an Island has the Island's ability and no longer the Forest's.
    [Fact]
    public async Task ALandMadeAnIslandHasNoAbilityForItsOldType()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var green = ManaOf(forest);
        Assert.Null(ActivationPermission.WhyNot(green, game.Alice));
        game.Services.Effects.Register(TypeEffects.SetLandTypes(forest, Selector.Source, [Cards.Types.CardSubtype.Island]));

        Assert.NotNull(ActivationPermission.WhyNot(green, game.Alice));
        await Refused(game, game.Alice, forest, green);
        var blue = Assert.Single(EffectiveManaAbilities.For(forest, game.Services.Effects));
        Assert.Null(ActivationPermission.WhyNot(blue, game.Alice));
        Assert.True(await Tap(game, game.Alice, forest, blue));
        Assert.Equal(1, game.Alice.ManaPool.Blue);
    }

    // CR 614 — table 28. The cap is an effect on the mana, not a different ability.
    [Fact]
    public async Task ADampingSphereCapsAnAbilityThatIsStillPermitted()
    {
        using var game = new TestGame();
        var tomb = (Permanent)game.Place(game.Alice, "Ancient Tomb");
        game.Place(game.Bob, "Damping Sphere");
        var capped = Assert.Single(EffectiveManaAbilities.For(tomb, game.Services.Effects, null, game.Players));
        Assert.IsType<DampingSphereCappedManaAbility>(capped);

        await Refused(game, game.Bob, tomb, capped);
        Assert.True(await Tap(game, game.Alice, tomb, capped));
        Assert.Equal(1, game.Alice.ManaPool.Colorless);
        Assert.Equal(1, game.Alice.ManaPool.Total);
    }

    // CR 113.6, 108.4a — table 29. Simian Spirit Guide works from its owner's hand.
    [Fact]
    public async Task AManaAbilityFromTheHandIsTheOwnersAndWorksOnlyThere()
    {
        using var game = new TestGame();
        var inHand = game.Place(game.Alice, "Simian Spirit Guide", ZoneType.Hand);
        var onBattlefield = game.Place(game.Alice, "Simian Spirit Guide");
        Assert.Equal(ZoneType.Hand, ActivationZone.Of(ManaOf(inHand)));

        await Refused(game, game.Bob, inHand, ManaOf(inHand));
        await Refused(game, game.Alice, onBattlefield, ManaOf(onBattlefield));
        await Refused(game, game.Bob, onBattlefield, ManaOf(onBattlefield));
        Assert.True(await Tap(game, game.Alice, inHand, ManaOf(inHand)));
        Assert.Equal(1, game.Alice.ManaPool.Red);
        Assert.Equal(ZoneType.Exile, inHand.Zone);
    }

    // CR 605.3a — table 30. A permission to pay life for mana is a player's, and is in no zone.
    [Fact]
    public async Task APermissionToPayLifeForManaIsUsedOnlyByItsPlayer()
    {
        using var game = new TestGame();
        var permission = new ManaPaymentPermission(game.Alice, "Pay life for mana", ManaCost.Parse("R"), 2);
        game.Alice.GrantManaPaymentPermission(permission);
        var ability = ManaOf(permission);
        Assert.True(Offers(game, game.Alice, permission));
        Assert.False(Offers(game, game.Bob, permission));

        await Refused(game, game.Bob, permission, ability);
        Assert.True(await Tap(game, game.Alice, permission, ability));
        Assert.Equal(1, game.Alice.ManaPool.Red);
        Assert.Equal(18, game.Alice.LifeTotal);
    }

    // CR 400.7 — table 31. The source of a sacrifice cost is gone after the first activation.
    [Fact]
    public async Task ASourceSacrificedForItsManaCantBeActivatedAgain()
    {
        using var game = new TestGame();
        var petal = game.Place(game.Alice, "Lotus Petal");
        var ability = ManaOf(petal);
        var events = game.Record<ManaAbilityActivatedEvent>();

        Assert.True(await Tap(game, game.Alice, petal, ability));
        Assert.Equal(ZoneType.Graveyard, petal.Zone);
        await Refused(game, game.Alice, petal, ability);
        Assert.Single(events);
    }

    // CR 602.2 — table 32. Mana made with borrowed lands is the current controller's.
    [Fact]
    public async Task ABorrowedLandPaysForItsCurrentController()
    {
        using var game = new TestGame(carol: new());
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var elves = game.Place(game.Carol, "Llanowar Elves", ZoneType.Hand);
        game.Services.Effects.Register(ControlEffects.Gain(forest, game.Carol));
        game.SetTurn(game.Carol);

        Assert.True(await game.CastAsync(game.Carol, elves));
        Assert.True(forest.IsTapped);
        Assert.Equal(1, game.Services.Stack.Count);
    }

    // CR 117.1, 602.2 — table 18 for mana abilities. A seat is offered an ability exactly when the action is accepted.
    [Theory]
    [InlineData("Forest", false)]
    [InlineData("Izzet Signet", true)]
    public async Task TheOfferAndTheSubmittedActionAgreeForEverySeat(string name, bool needsMana)
    {
        foreach (var borrowed in new[] { false, true })
        foreach (var seat in Enumerable.Range(0, 4))
        {
            using var game = new TestGame(carol: new(), dave: new());
            var source = (Permanent)game.Place(game.Alice, name);
            if (borrowed) game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
            var player = game.Players[seat];
            if (needsMana) game.AddMana(player, "1");
            var ability = ManaOf(source);

            var offered = Offers(game, player, source);
            var accepted = await Tap(game, player, source, ability);

            Assert.Equal(offered, accepted);
            Assert.Equal(player == (borrowed ? game.Carol : game.Alice), accepted);
        }
    }

    // The plan's bound: asking costs a list lookup and reference comparisons, and no string unless refused.
    [Theory]
    [InlineData("Forest", false)]
    [InlineData("Forest", true)]
    // CR 613.1d — a warm check reads the cached type line without copying the full characteristics.
    [InlineData("Wastes", false)]
    public void APermittedManaCheckKeepsTheAllocationBound(string name, bool borrowed)
    {
        using var game = new TestGame(carol: new());
        var land = (Permanent)game.Place(game.Alice, name);
        if (name == "Wastes") game.Enter(game.Alice, "Leyline of the Guildpact");
        if (borrowed) game.Services.Effects.Register(ControlEffects.Gain(land, game.Carol));
        var player = borrowed ? game.Carol : game.Alice;
        var ability = name == "Wastes"
            ? EffectiveManaAbilities.For(land, game.Services.Effects).First(a => a is ManaAbility { GivenBy: not null })
            : ManaOf(land);
        Assert.True(ManaAbilityActivator.Allows(ability, player));
        const int checks = 4096;
        var best = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < checks; i++) _ = ManaAbilityActivator.Allows(ability, player);
            best = Math.Min(best, (GC.GetAllocatedBytesForCurrentThread() - before) / checks);
        }
        output.WriteLine($"{name}{(borrowed ? " (borrowed)" : "")}: {best} bytes/check");
        Assert.Equal(0, best);
    }

    // CR 605.3a — the refused action is an action that did not happen, and a person is asked again.
    [Fact]
    public async Task AHumansRefusedManaCommandLeavesTheSamePrompt()
    {
        // Gloomlake Verge: "{T}: Add {U}." and "{T}: Add {B}. Activate only if you control an Island or a Swamp."
        var t = LiveTable.Create(new Seat(Battlefield: ["Gloomlake Verge"]), new Seat());
        var verge = t.In(t.Alice, ZoneType.Battlefield, "Gloomlake Verge");
        var step = 0;
        var phases = new List<Majik.Core.StateMachine.StepStateType?>();
        var poolAtTheNextPrompt = -1;
        await t.RunAsync(maxTurns: 1, alice: p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            phases.Add(t.Facade.CurrentPhase);
            switch (step++)
            {
                case 0:
                    t.Facade.SubmitAsync(new ActivateManaAbilityCommand(verge.InstanceId, "B")
                        { PlayerId = p.PlayerId }).IsFaulted.Should().BeTrue();
                    return new ActivateManaAbilityCommand(verge.InstanceId, "U");
                case 1: poolAtTheNextPrompt = t.Alice.ManaPool.Blue; return null;
                default: return null;
            }
        });

        t.Problems.Should().BeEmpty();
        phases.Take(2).Should().AllBeEquivalentTo(phases[0], "the refusal did not pass priority");
        poolAtTheNextPrompt.Should().Be(1, "the second command in the same window made {U}");
    }
}
