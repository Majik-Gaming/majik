using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class SelfEntryOrAttackExileCountPartitionTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = SelfEntryOrAttackExileCountPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedLineAndItsHostileMutations(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task EveryCardCountsAndDealsForTheControllerOfAStolenBearer() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ControlChange, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task EveryCardCountsAndDealsForATokenCopy() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = "each opponent")]
    public Task EveryCardDealsToEachOpponentAtThreeSeats() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ThreeSeats, TriggeredLineProofTests.Plays, output);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatLeftStillDealsTheDamage(LineReading reading)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var source = SelfEntryOrAttackExileCountGame.Fixture(game, game.Alice, reading, TriggeredLineFamily.Frame(reading));
        await SelfEntryOrAttackExileCountGame.Verify(game, game.Alice, reading, source, leaveBeforeEndStep: true);
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ACardReplacedOnItsWayToExileIsNotCounted(LineReading reading)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var first = game.Alice.Zones.Library.GetCards().First();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, first) && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }));
        var source = SelfEntryOrAttackExileCountGame.Fixture(game, game.Alice, reading, TriggeredLineFamily.Frame(reading));
        await SelfEntryOrAttackExileCountGame.Verify(game, game.Alice, reading, source, replaced: 1);
    }
}

internal sealed partial class SelfEntryOrAttackExileCountGame : TriggeredPartitionGame
{
    internal override string Id => SelfEntryOrAttackExileCountPartition.Name;

    [GeneratedRegex(@"with power (\d+) or greater")]
    private static partial Regex Power();

    [GeneratedRegex(@"deals (\d+) damage")]
    private static partial Regex PerCard();

    internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
        Verify(game, game.Alice, printed, Fixture(game, game.Alice, printed, frame));

    internal override Task PlayCard(TestGame game, Table table, string card) =>
        Verify(game, table.You, CardLine(card), table.Put(card));

    private static LineReading CardLine(string card) => FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName)
        .LinesOf(card).Single(line => line.Reading.Parameters.StartsWith(SelfEntryOrAttackExileCountPartition.Name + ";",
            StringComparison.Ordinal)).Reading;

    internal override IEnumerable<string> Mutations(string line)
    {
        yield return line.Replace("enters or attacks", "enters", StringComparison.Ordinal);
        yield return line.Replace("with power 4 or greater", "with power 5 or greater", StringComparison.Ordinal);
        yield return line.Replace("with power 4 or greater", "with power 3 or greater", StringComparison.Ordinal);
        yield return line.Replace("with power 4 or greater", "with power 4 or less", StringComparison.Ordinal);
        yield return line.Replace("deals 2 damage", "deals 3 damage", StringComparison.Ordinal);
        yield return line.Replace("each opponent", "each player", StringComparison.Ordinal);
        yield return line.Replace("until your next end step", "this turn", StringComparison.Ordinal);
        yield return line.Replace("that are still exiled", "that were exiled", StringComparison.Ordinal);
    }

    // The source is the reading's own name, so that the line it was read from is the card it is on; its power is 3.
    internal static Permanent Fixture(TestGame game, Player controller, LineReading printed, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature(printed.Self ?? "Source", "{R}", 3, 3);
        if (frame is not null) definition.WithAbility(frame);
        return (Permanent)DefinitionBuild.Build(definition.Build(), controller);
    }

    /// <summary>
    /// The source enters (or, already on the battlefield, attacks) beside creatures of powers 3 to 7 under its
    /// controller and one of power 6 under an opponent. As many cards as the printed count are exiled, one of them is
    /// played if it is a land, and at the controller's end step each opponent is dealt the printed damage for each card
    /// still in exile.
    /// </summary>
    internal static async Task Verify(TestGame game, Player controller, LineReading printed, Permanent source,
        bool leaveBeforeEndStep = false, int replaced = 0)
    {
        var line = printed.Parameters;
        var minimum = int.Parse(Power().Match(line).Groups[1].Value, CultureInfo.InvariantCulture);
        var perCard = int.Parse(PerCard().Match(line).Groups[1].Value, CultureInfo.InvariantCulture);
        var opponents = game.Players.Where(player => !ReferenceEquals(player, controller)).ToArray();
        var bodies = new[] { 3, 4, 5, 6, 7 };
        foreach (var power in bodies)
            game.Place(controller, new Creature($"Body {power}", "", power, power));
        game.Place(opponents[0], new Creature("Theirs", "", 6, 6));
        game.SetTurn(controller);

        var onBattlefield = source.Zone == ZoneType.Battlefield;
        if (onBattlefield) await Declare(game, controller, opponents[0], source);
        else game.Enter(controller, source);
        var expected = controller.Zones.Battlefield.GetCards().OfType<Creature>().Count(creature => creature.Power >= minimum)
            - replaced;
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        await game.ResolveAsync();
        if (onBattlefield)
            using (game.Game.EnterScope()) LiveAttack.End(controller);

        var exiled = controller.Zones.Exile.GetCards().OfType<Card>().ToArray();
        exiled.Should().HaveCount(expected);
        exiled.Should().OnlyContain(card => ReferenceEquals(card.RuntimeExileCastAllowedCaster, controller));
        var played = 0;
        if (exiled.FirstOrDefault(card => card.CardTypes.Contains(CardType.Land)) is { } land)
        {
            (await game.ActAsync(controller, new PriorityAction.PlayLand(land))).Should().BeTrue();
            played = 1;
        }

        foreach (var (player, before) in life) player.LifeTotal.Should().Be(before, "no damage before the end step");
        if (leaveBeforeEndStep) game.Leave(source, ZoneType.Graveyard);

        // An opponent's end step comes first and is not "your next end step".
        game.SetTurn(opponents[0], StepStateType.PostCombatMain, 2);
        await game.BeginStepAsync(StepStateType.End);
        foreach (var (player, before) in life) player.LifeTotal.Should().Be(before);

        game.SetTurn(controller, StepStateType.PostCombatMain, 3);
        await game.BeginStepAsync(StepStateType.End);
        controller.LifeTotal.Should().Be(life[controller]);
        var damage = (expected - played) * perCard;
        foreach (var opponent in opponents) opponent.LifeTotal.Should().Be(life[opponent] - damage);
        exiled.Where(card => card.Zone == ZoneType.Exile).Should()
            .OnlyContain(card => !ReferenceEquals(card.RuntimeExileCastAllowedCaster, controller));
    }

    private static async Task Declare(TestGame game, Player controller, Player defender, Permanent attacker)
    {
        using var scope = game.Game.EnterScope();
        var script = game.Script(controller);
        script.QueueAttackers(new CombatPlan([new(attacker, defender)]));
        var request = new AttackRequest(controller, [attacker], game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
        var context = new DeclarationContext(controller, script, game.Context(controller),
            game.Services.Effects, game.Services.EventBus);
        var proposal = await AttackDeclaring.RunAsync(request, context, default);
        AttackDeclaring.Commit(proposal, game.Game.BeginCombat(controller), context);
    }
}
