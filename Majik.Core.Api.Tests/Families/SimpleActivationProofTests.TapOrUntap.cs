using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string TapOrUntap = "tap-or-untap";

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TapOrUntap)]
    public Task TapOrUntap_OnThePrintedCard() => Sweep(TapOrUntap, Variant.Plain);
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TapOrUntap)]
    public Task TapOrUntap_UnderAnotherController() => Sweep(TapOrUntap, Variant.ControlChange);
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TapOrUntap)]
    public Task TapOrUntap_AtThreeSeats() => Sweep(TapOrUntap, Variant.ThreeSeats);
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TapOrUntap)]
    public Task TapOrUntap_AsATokenCopy() => Sweep(TapOrUntap, Variant.Copy);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TapOrUntap)]
    public Task TapOrUntap_SourceLeaves() =>
        Proof.Sweep(TapOrUntap, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = TapOrUntap)]
    public async Task TapOrUntap_StunReplacesUntapping()
    {
        var (game, table, source) = Open("Puppet Strings", Variant.Plain);
        using var opened = game;
        var target = (Permanent)game.Place(table.Foe, "Grizzly Bears");
        target.Tap();
        target.Counters.Add(CounterType.Stun);
        game.AddMana(table.You, "CC");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.TapOrUntap });
        game.Script(table.You).QueueTargets([target]);
        game.Script(table.You).QueueChoice(options => [Assert.Single(options, option => Equals(option, "Untap"))]);
        Assert.True(await game.ActivateAsync(table.You, ability));
        await game.ResolveAsync();
        Assert.True(target.IsTapped);
        Assert.Equal(0, target.Counters.Count(CounterType.Stun));
    }
}
