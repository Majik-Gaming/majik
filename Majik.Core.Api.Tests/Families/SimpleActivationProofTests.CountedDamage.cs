using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    [Trait("ReleaseCohortFiltered", "check")]
    [Theory, InlineData(Variant.Plain), InlineData(Variant.ControlChange), InlineData(Variant.ThreeSeats), InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "damage")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "damage")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "damage")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "damage")]
    public Task CountedDamageAcrossSeats(Variant variant) => Sweep("damage", variant);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = "damage")]
    public Task CountedDamageCanBePrevented() => Proof.Sweep("damage", Variant.Plain, Prevent, output);

    private static async Task Prevent(string name, Variant variant)
    {
        foreach (var line in LinesOf(name).Where(line => CountDamageWords.Read(line) is not null))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            var dealt = game.Record<DamageDealtEvent>();
            var prevented = 0;
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => ReferenceEquals(hit.Source, source), (_, _) => { prevented++; return null; }));

            Assert.True(await run.ActivateAsync(run.Ability()!));
            await game.ResolveAsync();

            Assert.Equal(1, prevented);
            Assert.DoesNotContain(dealt, hit => ReferenceEquals(hit.SourceCard, source));
        }
    }

}
