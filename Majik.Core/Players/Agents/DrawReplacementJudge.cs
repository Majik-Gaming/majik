using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Decides whether the substitute is worth more than a draw, using only the instruction and public state.
/// Both bots use the same verdict through the existing optional-choice channel (CR 121.6a, 704.5b).</summary>
internal static class DrawReplacementJudge
{
    internal static bool SavesFromEmptyLibrary(EffectDef instruction, Permanent source, Player controller, Player drawer) =>
        ProjectDraws(instruction, source, controller, drawer) == 0;

    internal static BotIntent Intent(EffectDef instruction, Permanent source, Player controller, Player drawer)
    {
        var remaining = drawer.Zones.Library.Count;
        var draws = ProjectDraws(instruction, source, controller, drawer);
        var accepts = draws <= remaining && (remaining == 0 ||
            ReferenceEquals(controller, drawer) && draws + instruction.DrawReplacementValue > 1);
        return accepts ? BotIntent.CardAdvantage : BotIntent.BenefitsOpponent;
    }

    private static int ProjectDraws(EffectDef instruction, Permanent source, Player controller, Player drawer) =>
        instruction.CardsTakenFromLibrary(new LibraryTakeProbe(controller, source, 0, null, [], DrawsOnly: true)
        {
            TriggeringPlayer = drawer,
        }, drawer);
}
