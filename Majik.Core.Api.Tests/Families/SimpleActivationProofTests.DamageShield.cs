using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Baseline() => Sweep(DamageShieldWords.Row, Variant.Plain);

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = DamageShieldWords.Row)]
    public Task DamageShield_ControlChange() => Sweep(DamageShieldWords.Row, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Multiplayer() => Sweep(DamageShieldWords.Row, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Copy() => Sweep(DamageShieldWords.Row, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = DamageShieldWords.Row)]
    public Task DamageShield_SourceLeaves() =>
        Proof.Sweep(DamageShieldWords.Row, Variant.Plain, (name, _) => Changed(name, "return"), output);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Replacement() =>
        Proof.Sweep(DamageShieldWords.Row, Variant.Plain, PlayThroughUnpreventableDamage, output);

    private static async Task PlayThroughUnpreventableDamage(string name, Variant variant)
    {
        foreach (var line in LinesOf(name))
        {
            if (PrintedActivation.Of(line).SharedInstruction?.DamageShield is null) continue;
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            Assert.True(await run.ActivateAsync(run.Ability()!));
            run.CheckPaid();
            await game.ResolveAsync();

            var bus = game.Services.Replacements;
            foreach (var recipient in DamageShieldWords.Stock(game))
            {
                if (DamageFunnel.IntentFor(recipient, 5, source, combat: true) is not { } hit) continue;
                Assert.Equal(5, bus.Apply(hit with { CantBePrevented = true })!.Amount);
            }
            run.Check();
        }
    }
}
