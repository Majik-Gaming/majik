using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string KeywordActions = "keyword-action";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = KeywordActions)]
    public Task KeywordActions_Baseline() =>
        ProofRunner.For(Proof).Baseline(new LineReading(SimpleActivationFamily.FamilyName,
            $"{KeywordActions};{{3}}: This creature connives."));

    [Theory]
    [InlineData("Venture into the dungeon")]
    [InlineData("You take the initiative")]
    public async Task AKeywordActionProofDistinguishesVentureFromTakingTheInitiative(string words)
    {
        var runner = ProofRunner.For(Proof);
        var reading = new LineReading(SimpleActivationFamily.FamilyName, $"{KeywordActions};{{3}}: {words}.");
        await runner.Baseline(reading);
        var other = words == "Venture into the dungeon" ? "You take the initiative" : "Venture into the dungeon";
        var mutant = Assert.Single(runner.Mutations(reading).OfType<LineReading>(),
            candidate => candidate.Parameters == $"{KeywordActions};{{3}}: {other}.");
        Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    [Theory]
    [InlineData("Goad target creature.", "Goad target creature an opponent controls.")]
    [InlineData("Until your next turn, target creature an opponent controls can't be blocked. Goad that creature.",
        "Goad target creature an opponent controls.")]
    [InlineData("Until your next turn, target creature an opponent controls can't be blocked. Goad that creature.",
        "Until your next turn, target creature can't be blocked. Goad that creature.")]
    [InlineData("If this creature is suspected, put a +1/+1 counter on it. Otherwise, suspect it.",
        "If this creature is suspected, put two +1/+1 counters on it. Otherwise, suspect it.")]
    [InlineData("If this creature is suspected, put a +1/+1 counter on it. Otherwise, suspect it.", "Suspect this creature.")]
    public async Task DesignationMutantsFailTheGameAssertion(string printed, string changed)
    {
        var original = new LineReading(SimpleActivationFamily.FamilyName, $"{KeywordActions};{{3}}: {printed}");
        var mutant = Assert.Single(Proof.Mutations(original), candidate => candidate.Parameters == $"{KeywordActions};{{3}}: {changed}");
        using var scene = Proof.NewScene();
        Proof.Arrange(original, scene);
        var before = scene.Snapshot();
        Assert.True(await FamilyAudit.AssertionFails(async () =>
        {
            await Proof.Play(mutant, scene);
            Proof.Check(original, scene, before, scene.Snapshot());
        }), mutant.Parameters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatOffenderProofRejectsSwappingTheBranches(bool alreadySuspected)
    {
        var original = new LineReading(SimpleActivationFamily.FamilyName,
            $"{KeywordActions};{{2}}{{B}}: If this creature is suspected, put a +1/+1 counter on it. Otherwise, suspect it.");
        var definition = new SimpleActivationFamily().From(original)!;
        var source = new Affected.ThisObject("this creature");
        // Play the swapped instructions in order. The card-text reader only recognizes the printed branch order.
        var mutant = definition with
        {
            Effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.Conditional(new ConditionDef.SourceSuspected(source, false),
                    new EffectDef.PutCounters(source, CounterType.PlusOnePlusOne, 1)),
                new EffectDef.Conditional(new ConditionDef.SourceSuspected(source, true),
                    new EffectDef.KeywordAction(new KeywordActionKind.Suspect(), source))))
        };
        using var scene = Proof.NewScene();
        var before = scene.Snapshot();
        await Proof.PlayActivation(original, mutant, scene, alreadySuspected);
        Assert.True(await FamilyAudit.AssertionFails(() =>
        {
            Proof.Check(original, scene, before, scene.Snapshot());
            return Task.CompletedTask;
        }));
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = KeywordActions)]
    public Task KeywordActions_ControlChange() => Sweep(KeywordActions, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = KeywordActions)]
    public Task KeywordActions_Multiplayer() => Sweep(KeywordActions, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = KeywordActions)]
    public Task KeywordActions_Copy() => Sweep(KeywordActions, Variant.Copy);
}
