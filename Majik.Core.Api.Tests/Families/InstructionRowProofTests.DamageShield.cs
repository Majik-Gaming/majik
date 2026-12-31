using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Baseline() => Baseline(DamageShieldWords.Row);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = DamageShieldWords.Row)]
    public Task DamageShield_ControlChange() => Sweep(DamageShieldWords.Row, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Multiplayer() => Sweep(DamageShieldWords.Row, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Copy() => Sweep(DamageShieldWords.Row, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = DamageShieldWords.Row)]
    public Task DamageShield_Countered() => Countered(DamageShieldWords.Row);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = DamageShieldWords.Row)]
    public Task DamageShield_RestInPeace() => RestInPeace(DamageShieldWords.Row);
}
