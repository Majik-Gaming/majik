using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ExileCreatedTokensSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Whenever you cast a noncreature spell^ "
        + "create an X/X red Dragon Illusion creature token with flying and haste^ where X is the amount of mana spent to cast that spell. "
        + "Exile that token at the beginning of the next end step.)";

    private static readonly EffectDef.CreateCreatureTokens Batch = new(QuantityDef.Of(1), 0, 0, ManaColor.Red,
        Seq.Of(CardSubtype.Dragon, CardSubtype.Illusion), Seq.Of("Flying", "Haste"))
    {
        BodySize = new QuantityDef.TriggeringCastManaSpent(),
        Fate = new(TokenFateAction.Exile, TokenFateTiming.NextEndStep, TokenFateReference.ThatToken),
    };

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game(new("triggered", "operand/triggering cast payment", "committed mana", ReadTime.Event), "ability[0].Effect.BodySize",
            Batch.BodySize!, nameof(VariableBodyTokensInAGameTests.ACounteredDiscountedCastStillMakesItsPaidBody), [], "Goblin Electromancer"),
        Game(Key("entry replacements"), "ability[0].Effect", Batch,
            nameof(VariableBodyTokensInAGameTests.ZeroPaymentEntersAndDiesUnlessAnEntryCounterKeepsItAlive),
            [true], "Dragonstorm Globe"),
        Game(Key("object identity"), "ability[0].Effect", Batch,
            nameof(VariableBodyTokensInAGameTests.TheStolenEntrantIsExiledAndACopyKeepsTheCreatedSize), [], "Cackling Counterpart"),
        Game(Key("delayed firing"), "ability[0].Effect", Batch,
            nameof(VariableBodyTokensInAGameTests.AnEndStepCastWaitsForTheNextEndStepAndTheDelayedTriggerCanBeAnswered), [true], "Stifle"),
    ];

    private static ReadKey Key(string property) => new("triggered", "created tokens", property, ReadTime.Resolve);

    private static SecondEffectGame Game(ReadKey key, string slot, object node, string method, object[] row, string helper) =>
        new(key, VariableBodyTokensInAGameTests.Hellkite, Citation, slot, node, typeof(VariableBodyTokensInAGameTests), method, row, [helper]);
}
