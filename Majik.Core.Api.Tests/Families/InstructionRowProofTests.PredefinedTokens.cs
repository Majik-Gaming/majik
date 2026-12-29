using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PredefinedTokensSpellGame : BoardSpellGame
{
    internal override string Row => "predefined-tokens";
    internal override string Words => "create five Treasure tokens";
    internal override IEnumerable<string> OtherWords => ["create five Treasure tokens and roll a die", "each player creates a Treasure token"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var tokens = PredefinedTokenWords.Read(words)!;
        return new(() => string.Join(",", game.Players.Select(player => tokens.Tokens(player).Count())),
            string.Join(",", game.Players.Select(player => tokens.Count * casters.Count(caster => caster == player))));
    }
}

public sealed partial class InstructionRowProofTests
{
    private const string PredefinedTokens = "predefined-tokens";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = PredefinedTokens)]
    public Task PredefinedTokens_Baseline() => Baseline(PredefinedTokens);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_ControlChange() => Sweep(PredefinedTokens, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_ThreeSeats() => Sweep(PredefinedTokens, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_Copy() => Sweep(PredefinedTokens, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_Countered() => Countered(PredefinedTokens);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_Replaced() => RestInPeace(PredefinedTokens);
}
