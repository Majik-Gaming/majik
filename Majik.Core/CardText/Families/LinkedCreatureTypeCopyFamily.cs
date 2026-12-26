using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.12, 607.2d, 601.2i, 707.10. An ordinary enchantment's entry choice
/// links a mandatory cast trigger that copies its triggering spell with the same targets.</summary>
public sealed class LinkedCreatureTypeCopyFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "linked-creature-type-copy";

    internal const string ChooseType = "As this enchantment enters, choose a creature type.";
    internal const string CopySpell = "Whenever you cast a spell of the chosen type, copy that spell.";

    private const string Choice = "choose-type";
    private const string Copy = "copy-spell";

    private static readonly AsEntersChoiceDef Setter = new();
    private static readonly TriggeredAbilityDef Copier = new(new TriggerDef.SpellCastOfChosenCreatureType(),
        new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep));

    public LinkedCreatureTypeCopyFamily() : base(FamilyName, "CR 614.12", "CR 607.2d", "CR 601.2i", "CR 707.10")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349650171" };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var part = text switch { ChooseType => Choice, CopySpell => Copy, _ => null };
        if (part is null || printed.Face is not null || !LineText.IsA(card, "Enchantment") || !LineText.HasOneFace(card)
            || card is not { Faces.Count: 0, Layout: null or "normal" }) return null;

        var lines = PrintedLines.Of(card).Where(LineText.IsUnconditional).ToArray();
        return lines.Count(line => line.Text.Contains("choose a creature type", StringComparison.OrdinalIgnoreCase)) == 1
            && lines.Any(line => line.Text == ChooseType)
            && lines.Any(line => line.Text == CopySpell)
            ? new LineReading(FamilyName, part) : null;
    }

    protected override string? PrintLine(LineReading reading) => reading switch
    {
        { Family: FamilyName, Parameters: Choice, Self: null, Rest: null } => ChooseType,
        { Family: FamilyName, Parameters: Copy, Self: null, Rest: null } => CopySpell,
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) => PrintLine(reading) switch
    {
        ChooseType => Seq.Of<AbilityDef>(Setter),
        CopySpell => Seq.Of<AbilityDef>(Copier),
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Copier) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(Copier, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
