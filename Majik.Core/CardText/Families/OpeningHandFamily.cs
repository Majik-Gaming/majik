using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Read the actions a card has from the opening hand (CR 103.6): beginning the game with it on the
/// battlefield (CR 103.6a), and revealing it for an instruction carried out later (CR 103.6b, 603.7b).</summary>
public sealed class OpeningHandFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "opening-hand";

    private const string Begin = "If this card is in your opening hand, you may begin the game with it on the battlefield.";
    private const string Reveal = "You may reveal this card from your opening hand. If you do, ";
    private const char Separator = ';';

    public OpeningHandFamily() : base(FamilyName, "CR 103.6", "CR 103.6a", "CR 103.6b", "CR 603.7b") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693457" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" opening hand"];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (text == Begin) return new LineReading(FamilyName, "begin");
        if (!text.StartsWith(Reveal, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var rest = text[Reveal.Length..^1];
        foreach (var (moment, key) in Moments)
        {
            var words = Words(moment);
            var leading = $"{words}, ";
            var trailing = $" {words}";
            var (momentLast, instruction) = rest.StartsWith(leading, StringComparison.Ordinal) ? (false, rest[leading.Length..])
                : rest.EndsWith(trailing, StringComparison.Ordinal) ? (true, rest[..^trailing.Length])
                : (false, null);
            if (instruction is null) continue;
            var parameters = $"{(momentLast ? key + "-last" : key)}{Separator}{instruction}";
            // The line is read only when the definition it makes prints it back.
            return DefinitionOf(card, parameters) is { } definition && Print(card, definition) == text
                ? new LineReading(FamilyName, parameters) : null;
        }
        return null;
    }

    private static readonly (OpeningHandMoment Moment, string Key)[] Moments =
    [
        (OpeningHandMoment.YourFirstUpkeep, "your-upkeep"),
        (OpeningHandMoment.TheFirstUpkeep, "upkeep"),
        (OpeningHandMoment.YourFirstMainPhase, "main"),
    ];

    private static string Words(OpeningHandMoment moment) => moment switch
    {
        OpeningHandMoment.YourFirstUpkeep => "at the beginning of your first upkeep",
        OpeningHandMoment.TheFirstUpkeep => "at the beginning of the first upkeep",
        OpeningHandMoment.YourFirstMainPhase => "at the beginning of your first main phase of the game",
        _ => throw new ArgumentOutOfRangeException(nameof(moment), moment, "Not a moment a reveal waits for."),
    };

    private static OpeningHandActionDef? DefinitionOf(CardEntity? card, string parameters)
    {
        if (parameters == "begin") return new OpeningHandActionDef();
        var at = parameters.IndexOf(Separator, StringComparison.Ordinal);
        if (at < 0 || card is null) return null;
        var key = parameters[..at];
        var momentLast = key.EndsWith("-last", StringComparison.Ordinal);
        if (momentLast) key = key[..^"-last".Length];
        var moment = Moments.FirstOrDefault(m => m.Key == key);
        if (moment.Key is null) return null;
        var instruction = parameters[(at + 1)..];
        var session = Grammar.Engine.Start(card);
        var effect = session.Read<EffectDef>(NodeKind.Effect, new Phrase(instruction, card))
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(SliceInfo.Sentence(instruction), card));
        // Nothing here chooses a target: a delayed ability that has one is another shape.
        return effect is null || session.Targets.Count != 0 ? null
            : new OpeningHandActionDef(moment.Moment, effect, momentLast);
    }

    private static string? Print(CardEntity? card, OpeningHandActionDef definition)
    {
        if (definition.Effect is not { } effect) return Begin;
        var instruction = SliceInfo.Lower(Grammar.Engine.Start(card).Render(NodeKind.Effect, effect));
        var words = Words(definition.Moment);
        return Reveal + (definition.MomentLast ? $"{instruction} {words}." : $"{words}, {instruction}.");
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Parameters == "begin" ? Begin
            : reading.Parameters.IndexOf(Separator, StringComparison.Ordinal) is var at and > 0
                && Moments.FirstOrDefault(m => m.Key == reading.Parameters[..at].Replace("-last", "", StringComparison.Ordinal))
                    is { Key: not null } moment
                ? Reveal + (reading.Parameters[..at].EndsWith("-last", StringComparison.Ordinal)
                    ? $"{reading.Parameters[(at + 1)..]} {Words(moment.Moment)}."
                    : $"{Words(moment.Moment)}, {reading.Parameters[(at + 1)..]}.")
                : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Parameters == "begin" ? Seq.Of<AbilityDef>(new OpeningHandActionDef()) : null;

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) =>
        DefinitionOf(card, reading.Parameters) is { } definition ? Seq.Of<AbilityDef>(definition) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is OpeningHandActionDef frame
            ? new AbilitySourceCall($"WithAbility({frame.SourceIn(new DefinitionSourceWriter(cardName))})") : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is OpeningHandActionDef frame ? Print(null, frame) : null;
}
