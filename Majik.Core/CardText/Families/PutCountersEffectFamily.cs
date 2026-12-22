using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Put a +1/+1 counter on target creature", "put two +1/+1 counters on target creature", "put a flying counter on
/// target creature": the counters the number and the kind give, put on the object an ability's target names, all at once
/// through the one placement path so a replacement applies to them as one event (CR 122.1a, 122.1b, 122.6, 614.16, 616.1).
/// A target takes +1/+1, -1/-1 and the supported keyword counters (CR 115.1, 122.1b). A printed reference to the
/// source takes fixed +1/+1 or gold counters, or one stun counter, without declaring a target (CR 122.1, 201.5, 400.7).
/// A group ("each creature you control") and an attached creature ("enchanted creature", "equipped creature") take
/// +1/+1 counters and declare no target either: the group is picked as the effect resolves (CR 608.2c, 301.5, 303.4).</summary>
public sealed class PutCountersEffectFamily : INodeFamily<EffectDef.PutCounters>
{
    private const string Put = "put ";
    private const string On = " on ";
    private const string EachOf = "each of ";
    private const string Each = "each ";
    private const string StunSelf = "put a stun counter on it";
    private const int Largest = 5;

    public string Id => "effect.put-counters";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.PutCounters);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1a", "CR 122.1b", "CR 122.6", "CR 614.16", "CR 616.1"],
        Item = "Majik-Gaming/majik#6120",
        // Its claims come through PutCountersOnTargetFamily until composed lines are cited.
        Form = ProofForm.PerCardGames,
    };

    /// <summary>The keyword counters a family reads (CR 122.1b), in their printed words. Decayed and exalted counters are
    /// not read: the engine does not run those keywords.</summary>
    private static readonly (string Text, CounterType Counter)[] KeywordKinds =
    [
        ("flying", CounterType.Flying), ("first strike", CounterType.FirstStrike), ("double strike", CounterType.DoubleStrike),
        ("deathtouch", CounterType.Deathtouch), ("haste", CounterType.Haste), ("hexproof", CounterType.Hexproof),
        ("indestructible", CounterType.Indestructible), ("lifelink", CounterType.Lifelink), ("menace", CounterType.Menace),
        ("reach", CounterType.Reach), ("shadow", CounterType.Shadow), ("trample", CounterType.Trample), ("vigilance", CounterType.Vigilance),
    ];

    /// <summary>The C# that names a counter in a generated definition.</summary>
    internal static string SourceOf(CounterType counter) =>
        counter == CounterType.PlusOnePlusOne ? "CounterType." + nameof(CounterType.PlusOnePlusOne)
        : counter == CounterType.MinusOneMinusOne ? "CounterType." + nameof(CounterType.MinusOneMinusOne)
        : "CounterType." + string.Concat(counter.Name.Split(' ').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>The counter's printed name, or null for a kind the family does not read.</summary>
    internal static string? NameOf(CounterType counter)
    {
        if (counter == CounterType.PlusOnePlusOne || counter == CounterType.MinusOneMinusOne) return counter.Name;
        foreach (var kind in KeywordKinds)
            if (kind.Counter == counter) return kind.Text;
        return null;
    }

    /// <summary>The counter a printed kind names, or null for a kind the family does not read.</summary>
    internal static CounterType? CounterOf(string text)
    {
        if (text == "+1/+1") return CounterType.PlusOnePlusOne;
        if (text == "-1/-1") return CounterType.MinusOneMinusOne;
        foreach (var kind in KeywordKinds)
            if (kind.Text == text) return kind.Counter;
        return null;
    }

    /// <summary>Whether the counter is a keyword counter (CR 122.1b): the permanent has the keyword while it has one.</summary>
    internal static bool IsKeyword(CounterType counter) =>
        counter != CounterType.PlusOnePlusOne && counter != CounterType.MinusOneMinusOne && counter != CounterType.Stun;

    /// <summary>"a" for one ("an" before a vowel), the word for two to five; null outside them.</summary>
    internal static string? Number(int count, string kind) =>
        count == 1 ? kind[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a"
        : count is > 1 and <= Largest ? LineText.NumberWord(count) : null;

    // Named markers are supported only on explicit source references. Adding a new marker here does not admit a target
    // or a whole ability that uses it.
    internal static (CounterType Counter, int Count)? ReadCounter(string words, bool onSource)
    {
        var parts = words.Split(' ');
        if (parts.Length < 3) return null;
        var (number, noun) = (parts[0], parts[^1]);
        var kind = string.Join(' ', parts[1..^1]);
        var counter = onSource ? kind switch { "gold" => CounterType.Gold, "charge" => CounterType.Charge, _ => CounterOf(kind) }
            : CounterOf(kind);
        var count = number is "a" or "an" ? 1 : LineText.NumberOf(number);
        return counter is not null && count is >= 1 and <= Largest && Number(count, kind) == number
            && noun == (count == 1 ? "counter" : "counters") ? (counter, count) : null;
    }

    internal static string? PrintCounter(CounterType counter, int count, bool onSource)
    {
        var kind = onSource && counter == CounterType.Gold ? "gold" : onSource && counter == CounterType.Charge ? "charge" : NameOf(counter);
        return kind is not null && Number(count, kind) is { } number
            ? $"{number} {kind} {(count == 1 ? "counter" : "counters")}" : null;
    }

    public EffectDef.PutCounters? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        if (text == StunSelf)
            return EffectPhrases.Subject(grammar, phrase, "it") is Affected.ThisObject { PrintedReference: "it" } source
                ? new EffectDef.PutCounters(source, CounterType.Stun, 1) : null;
        var on = text.IndexOf(On, StringComparison.Ordinal);
        if (on <= Put.Length) return null;
        // "<number> <kind> counter(s)": the noun agrees with the number, so a node renders back to the words it was read from.
        // A kind may be two words ("double strike").
        if (ReadCounter(text[Put.Length..on], onSource: true) is not { } amount) return null;
        var (counter, count) = amount;
        var subject = text[(on + On.Length)..];
        if (counter == CounterType.PlusOnePlusOne && subject == "it" && phrase.Referent == Referent.TriggeringPermanent
            && EffectPhrases.Subject(grammar, phrase, subject) is Affected.TriggeringPermanent entrant)
            return new EffectDef.PutCounters(entrant, counter, count);
        if ((counter == CounterType.PlusOnePlusOne && subject == "it"
                || (counter == CounterType.PlusOnePlusOne || counter == CounterType.Gold)
                    && SelfReference.IsWholeReference(subject, phrase.Card))
            && EffectPhrases.Subject(grammar, phrase, subject) is Affected.ThisObject { PrintedReference: not null } self)
            return new EffectDef.PutCounters(self, counter, count);
        if (NameOf(counter) is null) return null;
        if (counter == CounterType.PlusOnePlusOne && Untargeted(phrase, subject, grammar) is { } untargeted)
            return new EffectDef.PutCounters(untargeted, counter, count);

        var distributive = subject.StartsWith(EachOf, StringComparison.Ordinal);
        var target = distributive ? subject[EachOf.Length..] : subject;
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = target }) is not { } spec
            || distributive != (spec.Max > 1) || TargetPhraseFamily.Print(spec) != target) return null;
        return new EffectDef.PutCounters(new Affected.Target(grammar.DeclareTarget(spec), distributive), counter, count);
    }

    // "each [group]" on the battlefield, or the creature the source is attached to. A plural group ("creatures you control")
    // is not a recipient of counters in print, and a subject beginning "each of" names targets.
    private static Affected? Untargeted(Phrase phrase, string subject, IGrammar grammar)
    {
        if (subject is "enchanted creature" or "equipped creature")
            return grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = subject });
        if (!subject.StartsWith(Each, StringComparison.Ordinal) || subject.StartsWith(EachOf, StringComparison.Ordinal)) return null;
        return grammar.Read<Affected.Each>(NodeKind.Filter, phrase with { Text = subject }) is
            { Distributive: true, ManaValue: null, Filter: Targeting.ZoneSelector { Zone: Zones.ZoneType.Battlefield } } group ? group : null;
    }

    public string Render(EffectDef.PutCounters node, IRenderer renderer)
    {
        if (node is { Who: Affected.ThisObject { PrintedReference: "it" }, Count: 1 } && node.Counter == CounterType.Stun)
            return StunSelf;
        var onSource = node.Who is Affected.ThisObject { PrintedReference: not null };
        if (PrintCounter(node.Counter, node.Count, onSource) is not { } counters)
            throw new InvalidOperationException($"{Id} does not write {node}.");
        string subject;
        if (node.Who is Affected.ThisObject { PrintedReference: not null } self
            && (node.Counter == CounterType.PlusOnePlusOne || node.Counter == CounterType.Gold))
            subject = renderer.Render(NodeKind.Filter, self);
        else if (node.Who is Affected.TriggeringPermanent entrant && node.Counter == CounterType.PlusOnePlusOne)
            subject = renderer.Render(NodeKind.Filter, entrant);
        else if (node.Who is Affected.Each { Distributive: true } or Affected.AttachedHost
            && node.Counter == CounterType.PlusOnePlusOne)
            subject = node.Who is Affected.Each each
                ? renderer.Render(NodeKind.Filter, each) : renderer.Render(NodeKind.Filter, (Affected.AttachedHost)node.Who);
        else if (node.Who is Affected.Target { JoinedSource: null } who)
            subject = RenderTarget(who, renderer);
        else
            throw new InvalidOperationException($"{Id} does not write {node}.");
        return $"{Put}{counters}{On}{subject}";
    }

    private string RenderTarget(Affected.Target who, IRenderer renderer)
    {
        var target = renderer.Target(who.Slot);
        if (who.Distributive != (target.Max > 1))
            throw new InvalidOperationException($"{Id} cannot distribute counters over {target}.");
        return (who.Distributive ? EachOf : "") + renderer.Render(NodeKind.Filter, target);
    }
}
