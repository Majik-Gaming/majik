using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's own entry or attack privately offers a Dragon creature from its controller's top eight.</summary>
public sealed class EntryOrAttackLibraryDragonFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "entry-or-attack-library-dragon";
    private const string Parameters = "8;Dragon";
    private const string Look = "Look at the top eight cards of your library. You may put a Dragon creature "
        + "card from among them onto the battlefield. Put the rest on the bottom of your library in a random order";
    private static readonly string Instructions = ", l" + Look[1..] + ".";
    private static readonly EntersOrAttacksSelfTriggerFamily Event = new();
    private static readonly EffectDef.LookForSubtypeCreatureToBattlefield Selection = LookForSubtypeCreaturePhrase.Read(Look)!;

    public EntryOrAttackLibraryDragonFamily() : base(FamilyName, "CR 401.4", "CR 508.3a", "CR 603.6a", "CR 608.2c", "CR 701.20") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349155097" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!text.EndsWith(Instructions, StringComparison.Ordinal)
            || printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || !LineText.IsA(card, "Creature")) return null;
        var header = text[..^Instructions.Length];
        return Event.Read(new Phrase(header, card), Grammar.Engine.Start()) is { PrintedReference: { } self }
            ? new LineReading(Name, Parameters, self) : null;
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading) is { When: TriggerDef.EntersOrAttacksSelf trigger }
        ? Event.Render(trigger, Grammar.Engine.Start()) + Instructions : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static TriggeredAbilityDef? FrameOf(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameters, Self: { Length: > 0 } self, Rest: null }
            ? new TriggeredAbilityDef(new TriggerDef.EntersOrAttacksSelf(self), Selection) : null;

    private static LineReading? ReadingOf(AbilityDef ability)
    {
        if (ability is not TriggeredAbilityDef { When: TriggerDef.EntersOrAttacksSelf { PrintedReference: { } self } })
            return null;
        var reading = new LineReading(FamilyName, Parameters, self);
        return FrameOf(reading) == ability ? reading : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ReadingOf(ability) is { } reading ? PrintLine(reading) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ReadingOf(ability) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf((TriggeredAbilityDef)ability, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
