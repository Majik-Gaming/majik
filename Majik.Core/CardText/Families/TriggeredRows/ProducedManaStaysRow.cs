using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Mana made by this instruction alone survives for the turn (CR 106.4, 500.5, 514.2).</summary>
internal sealed partial class ProducedManaStaysRow : TriggerInstructionRow
{
    private const string Add = "add ";
    private const string AnyColor = "one mana of any color";
    private const string Retention = ". Until end of turn, you don't lose this mana as steps and phases end";
    private static readonly Seq<ManaColor> Colors = Seq.Of(ManaColor.White, ManaColor.Blue, ManaColor.Black,
        ManaColor.Red, ManaColor.Green);

    // These are literal outputs. Variable amounts and mana-spending clauses need their own readings.
    [GeneratedRegex(@"\A(?:\{[WUBRGC]\})+\z", RegexOptions.CultureInvariant)]
    private static partial Regex FixedSymbols();

    internal override string Id => "produced-mana-stays";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Attack;
    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.AddFixedMana { Lasts: ManaDuration.Turn } or EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Turn };
    internal override bool Matches(EffectDef effect) => effect switch
    {
        EffectDef.AddFixedMana { Lasts: ManaDuration.Turn } fixedMana => FixedSymbols().IsMatch(fixedMana.Mana),
        EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Turn } choice => choice.Colors == Colors,
        _ => false,
    };
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text.AsSpan();
        if (words.Length <= Add.Length + Retention.Length || !words.StartsWith(Add, StringComparison.Ordinal)
            || !words.EndsWith(Retention, StringComparison.Ordinal)) return null;
        var output = words[Add.Length..^Retention.Length];
        if (output.SequenceEqual(AnyColor)) return new EffectDef.AddManaOfChosenColor(Colors, ManaDuration.Turn);
        return FixedSymbols().IsMatch(output) ? new EffectDef.AddFixedMana(output.ToString(), ManaDuration.Turn) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect)
        ? Add + (effect is EffectDef.AddFixedMana fixedMana ? fixedMana.Mana : AnyColor) + Retention
        : null;
}
