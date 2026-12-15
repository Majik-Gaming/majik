using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using static Majik.Core.Api.Tests.Families.BloodthirstLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class BloodthirstProof : WholeLineProof<BloodthirstKeywordFamily>
{
    private const string HostName = "Bloodthirst bearer";
    private const string Outcomes = "bloodthirst counter totals";

    protected override CardEntity Host(LineReading node) => new() { Name = HostName, TypeLine = "Creature" };

    public override string PartitionOf(LineReading node) =>
        node.Parameters == BloodthirstKeywordFamily.Variable ? BloodthirstKeywordFamily.Variable : BloodthirstKeywordFamily.Fixed;

    public override void Arrange(LineReading node, Scene scene) => scene.Facts.Add(Outcomes, new List<int>());

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var builder = CardDefinition.Creature(HostName, "{1}", 2, 2);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);

        var definition = builder.Build();
        var game = scene.Game;
        var source = game.Place(game.Bob, "Grizzly Bears");
        var totals = (List<int>)scene.Facts[Outcomes]!;

        await EnterBearer();
        Deal(game, source, game.Alice, 8);
        await EnterBearer();
        Deal(game, source, game.Bob, 4);
        await EnterBearer();
        Deal(game, source, game.Bob, 5, combat: true);
        await EnterBearer();

        async Task EnterBearer()
        {
            var bearer = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Library);
            await Enter(game, bearer, game.Alice);
            totals.Add(EntryCountersOn(bearer));
        }
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((List<int>)scene.Facts[Outcomes]!).Should().Equal(0, 0, Expected(node.Parameters, 4), Expected(node.Parameters, 9));

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        if (node.Parameters == "X")
        {
            // The first damaged entry alone would pass with a fixed four.
            yield return node with { Parameters = "4" };
            yield break;
        }

        var value = int.Parse(node.Parameters, CultureInfo.InvariantCulture);
        yield return node with { Parameters = (value + 1).ToString(CultureInfo.InvariantCulture) };
        yield return node with { Parameters = "0" };
        yield return node with { Parameters = "X" };
    }
}
