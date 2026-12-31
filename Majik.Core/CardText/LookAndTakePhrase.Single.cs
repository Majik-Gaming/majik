using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

internal static partial class LookAndTakePhrase
{
    private const string Single = "Look at the top card of your library. ";
    private const string Snow = "If that card is snow";
    private const string IfKind = "If it's ";
    private const string Take = ", you may reveal it and put it into your hand";
    private const string NotTaken = ". If you don't put ";
    private const string IntoHand = " into your hand, ";
    private const string BottomOne = "put it on the bottom of your library";
    private const string GraveyardOne = "put it into your graveyard";
    private const string NoHand = ". If you didn't put a card into your hand this way, ";

    internal static bool HasFallback(string words) =>
        words.StartsWith("look at the top ", StringComparison.OrdinalIgnoreCase)
        && words.Contains(NoHand, StringComparison.Ordinal);

    private static bool IsFallback(EffectDef? effect) => effect is
        EffectDef.Draw { Count: QuantityDef.Fixed }
        or EffectDef.GainLife { Who: null or Drawers.You, Amount: QuantityDef.Fixed }
        or EffectDef.KeywordAction { Action: KeywordActionKind.Proliferate }
        || effect is EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not (null or "it") } } counters
            && counters.Counter == CounterType.PlusOnePlusOne;

    private static EffectDef.LookAndTakeToHand? ReadSingle(string words)
    {
        var comma = words.IndexOf(Take, Single.Length, StringComparison.Ordinal);
        if (comma < 0) return null;
        var condition = words[Single.Length..comma];
        var snow = condition == Snow;
        var filter = snow ? new CostSpellFilter.Supertype(CardSupertype.Snow)
            : condition.StartsWith(IfKind, StringComparison.Ordinal) && condition.EndsWith(" card", StringComparison.Ordinal)
                ? CardKindPhrase.Read(condition[IfKind.Length..^" card".Length]) : null;
        if (filter is null || !CardKindPhrase.CanWrite(filter)) return null;
        var look = new EffectDef.LookAndTakeToHand(1, filter) { SnowWithoutNoun = snow };
        var tail = words[(comma + Take.Length)..];
        if (tail.Length == 0) return look;
        if (!tail.StartsWith(NotTaken, StringComparison.Ordinal)) return null;
        var end = tail.IndexOf(IntoHand, NotTaken.Length, StringComparison.Ordinal);
        if (end < 0) return null;
        var card = tail[NotTaken.Length..end];
        if (card is not ("it" or "the card")) return null;
        var rest = tail[(end + IntoHand.Length)..];
        var may = rest.StartsWith("you may ", StringComparison.Ordinal);
        if (may) rest = rest["you may ".Length..];
        return rest switch
        {
            GraveyardOne => look with { SingleRest = EffectDef.LookRemainder.ToGraveyard,
                MayMoveSingleRest = may, ThatCardOnMiss = card == "the card" },
            BottomOne => look with { SingleRest = EffectDef.LookRemainder.ChosenBottom,
                MayMoveSingleRest = may, ThatCardOnMiss = card == "the card" },
            _ => null,
        };
    }

    private static string? PrintSingle(EffectDef.LookAndTakeToHand effect)
    {
        if (effect is { Reveals: true } or { AnyOrder: true } or { Then: true } or { ThatCard: true } or { OnMiss: not null }
            || !CardKindPhrase.CanWrite(effect.What)
            || effect.SnowWithoutNoun && effect.What is not CostSpellFilter.Supertype { Value: CardSupertype.Snow }) return null;
        var condition = effect.SnowWithoutNoun ? Snow : IfKind + CardKindPhrase.Print(effect.What) + " card";
        var reference = effect.ThatCardOnMiss ? "the card" : "it";
        var may = effect.MayMoveSingleRest ? "you may " : "";
        var rest = effect.SingleRest switch
        {
            EffectDef.LookRemainder.Stay when !effect.MayMoveSingleRest && !effect.ThatCardOnMiss => "",
            EffectDef.LookRemainder.ToGraveyard => NotTaken + reference + IntoHand + may + GraveyardOne,
            EffectDef.LookRemainder.ChosenBottom => NotTaken + reference + IntoHand + may + BottomOne,
            _ => null,
        };
        return rest is null ? null : Single + condition + Take + rest;
    }
}
