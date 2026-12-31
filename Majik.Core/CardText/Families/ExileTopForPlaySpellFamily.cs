using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Exile the top two cards of your library. Until the end of your next turn, you may play those cards." as the one
/// paragraph instruction of a one-face instant or sorcery (CR 113.3a, 406, 611.2a, 305.2, 601.2). The parameters are the
/// count (1 to 10, or the announced X of a card whose mana cost has {X}, CR 107.3a), the duration and, when the card
/// prints them, the pronoun and the other duration place. Whoever controls the spell exiles from their own library and
/// gets the permission (CR 109.5). The definition is a targetless <see cref="SpellDef"/> of
/// <see cref="EffectDef.ExileTopForPlay"/>, which the family writes itself. Faces of split, adventure and prepared cards
/// are not read (CR 712, 716).
/// </summary>
public sealed class ExileTopForPlaySpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>The partition of a printed number of cards.</summary>
    public const string Printed = "printed number";

    /// <summary>The partition of the announced X.</summary>
    public const string Announced = "announced X";

    public const string FamilyName = "exile-top-for-play-spell";

    public ExileTopForPlaySpellFamily() : base(FamilyName, "CR 113.3a", "CR 406", "CR 611.2a", "CR 305.2", "CR 601.2",
        "CR 608.2h", "CR 107.3a", "CR 109.5", "CR 400.7", "CR 514.2", "CR 707.10") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350720496",
        Form = ProofForm.Scenarios,
        Partitions = [Printed, Announced],
    };

    internal override bool ReferencesStayInParagraph(SpellDef spell) => true;

    /// <summary>The partition of a reading.</summary>
    public static string PartitionOf(LineReading reading) =>
        reading.Parameters.StartsWith("X;", StringComparison.Ordinal) ? Announced : Printed;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card)
            || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            || Read(text) is not { } node) return null;
        // "X" in this sentence is defined nowhere else, so it is the one the cost announces (CR 107.3a).
        if (node.ReadsAnnouncedX && card.ManaCost?.Contains("{X}", StringComparison.Ordinal) != true) return null;
        return new LineReading(Name, Parameters(node));
    }

    private static EffectDef.ExileTopForPlay? Read(string line) =>
        line.Length > 1 && line[0] == 'E' && line[^1] == '.'
            && ExileTopPlayRow.Read(line[..^1]) is { ChooseOne: false } node ? node : null;

    private static string Parameters(EffectDef.ExileTopForPlay node) =>
        string.Join(';', new[]
        {
            ExileTopForPlayPhrase.CountText(node.Count),
            DurationText(node.Expiry),
            node.Words.Pronoun ? "pronoun" : null,
            node.Words.DurationElsewhere ? "moved" : null,
            node.Words.CardsExiledThisWay ? "this-way" : null,
        }.OfType<string>());

    private static string DurationText(ExilePlayExpiry expiry) => expiry switch
    {
        ExilePlayExpiry.EndOfTurn => "this-turn",
        ExilePlayExpiry.EndOfYourNextTurn => "next-turn",
        ExilePlayExpiry.UntilYourNextEndStep => "next-end-step",
        _ => throw new InvalidOperationException($"No citation for {expiry}."),
    };

    // The node a citation's parameters stand for: only the canonical spelling, the one the reader writes.
    private EffectDef.ExileTopForPlay? NodeOf(LineReading reading)
    {
        if (reading.Family != Name || reading.Self is not null || reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';');
        if (parts.Length < 2) return null;
        QuantityDef? count = parts[0] == "X" ? QuantityDef.AnnouncedX
            : int.TryParse(parts[0], out var n) ? QuantityDef.Of(n) : null;
        ExilePlayExpiry? expiry = parts[1] switch
        {
            "this-turn" => ExilePlayExpiry.EndOfTurn,
            "next-turn" => ExilePlayExpiry.EndOfYourNextTurn,
            "next-end-step" => ExilePlayExpiry.UntilYourNextEndStep,
            _ => null,
        };
        if (count is null || expiry is null) return null;
        var node = new EffectDef.ExileTopForPlay(count)
        {
            Expiry = expiry.Value, Words = new(parts.Contains("pronoun"), parts.Contains("moved"), CardsExiledThisWay: parts.Contains("this-way")),
        };
        return Parameters(node) == reading.Parameters && ExileTopPlayRow.Print(node) is not null ? node : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        NodeOf(reading) is { } node && ExileTopPlayRow.Print(node) is { } phrase
            ? "E" + phrase[1..] + "."
            : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        NodeOf(reading) is { } node ? new SpellDef(Seq<TargetSpec>.Empty, node) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.ExileTopForPlay { ChooseOne: false } node }
            || ExileTopPlayRow.Print(node) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return node.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {source})", [.. writer.Namespaces])
            : null;
    }
}
