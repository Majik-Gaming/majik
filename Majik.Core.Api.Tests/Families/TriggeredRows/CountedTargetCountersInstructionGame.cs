using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CountedTargetCountersInstructionGame : TriggerInstructionGame
{
    private static readonly ConditionalWeakTable<TestGame, Permanent[]> Targets = new();

    internal const string Fixed = "put two +1/+1 counters on each of up to three target creatures";

    internal override string Id => "counted-target-counters";

    internal override IReadOnlyList<string> Words =>
        ["put a +1/+1 counter on each of up to X target creatures you control, where X is the number of Gates you control", Fixed];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var targets = Enumerable.Range(0, 3).Select(_ => TriggerEventGame.Creature(game, you)).ToArray();
        Targets.Add(game, targets);
        if (words != Fixed)
            for (var i = 0; i < 2; i++)
                game.Place(you, (Card)DefinitionBuild.Build(
                    CardDefinition.Land("Fixture Gate").WithSubtype(CardSubtype.Gate).Build(), you));
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, words == Fixed ? 3 : 2), (request.MinTargets, request.MaxTargets));
            Assert.All(targets, target => Assert.Contains(target, request.LegalCandidates));
            return [targets[0], targets[1]];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => times =>
    {
        var targets = Targets.GetValue(game, _ => throw new InvalidOperationException("Targets were not arranged."));
        var placed = words == Fixed ? times * 2 : times;
        Assert.Equal(placed, targets[0].Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(placed, targets[1].Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, targets[2].Counters.Count(CounterType.PlusOnePlusOne));
    };
}
