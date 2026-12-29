using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 400.7, 611.3a, 613.1f. A source that entered this turn grants a keyword to a live group or its enchanted creature.</summary>
public sealed class RecentSourceKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "recent-source-keyword";
    private const string Prefix = "As long as ";
    private const string Attached = "enchanted creature has ";
    private const string GroupVerb = " have ";

    public RecentSourceKeywordFamily() : base(FamilyName, "CR 400.7", "CR 611.3a", "CR 613.1f")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix, " entered "];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var at = text.IndexOf(", ", StringComparison.Ordinal);
        if (at <= Prefix.Length || ConditionPhrases.Condition(text[Prefix.Length..at], card) is not ConditionDef.SourceEnteredThisTurn entry)
            return null;
        var grant = text[(at + 2)..^1];
        var reading = new LineReading(Name,
            entry.SpellsOutBattlefield ? "battlefield;" + grant : grant, Self: entry.Subject);
        return TryRender(reading) == text && Define(reading) is not null ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        var (longForm, grant) = Parts(reading.Parameters);
        return reading.Self is { } self && Grant(grant, new ObjectFilter.EnteredThisTurn(longForm)) is not null
            ? $"{Prefix}{self}{(longForm ? " entered the battlefield this turn" : " entered this turn")}, {grant}." : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        var (longForm, grant) = Parts(reading.Parameters);
        return Grant(grant, new ObjectFilter.EnteredThisTurn(longForm)) is { } ability ? Seq.Of<AbilityDef>(ability) : null;
    }

    private static (bool LongForm, string Grant) Parts(string parameters) =>
        parameters.StartsWith("battlefield;", StringComparison.Ordinal) ? (true, parameters["battlefield;".Length..]) : (false, parameters);

    private static AbilityDef.Static? Grant(string text, ObjectFilter.EnteredThisTurn entry)
    {
        var condition = new ObjectFilter.SourceMatches(entry);
        Selector selector;
        string word;
        if (text.StartsWith(Attached, StringComparison.Ordinal))
        {
            selector = Selector.AttachedToMatching(condition);
            word = text[Attached.Length..];
        }
        else
        {
            var at = text.IndexOf(GroupVerb, StringComparison.Ordinal);
            if (at <= 0 || AffectedGroupFamily.ReadDeclarationGroup(text[..at]) is not { } group
                || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) != text[..at]) return null;
            selector = group with { Filter = condition & group.Filter };
            word = text[(at + GroupVerb.Length)..];
        }
        return StaticBonusFamily.IsReadKeyword(word)
            ? new AbilityDef.Static(ContinuousEffectDef.Of(selector, new LayerPart.Abilities(AbilityChange.AddKeywords(SliceInfo.Sentence(word)))))
            : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { Effect: var effect }
            || effect.Parts is not [LayerPart.Abilities { Change: AbilityChange.AddAbilities
                { Added: [AbilityDef.Keyword { Name: var name, Value: null }] } }]
            || effect.Duration != DurationDef.WhileAbilityExists) return null;

        var writer = new DefinitionSourceWriter(cardName);
        var selector = effect.Affects switch
        {
            AttachedToSelector { Filter: ObjectFilter.SourceMatches { Condition: ObjectFilter.EnteredThisTurn } attached }
                when writer.Filter(attached) is { } filter => $"Selector.AttachedToMatching({filter})",
            ZoneSelector { Filter: ObjectFilter.And(ObjectFilter.SourceMatches { Condition: ObjectFilter.EnteredThisTurn }, var group) }
                when AffectedGroupFamily.PrintDeclarationGroup(group) is not null
                    && writer.Filter(((ZoneSelector)effect.Affects).Filter) is { } filter => $"Selector.Permanents({filter})",
            _ => null,
        };
        return selector is not null && StaticBonusFamily.IsReadKeyword(SliceInfo.Lower(name))
            ? AbilitySourceCall.Needing($"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n"
                + $"            new LayerPart.Abilities(AbilityChange.AddKeywords({DefinitionLiterals.Literal(name)})))))",
                ["Majik.Core.Layers", .. writer.Namespaces])
            : null;
    }
}
