using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.10e, 115.1, 608.2b–c. Double the named counter kind or all kinds, on the selected battlefield
/// permanents. The words use the counter names and permanent phrases shared with counter placements.</summary>
public sealed class DoubleCountersEffectFamily : INodeFamily<EffectDef.DoubleCounters>
{
    internal const string Prefix = "double the number of ";
    private const string EveryKind = "each kind of counter";
    private const string NamedKind = " counters";
    private const string On = " on ";
    private const string EachOf = "each of ";

    private static readonly CounterType[] RulesCounters =
        [CounterType.Defense, CounterType.Loyalty, CounterType.Lore, CounterType.Level, CounterType.Time];

    private static string NameOf(CounterType counter) => counter.Name.ToLowerInvariant();

    public string Id => "effect.double-counters";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.DoubleCounters);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 701.10e", "CR 608.2b", "CR 608.2c", "CR 122.6");

    public EffectDef.DoubleCounters? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var on = phrase.Text.IndexOf(On, Prefix.Length, StringComparison.Ordinal);
        if (on < 0) return null;
        var kind = phrase.Text[Prefix.Length..on];
        CounterType? counter = null;
        if (kind != EveryKind)
        {
            if (!kind.EndsWith(NamedKind, StringComparison.Ordinal)) return null;
            var name = kind[..^NamedKind.Length];
            counter = CounterWords.Of(name)?.Counter ?? Array.Find(RulesCounters, known => NameOf(known) == name);
            if (counter is null) return null;
        }

        var words = phrase.Text[(on + On.Length)..];
        if (words == "it" || SelfReference.IsWholeReference(words, phrase.Card))
            return EffectPhrases.Subject(grammar, phrase, words) is (Affected.ThisObject or Affected.TriggeringPermanent) and var namedObject
                ? new(namedObject, counter) : null;
        if (PutCountersEffectFamily.Untargeted(phrase, words, grammar) is { } group)
            return new(group, counter);

        var each = words.StartsWith(EachOf, StringComparison.Ordinal);
        var target = each ? words[EachOf.Length..] : words;
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = target }) is not { } spec
            || !IsPermanentTarget(spec) || each && spec.Max == 1 || TargetPhraseFamily.Print(spec) != target)
            return null;
        return new(new Affected.Target(grammar.DeclareTarget(spec), spec.Max > 1) { NoEach = spec.Max > 1 && !each },
            counter);
    }

    internal static bool IsPermanentTarget(TargetSpec spec) =>
        spec is { Filter: ZoneSelector { Zone: ZoneType.Battlefield }, MaximumQuantity: null, CountIsX: false };

    public string Render(EffectDef.DoubleCounters node, IRenderer renderer)
    {
        var kind = node.Counter is null ? EveryKind
            : (CounterWords.Of(node.Counter)?.Word ?? NameOf(node.Counter)) + NamedKind;
        var subject = node.Who switch
        {
            Affected.Target target => (target.Distributive && !target.NoEach ? EachOf : "")
                + renderer.Render(NodeKind.Filter, renderer.Target(target.Slot)),
            Affected.ThisObject self => renderer.Render(NodeKind.Filter, self),
            Affected.Each group => renderer.Render(NodeKind.Filter, group),
            Affected.AttachedHost attached => renderer.Render(NodeKind.Filter, attached),
            Affected.TriggeringPermanent => "it",
            _ => throw new InvalidOperationException($"{Id} does not write {node.Who}."),
        };
        return Prefix + kind + On + subject;
    }

    internal static bool Takes(EffectDef.DoubleCounters effect, IReadOnlyList<TargetSpec> targets) =>
        effect.Who is Affected.Target { JoinedSource: null } target
            ? targets is [var spec] && IsPermanentTarget(spec) && target.Distributive == (spec.Max > 1)
            : targets.Count == 0;
}
