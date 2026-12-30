using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 205.3i, 602.5b, 605.3b, 608.2h. Land types can gate a tap ability before activation,
/// or determine which bundle it makes after the tap. Each term of the alternate output needs a land
/// with all its named types. Either term can be witnessed by the same land.</summary>
public sealed class ConditionalLandManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "conditional-land-mana";
    private const string Head = "{T}: Add ";
    private const string Control = "you control ";
    private const string Restriction = ". " + ActivationRestrictionText.Prefix + ActivationRestrictionText.IfPrefix;
    private const string OutputCondition = ". If ";
    private const string Instead = " instead.";

    public ConditionalLandManaFamily() : base(FamilyName, "CR 205.3i", "CR 602.5b", "CR 605.3b", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350815395" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head, Control];

    internal static bool HasConditionalLineWords(string text)
    {
        if (!text.Contains(Head, StringComparison.Ordinal)) return false;
        var gate = text.IndexOf(Restriction + Control, StringComparison.Ordinal);
        if (gate >= 0)
        {
            var condition = text.AsSpan(gate + Restriction.Length + Control.Length);
            if (condition.Contains(" or a ", StringComparison.Ordinal) || condition.Contains(" or an ", StringComparison.Ordinal))
                return true;
        }
        return text.Contains(OutputCondition + Control, StringComparison.Ordinal)
            && (text.Contains(" and a ", StringComparison.Ordinal) || text.Contains(" and an ", StringComparison.Ordinal))
            && text.Contains(Instead, StringComparison.Ordinal);
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && LineText.IsA(card, "Land") ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Head, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var split = text.IndexOf('.', Head.Length);
        if (split < 0) return null;
        var rider = text.AsSpan(split);
        if (!rider.StartsWith(Restriction + Control, StringComparison.Ordinal)
            && !rider.StartsWith(OutputCondition + Control, StringComparison.Ordinal)) return null;
        if (FixedManaOutputRow.Read(text[Head.Length..split]) is not { } mana || !FixedManaOutputRow.IsBundle(mana)) return null;

        LineReading reading;
        if (rider.StartsWith(Restriction, StringComparison.Ordinal))
        {
            var condition = text[(split + Restriction.Length)..^1];
            if (!condition.Contains(" or ", StringComparison.Ordinal)) return null;
            reading = new(Name, $"{mana};{condition}");
        }
        else
        {
            var comma = text.IndexOf(", add ", split, StringComparison.Ordinal);
            if (comma < 0 || !text.EndsWith(Instead, StringComparison.Ordinal)) return null;
            var condition = text[(split + OutputCondition.Length)..comma];
            if (!condition.Contains(" and ", StringComparison.Ordinal)
                || FixedManaOutputRow.Read(text[(comma + ", add ".Length)..^Instead.Length]) is not { } alternate
                || !FixedManaOutputRow.IsBundle(alternate)) return null;
            reading = new(Name, $"{mana};{condition};{alternate}");
        }
        return TryRender(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Frame(reading) is not { } frame) return null;
        var words = reading.Parameters.Split(';')[1];
        return Head + frame.Outputs[0] + (frame.Alternate is { } alternate
            ? OutputCondition + words + ", add " + alternate.Output + Instead
            : Restriction + words + ".");
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static TapManaDef? Frame(LineReading reading)
    {
        if (reading is not { Self: null, Rest: null }) return null;
        var parts = reading.Parameters.Split(';');
        if (parts.Length is not (2 or 3) || !FixedManaOutputRow.IsBundle(parts[0])
            || !parts[1].StartsWith(Control, StringComparison.Ordinal)) return null;
        var mana = Seq.Of(LineText.Symbols(parts[0]));
        if (parts.Length == 2)
        {
            var timing = ActivationRestrictionText.Read(ActivationRestrictionText.IfPrefix + parts[1], card: null);
            return timing is { Window: ActivationWindow.AnyTime, Limit: ActivationLimit.None, If: ConditionDef.YouControl
                { ArticleEach: true, Filter: ObjectFilter.Or(ObjectFilter.HasCardSubtype first, ObjectFilter.HasCardSubtype second) } condition }
                && LandSubtypes.All.Contains(first.Subtype) && LandSubtypes.All.Contains(second.Subtype)
                && first.Subtype != second.Subtype ? new(mana, ActivationCondition: condition) : null;
        }
        return FixedManaOutputRow.IsBundle(parts[2]) && parts[0] != parts[2]
            && ConditionPhrases.Condition(parts[1], card: null) is ConditionDef.YouControlBoth both
            && LandTypePair(both.First) && LandTypePair(both.Second) && both.First != both.Second
                ? new(mana, Alternate: new(both, LineText.Symbols(parts[2]))) : null;
    }

    private static bool LandTypePair(ObjectFilter filter) => filter is ObjectFilter.And(
        ObjectFilter.HasCardType { Type: CardType.Land },
        ObjectFilter.And(ObjectFilter.HasCardSubtype first, ObjectFilter.HasCardSubtype second))
        && LandSubtypes.All.Contains(first.Subtype) && LandSubtypes.All.Contains(second.Subtype);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Outputs.Count: 1 } tap
            || (tap.Alternate?.If ?? tap.ActivationCondition) is not { } condition) return null;
        var output = LineText.Letters(tap.Outputs[0]);
        if (!FixedManaOutputRow.IsBundle(output)
            || condition is not (ConditionDef.YouControl
                { ArticleEach: true, Filter: ObjectFilter.Or(ObjectFilter.HasCardSubtype, ObjectFilter.HasCardSubtype) }
                or ConditionDef.YouControlBoth)
            || condition is ConditionDef.YouControlBoth both && (!LandTypePair(both.First) || !LandTypePair(both.Second)))
            return null;
        var words = Grammar.Engine.Start().Render(NodeKind.Condition, condition);
        var parameters = $"{output};{char.ToLowerInvariant(words[0])}{words[1..]}"
            + (tap.Alternate is { } alternate ? ";" + LineText.Letters(alternate.Output) : "");
        if (tap != Frame(new(FamilyName, parameters))) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Condition(condition) is not { } source) return null;
        var field = tap.Alternate is { } other
            ? $"Alternate: new AlternateTapManaDef({source}, {DefinitionLiterals.Literal(other.Output)})"
            : $"ActivationCondition: {source}";
        return AbilitySourceCall.Needing(
            $"WithAbility(new TapManaDef(Seq.Of({DefinitionLiterals.Literal(tap.Outputs[0])}), {field}))", [.. writer.Namespaces]);
    }
}
