using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>An unrestricted activated draw with an explicit sacrifice of its own source (CR 602.2b, 601.2h).
/// The optional mana and tap precede the sacrifice. The shared frame resolves only the fixed draw (CR 109.5, 121.1).
/// The two established artifact wordings keep their original family and citation.</summary>
public sealed class SacrificeSourceFixedDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "sacrifice-source-fixed-draw";

    public SacrificeSourceFixedDrawFamily() : base(FamilyName, "CR 109.5", "CR 121.1", "CR 400.7", "CR 601.2h",
        "CR 602.2b", "CR 701.21a", "CR 707.10") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349254674",
        Form = ProofForm.Scenarios,
    };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !LineText.HasOneFace(card) || card.Faces.Count != 0
            || !text.Contains("Sacrifice ", StringComparison.Ordinal) || !text.Contains(": Draw ", StringComparison.Ordinal)
            || !(LineText.IsA(card, "Land") || LineText.IsA(card, "Creature") || LineText.IsA(card, "Artifact")))
            return null;

        var frame = ActivatedFrameFamily.Read(new Phrase(text, card), Grammar.Engine.Start(card),
            static (effect, _) => FixedDraw.Read(effect.Text + ".") is { } count
                ? new EffectDef.Draw(QuantityDef.Of(count)) : null);
        if (frame is null || Shape.Of(frame) is not { } shape || RenderFrame(frame, shape.Cards) != text) return null;

        return new LineReading(Name, FormattableString.Invariant($"{shape.Mana};{shape.Cards};{(shape.Tap ? "tap" : "untapped")};{SourceKey(shape.Reference)}"),
            shape.Reference);
    }

    internal readonly record struct Shape(string Mana, bool Tap, string Reference, int Cards)
    {
        internal ActivatedAbilityDef Frame()
        {
            List<CostDef> costs = [];
            if (Mana.Length > 0) costs.Add(new CostDef.Mana(Mana));
            if (Tap) costs.Add(new CostDef.TapSelf());
            costs.Add(new CostDef.SacrificeSelf(Reference));
            return ArtifactSacrificeDraw.Definition(new Seq<CostDef>(costs), Cards);
        }

        internal static Shape? Of(ActivatedAbilityDef frame)
        {
            if (frame.Effect is not EffectDef.Draw { Count: QuantityDef.Fixed(var cards) } || !FixedDraw.IsCount(cards))
                return null;
            var shape = frame.Costs switch
            {
                [CostDef.SacrificeSelf { PrintedReference: { } reference }] =>
                    new Shape("", false, reference, cards),
                [CostDef.TapSelf, CostDef.SacrificeSelf { PrintedReference: { } reference }] =>
                    new Shape("", true, reference, cards),
                [CostDef.Mana mana, CostDef.SacrificeSelf { PrintedReference: { } reference }] =>
                    new Shape(mana.Cost, false, reference, cards),
                [CostDef.Mana mana, CostDef.TapSelf, CostDef.SacrificeSelf { PrintedReference: { } reference }] =>
                    new Shape(mana.Cost, true, reference, cards),
                _ => (Shape?)null,
            };
            return shape is { } read && SourceKey(read.Reference) is not null
                && (read.Mana.Length == 0 || PayAndTapTargetFamily.IsManaCost(read.Mana))
                && read.Frame() == frame && ArtifactSacrificeDrawFamily.Of(frame) is null
                ? read : null;
        }
    }

    private static string? SourceKey(string? reference) => reference switch
    {
        "this artifact" => "artifact",
        "this creature" => "creature",
        "this land" => "land",
        { Length: > 0 } name when !name.StartsWith("this ", StringComparison.Ordinal) && name != OwnName => "named",
        _ => null,
    };

    internal static Shape? From(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: { } self, Rest: null }) return null;
        if (reading.Parameters.Split(';') is not [var mana, var number, var tap, var source]
            || tap is not ("tap" or "untapped") || source != SourceKey(self)
            || number.Length != 1 || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var cards)
            || !FixedDraw.IsCount(cards) || mana.Length > 0 && !PayAndTapTargetFamily.IsManaCost(mana)) return null;

        var shape = new Shape(mana, tap == "tap", self, cards);
        return Shape.Of(shape.Frame());
    }

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        const string prefix = CardRecords.FamilyProofPrefix + FamilyName + "(";
        if (!citation.StartsWith(prefix, StringComparison.Ordinal) || !citation.EndsWith(')')) return null;
        var parameters = citation[prefix.Length..^1];
        var index = parameters.LastIndexOf(';');
        var kind = index < 0 ? "" : parameters[(index + 1)..];
        if (kind is not ("artifact" or "creature" or "land")) return null;
        var reading = new LineReading(Name, parameters, "this " + kind);
        return From(reading) is not null ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        From(reading) is { } shape ? RenderFrame(shape.Frame(), shape.Cards) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        From(reading) is { } shape ? Seq.Of<AbilityDef>(shape.Frame()) : null;

    private static string RenderFrame(ActivatedAbilityDef frame, int cards) =>
        ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(), (_, _) => FixedDraw.Print(cards)![..^1]);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || Shape.Of(frame) is not { } shape) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, namespaces)).ToArray();
        if (costs.Any(cost => cost is null)) return null;
        return new AbilitySourceCall($"WithAbility(ArtifactSacrificeDraw.Definition(Seq.Of<CostDef>({string.Join(", ", costs)}), "
            + $"{DefinitionLiterals.Number(shape.Cards)}))", [.. namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Shape.Of(frame) is { } shape ? RenderFrame(frame, shape.Cards) : null;
}
