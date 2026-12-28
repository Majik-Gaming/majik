using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed mana and/or tap activation whose controller draws one or two cards, then discards one.
/// The two instructions are ordered independently of draw replacement and draw success (CR 121, 608.2c, 609.3,
/// 614, 616, 701.9). Each other paragraph of the permanent has its own proof.</summary>
/// <remarks>
/// Reads an unsectioned permanent ability (#6108). The controller pays on activation (CR 602.2), then draws one or two cards and
/// discards one as the ability resolves (CR 701.9). Draw replacements finish before the discard reads the controller's hand.
/// Draw and discard triggers wait until the ability finishes resolving before they go on the stack (CR 603.2, 603.3).
/// Generated definitions and the existing land routes use the same typed activation.
/// </remarks>
public sealed class ActivatedLootFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "activated-loot";
    public const string One = "1";
    public const string Two = "2";
    public const string Reflexive = "reflexive";

    protected override IReadOnlyList<string> RequiredWords { get; } = ["then discard a card."];

    public ActivatedLootFamily() : base(FamilyName, "CR 109.5", "CR 121", "CR 302.6", "CR 602.2", "CR 608.2c",
        "CR 614", "CR 616", "CR 701.9") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6108",
        Form = ProofForm.Scenarios,
        Partitions = [One, Two, Reflexive],
    };

    public static string PartitionOf(LineReading reading) => reading.Parameters.Contains(DiscardReflexiveRow.Start, StringComparison.Ordinal)
        ? Reflexive : reading.Parameters[^1] == '1' ? One : Two;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null) return null;
        if (text.EndsWith(')') && text.Contains("then discard a card.", StringComparison.Ordinal))
            text = LineText.Bare(text);
        if (!text.Contains("then discard a card.", StringComparison.Ordinal)) return null;

        string? face = null;
        var typeLine = card.TypeLine;
        if (card.Faces.Count > 0 || !string.IsNullOrEmpty(card.OracleText))
        {
            var matches = PrintedLines.Of(card).Where(line => line.Number > 0 && line.RecordText == text).ToArray();
            if (matches.Length == 0 || matches.Any(line => line.Section.Kind != SectionKind.None || line.IsModal)) return null;
            var printed = matches[0];
            face = printed.Face;
            if (card.Faces.Count > 0)
            {
                var faceRow = card.Faces.FirstOrDefault(f => f.Name == face);
                if (faceRow?.TypeLine is not { } faceType) return null;
                typeLine = faceType;
            }
            text = printed.Text;
        }

        if (ActivatedLoot.Read(text) is not { } loot || !IsPermanent(typeLine)) return null;
        var tail = loot.Reflexive is { } reflexive ? $";{loot.Flavor};{DiscardReflexiveRow.Print(reflexive)}" : "";
        return new LineReading(Name, $"{loot.Mana};{(loot.Tap ? "1" : "0")};{(loot.Draws == 1 ? One : Two)}{tail}", Rest: face);
    }

    private static bool IsPermanent(string typeLine) => typeLine.Split('—')[0].Split(' ').Any(
        type => type is "Artifact" or "Battle" or "Creature" or "Enchantment" or "Land" or "Planeswalker");

    protected override string? PrintLine(LineReading reading) => ShapeOf(reading) is { } loot
        ? reading.Rest is { } face ? $"{face}: {loot.Render()}" : loot.Render()
        : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);
        if (reading is null || card is null || card.Faces.Count == 0) return reading;
        var matches = ReadDistinctPrintedLines(card).Where(line => line.Parameters == reading.Parameters).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ShapeOf(reading) is { } loot ? Seq.Of<AbilityDef>(loot.Definition()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || ActivatedLoot.Of(frame) is not { } loot || frame != loot.Definition())
            return null;

        if (loot.Reflexive is not null)
        {
            var writer = new DefinitionSourceWriter(cardName);
            if (frame.Effect.SourceIn(writer) is not { } effect) return null;
            var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, writer.Namespaces));
            var word = loot.Flavor is null ? "" : $", {DefinitionLiterals.Literal(loot.Flavor)}";
            return AbilitySourceCall.Needing($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}), "
                + $"default, {effect}, TimingDef.AnyTime{word}))", [.. writer.Namespaces]);
        }
        var cost = loot.Mana is { } mana ? $".Mana({DefinitionLiterals.Literal(mana)})" : "";
        if (loot.Tap) cost += ".Tap()";
        return new AbilitySourceCall($"Activated(static costs => costs{cost}, static _ => {{ }}, "
            + $"new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(new QuantityDef.Fixed({DefinitionLiterals.Number(loot.Draws)})), "
            + "new EffectDef.Discard(1))))");
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame ? ActivatedLoot.Of(frame)?.Render() : null;

    private ActivatedLoot? ShapeOf(LineReading reading)
    {
        if (reading.Family != Name || reading.Self is not null || reading.Rest is "") return null;
        var parts = reading.Parameters.Split(';');
        if (parts is not [var mana, var tap, var draws, ..] || tap is not ("0" or "1") || draws is not (One or Two)
            || ActivatedLoot.Create(mana.Length == 0 ? null : mana, tap == "1", draws == One ? 1 : 2) is not { } loot)
            return null;
        if (parts.Length == 3) return loot;
        return parts is [_, _, _, var flavor, var reflexive]
            ? ActivatedLoot.Read((flavor.Length == 0 ? "" : flavor + " — ") + loot.Render() + " " + reflexive)
            : null;
    }
}
