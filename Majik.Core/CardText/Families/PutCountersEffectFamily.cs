using System.Globalization;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Put a +1/+1 counter on target creature", "put two +1/+1 counters on target creature": the counters the number and
/// the kind give, put on the object an ability's target names, all at once through the one placement path so a replacement
/// applies to them as one event (CR 122.1a, 122.6, 614.16, 616.1). The target is read through the grammar and declared as the
/// ability's own (CR 115.1); another subject is not read here.</summary>
public sealed class PutCountersEffectFamily : INodeFamily<EffectDef.PutCounters>
{
    private const string Put = "put ";
    private const string On = " on ";
    private const string EachOf = "each of ";
    private const int Largest = 5;

    public string Id => "effect.put-counters";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.PutCounters);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1a", "CR 122.6", "CR 614.16", "CR 616.1"],
        Item = "Majik-Gaming/majik#6120",
        // Its claims come through PutCountersOnTargetFamily until composed lines are cited.
        Form = ProofForm.PerCardGames,
    };

    /// <summary>The counters of a kind a family reads, with their printed name; null for a kind it does not.</summary>
    internal static string? NameOf(CounterType counter) =>
        CounterOf(counter.Name) is not null ? counter.Name : null;

    /// <summary>The counter a printed kind names; null for a kind the family does not read.</summary>
    internal static CounterType? CounterOf(string text) =>
        text switch
        {
            "+1/+1" => CounterType.PlusOnePlusOne,
            "-1/-1" => CounterType.MinusOneMinusOne,
            _ => null,
        };

    /// <summary>"a" for one, the word for two to five; null outside them.</summary>
    internal static string? Number(int count) => count == 1 ? "a" : count is > 1 and <= Largest ? LineText.NumberWord(count) : null;

    public EffectDef.PutCounters? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        var on = text.IndexOf(On, StringComparison.Ordinal);
        if (on <= Put.Length) return null;
        // "<number> <kind> counter(s)": the noun agrees with the number, so a node renders back to the words it was read from.
        if (text[Put.Length..on].Split(' ') is not [var number, var kind, var noun]
            || CounterOf(kind) is not { } counter) return null;
        var count = number == "a" ? 1 : LineText.NumberOf(number);
        if (count is < 1 or > Largest || Number(count) != number || noun != (count == 1 ? "counter" : "counters")) return null;
        var subject = text[(on + On.Length)..];
        var distributive = subject.StartsWith(EachOf, StringComparison.Ordinal);
        var target = distributive ? subject[EachOf.Length..] : subject;
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = target }) is not { } spec
            || distributive != (spec.Max > 1) || TargetPhraseFamily.Print(spec) != target) return null;
        return new EffectDef.PutCounters(new Affected.Target(grammar.DeclareTarget(spec), distributive), counter, count);
    }

    public string Render(EffectDef.PutCounters node, IRenderer renderer)
    {
        if (node.Who is not Affected.Target { JoinedSource: null } who
            || NameOf(node.Counter) is not { } kind || Number(node.Count) is not { } number)
            throw new InvalidOperationException($"{Id} does not write {node}.");
        var target = renderer.Target(who.Slot);
        if (who.Distributive != (target.Max > 1))
            throw new InvalidOperationException($"{Id} cannot distribute counters over {target}.");
        var prefix = who.Distributive ? EachOf : "";
        var noun = node.Count == 1 ? "counter" : "counters";
        return string.Create(CultureInfo.InvariantCulture,
            $"{Put}{number} {kind} {noun}{On}{prefix}{renderer.Render(NodeKind.Filter, target)}");
    }
}
