using System.Globalization;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The optional reveal and its qualification are one instruction (CR 701.20, 608.2c).
/// A scry or surveil before it uses the ordinary library action.</summary>
internal static class OptionalTopRevealWords
{
    internal const string Reveal = ", then you may reveal the top card of your library. If ";
    internal const string Match = " is revealed this way, draw ";
    internal const string NoDraw = ". If you don't draw a card this way, ";

    internal static EffectDef? Read(Phrase phrase, IGrammar grammar, LibraryOperation operation, bool requiresFallback)
    {
        var words = phrase.Text;
        var start = operation == LibraryOperation.Scry ? "scry " : "surveil ";
        if (!words.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return null;
        var reveal = words.IndexOf(Reveal, StringComparison.Ordinal);
        if (reveal <= start.Length || !int.TryParse(words.AsSpan(start.Length, reveal - start.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1) return null;
        var rest = words[(reveal + Reveal.Length)..];
        var match = rest.IndexOf(Match, StringComparison.Ordinal);
        if (match <= 0 || DiscardKind.Read(rest.AsSpan(0, match)) is not { } filter) return null;

        rest = rest[(match + Match.Length)..];
        var fallbackAt = rest.IndexOf(NoDraw, StringComparison.Ordinal);
        if (requiresFallback != (fallbackAt >= 0)) return null;
        var drawWords = fallbackAt < 0 ? rest : rest[..fallbackAt];
        if (CardCount.Read(drawWords) is not { } drawn) return null;

        var draw = new EffectDef.Draw(QuantityDef.Of(drawn));
        EffectDef.RevealTopIf revealStep;
        if (requiresFallback)
        {
            var fallback = new PutCountersEffectFamily().Read(phrase with { Text = rest[(fallbackAt + NoDraw.Length)..] }, grammar);
            if (fallback is not { Who: Affected.ThisObject }) return null;
            revealStep = new(filter, new EffectDef.DrawThen(draw, 1, Otherwise: fallback), fallback);
        }
        else revealStep = new(filter, draw);

        return revealStep with { Before = new EffectDef.LibraryLook(operation, QuantityDef.Of(count)) };
    }

    internal static (int Count, ObjectFilter Filter, int Draws, EffectDef.PutCounters? Fallback)? Shape(
        EffectDef effect, LibraryOperation operation, bool requiresFallback)
    {
        if (effect is not EffectDef.RevealTopIf
            {
                LookFirst: false, MinimumManaValue: 0,
                Before: { Count: QuantityDef.Fixed { Value: var count } } look,
            } reveal || look.Operation != operation || count < 1 || DiscardKind.Words(reveal.Filter) is null) return null;

        if (requiresFallback)
            return reveal is
                {
                    Then: EffectDef.DrawThen { Drawing.Count: QuantityDef.Fixed { Value: var drawCount },
                        MinimumDrawn: 1, Then: null, Otherwise: EffectDef.PutCounters { Who: Affected.ThisObject } fallback },
                } && reveal.Otherwise == fallback && CardCount.Words(drawCount) is not null
                ? (count, reveal.Filter, drawCount, fallback) : null;

        return reveal is { Then: EffectDef.Draw { Count: QuantityDef.Fixed { Value: var draws } }, Otherwise: null }
            && CardCount.Words(draws) is not null ? (count, reveal.Filter, draws, null) : null;
    }

    internal static string? Write(EffectDef effect, LibraryOperation operation, bool requiresFallback, IRenderer? renderer = null)
    {
        if (Shape(effect, operation, requiresFallback) is not { } shape) return null;
        var action = operation == LibraryOperation.Scry ? "scry" : "surveil";
        var words = $"{action} {shape.Count}{Reveal}{DiscardKind.Words(shape.Filter)}{Match}{CardCount.Words(shape.Draws)}";
        return shape.Fallback is null ? words
            : words + NoDraw + PutCountersEffectFamily.RenderActivation(shape.Fallback, renderer!);
    }
}
