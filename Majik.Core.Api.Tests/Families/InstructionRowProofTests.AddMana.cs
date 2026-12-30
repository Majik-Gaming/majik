using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string AddMana = "add-mana";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = AddMana)]
    public Task AddMana_Baseline() => Baseline(AddMana);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = AddMana)]
    public Task AddMana_ControlChange() => Sweep(AddMana, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = AddMana)]
    public Task AddMana_ThreeSeats() => Sweep(AddMana, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = AddMana)]
    public Task AddMana_Copy() => Sweep(AddMana, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = AddMana)]
    public Task AddMana_Countered() => Countered(AddMana);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = AddMana)]
    public Task AddMana_RestInPeace() => RestInPeace(AddMana);
}
