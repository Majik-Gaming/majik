using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Stack;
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
