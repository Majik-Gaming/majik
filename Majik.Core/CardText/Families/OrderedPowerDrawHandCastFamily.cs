using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>Read the greatest-power draw and the optional cast that follows it (CR 121.2, 608.2c, 608.2g).</summary>
public sealed class OrderedPowerDrawHandCastFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "ordered-power-draw-hand-cast";
    private const string DrawText = "Draw cards equal to the greatest power among creatures you control.";
    private const string CastPrefix = "You may cast a spell with mana value ";
    private const string CastSuffix = " or less from your hand without paying its mana cost.";
    private const string DrawLine = "draw";
    private const string CastLine = "cast;";

    private static readonly EffectDef.Draw Draw = new(new QuantityDef.InView(Quantity.GreatestPower(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl))));

    public OrderedPowerDrawHandCastFamily()
        : base(FamilyName, "CR 118.9", "CR 121.2", "CR 601.3e", "CR 608.2c", "CR 608.2g", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349031544" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if ((text != DrawText && !text.StartsWith(CastPrefix, StringComparison.Ordinal))
            || card is not { Faces.Count: 0, Layout: null or "normal" } || !LineText.HasOneFace(card)
            || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            || printed.Source?.Lines is not [_, { Face: null } draw, { Face: null } cast]
            || !LineText.IsUnconditional(draw) || !LineText.IsUnconditional(cast)
            || draw.RecordText != DrawText || !TryReadBound(cast.RecordText, out var maximum)) return null;

        return new(Name, printed.Number == draw.Number ? DrawLine : CastLine + Format(maximum));
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        if (reading.Parameters == DrawLine) return DrawText;
        return CastBound(reading.Parameters, out var maximum) ? CastPrefix + Format(maximum) + CastSuffix : null;
    }

    public override SpellDef? DefineSpell(LineReading reading) =>
        ReadEffect(reading) is { } effect ? new(default, effect) : null;

    internal static bool CanCompose(EffectDef first, EffectDef second) =>
        first == Draw && second is EffectDef.CastFromHandForFree;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets.Count != 0 || spell.Effect != Draw && spell.Effect is not EffectDef.CastFromHandForFree
            && (spell.Effect is not EffectDef.Sequence { Steps: [var first, var second] } || !CanCompose(first, second)))
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {source})", [.. writer.Namespaces])
            : null;
    }

    private static EffectDef? ReadEffect(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        if (reading.Parameters == DrawLine) return Draw;
        return CastBound(reading.Parameters, out var maximum) ? new EffectDef.CastFromHandForFree(maximum) : null;
    }

    private static bool CastBound(string parameters, out int maximum)
    {
        maximum = 0;
        return parameters.StartsWith(CastLine, StringComparison.Ordinal)
            && TryReadNumber(parameters.AsSpan(CastLine.Length), out maximum);
    }

    private static bool TryReadBound(string text, out int value)
    {
        value = 0;
        return text.Length > CastPrefix.Length + CastSuffix.Length
            && text.StartsWith(CastPrefix, StringComparison.Ordinal) && text.EndsWith(CastSuffix, StringComparison.Ordinal)
            && TryReadNumber(text.AsSpan(CastPrefix.Length, text.Length - CastPrefix.Length - CastSuffix.Length), out value);
    }

    private static bool TryReadNumber(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && value < int.MaxValue && text.SequenceEqual(Format(value));

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
}
