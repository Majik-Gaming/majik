using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.6a, 608.2h and 120.7: the source of the trigger and the dealer are separate.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class WarstormSurgeInAGameTests
{
    internal const string Surge = "Warstorm Surge";
    private const string Family = "line.triggered";
    private const string Partition = EntryPowerDamagePartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingHasTheEntrantDealItsOwnPower(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheLineOrChangingItsTriggerDealerAmountOrTargetFailsTheProof(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        mutations.Select(mutant => TriggeredLineProof.Line(mutant)).Should().Contain(line =>
            line.Contains("another creature you control", StringComparison.Ordinal))
            .And.Contain(line => line.Contains("an opponent controls", StringComparison.Ordinal))
            .And.Contain(line => line.Contains("its toughness", StringComparison.Ordinal))
            .And.Contain(line => line.Contains("target creature", StringComparison.Ordinal))
            .And.Contain(line => line.Contains("this enchantment deals", StringComparison.Ordinal));
        foreach (var mutant in mutations)
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) => Baseline(game, frame);

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            PlayEntries(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("a creature you control", "another creature you control", StringComparison.Ordinal);
            yield return line.Replace("you control", "an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("its power", "its toughness", StringComparison.Ordinal);
            yield return line.Replace("any target", "target creature", StringComparison.Ordinal);
            yield return line.Replace("it deals", "this enchantment deals", StringComparison.Ordinal);
        }
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Enchantment("Fixture Source", "");
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return PlayEntries(game, game.Alice, game.Bob, source);
    }

    internal static async Task PlayEntries(TestGame game, Player you, Player foe, Permanent source)
    {
        game.Place(you, "Grizzly Bears");
        var damage = game.Record<DamageDealtEvent>();
        var life = foe.LifeTotal;
        game.Enter(foe, "Grizzly Bears");
        game.Enter(you, "Sol Ring");
        var entrant = (Permanent)game.Enter(you, "Grizzly Bears");
        var firing = PendingFrom(game, source).Should().ContainSingle().Which;
        firing.ControllerWhenTriggered.Should().BeSameAs(you);
        firing.TriggeringObject!.Object.Should().Be(entrant.Ref);
        game.Script(you).QueueTargets([foe]);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, 3, 0));
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        var hit = damage.Should().ContainSingle().Which;
        hit.SourceCard.Should().BeSameAs(entrant);
        hit.ExplicitSource!.Object.Should().Be(entrant.Ref);
        hit.TargetPlayer.Should().BeSameAs(foe);
        hit.Amount.Should().Be(5);
        foe.LifeTotal.Should().Be(life - 5);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameCastsWarstormAndItsEntrantDealsDamage(int seats)
    {
        CardPlayability.RefusedIn([Surge], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        using var game = new TestGame(alice: new(Commanders: ["Lathliss, Dragon Queen"]),
            bob: new(Commanders: ["Ghalta, Primal Hunger"]),
            carol: seats == 4 ? new(Commanders: ["Tasigur, the Golden Fang"]) : null,
            dave: seats == 4 ? new(Commanders: ["Aurelia, the Warleader"]) : null,
            format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var source = (Permanent)await ScenarioKit.Cast(game, caster, Surge, "5R");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        await PlayEntries(game, caster, game.Alice, source);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task EachSimultaneousEntryKeepsItsOwnPowerAndTargetThroughTriggerOrdering()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Surge);
        var original = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        IReadOnlyList<Permanent> copies;
        using (game.Game.EnterScope())
            copies = TokenFactory.CreateCopies(original, game.Alice, 2, game.Services.Zones);

        var firings = PendingFrom(game, source);
        firings.Select(firing => firing.TriggeringObject!.Object).Should().Equal(copies.Select(copy => copy.Ref));
        game.Script(game.Alice).QueueTriggerOrder(firings.Reverse().ToArray());
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(copies[1], 3, 0));
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        damage.Select(hit => (hit.ExplicitSource!.Object, hit.Amount, hit.TargetPlayer))
            .Should().Equal((copies[0].Ref, 2, game.Carol), (copies[1].Ref, 5, game.Bob));
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 15, 18);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringControllerChoosesTheTargetAndTheCurrentDealerControllerGetsLifelink()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Surge);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var firing = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
            firing.ControllerWhenTriggered.Should().BeSameAs(game.Alice);
            firing.SourceObject.Should().Be(source.Ref);
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            game.Services.Effects.Register(ControlEffects.Gain(entrant, game.Carol));
            game.Services.Effects.Register(AbilityEffects.Grant(entrant, "Lifelink"));
            return PriorityAction.Pass;
        });
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        var hit = damage.Should().ContainSingle().Which;
        hit.ExplicitSource!.Object.Should().Be(entrant.Ref);
        hit.TargetPlayer.Should().BeSameAs(game.Bob);
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 18, 22);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task OnlyTheCopiedEnchantmentFiresForItsControllersCreature()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, Surge);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        await PlayEntries(game, game.Carol, game.Bob, copy);
        PendingFrom(game, original).Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedOrBlinkedDealerUsesItsExactDeparturePowerAndLifelink(bool returns)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Surge);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        var original = entrant.Ref;
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, 4, 0));
        game.Services.Effects.Register(AbilityEffects.Grant(entrant, "Lifelink"));
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(entrant, ZoneType.Exile);
            game.Leave(source, ZoneType.Exile);
            if (returns) game.Services.Zones.MoveCard(entrant, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            return PriorityAction.Pass;
        });
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        entrant.Ref.Should().NotBe(original);
        if (returns) entrant.GetEffectivePower().Should().Be(2);
        var hit = damage.Should().ContainSingle().Which;
        hit.ExplicitSource!.Object.Should().Be(original);
        hit.Amount.Should().Be(6);
        hit.TargetPlayer.Should().BeSameAs(game.Carol);
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(26, 20, 14);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task PreventionChangesBothTheDamageAndTheDealersLifelink()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Surge);
        var entrant = (Permanent)game.Enter(game.Alice, "Rumbling Baloth");
        game.Services.Effects.Register(AbilityEffects.Grant(entrant, "Lifelink"));
        var shield = new PreventNextNDamageToAnyTargetShield(1);
        game.Services.Replacements.Register(shield);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        var hit = damage.Should().ContainSingle().Which;
        hit.ExplicitSource!.Object.Should().Be(entrant.Ref);
        hit.Amount.Should().Be(3);
        shield.RemainingPool.Should().Be(0);
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(23, 17);
    }

    [Fact]
    public async Task TheOldTargetIsIllegalAfterItBlinksEvenWhenTheSameCardReturns()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Surge);
        var target = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var original = target.Ref;
        game.Enter(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            return PriorityAction.Pass;
        });
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        target.Ref.Should().NotBe(original);
        damage.Should().BeEmpty();
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(-3)]
    public async Task ZeroAndNegativePowerDealNoDamage(int powerChange)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Surge);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        PendingFrom(game, source).Should().ContainSingle();
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, powerChange, 0));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        damage.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ThePrintedTriggerAlsoFiresWhenItsOwnBearerEntersAsACreature()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Surge)!;
        var line = PrintedLines.Of(row).Single(printed => printed.Number == 1);
        var reading = new TriggeredLineFamily().Read(row, line)!;
        var frame = TriggeredLineFamily.Frame(reading)!;
        using var game = new TestGame();
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bearer", "", 3, 5)
            .WithAbility(frame).Build(), game.Alice);
        game.Enter(game.Alice, source);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        var hit = damage.Should().ContainSingle().Which;
        hit.ExplicitSource!.Object.Should().Be(source.Ref);
        hit.Amount.Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingAndStackedNestedForksRetainTheDepartedDealerAndChosenSeat(bool stacked)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Surge);
        var dealer = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        var original = dealer.Ref;
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(dealer, 3, 0));
        game.Script(game.Alice).QueueTargets([game.Carol]);
        using (game.Game.EnterScope())
        {
            if (stacked)
                await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                    game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());
            game.Services.Zones.MoveCardsTo([new(dealer, ZoneType.Exile), new(source, ZoneType.Graveyard)]);
            game.Services.Zones.MoveCard(dealer, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }

        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        foreach (var fork in new[] { child, parent })
        {
            fork.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? fork.Game.Services.Stack.Top!
                : fork.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.TriggeringObject!.Object.Should().Be(original);
            firing.TriggeringObject.Card.Ref.Should().Be(dealer.Ref);
            fork.Game.LastKnown(original)!.Status.Power.Should().Be(5);
            var hits = new List<DamageDealtEvent>();
            fork.Game.Services.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            var hit = hits.Should().ContainSingle().Which;
            hit.ExplicitSource!.Object.Should().Be(original);
            hit.TargetPlayer!.Id.Should().Be(game.Carol.Id);
            hit.Amount.Should().Be(5);
            game.Carol.LifeTotal.Should().Be(20);
        }
        await game.ResolveAsync();
        game.Carol.LifeTotal.Should().Be(15);

        SandboxGame Fork(Majik.Core.Game.Game position)
        {
            ScriptedAgent? caster = null;
            var fork = SandboxGame.From(position.Players, new GameRandom(12), player =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == game.Alice.Id) caster = agent;
                return agent;
            }, position.Services.Stack, position.Services.TurnState, EmbeddedCardRepository.Shared);
            if (!stacked) caster!.QueueTargets([fork.Game.Players.Single(seat => seat.Id == game.Carol.Id)]);
            return fork;
        }
    }

    private static TriggeredAbility[] PendingFrom(TestGame game, Permanent source) =>
        game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>()
            .Where(firing => ReferenceEquals(firing.Source, source)).ToArray();
}
