using Majik.Core.Definitions;
using Majik.Core.Services;
using static Majik.Core.Api.Tests.Families.CopyTriggeringCastInAGameTests;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CopyTriggeringCastSecondEffects : ISecondEffectGames
{
    private static readonly string Citation = $"family:triggered(watched-event;Flurry — {Head}^ {Instruction.Replace(',', '^')}.)";
    private static readonly EffectDef InstructionNode = new EffectDef.CopyTriggeringCastOrDraw(
        new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.MayChooseNew),
        new EffectDef.Draw(QuantityDef.Of(1)));

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("retargeting", nameof(CopyTriggeringCastInAGameTests.TheCopyStartsWithTheRevisedTargetAndMayChooseAnother), [4], ["Shock", "Grizzly Bears"]),
        Game("copy prohibition", nameof(CopyTriggeringCastInAGameTests.AnUncopiableTargetedSpellDrawsOnceEvenIfCountered), [4, true], ["Counterspell", "Grizzly Bears"]),
        Game("last known information", nameof(CopyTriggeringCastInAGameTests.ACounteredXSpellIsStillCopiedByTheControllerOfTheWaitingTrigger), [4],
            ["Blaze", "Counterspell", "Keiga, the Tide Star", "Murder"]),
        Game("chosen mode", nameof(CopyTriggeringCastInAGameTests.AModalCastUsesTheChosenModeAndTheBotRetargetsToAnOpponent), [4], ["Abrade", "Grizzly Bears", "Wind Drake"]),
        Game("additional firings", nameof(CopyTriggeringCastInAGameTests.VeyranMakesIndependentFiringsAndFlyingAndVigilanceStillApply), [4, true],
            ["Veyran, Voice of Duality", "Shock", "Grizzly Bears"]),
    ];

    private static SecondEffectGame Game(string property, string method, object[] row, string[] helpers) =>
        new(new("triggered", "operand/triggering cast", property, ReadTime.Resolve), CardName, Citation, "ability[0].Effect",
            InstructionNode, typeof(CopyTriggeringCastInAGameTests), method, row, helpers);
}
