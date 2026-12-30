using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Add {B}{B}{B}", "add {R} or {G}" and "add one mana of any color" as the instruction of a spell or of a triggered ability.
/// Either uses the stack and can be answered; the mana arrives as it resolves and lasts until the step ends (CR 106.4,
/// 605.1b, 605.5b, 608.2c). Activated abilities and triggers on tapping for mana are mana abilities and are not this row
/// (CR 605.1a, 605.1b). Mana with a spending limit, a longer life or a computed amount has its own reading.
/// </summary>
internal sealed partial class AddManaRow : TriggerInstructionRow
{
    private const string Add = "add ";
    private const string Or = " or ";
    private static readonly Seq<ManaColor> AnyColor = Seq.Of(ManaColor.White, ManaColor.Blue, ManaColor.Black,
        ManaColor.Red, ManaColor.Green);

    [GeneratedRegex(@"\A(?:\{[WUBRGC]\})+\z", RegexOptions.CultureInvariant)]
    private static partial Regex FixedSymbols();

    internal override string Id => "add-mana";
    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.AddFixedMana), InstructionHost.Spell | InstructionHost.Trigger, [Add])
        { OtherRecords = [typeof(EffectDef.AddManaOfChosenColor)] };

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.AddFixedMana { Lasts: ManaDuration.Step } or EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Step };

    internal override bool Matches(EffectDef effect) => Words(effect) is not null;

    // A joined step would need a game of its own.
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Add, StringComparison.OrdinalIgnoreCase)) return null;
        if (FixedManaOutputRow.Read(text[Add.Length..]) is not { } output) return null;
        if (FixedManaOutputRow.IsBundle(output)) return new EffectDef.AddFixedMana(LineText.Symbols(output));
        if (output == FixedManaOutputRow.AnyColor) return new EffectDef.AddManaOfChosenColor(AnyColor);
        if (!FixedManaOutputRow.IsChoice(output)) return null;
        var options = output.Split(Or);
        var colors = new ManaColor[options.Length];
        for (var i = 0; i < options.Length; i++)
            if (ColorOf(options[i]) is { } color) colors[i] = color;
            else return null;
        return new EffectDef.AddManaOfChosenColor(Seq.Of(colors));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => Words(effect);

    private static string? Words(EffectDef effect)
    {
        var printed = effect switch
        {
            EffectDef.AddFixedMana { Lasts: ManaDuration.Step } mana when FixedSymbols().IsMatch(mana.Mana) => mana.Mana,
            EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Step } choice when choice.Colors == AnyColor =>
                FixedManaOutputRow.AnyColorWords,
            EffectDef.AddManaOfChosenColor { Lasts: ManaDuration.Step } choice =>
                FixedManaOutputRow.Print(string.Join(Or, choice.Colors.Select(LetterOf))),
            _ => null,
        };
        return printed is null ? null : Add + printed;
    }

    private static ManaColor? ColorOf(string letter) => letter switch
    {
        "W" => ManaColor.White, "U" => ManaColor.Blue, "B" => ManaColor.Black, "R" => ManaColor.Red,
        "G" => ManaColor.Green, _ => null,
    };

    private static string LetterOf(ManaColor color) => color switch
    {
        ManaColor.White => "W", ManaColor.Blue => "U", ManaColor.Black => "B", ManaColor.Red => "R",
        ManaColor.Green => "G", _ => "?",
    };
}
