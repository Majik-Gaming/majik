using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DeclarationRequirementSpellGame : BoardSpellGame
{
    internal override string Row => DeclarationRequirementRow.Partition;
    internal override string Words => "target creature attacks this turn if able";

    internal override IEnumerable<string> OtherWords =>
        ["target creature attack this turn if able", "target creature attacks next turn if able",
            "target creature attacks that creature this turn if able"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var piece = DeclarationWitness.Place(game, casters[0]);
        var rival = DeclarationWitness.Place(game, foe);
        var pair = words.StartsWith("target creature blocks ", StringComparison.OrdinalIgnoreCase);
        var all = words.StartsWith("all creatures ", StringComparison.OrdinalIgnoreCase);
        var copies = casters.Count;
        return new Board(() => (pair || all
            ? DeclarationWitness.Blocks(game, rival, piece)
            : DeclarationWitness.Attacks(game, rival, casters[0])).ToString(), copies.ToString())
        {
            Slots = pair ? [new([rival], null), new([piece], null)] : null,
            Chosen = pair ? [] : [all ? piece : rival],
        };
    }
}

internal static class DeclarationWitness
{
    internal static bool Reads(string words) =>
        words.EndsWith(" if able", StringComparison.Ordinal)
        && (words.Contains(" attack", StringComparison.Ordinal) || words.Contains(" blocks ", StringComparison.Ordinal))
        || words.EndsWith(" do so", StringComparison.Ordinal) && words.Contains(" able to block ", StringComparison.Ordinal);

    internal static Permanent Place(TestGame game, Player owner)
    {
        var creature = (Permanent)game.Place(owner, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    internal static int Blocks(TestGame game, Permanent blocker, Permanent attacker) =>
        new BlockRequest(blocker.Controller!, [attacker], [blocker], game.Services.Effects,
            game.Services.AttackRestrictions).RequirementsToObey;

    internal static int Attacks(TestGame game, Permanent attacker, Player foe) =>
        AttackEachCombatInAGameTests.Request(game, attacker.Controller!).RequirementsObeyed(attacker, foe);
}

public sealed partial class InstructionRowProofTests
{
    private const string Requirement = DeclarationRequirementRow.Partition;

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Requirement)]
    public Task DeclarationRequirement_Baseline() => Baseline(Requirement);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Requirement)]
    public Task DeclarationRequirement_ControlChange() => Sweep(Requirement, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Requirement)]
    public Task DeclarationRequirement_ThreeSeats() => Sweep(Requirement, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Requirement)]
    public Task DeclarationRequirement_Copy() => Sweep(Requirement, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Requirement)]
    public Task DeclarationRequirement_Countered() => Countered(Requirement);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Requirement)]
    public Task DeclarationRequirement_RestInPeace() => RestInPeace(Requirement);
}

public sealed partial class SimpleActivationProofTests
{
    private const string Requirement = DeclarationRequirementRow.Partition;

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = Requirement)]
    public Task DeclarationRequirement_Baseline() => Sweep(Requirement, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Requirement)]
    public Task DeclarationRequirement_ControlChange() => Sweep(Requirement, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Requirement)]
    public Task DeclarationRequirement_ThreeSeats() => Sweep(Requirement, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = Requirement)]
    public Task DeclarationRequirement_Copy() => Sweep(Requirement, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Requirement)]
    public Task DeclarationRequirement_SourceLeaves() =>
        Proof.Sweep(Requirement, Variant.Plain, (name, _) => Changed(name, "return"), output);
}
