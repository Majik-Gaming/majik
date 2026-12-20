using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A land's paid tap and sacrifice ability to return one creature card of a named subtype or one Ugin
/// planeswalker card from your graveyard to your hand (CR 602.2b, 608.2b, 701.21a). The target is chosen before
/// the costs are paid and held as that graveyard object through resolution (CR 400.7).</summary>
public sealed class GraveyardReturnActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "graveyard-return-activation";
    private const string Return = "Return ";
    private const string ToHand = " to your hand";

    public GraveyardReturnActivationFamily() : base(FamilyName, "CR 109.5", "CR 400.7", "CR 602.2b", "CR 608.2b", "CR 701.21a")
        => Info = Info with { Form = ProofForm.Scenarios };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.EndsWith(" from your graveyard to your hand.", StringComparison.Ordinal)
            || !text.Contains(": Return target ", StringComparison.Ordinal) || card is null
            || card.Faces.Count != 0 || !LineText.HasOneFace(card) || !LineText.IsA(card, "Land")
            || LineText.UnconditionalParagraph(card, text) is not { Face: null }) return null;
        return ActivatedFrameFamily.Read(new Phrase(text, card), Grammar.Engine.Start(), ReadEffect) is { } frame
            && ParametersOf(frame) is { } parameters && FrameOf(parameters) == frame && Print(frame) == text
            ? new LineReading(Name, parameters) : null;
    }

    private static EffectDef? ReadEffect(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith(Return, StringComparison.Ordinal) && phrase.Text.EndsWith(ToHand, StringComparison.Ordinal)
        && GraveyardTargetPhrase.Read(phrase.Text[Return.Length..^ToHand.Length]) is { } target
            ? new EffectDef.ReturnCardFromGraveyard(grammar.DeclareTarget(target)) : null;

    protected override string? PrintLine(LineReading reading) =>
        FrameOf(reading) is { } frame ? Print(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static ActivatedAbilityDef? FrameOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? FrameOf(reading.Parameters) : null;

    private static ActivatedAbilityDef? FrameOf(string parameters) =>
        parameters.Split(';') is [var price, var noun, "Ugin"] && GenericPrice(price)
        && GraveyardTargetPhrase.ReadCreatureSubtype(noun) is { } subtype
            ? new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{" + price + "}"), new CostDef.TapSelf(),
                    CostDef.SacrificeSelf.ThisLand), Seq.Of(GraveyardTargetPhrase.Of(subtype)),
                new EffectDef.ReturnCardFromGraveyard(0), TimingDef.AnyTime)
            : null;

    private static string? ParametersOf(ActivatedAbilityDef frame)
    {
        if (frame.Costs is not [CostDef.Mana mana, CostDef.TapSelf, CostDef.SacrificeSelf self]
            || self != CostDef.SacrificeSelf.ThisLand || frame.Effect is not EffectDef.ReturnCardFromGraveyard(0)
            || frame.Targets is not [var target] || GraveyardTargetPhrase.SubtypeOf(target) is not { } subtype
            || !mana.Cost.StartsWith('{') || !mana.Cost.EndsWith('}')) return null;
        var price = mana.Cost[1..^1];
        return GenericPrice(price) ? $"{price};{subtype};Ugin" : null;
    }

    private static bool GenericPrice(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 && DefinitionLiterals.Number(n) == text;

    private static string Print(ActivatedAbilityDef frame) => ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(),
        static (effect, renderer) => effect is EffectDef.ReturnCardFromGraveyard(var slot)
            && GraveyardTargetPhrase.Print(renderer.Target(slot)) is { } target
                ? Return + target + ToHand : throw new InvalidOperationException("Expected a graveyard return effect."));

    private static bool Owns(ActivatedAbilityDef frame) => ParametersOf(frame) is { } parameters && FrameOf(parameters) == frame;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Owns(frame) ? Print(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || !Owns(frame)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        writer.Namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting", "Majik.Core.Zones"]);
        if (TargetSpecSource.TryWrite(frame.Targets[0], writer) is not { } target || frame.Effect.SourceIn(writer) is not { } effect)
            return null;
        var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, writer.Namespaces)).ToArray();
        if (costs.Any(cost => cost is null)) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + $"            Seq.Of({target}),\n"
            + $"            {effect}, TimingDef.AnyTime))",
            [.. writer.Namespaces]);
    }
}
