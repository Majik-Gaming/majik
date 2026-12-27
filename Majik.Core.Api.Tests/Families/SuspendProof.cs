using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

public sealed class SuspendProof : WholeLineProof<SuspendKeywordFamily>
{
    private const string Fixture = "Suspend Fixture";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Sorcery", Layout = "normal", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        var (_, mana) = SuspendOracleParser.ReadParameters(node.Parameters)!.Value;
        scene.Game.AddMana(scene.You, mana);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Sorcery(Fixture, "")
            .Spell(static _ => { }, new EffectDef.GainLife(new QuantityDef.Fixed(3)));
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        var card = (Card)game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);

        var cost = PrintedCastCosts.Suspend(card);
        if (cost is null) return;

        (await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: cost))).Should().BeTrue();
        scene.Facts["counters"] = card.SuspendTimeCounters;
        scene.Facts["paid"] = you.ManaPool.IsEmpty;
        card.Zone.Should().Be(ZoneType.Exile);
        game.Script(you).QueueYesNo(true);
        for (var upkeep = 1; upkeep <= cost.TimeCounters; upkeep++)
        {
            game.SetTurn(you, turn: upkeep * 2 + 1);
            await game.BeginStepAsync(StepStateType.Upkeep);
            card.SuspendTimeCounters.Should().Be(upkeep == cost.TimeCounters ? null : cost.TimeCounters - upkeep);
        }
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (count, _) = SuspendOracleParser.ReadParameters(node.Parameters)!.Value;
        scene.Facts.GetValueOrDefault("counters").Should().Be(count);
        scene.Facts.GetValueOrDefault("paid").Should().Be(true);
        after[0].Life.Should().Be(before[0].Life + 3);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (count, mana) = SuspendOracleParser.ReadParameters(node.Parameters)!.Value;
        yield return node with { Parameters = SuspendOracleParser.Parameters(count + 1, mana) };
        yield return node with { Parameters = SuspendOracleParser.Parameters(count, "{1}" + mana) };
        yield return node with { Parameters = SuspendOracleParser.Parameters(0, mana) };
        yield return node with { Parameters = SuspendOracleParser.Parameters(count, "{X}") };
    }
}
