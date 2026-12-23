using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The proof of <see cref="InstructionSpellFamily"/>'s draw row: an instant whose only instruction is the reading is
/// cast for X = 3, and its controller draws three as it resolves (CR 107.3a, 121.2, 109.5).</summary>
public sealed class InstructionSpellProof : WholeLineProof<InstructionSpellFamily>
{
    private const string Fixture = "Instruction Fixture";
    private const int X = 3;

    public override string PartitionOf(LineReading node) => InstructionSpellFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = "{X}", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Instant(Fixture, "{X}");
        if (!omitLine) definition.Spell(_ => { }, Family.DefineSpell(node)!.Effect);
        var spell = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.AddMana(you, new string('C', X));
        game.Script(you).QueueX(X);
        (await game.CastAsync(you, spell)).Should().BeTrue("the fixture instant is cast");
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(X));
        after[0].Library.Should().Be(before[0].Library - X);
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    /// <summary>Another row, a printed number and the other spellings: none of them is this reading.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "zz;draw X cards" };
        yield return node with { Parameters = "draw;draw a card" };
        yield return node with { Parameters = "draw;draw X card" };
        yield return node with { Parameters = "draw" };
    }
}
