using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Graveyard returns paid for by an activation (CR 602.2b). Chosen targets are held from announcement through
/// resolution (CR 400.7, 608.2b). An opponent's pick happens during resolution, after any preceding mill (CR 608.2c–d).</summary>
public sealed class GraveyardReturnActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "graveyard-return-activation";
    private const string FromGraveyard = " from your graveyard";
    private const string ToHand = " to your hand";
    private const string Return = "Return ";

    public GraveyardReturnActivationFamily() : base(FamilyName, "CR 109.5", "CR 400.7", "CR 602.2b", "CR 608.2b", "CR 701.21a")
        => Info = Info with { Form = ProofForm.Scenarios };

    protected override IReadOnlyList<string> RequiredWords { get; } = [FromGraveyard];

    private protected override bool Candidate(string line) =>
        line.Contains(FromGraveyard, StringComparison.Ordinal)
        && (line.Contains(": Return target ", StringComparison.Ordinal)
            || line.Contains(": Put up to one target ", StringComparison.Ordinal)
            || line.Contains(": Mill ", StringComparison.Ordinal));

    private protected override bool Leaves(CardEntity card, string line) =>
        line.EndsWith(ToHand + ".", StringComparison.Ordinal)
        && line.Contains(": Return target ", StringComparison.Ordinal) && !LineText.IsA(card, "Land");

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || cost is CostDef.ReturnPermanents { OrdinaryPrice: true }
        || ActivationCostRows.Accepts(ActivationCostRows.AnnouncedMana, cost);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text.StartsWith(Return, StringComparison.Ordinal))
        {
            if (phrase.Text.EndsWith(ToHand, StringComparison.Ordinal)
                && GraveyardTargetPhrase.Read(phrase.Text[Return.Length..^ToHand.Length]) is { } legacy
                && GraveyardTargetPhrase.SubtypeOf(legacy) is not null)
                return new EffectDef.ReturnCardFromGraveyard(grammar.DeclareTarget(legacy));
            return grammar.Read<EffectDef.ReturnFromGraveyard>(NodeKind.Effect, phrase with { ActivatedBounds = true });
        }

        return OrderedSteps.Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar,
            static effect => effect is EffectDef.ReturnFromGraveyard or EffectDef.Draw or EffectDef.Mill);
    }

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnCardFromGraveyard(var slot)
            && GraveyardTargetPhrase.Print(renderer.Target(slot)) is { } target ? Return + target + ToHand : null;

    private protected override bool AcceptsEffect(EffectDef effect) =>
        effect is EffectDef.ReturnCardFromGraveyard or EffectDef.ReturnFromGraveyard or EffectDef.Instructions;

    private protected override bool Accepts(ActivatedAbilityDef frame) => PartitionOfFrame(frame).Length != 0;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame)
    {
        if (LegacyParameters(frame) is { } legacy) return legacy;
        if (frame is
            {
                Costs: [CostDef.TapSelf, CostDef.SacrificeSelf], Targets: [{ Min: 0, Max: 1 }],
                Effect: EffectDef.Instructions
                {
                    Joins: [EffectDef.StepJoin.Sentence],
                    Steps: [EffectDef.ReturnFromGraveyard { Who: Affected.Target { Slot: 0 }, To: ReturnTo.LibraryBottom },
                        EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } }],
                },
            } && frame.Timing == TimingDef.AnyTime)
            return "bottom-then-draw";
        if (frame is
            {
                Costs: [CostDef.Mana fixedMana], Targets.Count: 0,
                Effect: EffectDef.Instructions
                {
                    Joins: [EffectDef.StepJoin.CommaThen],
                    Steps: [EffectDef.Mill { Count: QuantityDef.Fixed, Who: Drawers.You },
                        EffectDef.ReturnFromGraveyard { OpponentChoosesOne: true }],
                },
            } && frame.Timing == TimingDef.AnyTime && ActivationCostRows.IsFixedMana(fixedMana))
            return "opponent-picks";
        if (frame is
            {
                Costs: [CostDef.Mana variableMana, CostDef.ReturnPermanents { Count: 1, Noun: "a land" }],
                Targets: [{ Min: 1, Max: 1, Filter: AnnouncedXSelector { Basis: ZoneSelector { Zone: ZoneType.Graveyard } } }],
                Effect: EffectDef.ReturnFromGraveyard { Who: Affected.Target { Slot: 0 }, To: ReturnTo.Battlefield },
            } && frame.Timing == TimingDef.Sorcery && ActivationCostRows.Accepts(ActivationCostRows.AnnouncedMana, variableMana))
            return "announced-return";
        return "";
    }

    private static string? LegacyParameters(ActivatedAbilityDef frame)
    {
        if (frame.Costs is not [CostDef.Mana mana, CostDef.TapSelf, CostDef.SacrificeSelf self]
            || self != CostDef.SacrificeSelf.ThisLand || frame.Effect is not EffectDef.ReturnCardFromGraveyard(0)
            || frame.Timing != TimingDef.AnyTime
            || frame.Targets is not [var target] || GraveyardTargetPhrase.SubtypeOf(target) is not { } subtype
            || !mana.Cost.StartsWith('{') || !mana.Cost.EndsWith('}')) return null;
        var price = mana.Cost[1..^1];
        return GenericPrice(price) ? $"{price};{subtype};Ugin" : null;
    }

    private static bool GenericPrice(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 && DefinitionLiterals.Number(n) == text;

    // The subtype lands keep their existing citations. The shared frame reads those paragraphs back too.
    private protected override string Parameters(string partition, string line) =>
        partition.EndsWith(";Ugin", StringComparison.Ordinal) ? partition : base.Parameters(partition, line);

    private protected override (string Partition, string Line)? Split(string parameters) =>
        parameters.Split(';') is [var price, var subtype, "Ugin"] && GenericPrice(price)
            && GraveyardTargetPhrase.ReadCreatureSubtype(subtype) is not null
            ? (parameters, $"{{{price}}}, {{T}}, Sacrifice this land: Return target {subtype} creature card or Ugin planeswalker card from your graveyard to your hand.")
            : base.Split(parameters);
}
