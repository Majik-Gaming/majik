using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Reads a lasting condition on the source of a resolving ability (CR 611.2b).</summary>
public sealed class ConditionalDurationFamily : INodeFamily<DurationDef.Conditional>
{
    private const string Prefix = "for as long as ";
    private const string Tapped = " remains tapped";
    private const string Present = " remains on the battlefield";
    private const string HeldCounter = Prefix + "it has ";
    private const string OnIt = " counter on it";
    private const string Enchanted = Prefix + "that creature is enchanted";

    public string Id => "duration.conditional";

    public NodeKind Kind => NodeKind.Duration;

    public Type NodeType => typeof(DurationDef.Conditional);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 611.2b", "CR 400.7"],
        Item = "Majik-Gaming/majik#5453",
        Form = ProofForm.Scenarios,
    };

    public DurationDef.Conditional? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var body = phrase.Text[Prefix.Length..];
        if (body.StartsWith("you control ", StringComparison.Ordinal))
        {
            var terms = body["you control ".Length..].Split(" and ", StringSplitOptions.None);
            if (!IsSource(terms[0], phrase) || terms.Length > 2) return null;
            var control = new DurationCondition(DurationObject.Source, DurationState.ControlledByYou);
            if (terms.Length == 1) return new(Seq.Of(control), terms[0]);
            return terms[1] == terms[0] + Tapped
                ? new(Seq.Of(control, new DurationCondition(DurationObject.Source, DurationState.Tapped)), terms[0])
                : null;
        }

        var suffix = body.EndsWith(Tapped, StringComparison.Ordinal) ? Tapped
            : body.EndsWith(Present, StringComparison.Ordinal) ? Present : null;
        if (suffix is null) return null;
        var source = body[..^suffix.Length];
        return IsSource(source, phrase)
            ? new(Seq.Of(new DurationCondition(DurationObject.Source, suffix == Tapped
                ? DurationState.Tapped : DurationState.OnBattlefield)), source)
            : null;
    }

    private static bool IsSource(string text, Phrase phrase) => SelfReference.IsWholeReference(text, phrase.Card);

    internal static DurationDef.Conditional? ReadAffected(string words, bool readsEnchanted = false)
    {
        if (readsEnchanted && words == Enchanted)
            return new([new(DurationObject.Affected, DurationState.Enchanted)]);
        if (!words.StartsWith(HeldCounter, StringComparison.Ordinal) || !words.EndsWith(OnIt, StringComparison.Ordinal))
            return null;
        var named = words[HeldCounter.Length..^OnIt.Length];
        var name = named.StartsWith("an ", StringComparison.Ordinal) ? named[3..]
            : named.StartsWith("a ", StringComparison.Ordinal) ? named[2..] : "";
        var known = CounterWords.Of(name);
        if (name.Length == 0 || (known is null && name.Any(c => !char.IsAsciiLetterLower(c)))
            || named != $"{CounterWords.Article(name)} {name}") return null;
        var counter = known?.Counter ?? new CounterType(SliceInfo.Sentence(name));
        return new([new(DurationObject.Affected, DurationState.HasCounter) { Counter = counter }]);
    }

    internal static string? PrintAffected(DurationDef.Conditional duration, bool readsEnchanted = false)
    {
        if (readsEnchanted && duration.Conditions is [{ Object: DurationObject.Affected, State: DurationState.Enchanted }])
            return Enchanted;
        if (duration.Conditions is not
            [{ Object: DurationObject.Affected, State: DurationState.HasCounter, Counter: { } counter }]) return null;
        var name = SliceInfo.Lower(counter.Name);
        return $"{HeldCounter}{CounterWords.Article(name)} {name}{OnIt}";
    }

    public string Render(DurationDef.Conditional node, IRenderer renderer)
    {
        var source = node.SourceWords ?? "~";
        if (node.Conditions.Any(t => t.Object != DurationObject.Source))
            throw new InvalidOperationException("This family renders conditions on the source.");
        return Prefix + (node.Conditions switch
        {
            [{ State: DurationState.Tapped }] => source + Tapped,
            [{ State: DurationState.OnBattlefield }] => source + Present,
            [{ State: DurationState.ControlledByYou }] => "you control " + source,
            [{ State: DurationState.ControlledByYou }, { State: DurationState.Tapped }] =>
                "you control " + source + " and " + source + Tapped,
            _ => throw new InvalidOperationException("This family does not render that combination of duration terms."),
        });
    }
}
