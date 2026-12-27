using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class LesserSharedTypeCastSecondEffects : ISecondEffectGames
{
    private const string Head = LesserSharedTypeCastInAGameTests.Head;
    private const string Words = LesserSharedTypeCastInAGameTests.Instruction;
    private const string Reader = TriggeredLineFamily.FamilyName;
    private const string Role = "operand/private hand cast";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("announced mana value", ReadTime.Event,
            nameof(LesserSharedTypeCastInAGameTests.ACompletedFreeCastCountsEvenWhenBothSpellsAreCountered), [4]),
        Game("announced card types", ReadTime.Event,
            nameof(LesserSharedTypeCastInAGameTests.ACompletedFreeCastCountsEvenWhenBothSpellsAreCountered), [4]),
        Game("zone identity", ReadTime.Resolve,
            nameof(LesserSharedTypeCastInAGameTests.ReplacingTheHandObjectBeforeTheAnswerMakesTheToken), []),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string test, object[] row) =>
        new(new(Reader, Role, property, time), LesserSharedTypeCastInAGameTests.Baral,
            $"family:{Reader}(watched-event;{Head}^ {Words.Replace(',', '^')}.)", "ability[0].Effect",
            (EffectDef.CastLesserSharedTypeFromHand)TriggerProductGame.Frame(Head, Words).Effect,
            typeof(LesserSharedTypeCastInAGameTests), test, row, ["Lightning Bolt", "Beast Within"]);
}
