using System.Text;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// The C# file of a <see cref="GeneratedCard"/> (#4625): a <c>[CardName]</c> partial class with the definition as
/// builder calls, the shape of the hand-written definitions under <c>CardData/Defined</c>. The same card always
/// writes the same bytes: fixed order, "\n" line ends, no date. It holds no printed rules text; the card's done
/// record holds that and its hash.
/// </summary>
public static class DefinitionSource
{
    /// <summary>The exact UTF-8 bytes written by the generator, without a byte order mark.</summary>
    public static byte[] WriteBytes(GeneratedCard card) => Encoding.UTF8.GetBytes(Write(card));

    /// <summary>The file text of a generated card.</summary>
    /// <exception cref="NotSupportedException">The definition has an ability this writer has no call for.</exception>
    public static string Write(GeneratedCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var face = card.Definition.Faces[0];
        var printed = face.Printed;
        var primary = DeckCardShellBuilder.PickPrimaryType(printed.Types)!.Value;

        var calls = new List<string>();
        calls.AddRange(printed.Types.Where(t => t != primary).Select(t => $"WithType(CardType.{t})"));
        calls.AddRange(printed.Supertypes.Select(t => $"WithSupertype(CardSupertype.{t})"));
        if (printed.Subtypes.Count > 0)
            calls.Add($"WithSubtypes({string.Join(", ", printed.Subtypes.Select(t => $"CardSubtype.{t}"))})");
        var usesCardTypes = calls.Count > 0;
        calls.AddRange(printed.ColorIndicator.Select(c => $"WithColorIndicator(ManaColor.{c})"));
        var usesTargetedPump = false;
        calls.AddRange(face.Abilities.Select(ability => ability switch
        {
            AbilityDef.Keyword { Value: null } keyword => $"WithKeyword({Literal(keyword.Name)})",
            TriggeredAbilityDef
            {
                When: TriggerDef.EntersSelf,
                Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed amount },
                Targets.Count: 0,
            } => $"WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed({Number(amount.Value)}))))",
            TriggeredAbilityDef
            {
                When: TriggerDef.LandEntersUnderYourControl,
                Effect: EffectDef.ModifyPt { Who: Affected.ThisObject { PrintedReference: null }, Duration: var duration,
                    Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness },
                Targets.Count: 0,
            } frame when duration == DurationDef.UntilEndOfTurn
                && frame == LandfallPumpFamily.Ability(power.Value, toughness.Value) =>
                "WithAbility(new TriggeredAbilityDef(new TriggerDef.LandEntersUnderYourControl(), EffectDef.Pump(new Affected.ThisObject(), "
                + $"new QuantityDef.Fixed({Number(power.Value)}), new QuantityDef.Fixed({Number(toughness.Value)}))))",
            TriggeredAbilityDef
            {
                When: TriggerDef.DiesSelf,
                Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 3 } count },
                Targets.Count: 0,
            } => $"WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed({Number(count.Value)}))))",
            TriggeredAbilityDef { Effect: EffectDef.ModifyPt { Power: QuantityDef.Fixed { Value: >= 0 } power,
                Toughness: QuantityDef.Fixed { Value: >= 0 } toughness } } frame
                when frame == PumpUntilEndOfTurnFamily.Frame(power.Value, toughness.Value) =>
                WriteTargetedPump(power.Value, toughness.Value, out usesTargetedPump),
            ActivatedAbilityDef { Costs: [CostDef.Mana mana], Effect: EffectDef.Regenerate { Who: Affected.ThisObject self } } frame
                when ManaCostFamily.IsCost(mana.Cost) && frame == RegenerateSelfFamily.Frame(mana.Cost, self) =>
                $"Activated(static c => c.Mana({Literal(mana.Cost)}), static t => {{ }}, new EffectDef.Regenerate(new Affected.ThisObject({SelfReferenceSource(self.PrintedReference, card.Card)})))",
            ActivatedAbilityDef frame when PumpUntilEndOfTurnFamily.Activation.Of(frame) is { } pump =>
                WritePumpActivation(pump, card.Card),
            ActivatedAbilityDef frame when SelfPtTradeFamily.Of(frame) is { } trade =>
                $"Activated(static c => c.Mana({Literal(trade.Cost)}), static t => {{ }}, new EffectDef.ModifyPt({SelfSource(trade.Self, card.Card)}, new QuantityDef.Fixed({Number(trade.Power)}), new QuantityDef.Fixed({Number(trade.Toughness)}), DurationDef.UntilEndOfTurn))",
            ActivatedAbilityDef { Costs: [CostDef.Mana mana, CostDef.TapSelf] } frame
                when PayAndTapTargetFamily.IsManaCost(mana.Cost) && frame == PayAndTapTargetFamily.Frame(mana.Cost) =>
                $"Activated(static costs => costs.Mana({Literal(mana.Cost)}).Tap(), static targets => targets.Target(\"target creature\"), new EffectDef.Tap(new Affected.Target(0)))",
            AbilityDef.Static fixedAbility when EquippedChange(fixedAbility) is { } change =>
                "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n            "
                + $"new LayerPart.PtModify(PtFormula.Of({Number(change.Power)}, {Number(change.Toughness)})))))",
            EquipDef equip => $"WithAbility(new EquipDef({Literal(equip.Cost)}))",
            _ => throw new NotSupportedException($"{card.Card}: the writer has no builder call for {ability}."),
        }));
        var statics = face.Abilities.Any(a => a is AbilityDef.Static);

        var cost = Literal(printed.ManaCost);
        var entry = primary switch
        {
            CardType.Creature => $"Creature(CardName, {cost}, {Number(printed.Power)}, {Number(printed.Toughness)})",
            CardType.Planeswalker => $"Planeswalker(CardName, {cost}, {Number(printed.Loyalty)})",
            CardType.Land => "Land(CardName)",
            _ => $"{primary}(CardName, {cost})",
        };

        var file = new StringBuilder();
        void Line(string text = "") => file.Append(text).Append('\n');
        Line("// Generated by generate-definitions (Majik-Gaming/majik#4625). Regenerate with the command; do not edit.");
        if (usesCardTypes) Line("using Majik.Core.Cards.Types;");
        Line("using Majik.Core.Definitions;");
        if (statics || usesTargetedPump || face.Abilities.Any(a => a is ActivatedAbilityDef { Effect: EffectDef.ModifyPt }))
            Line("using Majik.Core.Layers;");
        if (statics || usesTargetedPump) Line("using Majik.Core.Targeting;");
        if (printed.ColorIndicator.Count > 0) Line("using Majik.Core.ValueObjects;");
        Line();
        Line($"namespace {DefinitionGenerator.GeneratedNamespace};");
        Line();
        Line("[CardName(CardName)]");
        Line($"public static partial class {card.ClassName}");
        Line("{");
        Line($"    public const string CardName = {Literal(card.Card)};");
        Line();
        file.Append($"    public static CardDefinition Definition {{ get; }} = CardDefinition.{entry}");
        foreach (var call in calls) file.Append("\n        .").Append(call);
        Line(";");
        Line("}");
        return file.ToString();
    }

    private static string WriteTargetedPump(int power, int toughness, out bool usesTargetedPump)
    {
        usesTargetedPump = true;
        return "WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n"
            + $"            new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed({Number(power)}), new QuantityDef.Fixed({Number(toughness)}), DurationDef.UntilEndOfTurn),\n"
            + "            Seq.Of(TargetSpec.CreaturePermanent)))";
    }

    // The change of "Equipped creature gets +a/+b." (CR 613.4c), the one static ability the writer can write: two
    // printed numbers on the permanent the card is attached to. Any other static ability has no call yet.
    private static (int Power, int Toughness)? EquippedChange(AbilityDef.Static ability)
    {
        if (ability.CharacteristicDefining || ability.FunctionsIn is not null) return null;
        if (ability.Effect.Parts is not [LayerPart.PtModify { Delta: { Power: { } power, Toughness: { } toughness } }]) return null;
        if (power is not Quantity.Constant p || toughness is not Quantity.Constant t) return null;
        return ability.Effect == ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(p.Value, t.Value)))
            ? (p.Value, t.Value)
            : null;
    }

    private static string Number(int? value) => value!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string WritePumpActivation(PumpUntilEndOfTurnFamily.Activation pump, string cardName)
    {
        var costs = $"static c => c.Mana({Literal(pump.Cost)}), static t => {{ }}";
        var amounts = $"{Number(pump.Power)}, {Number(pump.Toughness)}";
        return pump.Self is null
            ? $"Activated({costs}, EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn({amounts}))"
            : $"Activated({costs}, new EffectDef.ModifyPt({SelfSource(pump.Self, cardName)}, new QuantityDef.Fixed({Number(pump.Power)}), "
                + $"new QuantityDef.Fixed({Number(pump.Toughness)}), DurationDef.UntilEndOfTurn), TimingDef.OncePerTurn)";
    }

    private static string SelfSource(string? reference, string cardName) =>
        reference == Affected.ThisObject.ThisCreature.PrintedReference
            ? "Affected.ThisObject.ThisCreature"
            : $"new Affected.ThisObject({SelfReferenceSource(reference, cardName)})";

    private static string SelfReferenceSource(string? reference, string cardName)
    {
        if (reference is null) return "";
        if (reference == cardName) return "CardName";
        if (cardName.StartsWith(reference, StringComparison.Ordinal)) return $"CardName[..{Number(reference.Length)}]";
        return Literal(reference);
    }

    private static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
