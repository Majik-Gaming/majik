using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>The fixed top-of-library instruction shared by spells, triggers and activations (CR 401.4, 701.20).</summary>
internal static partial class LookAndTakePhrase
{
    private const string Look = "Look at the top ";
    private const string Reveal = "Reveal the top ";
    private const string Library = " of your library. You may ";
    private const string From = " card from among them";
    private const string Bottom = "put the rest on the bottom of your library in ";
    private const string Graveyard = "put the rest into your graveyard";
    private const string AnyOrder = "any order";
    private const string RandomOrder = "a random order";

    internal static EffectDef.LookAndTakeToHand? Read(string text, CardEntity? card = null)
    {
        if (text.StartsWith(Single, StringComparison.Ordinal)) return ReadSingle(text);
        var fallback = text.IndexOf(NoHand, StringComparison.Ordinal);
        if (fallback >= 0)
        {
            var session = Grammar.Engine.Start(card);
            var words = text[(fallback + NoHand.Length)..];
            var effect = JoinedInstructionSteps.Trigger.Read(
                new Phrase(words, card) { AsStep = true, Referent = Referent.Source }, session);
            if (session.Targets.Count != 0 || !IsFallback(effect)) return null;
            return ReadPrefix(text[..fallback]) is { } look
                ? look with { OnMiss = effect } : null;
        }
        return ReadPrefix(text);
    }

    private static EffectDef.LookAndTakeToHand? ReadPrefix(string text)
    {
        var reveals = text.StartsWith(Reveal, StringComparison.Ordinal);
        if (!reveals && !text.StartsWith(Look, StringComparison.Ordinal)) return null;
        var start = reveals ? Reveal.Length : Look.Length;
        var end = text.IndexOf(Library, start, StringComparison.Ordinal);
        if (end < 0 || CardCount.Read(text.AsSpan(start, end - start), extended: true) is not int count || count is < 2 or > 10) return null;

        var take = reveals ? "put " : "reveal ";
        var instruction = text.AsSpan(end + Library.Length);
        if (!instruction.StartsWith(take, StringComparison.Ordinal)) return null;
        var kindEnd = instruction.IndexOf(From, StringComparison.Ordinal);
        if (kindEnd <= take.Length || CardKindPhrase.Read(instruction[take.Length..kindEnd].ToString()) is not { } kind
            || !CardKindPhrase.CanWrite(kind)) return null;

        var tail = instruction[(kindEnd + From.Length)..];
        var thatCard = !reveals && tail.StartsWith(" and put that card", StringComparison.Ordinal);
        var hand = reveals ? " into your hand. " : $" and put {(thatCard ? "that card" : "it")} into your hand. ";
        if (!tail.StartsWith(hand, StringComparison.Ordinal)) return null;
        tail = tail[hand.Length..];
        var then = tail.StartsWith("Then ", StringComparison.Ordinal);
        if (then) tail = tail["Then ".Length..];
        var anyOrder = !reveals && tail.EndsWith(AnyOrder, StringComparison.Ordinal);
        var effect = new EffectDef.LookAndTakeToHand(count, kind)
            { Reveals = reveals, AnyOrder = anyOrder, Then = then, ThatCard = thatCard };
        return PrintPrefix(effect) == text ? effect : null;
    }

    internal static string? Print(EffectDef.LookAndTakeToHand effect, IRenderer? renderer = null)
    {
        if (effect.Count == 1) return PrintSingle(effect);
        var prefix = PrintPrefix(effect);
        if (prefix is null || effect.OnMiss is null) return prefix;
        if (!IsFallback(effect.OnMiss)) return null;
        return JoinedInstructionSteps.Trigger.Render(effect.OnMiss, renderer ?? Grammar.Engine.Start()) is { } words
            ? prefix + NoHand + words : null;
    }

    private static string? PrintPrefix(EffectDef.LookAndTakeToHand effect)
    {
        if (effect.Count is < 2 or > 10 || !CardKindPhrase.CanWrite(effect.What)
            || effect.Reveals && (effect.AnyOrder || effect.ThatCard)
            || effect.SingleRest != EffectDef.LookRemainder.Stay || effect.MayMoveSingleRest
            || effect.ThatCardOnMiss || effect.SnowWithoutNoun) return null;
        var kind = CardKindPhrase.Print(effect.What);
        var take = effect.Reveals ? $"put {kind}{From}"
            : $"reveal {kind}{From} and put {(effect.ThatCard ? "that card" : "it")}";
        var rest = effect.Reveals ? Graveyard : Bottom + (effect.AnyOrder ? AnyOrder : RandomOrder);
        var join = effect.Then ? $"Then {rest}" : SliceInfo.Sentence(rest);
        return $"{(effect.Reveals ? Reveal : Look)}{CardCount.Words(effect.Count, extended: true)}{Library}{take} into your hand. {join}";
    }

    // The old activation citation stores just the cost, count and kind rather than the full sentence.
    internal static bool HasLegacyKind(CostSpellFilter kind) => kind is CostSpellFilter.Type or CostSpellFilter.Subtype
        || kind is CostSpellFilter.Either { UsesAnd: false, Left: CostSpellFilter.Type or CostSpellFilter.Subtype } either
            && HasLegacyKind(either.Right);

    internal static string LegacyWords(CostSpellFilter filter) => CostModifierFamily.Print(filter);
}
