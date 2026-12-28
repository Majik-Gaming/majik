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
    internal const string AfterPlacement = ", then " + Prefix;

    public string Id => "effect.double-counters";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.DoubleCounters);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 701.10e", "CR 608.2b", "CR 608.2c", "CR 122.6");

    public EffectDef.DoubleCounters? Read(Phrase phrase, IGrammar grammar)
    {
        if (ReadWords(phrase.Text) is not { } parsed) return null;
        var (counter, words) = parsed;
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

    private static (CounterType? Counter, string Who)? ReadWords(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var on = text.IndexOf(On, Prefix.Length, StringComparison.Ordinal);
        if (on < 0) return null;
        var kind = text[Prefix.Length..on];
        var who = text[(on + On.Length)..];
        if (kind == EveryKind) return (null, who);
        if (!kind.EndsWith(NamedKind, StringComparison.Ordinal)) return null;
        var name = kind[..^NamedKind.Length];
        var counter = CounterWords.ForDoubling(name)?.Counter;
        return counter is null ? null : (counter, who);
    }

    /// <summary>CR 601.2c, 608.2b–c. A placement followed by doubling on “it” or “that creature” has one target.
    /// The number the second step reads includes the counters actually placed by the first, after replacements.</summary>
    internal static EffectDef.Instructions? ReadAfterPlacement(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith("put ", StringComparison.Ordinal)) return null;
        var split = text.IndexOf(AfterPlacement, StringComparison.Ordinal);
        if (split < 0 || ReadWords(text[(split + ", then ".Length)..]) is not { } parsed) return null;
        var (counter, pronoun) = parsed;
        EffectDef.DoubleCounters.PreviousTarget? reference = pronoun switch
        {
            "it" => EffectDef.DoubleCounters.PreviousTarget.It,
            "that creature" => EffectDef.DoubleCounters.PreviousTarget.ThatCreature,
            _ => null,
        };
        if (reference is null) return null;
        var first = phrase with { Text = text[..split] };
        var probe = Grammar.Engine.Start(phrase.Card);
        if (probe.Read<EffectDef.PutCounters>(NodeKind.Effect, first) is not { Who: Affected.Target { Distributive: false } }
            || probe.Targets is not [var spec] || !IsPermanentTarget(spec)
            || reference == EffectDef.DoubleCounters.PreviousTarget.ThatCreature
                && !spec.Description.StartsWith("target creature", StringComparison.Ordinal))
            return null;
        if (grammar.Read<EffectDef.PutCounters>(NodeKind.Effect, first) is not { Who: Affected.Target target } put) return null;
        return new EffectDef.Instructions(Seq.Of<EffectDef>(put, new EffectDef.DoubleCounters(target, counter)
        {
            EarlierTarget = reference,
        })) { Joins = Seq.Of(EffectDef.StepJoin.CommaThen) };
    }

    internal static bool IsPlacementThenDouble(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.CommaThen],
        Steps: [EffectDef.PutCounters { Who: Affected.Target put },
            EffectDef.DoubleCounters { Who: Affected.Target doubled, EarlierTarget: not null }],
    } && put == doubled;

    internal static bool IsPermanentTarget(TargetSpec spec) =>
        spec is { Filter: ZoneSelector { Zone: ZoneType.Battlefield }, MaximumQuantity: null, CountIsX: false };

    public string Render(EffectDef.DoubleCounters node, IRenderer renderer)
    {
        var kind = node.Counter is null ? EveryKind
            : (CounterWords.ForDoubling(node.Counter)?.Word ?? node.Counter.Name.ToLowerInvariant()) + NamedKind;
        var subject = node.EarlierTarget switch
        {
            EffectDef.DoubleCounters.PreviousTarget.It => "it",
            EffectDef.DoubleCounters.PreviousTarget.ThatCreature => "that creature",
            _ => node.Who is Affected.Target target
                ? (target.Distributive && !target.NoEach ? EachOf : "") + renderer.Render(NodeKind.Filter, renderer.Target(target.Slot))
                : renderer.Render(NodeKind.Filter, node.Who),
        };
        return Prefix + kind + On + subject;
    }

    internal static bool Takes(EffectDef.DoubleCounters effect, IReadOnlyList<TargetSpec> targets) =>
        effect.Who is Affected.Target { JoinedSource: null } target
            ? targets is [var spec] && IsPermanentTarget(spec) && target.Distributive == (spec.Max > 1)
            : targets.Count == 0;
}
