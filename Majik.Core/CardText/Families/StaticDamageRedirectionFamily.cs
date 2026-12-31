using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.9, 611.3b. A standing ability gives the pending damage a new recipient.</summary>
public sealed class StaticDamageRedirectionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-damage-redirection";
    protected override IReadOnlyList<string> RequiredWords { get; } = ["damage", " instead."];

    public StaticDamageRedirectionFamily() : base(FamilyName, "CR 614.9", "CR 611.3b", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360725010" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        var words = Normalised(text, card);
        if (Parse(words, card) is not { Frame: { } frame } || SourceOf(frame, new DefinitionSourceWriter(card.Name)) is null) return null;
        if ((frame.Damage.To.Kind == DamageEndpointKind.Attached || frame.Destination.Kind == DamageDestinationKind.Attached)
            && !card.TypeLine.Split(' ').Contains(words.Contains("equipped creature", StringComparison.Ordinal) ? "Equipment" : "Aura")) return null;
        return new(Name, words.Replace(",", "%2C", StringComparison.Ordinal));
    }

    private static string Text(LineReading reading) => reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal);

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Self: null, Rest: null } || Parse(Text(reading)) is not { } parsed) return null;
        var (frame, wording, equipped) = parsed;
        var text = DamageRedirectWords.Print(frame.Damage, frame.Destination, false, wording, Grammar.Engine.Start(),
            standing: true, equipped: equipped, self: OwnName);
        if (text is null) return null;
        return frame.OnlyUntapped ? "As long as " + OwnName + " is untapped, " + text + "."
            : char.ToUpperInvariant(text[0]) + text[1..] + ".";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(Text(reading)) is { Frame: { } frame } ? Seq.Of<AbilityDef>(frame) : null;

    private static (StaticDamageRedirectionDef Frame, DamageWording Wording, bool Equipped)? Parse(string words, CardEntity? card = null)
    {
        var text = words.Replace("~", "this creature", StringComparison.Ordinal);
        var untapped = InstructionRows.Starts(text.AsSpan(), DamageRedirectWords.Untapped);
        if (untapped) text = text[DamageRedirectWords.Untapped.Length..];
        var grammar = Grammar.Engine.Start();
        return DamageRedirectWords.Read(new Phrase(text, card), grammar, standing: true) is { } redirect
            && grammar.Targets.Count == 0 ? (new(redirect.Match, redirect.Destination, untapped), redirect.Wording, redirect.Equipped) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return ability is StaticDamageRedirectionDef frame && SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", ["Majik.Core.Definitions", .. writer.Namespaces]) : null;
    }

    private static string? SourceOf(StaticDamageRedirectionDef frame, DefinitionSourceWriter writer) =>
        DamageMatchWords.WriteSource(frame.Damage, writer) is { } match
            ? $"new StaticDamageRedirectionDef({match}, {frame.Destination.SourceIn()}, {(frame.OnlyUntapped ? "true" : "false")})"
            : null;
}
