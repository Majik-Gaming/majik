using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"End the turn." (CR 725.1).</summary>
internal sealed class EndTurnSpellRow : ListedSpellRow
{
    private const string Words = "end the turn";

    private static readonly IReadOnlyList<Instruction> List =
        [new(Words, null, static _ => new EffectDef.EndThePeriod(EndedPeriod.Turn))];

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override bool JoinsSteps => true;

    internal override string Id => "end-turn";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("End the turn", StringComparison.Ordinal);
}
