using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.57c, 608.2c, 608.2h. Discover and create tapped Treasures
/// for the positive mana value difference in one ordinary spell instruction.</summary>
public sealed class DiscoverTreasureSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "discover-treasure-shortfall";
    private const string Prefix = "Discover ";

    public DiscoverTreasureSpellFamily() : base(FamilyName, "CR 400.7h", "CR 608.2c", "CR 608.2h", "CR 701.57",
        "CR 701.7a", "CR 111.10a")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349775503" };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card is not { Faces.Count: 0, Layout: null or "normal" }
            || !LineText.IsInstantOrSorcery(card) || !text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var end = text.IndexOf('.');
        if (end <= Prefix.Length) return null;
        var printedAmount = text.AsSpan(Prefix.Length, end - Prefix.Length);
        return DiscoverEffectFamily.ReadAmount(printedAmount) is { } amount && text == Printed(amount)
            ? new LineReading(FamilyName, amount.ToString(CultureInfo.InvariantCulture)) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        AmountOf(reading) is { } amount ? Printed(amount) : null;

    public override SpellDef? DefineSpell(LineReading reading) => AmountOf(reading) is { } amount
        ? new SpellDef(default, new EffectDef.Discover(QuantityDef.Of(amount),
            new EffectDef.CreatePredefinedTokens(new QuantityDef.DiscoveredManaValueShortfall(amount),
                PredefinedToken.Treasure, Tapped: true)))
        : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not
            {
                Targets.Count: 0,
                Effect: EffectDef.Discover
                {
                    Amount: QuantityDef.Fixed { Value: var amount },
                    Then: EffectDef.CreatePredefinedTokens
                    {
                        Count: QuantityDef.DiscoveredManaValueShortfall shortfall,
                        Tapped: true, Investigate: false,
                    } tokens,
                },
            } || shortfall.Bound != amount || tokens.Token != PredefinedToken.Treasure
            || DiscoverEffectFamily.ReadAmount(amount.ToString(CultureInfo.InvariantCulture)) is null) return null;

        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }

    private static int? AmountOf(LineReading reading) => reading is { Family: FamilyName, Self: null, Rest: null }
        ? DiscoverEffectFamily.ReadAmount(reading.Parameters) : null;

    private static string Printed(int amount)
    {
        var number = amount.ToString(CultureInfo.InvariantCulture);
        return $"Discover {number}. If the discovered card's mana value is less than {number}, "
            + "create a number of tapped Treasure tokens equal to the difference.";
    }
}
