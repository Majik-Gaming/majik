using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReturnCostCardActivationProof : WholeLineProof<ReturnCostCardActivationFamily>
{
    private const string Entrant = "Elvish Visionary";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture",
        TypeLine = "Artifact Creature",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Game.Place(scene.You, Entrant);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var frame = Assert.IsType<ActivatedAbilityDef>(Family.Define(node)!.Value.Single());
        var builder = CardDefinition.Creature(Host(node).Name, "{0}", 1, 1);
        if (!omitLine) builder.WithAbility(frame);
        var game = scene.Game;
        var creature = Assert.Single(scene.You.Zones.Battlefield.CardsView);
        var source = game.Place(scene.You, DefinitionBuild.Build(builder.Build(), scene.You));
        var cost = Assert.IsType<CostDef.Mana>(frame.Costs[0]);
        game.AddMana(scene.You, cost.Cost);

        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } activation)
        {
            Assert.True(await game.ActivateAsync(scene.You, activation));
            Assert.Equal(ZoneType.Graveyard, creature.Zone);
            await game.ResolveAsync();
        }
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.Contains(Entrant, after[0].Battlefield);
        Assert.DoesNotContain(Entrant, after[0].Graveyard);
        Assert.Equal(before[0].Hand.Count + 1, after[0].Hand.Count);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters.Replace("nontoken ", "", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("another ", "a ", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("its owner's", "your", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("next end step", "next upkeep", StringComparison.Ordinal) };
    }
}
