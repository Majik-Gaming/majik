using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string BecomeForm = "become-form";

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = BecomeForm)]
    public Task ANewFormUnderAnotherController() => Sweep(BecomeForm, Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = BecomeForm)]
    public Task ANewFormAtThreeSeats() => Sweep(BecomeForm, Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = BecomeForm)]
    public Task ACopyTakesItsOwnNewForm() => Sweep(BecomeForm, Variant.Copy);

    // CR 113.7a, 400.7: the ability resolves after its source left, and the card that returns is another object.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = BecomeForm)]
    public async Task ASourceThatLeftAndReturnedIsNotChanged()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Opal Acrolith");
        InstructionGame.Wake(game, source);
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()));

        game.Leave(source, ZoneType.Exile);
        var returned = (Permanent)game.Place(game.Alice, "Opal Acrolith");
        InstructionGame.Wake(game, returned);
        await game.ResolveAsync();

        Assert.Equal([CardType.Creature], CurrentCharacteristics.Types(returned));
    }
}
