using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Xunit;
using static Majik.Core.Api.Tests.Families.SquadCopiesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class PrintedSquadProof : WholeLineProof<PrintedSquadFamily>
{
    protected override CardEntity Host(LineReading node) =>
        new() { Name = "Squad proof", TypeLine = "Creature", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Creature(Host(node).Name, "{G}", 3, 2);
        if (!omitLine) definition.WithAbility(Assert.Single(Family.Define(node)!.Value));
        var original = Fixture(scene.Game, definition);
        scene.Facts["entrant"] = original;

        // Fund all the printed prices. A changed price must change the actual total paid.
        await Cast(scene.Game, original, omitLine ? [] : [2], "10WWWGGG");
        scene.Facts["paid"] = Assert.IsType<Majik.Core.Spells.Spell>(scene.Game.Services.Stack.Top).TotalManaSpentThisCast;
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var original = Assert.IsAssignableFrom<Permanent>(scene.Facts["entrant"]);
        Assert.Equal(1 + 2 * ManaCost.Parse(node.Parameters).TotalValue, scene.Facts["paid"]);
        Assert.Equal(node.Parameters, Assert.Single(original.SquadPaid).Instance.Price.ToBraceString());
        var tokens = Copies(scene.You, original.Name);
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal(3, token.GetEffectivePower());
            Assert.Equal(2, token.GetEffectiveToughness());
            Assert.True(token.HasEffectiveKeyword("Squad"));
            Assert.Empty(token.SquadPaid);
        });
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        PrintedReadings.Where(other => other.Parameters != node.Parameters);
}
