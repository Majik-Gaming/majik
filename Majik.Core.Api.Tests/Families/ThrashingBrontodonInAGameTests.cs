using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ThrashingBrontodonInAGameTests
{
    internal const string Brontodon = "Thrashing Brontodon";
    private const string Artifact = "Lotus Petal";
    private const string Enchantment = "Seal of Fire";

    internal static async Task PlayTargets(string name)
    {
        foreach (var targetName in new[] { Artifact, Enchantment })
        foreach (var own in new[] { true, false })
        {
            using var game = new TestGame();
            var target = game.Place(own ? game.Alice : game.Bob, targetName);
            var bystander = game.Place(game.Bob, targetName == Artifact ? Enchantment : Artifact);
            var creature = game.Place(game.Bob, "Grizzly Bears");
            var land = game.Place(game.Bob, "Forest");
            var source = (Permanent)game.Place(game.Alice, name);
            var sacrifices = game.Record<PermanentSacrificedEvent>();
            game.AddMana(game.Alice, "G");

            Assert.True(await game.ActivateAsync(game.Alice, Ability(source), target));

            var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
            Assert.Equal(2, request.LegalCandidates.Count);
            Assert.Contains(target, request.LegalCandidates);
            Assert.Contains(bystander, request.LegalCandidates);
            Assert.Same(source, Assert.Single(sacrifices).SacrificedCard);
            Assert.Equal(ZoneType.Graveyard, source.Zone); // CR 602.2b: costs are paid during activation.
            Assert.Equal(ZoneType.Battlefield, target.Zone);
            Assert.True(game.Alice.ManaPool.IsEmpty);
            var onStack = Assert.IsType<StackActivation>(game.Services.Stack.Top);
            Assert.Same(target, Assert.Single(Assert.Single(onStack.ChosenTargets)));

            await game.ResolveAsync();

            Assert.Equal(ZoneType.Graveyard, target.Zone);
            Assert.All(new[] { bystander, creature, land }, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        }
    }

    [Theory]
    [InlineData(nameof(ChooseTargetsCommand))]
    [InlineData(nameof(ChooseManaCommand))]
    public async Task CancellingAtTargetSelectionOrPaymentLeavesTheBoardAndManaSourceUntouched(string promptKind)
    {
        var table = Position();
        using var game = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Brontodon);
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Forest");
        var target = table.In(table.Bob, ZoneType.Battlefield, Enchantment);
        var sacrifices = new List<PermanentSacrificedEvent>();
        game.EventBus.Subscribe<PermanentSacrificedEvent>(sacrifices.Add);
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(promptKind);

        await table.RunAsync(table.InMain(() => Activate(source)));

        Assert.Empty(table.Problems);
        Assert.Contains(table.Prompts, p => p.ExpectedKinds.Contains(promptKind) && p.ExpectedKinds.Contains(nameof(CancelCastCommand)));
        Assert.Empty(sacrifices);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.False(land.IsTapped);
        Assert.Empty(game.LiveStack.GetAll());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoActivationIsOfferedWithoutOneLegalTargetAndOneMana(bool missingTarget)
    {
        var table = LiveTable.Create(new Seat(Battlefield: missingTarget ? [Brontodon, "Forest"] : [Brontodon]),
            new Seat(Battlefield: missingTarget ? ["Grizzly Bears", "Forest"] : [Enchantment], Graveyard: [Artifact]));
        using var game = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, Brontodon);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        var priority = table.Prompts.Where(p => p.PlayerId == table.Alice.Id && p.LegalActions is not null).ToArray();
        Assert.NotEmpty(priority);
        Assert.All(priority, p => Assert.DoesNotContain(p.LegalActions!.ActivatableAbilities, a => a.PermanentInstanceId == source.InstanceId));
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATargetThatLeavesAndReturnsOrLosesItsTypeIsRecheckedBeforeResolution(bool blink)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, Artifact);
        var original = target.Ref;
        var source = await Pay(game, target);
        if (blink)
        {
            game.Leave(target, ZoneType.Exile);
            game.Enter(game.Bob, target);
            Assert.NotEqual(original, target.Ref);
        }
        else
        {
            var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            CopyEffects.RegisterCopy(game.Services.Effects, target, creature);
            Assert.Equal(original, target.Ref);
            Assert.Equal(CardType.Creature, Assert.Single(game.Services.Effects.EffectiveTypes(target)));
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, target.Zone); // CR 400.7, 608.2b.
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ProtectionFromArtifactsReadsTheSacrificedIncarnation(bool coated, bool sourceLeavesAgain)
    {
        using var game = new TestGame();
        var source = await CastBrontodon(game);
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var blessing = game.Place(game.Bob, "Apostle's Blessing", ZoneType.Hand);
        if (coated) await Coat(game, source);
        var sacrificed = source.Ref;
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source), target));
        var activation = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        Assert.Same(target, Assert.Single(Assert.Single(activation.ChosenTargets)));
        Assert.Same(source, Assert.Single(sacrifices).SacrificedCard);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.NotEqual(sacrificed, source.Ref);
        var snapshot = Assert.IsType<ObjectSnapshot>(game.Game.LastKnown(sacrificed));
        Assert.Equal(coated, snapshot.DamageCharacteristics!.Value.Types.Contains(CardType.Artifact));

        game.AddMana(game.Bob, "1W");
        Assert.True(await game.CastAsync(game.Bob, blessing, target));
        game.Script(game.Bob).QueueChoiceIndex(5); // artifacts, after the five colours
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Bob));

        Assert.Equal(ZoneType.Graveyard, blessing.Zone);
        Assert.Contains(target.Abilities.OfType<ProtectionAbility>(), p => p.Quality == "artifacts");
        Assert.Same(activation, game.Services.Stack.Top);
        if (sourceLeavesAgain)
        {
            game.Enter(game.Alice, source);
            Assert.False(CurrentCharacteristics.HasType(source, CardType.Artifact));
            game.Leave(source, ZoneType.Exile);
        }

        var expected = coated ? ZoneType.Battlefield : ZoneType.Graveyard;
        var fork = GameStateCloner.Clone(game.Players);

        await game.ResolveAsync();

        Assert.Equal(expected, target.Zone); // CR 608.2b, 702.16b.
        Assert.Equal(sourceLeavesAgain ? ZoneType.Exile : ZoneType.Graveyard, source.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Single(sacrifices);
        Assert.Empty(game.Services.Stack.GetAll());

        var forkTarget = fork.CardMap[target.InstanceId];
        var forkChooser = new TargetChooser(fork.PlayerFor(game.Alice), fork.CardMap[source.InstanceId])
            { SourceObject = activation.SourceObject };
        Assert.Equal(ZoneType.Battlefield, forkTarget.Zone);
        Assert.Equal(!coated, TargetEvaluator.StillLegal(Assert.Single(activation.TargetRequests).Spec, forkTarget, null, forkChooser));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectionFromRedReadsTheGreenCopyThatPaidForTheAbility(bool chooseNewTarget)
    {
        using var game = new TestGame();
        var brontodon = await CastBrontodon(game);
        var goblin = (Permanent)game.Place(game.Alice, "Raging Goblin");
        var firewalker = (Permanent)game.Place(game.Bob, "Kor Firewalker");
        await Coat(game, firewalker);
        Assert.True(Protection.IsProtectedFrom(firewalker, goblin));
        CopyEffects.RegisterCopy(game.Services.Effects, goblin, brontodon);
        Assert.Equal(ManaColor.Green, Assert.Single(goblin.GetEffectiveColors()));
        Assert.False(Protection.IsProtectedFrom(firewalker, goblin));
        var sacrificed = goblin.Ref;
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var target = chooseNewTarget ? game.Place(game.Bob, Artifact) : firewalker;

        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(goblin), target));
        var activation = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        Assert.Same(target, Assert.Single(Assert.Single(activation.ChosenTargets)));
        Assert.Same(goblin, Assert.Single(sacrifices).SacrificedCard);
        Assert.Equal(ZoneType.Graveyard, goblin.Zone);
        Assert.Equal(ManaColor.Red, Assert.Single(goblin.GetEffectiveColors()));
        var snapshot = Assert.IsType<ObjectSnapshot>(game.Game.LastKnown(sacrificed));
        Assert.Equal(ManaColor.Green, Assert.Single(snapshot.DamageCharacteristics!.Value.Colors));
        Assert.True(game.Alice.ManaPool.IsEmpty);

        if (chooseNewTarget)
        {
            game.Script(game.Alice).QueueTargets([firewalker]);
            var copy = await OntoTheStack.CopyActivationAsync(game.Services.Stack, activation, game.Alice,
                game.Services.EventBus, game.Context(game.Alice), new AgentDecisions(game.Script));
            Assert.Same(firewalker, Assert.Single(Assert.Single(copy.ChosenTargets)));
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, firewalker.Zone); // CR 608.2b, 702.16b.
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Battlefield, brontodon.Zone);
        Assert.Equal(ZoneType.Graveyard, goblin.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Single(sacrifices);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Fact]
    public async Task IndestructibleArtifactLandIsLegalAndStaysOnTheBattlefield()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Darksteel Citadel");
        await Pay(game, target);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, target.Zone); // CR 702.12b.
    }

    [Fact]
    public async Task RegenerationReplacesOneDestruction()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, Artifact);
        target.AddRegenerationShield();
        await Pay(game, target);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.True(target.IsTapped);
        Assert.Equal(0, target.RegenerationShieldCount);

        await Pay(game, target);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone); // CR 701.19a.
    }

    [Fact]
    public async Task RestInPeaceReplacesBothGraveyardMoves()
    {
        using var game = new TestGame();
        var target = await game.EnterAsync(game.Bob, "Rest in Peace");
        await game.ResolveAsync();

        var source = await Pay(game, target);
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, target.Zone); // CR 614.1.
    }

    [Fact]
    public async Task ANewControllerPaysForTheStolenSourceOnAnotherPlayersTurn()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Brontodon);
        source.ChangeController(game.Carol);
        var target = game.Place(game.Bob, Enchantment);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Alice, "G");
        game.AddMana(game.Carol, "U");
        game.SetTurn(game.Bob);

        Assert.True(await game.ActivateAsync(game.Carol, Ability(source), target));
        Assert.Same(game.Carol, Assert.IsType<StackActivation>(game.Services.Stack.Top).Controller);
        Assert.Same(game.Carol, Assert.Single(sacrifices).SacrificingPlayer);
        Assert.Contains(source, game.Alice.Zones.Graveyard.GetCards());
        Assert.False(game.Alice.ManaPool.IsEmpty);
        Assert.True(game.Carol.ManaPool.IsEmpty);

        await game.ResolveAsync();
        Assert.Contains(target, game.Bob.Zones.Graveyard.GetCards());
    }

    [Fact]
    public async Task ACreatureCopyPaysWithItselfAndAStackCopyCanChooseANewTargetForFree()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Brontodon);
        var receiver = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, receiver, source);
        var target = game.Place(game.Alice, Artifact);
        var newTarget = game.Place(game.Carol, Enchantment);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Bob, "R");

        Assert.True(await game.ActivateAsync(game.Bob, Ability(receiver), target));
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        game.Script(game.Carol).QueueTargets([newTarget]);
        var copy = await OntoTheStack.CopyActivationAsync(game.Services.Stack, original, game.Carol,
            game.Services.EventBus, game.Context(game.Carol), new AgentDecisions(game.Script));
        Assert.Same(game.Carol, copy.Controller);
        Assert.Same(newTarget, Assert.Single(Assert.Single(copy.ChosenTargets)));
        Assert.Same(receiver, Assert.Single(sacrifices).SacrificedCard);

        await game.ResolveAsync();
        Assert.Single(sacrifices);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Graveyard, newTarget.Zone);
    }

    [Fact]
    public async Task PaidStackAndCompletedSnapshotsReplayTheSameDestruction()
    {
        var table = Position();
        using var game = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Brontodon);
        var target = table.In(table.Bob, ZoneType.Battlefield, Enchantment);
        GameSnapshot? pending = null;

        await table.RunAsync(prompt =>
        {
            if (game.LiveStack.Top is StackActivation) pending ??= game.SaveSnapshot();
            return prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == source.InstanceId) == true
                ? Activate(source) : null;
        });

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        using var paused = await Replay(Assert.IsType<GameSnapshot>(pending));
        Assert.Contains(paused.Alice.Zones.Graveyard.GetCards(), c => c.Name == Brontodon);
        var activation = Assert.IsType<StackActivation>(paused.LiveStack.Top);
        Assert.Same(paused.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == Enchantment),
            Assert.Single(Assert.Single(activation.ChosenTargets)));
        using var completed = await Replay(game.SaveSnapshot());
        Assert.Empty(completed.LiveStack.GetAll());
        Assert.Contains(completed.Bob.Zones.Graveyard.GetCards(), c => c.Name == Enchantment);

        static Task<GameFacade> Replay(GameSnapshot snapshot) =>
            GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task ReplayReconstructsTheDepartedArtifactSourceAndTheProtectionResponse()
    {
        static LiveTable Start()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [Brontodon], Battlefield: ["Liquimetal Coating", "Forest", "Forest", "Forest", "Forest"]),
                new Seat(Hand: ["Apostle's Blessing"], Battlefield: ["Memnite", "Plains", "Plains"]));
            table.KeepOpeningHands = true;
            table.PreferNames.Add("Artifacts");
            return table;
        }

        var table = Start();
        using var game = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Hand, Brontodon);
        var sourceCoating = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Liquimetal Coating");
        var target = table.In(table.Bob, ZoneType.Battlefield, "Memnite");
        var blessing = table.In(table.Bob, ZoneType.Hand, "Apostle's Blessing");
        GameSnapshot? pending = null;

        var announce = table.InMain(() => LiveTable.Cast(source), () =>
        {
            table.TargetOrder.Enqueue(source.InstanceId);
            return Activate(sourceCoating);
        }, () =>
        {
            table.TargetOrder.Enqueue(target.InstanceId);
            return Activate(source);
        });
        await table.RunAsync(prompt =>
        {
            if (game.LiveStack.Top is StackActivation && blessing.Zone == ZoneType.Graveyard)
                pending ??= game.SaveSnapshot();
            return announce(prompt);
        }, _ =>
        {
            if (source.Zone != ZoneType.Graveyard || game.LiveStack.Top is not StackActivation || blessing.Zone != ZoneType.Hand)
                return null;
            table.TargetOrder.Enqueue(target.InstanceId);
            return LiveTable.Cast(blessing);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(pending);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        using var completed = await GameFacade.FromSnapshot(game.SaveSnapshot(), () => Start().Facade).WaitAsync(HangGuard.Bound);
        Assert.Empty(completed.LiveStack.GetAll());
        Assert.Contains(completed.Alice.Zones.Graveyard.GetCards(), c => c.Name == Brontodon);
        Assert.Contains(completed.Bob.Zones.Battlefield.GetCards(), c => c.Name == "Memnite");
        using var paused = await GameFacade.FromSnapshot(pending, () => Start().Facade).WaitAsync(HangGuard.Bound);
        var activation = Assert.IsType<StackActivation>(paused.LiveStack.Top);
        var departed = Assert.IsType<ObjectSnapshot>(paused.Alice.Game!.LastKnown(activation.SourceObject!.Value));
        Assert.Contains(CardType.Artifact, departed.DamageCharacteristics!.Value.Types);
        var protectedTarget = Assert.Single(paused.Bob.Zones.Battlefield.GetCards(), c => c.Name == "Memnite");
        Assert.Contains(protectedTarget.Abilities.OfType<ProtectionAbility>(), p => p.Quality == "artifacts");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACompleteCommanderDeckIsAdmittedByTheProductionFacade(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        DeckListEntry[] deck = [new("Ghalta, Primal Hunger", 1, IsCommander: true), new(Brontodon, 1), new("Forest", 98)];
        Assert.Empty(DeckCheck.Problems(deck, [], GameFormat.Commander, repository, seats));
        var setup = Enumerable.Range(1, seats).Select(i => SeatSetup.FromDeckList($"Seat {i}", deck, repository)).ToArray();
        using var game = GameFacade.Create(new GameSetup(setup, repository, new GameOptions { Format = GameFormat.Commander }));
        Assert.Equal(seats, game.Seats.Count);
        Assert.All(game.Seats, seat => Assert.Contains(seat.Zones.Library.GetCards(), c => c.Name == Brontodon));
    }

    private static ActivatedAbility Ability(Permanent source) => Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>());

    private static ActivateAbilityCommand Activate(Permanent source) => new(source.InstanceId, Ability(source).Id);
    private static async Task<Permanent> CastBrontodon(TestGame game)
    {
        var source = (Permanent)game.Place(game.Alice, Brontodon, ZoneType.Hand);
        game.AddMana(game.Alice, "1GG");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        return source;
    }

    private static async Task Coat(TestGame game, Permanent target)
    {
        var coating = (Permanent)game.Place(game.Alice, "Liquimetal Coating");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(coating), target));
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasType(target, CardType.Artifact));
    }


    private static async Task<Permanent> Pay(TestGame game, ICard target)
    {
        var source = (Permanent)game.Place(game.Alice, Brontodon);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source), target));
        return source;
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Brontodon, "Forest"]), new Seat(Battlefield: [Enchantment]));
        table.KeepOpeningHands = true;
        return table;
    }
}
