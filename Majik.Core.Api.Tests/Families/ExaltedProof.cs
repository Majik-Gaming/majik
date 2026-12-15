using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Every printed count of exalted on a definition-built 0/1 creature that never attacks (the ability is read on any permanent,
/// CR 702.83a). A vanilla creature attacks alone through a real turn: each instance has its own trigger (CR 113.2c, 603.2), nothing
/// changes until it resolves, and each gives +1/+1. A second game declares two attackers, where nothing triggers (CR 506.5).
/// The reader takes a line that is exalted alone, once or more, on a single-face permanent (CR 207.2), in one partition. The
/// per-card games play every card that prints the line, refused ones included, and add another player's lone attacker (CR 603.3a).
/// </summary>
public sealed class ExaltedProof : WholeLineProof<ExaltedKeywordFamily>
{
    private const string HostName = "Exalted Bearer";
    private const string Attacker = "Memnite";
    private const string Companion = "Grizzly Bears";
    private const string CaseKey = "exalted games";
    private static readonly CardEntity Creature = new() { Name = HostName, TypeLine = "Creature" };

    private sealed record ExaltedCase(LineReading Reading, CardDefinition Definition)
    {
        public List<Action> Checks { get; } = [];
    }

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts.Add(CaseKey, new ExaltedCase(node, DefinitionOf(node)));

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var games = (ExaltedCase)scene.Facts[CaseKey]!;
        var definition = omitLine ? CardDefinition.Creature(HostName, "{0}", 0, 1).Build()
            : node == games.Reading ? games.Definition : DefinitionOf(node);
        var instances = int.Parse(games.Reading.Parameters, System.Globalization.CultureInfo.InvariantCulture);

        await AttacksAlone(scene.Game, definition, instances, games.Checks);
        using var second = new Scene();
        await AttacksTogether(second.Game, definition, games.Checks);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var games = (ExaltedCase)scene.Facts[CaseKey]!;
        games.Checks.Should().NotBeEmpty();
        foreach (var check in games.Checks) check();
        // The attack goes to the second seat. The other seats are uninvolved.
        for (var seat = 2; seat < before.Seats.Count; seat++) ScenarioKit.Unchanged(before, after, seat);
    }

    // CR 702.83a, 603.3 — one trigger for each instance, and nothing changes before one resolves.
    private static async Task AttacksAlone(TestGame game, CardDefinition definition, int instances, List<Action> checks)
    {
        var (you, foe) = (game.Alice, game.Bob);
        var host = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var attacker = (Creature)game.Place(you, Attacker);
        var fired = Firings(game, host);
        game.SetTurn(you);
        (int, int)? waiting = null;
        (int, int)? resolved = null;
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            waiting = (attacker.Power, attacker.Toughness);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            resolved = (attacker.Power, attacker.Toughness);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        var life = foe.LifeTotal;
        checks.Add(() =>
        {
            fired.Should().HaveCount(instances, "each instance of exalted triggers separately (CR 113.2c, 603.2)");
            waiting.Should().Be((1, 1), "nothing changes before a trigger resolves (CR 603.3)");
            resolved.Should().Be((1 + instances, 1 + instances), "each instance gives +1/+1 (CR 702.83a)");
            life.Should().Be(20 - 1 - instances, "the pumped creature dealt the combat damage");
            (attacker.Power, attacker.Toughness).Should().Be((1, 1), "the bonus ends in cleanup (CR 514.2)");
        });
    }

    private static async Task AttacksTogether(TestGame game, CardDefinition definition, List<Action> checks)
    {
        var (you, foe) = (game.Alice, game.Bob);
        var host = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var first = (Creature)game.Place(you, Attacker);
        var second = (Creature)game.Place(you, Companion);
        var fired = Firings(game, host);
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(first, foe), new AttackerDeclaration(second, foe)]));

        await game.RunTurnAsync(you);

        var life = foe.LifeTotal;
        checks.Add(() =>
        {
            fired.Should().BeEmpty("neither attacked alone (CR 506.5)");
            life.Should().Be(17);
        });
    }

    /// <summary>The exalted triggers of <paramref name="source"/>, collected as they trigger.</summary>
    internal static List<TriggeredAbility> Firings(TestGame game, ICard source)
    {
        var fired = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Exalted" } trigger && ReferenceEquals(trigger.Source, source))
                fired.Add(trigger);
        });
        return fired;
    }

    private CardDefinition DefinitionOf(LineReading node)
    {
        var builder = CardDefinition.Creature(HostName, "{0}", 0, 1);
        foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);
        return builder.Build();
    }

    /// <summary>One instance more and one fewer: the second prints no line when there was one.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var instances = int.Parse(node.Parameters, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var other in new[] { instances + 1, instances - 1 })
            yield return node with { Parameters = other.ToString(System.Globalization.CultureInfo.InvariantCulture) };
    }
}
