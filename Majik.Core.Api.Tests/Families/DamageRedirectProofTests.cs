using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Baseline() => Baseline(DamageRedirectSpellGame.Id);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_ControlChange() => Sweep(DamageRedirectSpellGame.Id, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Multiplayer() => Sweep(DamageRedirectSpellGame.Id, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Copy() => Sweep(DamageRedirectSpellGame.Id, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Countered() => Countered(DamageRedirectSpellGame.Id);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_RestInPeace() => RestInPeace(DamageRedirectSpellGame.Id);
}

public sealed partial class SimpleActivationProofTests
{
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Baseline() => Sweep(DamageRedirectSpellGame.Id, Variant.Plain);

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_ControlChange() => Sweep(DamageRedirectSpellGame.Id, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Multiplayer() => Sweep(DamageRedirectSpellGame.Id, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Copy() => Sweep(DamageRedirectSpellGame.Id, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_SourceLeaves() =>
        Proof.Sweep(DamageRedirectSpellGame.Id, Variant.Plain, (name, _) => Changed(name, "return"), output);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = DamageRedirectSpellGame.Id)]
    public Task DamageRedirection_Unpreventable() =>
        new DamageFInAGameTests().PariahRedirectsUnpreventableDamageAndKeepsItsSource(4);
}
