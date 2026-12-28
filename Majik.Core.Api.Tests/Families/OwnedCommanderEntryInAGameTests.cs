using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class OwnedCommanderEntryInAGameTests
{
    private const string CardName = "Hellkite Courser";
    private const string Partition = OwnedCommanderEntryPartition.Name;
    private const string Family = "line." + TriggeredLineFamily.FamilyName;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task PrintedEntryUsesTheOwnedCommanderAndItsExactReturn(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheAbilityBreaksTheGame(LineReading reading) =>
        Assert.True(await ProofRunner.For(new TriggeredLineProof()).KillsLineRemoval(reading));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOwnedCommanderEntersWithoutCastingAndReturnsAtTheEndStep(int seats)
    {
        using var game = CreateTable(seats);
        await EnterAndCheckReturn(game, () => game.EnterAsync(game.Alice, Fixture(game, Frame())));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAdmittedCardCastsAndUsesTheSameEntryAndReturn(int seats)
    {
        CardPlayability.RefusedIn([CardName], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        using var game = CreateTable(seats);
        var card = (Permanent)game.Place(game.Alice, CardName, ZoneType.Hand);
        game.SetTurn(game.Alice);
        var commander = game.CommandersOf(game.Alice).Single();
        game.AddMana(game.Alice, "1R");
        (await game.CastAsync(game.Alice, commander)).Should().BeTrue();
        await game.ResolveAsync();
        game.Leave(commander, ZoneType.Command);
        game.Game.Commanders.TaxOn(commander, game.Alice).Should().Be(2);

        game.AddMana(game.Alice, "4RR");
        await EnterAndCheckReturn(game, async () =>
        {
            (await game.CastAsync(game.Alice, card)).Should().BeTrue();
            await game.ResolveAsync();
            card.HasEffectiveKeyword("Flying").Should().BeTrue();
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ADeclineOrPreventedEntryLeavesNoHasteOrDelayedReturn(bool preventEntry)
    {
        using var game = CreateTable(2);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        var opening = commander.Ref;
        if (preventEntry)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == commander && move.FromZone == ZoneType.Command && move.ToZone == ZoneType.Battlefield,
                (_, _) => null));
        }
        game.Script(game.Alice).QueueFromPile(options =>
        {
            options.Should().ContainSingle().Which.Should().BeSameAs(commander);
            return preventEntry ? commander : null;
        });

        await game.EnterAsync(game.Alice, CardName);
        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Command);
        commander.Ref.Should().Be(opening);
        commander.HasEffectiveKeyword("Haste").Should().BeFalse();
        game.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task MovingTheCommanderOutAndBackDuringTheOfferInvalidatesIt()
    {
        using var game = CreateTable(2);
        var you = game.Alice;
        var commander = game.CommandersOf(you).Single();
        var opening = commander.Ref;
        game.Script(you).QueueFromPile(options =>
        {
            options.Should().ContainSingle().Which.Should().BeSameAs(commander);
            game.Place(you, commander, ZoneType.Hand);
            game.Place(you, commander, ZoneType.Command);
            return commander;
        });
        await game.EnterAsync(you, Fixture(game, Frame()));
        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Command);
        commander.Ref.Should().NotBe(opening);
        game.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task PartnerChoicesAreOwnedAndInCommandEvenAfterTheSourceLeaves(bool partnerInHand)
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: ["Thrasios, Triton Hero", "Tymna the Weaver"]),
            bob: new(Commanders: ["Isamaru, Hound of Konda"]));
        var you = game.Alice;
        var partner = game.CommandersOf(you)[0];
        var chosen = game.CommandersOf(you)[1];
        var bystander = game.Place(you, "Hill Giant", ZoneType.Command);
        if (partnerInHand) game.Place(you, partner, ZoneType.Hand);
        game.Script(you).QueueFromPile(options =>
        {
            options.Should().BeEquivalentTo(partnerInHand ? [chosen] : new[] { partner, chosen });
            return chosen;
        });

        var source = await game.EnterAsync(you, CardName);
        var sourceObject = source.Ref;
        game.Services.Triggers.PutPendingTriggersOnStack(you);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Battlefield);
        partner.Zone.Should().Be(partnerInHand ? ZoneType.Hand : ZoneType.Command);
        bystander.Zone.Should().Be(ZoneType.Command);
        game.CommandersOf(game.Bob).Single().Zone.Should().Be(ZoneType.Command);
        var delayed = game.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().ContainSingle().Subject;
        delayed.CreationSource.Object.Should().Be(sourceObject);
        delayed.Controller.Should().BeSameAs(you);
        await game.BeginStepAsync(StepStateType.End);
        chosen.Zone.Should().Be(ZoneType.Command);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatChoosesItsOwnCommander()
    {
        using var game = CreateTable(3);
        game.SetTurn(game.Carol);
        await EnterAndCheckReturn(game, () => game.EnterAsync(game.Carol, CardName), game.Carol);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyOffersTheNewControllersCommander()
    {
        using var game = CreateTable(2);
        var original = game.Place(game.Alice, CardName);
        game.Script(game.Bob).QueueFromPile(original);
        await EnterAndCheckReturn(game, async () =>
        {
            var copy = await game.EnterAsync(game.Bob, "Clone");
            CardNames.Current(copy).Display.Should().Be(CardName);
        }, game.Bob);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringKeepsItsControllerAndTheReturnUsesTheCommandersOwner()
    {
        using var game = CreateTable(2);
        var commander = game.CommandersOf(game.Alice).Single();
        var opponent = game.CommandersOf(game.Bob).Single();
        var source = (Permanent)await game.EnterAsync(game.Alice, CardName);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Script(game.Alice).QueueFromPile(commander);
        await game.ResolveAsync();

        source.Controller.Should().BeSameAs(game.Bob);
        commander.Zone.Should().Be(ZoneType.Battlefield);
        opponent.Zone.Should().Be(ZoneType.Command);
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)commander, game.Bob));
        commander.Controller.Should().BeSameAs(game.Bob);
        await game.BeginStepAsync(StepStateType.End);
        game.Alice.Zones.Command.CardsView.Should().ContainSingle().Which.Should().BeSameAs(commander);
    }

    [Fact]
    public async Task ANewIncarnationDoesNotInheritHasteOrTheDelayedReturn()
    {
        using var game = CreateTable(2);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        game.Script(game.Alice).QueueFromPile(commander);
        await game.EnterAsync(game.Alice, Fixture(game, Frame()));
        await game.ResolveAsync();
        var entered = commander.Ref;
        commander.HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Leave(commander, ZoneType.Command);
        await game.EnterAsync(game.Alice, commander);
        commander.Ref.Should().NotBe(entered);
        commander.HasEffectiveKeyword("Haste").Should().BeFalse();
        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var tracked = fork.Game.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().ContainSingle().Subject;
        tracked.About.Named.Should().ContainSingle().Which.Ref.Should().Be(entered);
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.Game.Players[0], 1, StepStateType.PostCombatMain);
            fork.Driver.BeginStep(StepStateType.End);
            await fork.Driver.PriorityRoundAsync();
        }
        ((Card)fork.State.CardMap[commander.InstanceId]).Zone.Should().Be(ZoneType.Battlefield);

        await game.BeginStepAsync(StepStateType.End);

        commander.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    private static async Task EnterAndCheckReturn(TestGame game, Func<Task> enter, Player? controller = null)
    {
        var you = controller ?? game.Alice;
        var commander = (Permanent)game.CommandersOf(you).Single();
        var bystanders = game.Players.Where(player => player != you).SelectMany(game.CommandersOf).ToArray();
        var casts = game.Game.Commanders.CastsFromCommandZone(commander.Ref.CardId, you.Id);
        var offers = 0;
        game.Script(you).QueueFromPile(options =>
        {
            offers++;
            options.Should().ContainSingle().Which.Should().BeSameAs(commander);
            return commander;
        });

        await enter();
        await game.ResolveAsync();

        offers.Should().Be(1);
        commander.Zone.Should().Be(ZoneType.Battlefield);
        commander.HasEffectiveKeyword("Haste").Should().BeTrue();
        bystanders.Should().OnlyContain(card => card.Zone == ZoneType.Command);
        game.Game.Commanders.CastsFromCommandZone(commander.Ref.CardId, you.Id).Should().Be(casts);

        await game.BeginStepAsync(StepStateType.End);

        commander.Zone.Should().Be(ZoneType.Command);
        commander.HasEffectiveKeyword("Haste").Should().BeFalse();
        game.Game.Commanders.TaxOn(commander, you).Should().Be(casts * Majik.Core.Game.CommanderState.TaxPerCast);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override async Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            using var table = CreateTable(2);
            await EnterAndCheckReturn(table, () => table.EnterAsync(table.Alice, Fixture(table, frame)));
        }

        internal override async Task PlayCard(TestGame game, Table table, string card)
        {
            using var commander = CreateTable(game.Players.Count);
            await EnterAndCheckReturn(commander, () => commander.EnterAsync(commander.Alice, card));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("you own", "an opponent owns", StringComparison.Ordinal);
            yield return line.Replace("next end step", "your next end step", StringComparison.Ordinal);
            yield return line.Replace("It gains haste. ", "", StringComparison.Ordinal);
        }
    }

    private static TriggeredAbilityDef Frame() => new(new TriggerDef.EntersSelf("this creature"), new EffectDef.PutOwnedCommander(ZoneType.Battlefield, Optional: true, HasteAndReturn: true));

    private static Card Fixture(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Fixture Courier", "", 2, 4);
        if (frame is not null) definition.WithAbility(frame);
        return (Card)DefinitionBuild.Build(definition.Build(), game.Alice);
    }

    private static TestGame CreateTable(int seats) => new(
        alice: new(Commanders: ["Kari Zev, Skyship Raider"]),
        bob: new(Commanders: ["Isamaru, Hound of Konda"]),
        carol: seats >= 3 ? new(Commanders: ["Thalia, Guardian of Thraben"]) : null,
        dave: seats == 4 ? new(Commanders: ["Ragavan, Nimble Pilferer"]) : null,
        format: GameFormat.Commander);
}
