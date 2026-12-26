using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.CardText.Families;

/// <summary>"If it's a combat phase, you may end the combat phase." (CR 608.2d, 725.2), a later instruction of a spell. No
/// card prints it alone, so no family claims it; the joined games play it.</summary>
internal static class EndCombatStepWords
{
    private const string Words = "if it's a combat phase, you may end the combat phase";

    private static readonly EffectDef Step = new EffectDef.EndThePeriod(EndedPeriod.CombatPhase, May: true);

    internal static EffectDef? Read(string words) => words == Words ? Step : null;

    internal static string? Write(EffectDef step) => step == Step ? Words : null;
}
