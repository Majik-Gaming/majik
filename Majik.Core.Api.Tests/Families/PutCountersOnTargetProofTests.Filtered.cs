using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PutCountersOnTargetProofTests
{
    private const string Silversmith = "Gavony Silversmith";

    [Fact]
    public async Task AnotherTargetCannotBeTheSource()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var firings = game.Record<StackObjectAddedEvent>();
        var source = (Permanent)await game.EnterAsync(game.Alice, "Sterling Supplier");
        await game.ResolveAsync();

        firings.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().BeEmpty();
        Count(source).Should().Be(0);
    }

    [Theory]
    [InlineData("Kujar Seedsculptor", false)]
    [InlineData("Jade Bearer", true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Filtered)]
    public async Task TheTargetMustStillMeetThePrintedFilter(string card, bool subtypes)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Alice, subtypes ? "Merfolk Branchwalker" : "Hill Giant");
        var source = await game.EnterAsync(game.Alice, card);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
            game.Leave(source, ZoneType.Exile);
            game.Services.Effects.Register(subtypes ? TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(target)
                : ControlEffects.Gain(target, game.Carol));
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Contain(target);
        Count(target).Should().Be(0);
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, false, true)]
    public async Task DistributionHonorsTheOptionalCountAndRechecksEachTarget(int count, bool duplicate, bool loseFirst)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Carol, "Hill Giant");
        var script = game.Script(game.Alice);
        if (duplicate) script.QueueTargets([first, first]);
        script.QueueTargets(new[] { first, second }[..count]);
        var placements = game.Record<CounterAddedEvent>();
        await game.EnterAsync(game.Alice, Silversmith);
        if (loseFirst)
            script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
                game.Leave(first, ZoneType.Exile);
                return PriorityAction.Pass;
            });

        await game.ResolveAsync();

        script.TargetRequestsSeen.Should().HaveCount(duplicate ? 2 : 1)
            .And.OnlyContain(request => request.MinTargets == 0 && request.MaxTargets == 2);
        Count(first).Should().Be(count > 0 && !loseFirst ? 1 : 0);
        Count(second).Should().Be(count == 2 ? 1 : 0);
        placements.Select(e => e.Target).Should().OnlyHaveUniqueItems().And.HaveCount(count - (loseFirst ? 1 : 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Filtered)]
    public async Task EachTargetGetsItsOwnReplacementChoice(int bystanders)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await ScenarioKit.PutReplacement(game, game.Alice, "Hardened Scales");
        for (var i = 0; i < bystanders; i++) game.Place(game.Carol, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Alice, "Hill Giant");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueReplacementOrder(0);
        game.Script(game.Alice).QueueReplacementOrder(1);
        game.Script(game.Alice).QueueTargets([first, second]);
        var placements = game.Record<CounterAddedEvent>();
        await game.EnterAsync(game.Alice, Silversmith);
        await game.ResolveAsync();

        placements.Select(e => e.Target).Should().BeEquivalentTo([first, second]);
        new[] { Count(first), Count(second) }.Should().BeEquivalentTo([3, 4]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkinrenderKillsAtZeroToughnessOrCancelsOppositeCounters(bool positiveCounters)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Carol, positiveCounters ? "Craw Wurm" : "Hill Giant");
        if (positiveCounters) CountersService.Add(target, Plus, 2);
        game.Script(game.Alice).QueueTargets([target]);
        await game.EnterAsync(game.Alice, "Skinrender");
        await game.ResolveAsync();

        target.Zone.Should().Be(positiveCounters ? ZoneType.Battlefield : ZoneType.Graveyard);
        Count(target).Should().Be(0);
        if (positiveCounters) target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
    }

    [Fact]
    public async Task DistributedNegativeCountersCauseOneStateBasedMove()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var artist = (Permanent)game.Place(game.Bob, "Blood Artist");
        var other = (Permanent)game.Place(game.Carol, "Llanowar Elves");
        game.Script(game.Alice).QueueTargets([artist, other]);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var moves = game.Record<CardMovedEvent>();
        var row = EmbeddedCardRepository.Shared.GetByName("The Reaper, King No More")!;
        var reading = PrintedLines.Of(row).Select(line => Reader.Read(row, line.RecordText)).OfType<LineReading>().Single();
        var frame = PutCountersOnTargetFamily.EntersFrame(reading)!;
        var source = CardDefinition.Creature("Fixture", "", 4, 4).WithAbility(frame).Build();
        await game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(source, game.Alice));
        var life = game.Alice.LifeTotal;
        await game.ResolveAsync();

        var deaths = moves.Where(e => e.FromZone == ZoneType.Battlefield && e.ToZone == ZoneType.Graveyard).ToArray();
        deaths.Select(e => e.Card).Should().BeEquivalentTo([artist, other]);
        deaths.Select(e => e.Simultaneous).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
        game.Alice.LifeTotal.Should().Be(life - 2);
    }

    [Theory]
    [InlineData("Cenn's Tactician", "target Soldier creature", true)]
    [InlineData("Dragon Blood", "get 1 +1/+1 counter(s) target creature", false)]
    [InlineData("Hound Tamer // Untamed Pup", "target creature", false)]
    public void PrintedActivatedCountersKeepTheirTargetAndPlayability(string name, string description, bool playable)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var refusal = CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, 3);
        refusal.Count.Should().Be(playable ? 0 : 1);
        CheckFace(card);
        if (card.MdfcState is { BackFaceCharacteristics: not null } faces)
        {
            faces.Transform();
            CheckFace(card);
        }

        void CheckFace(Card face)
        {
            face.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
            var targets = face.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which.TargetRequests;
            var target = targets.Should().ContainSingle().Which;
            (target.Description, target.MinTargets, target.MaxTargets).Should().Be((description, 1, 1));
        }
    }

    [Fact]
    public async Task SimianSimulacrumUnearthsAndTriggersOnce()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        var card = game.Place(game.Alice, "Simian Simulacrum", ZoneType.Graveyard);
        game.AddMana(game.Alice, "11GG");
        game.Script(game.Alice).QueueTargets([target]);
        var unearth = Majik.Core.Keywords.ZoneKeywords.AbilityOf(card, "Unearth");
        unearth.Should().NotBeNull();
        (await game.ActivateAsync(game.Alice, unearth!, [])).Should().BeTrue();
        var stack = game.Record<StackObjectAddedEvent>();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        stack.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().ContainSingle();
        Count(target).Should().Be(2);
    }
}
