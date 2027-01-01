using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Put a +1/+1 counter on target creature", "put two +1/+1 counters on target creature", "put a flying counter on
/// target creature": the counters the number and the kind give, put on the object an ability's target names, all at once
/// through the one placement path so a replacement applies to them as one event (CR 122.1a, 122.1b, 122.6, 614.16, 616.1).
/// A target takes +1/+1, -1/-1 and the supported keyword counters (CR 115.1, 122.1b). The activated reader also
/// takes named markers for exactly one announced permanent (CR 115.1c). A printed reference to the
/// source takes fixed +1/+1, -1/-1 or marker counters, or one stun counter, without declaring a target (CR 122.1, 201.5,
/// 400.7). The counter words are <see cref="CounterWords"/>.
/// A group ("each creature you control") and an attached creature ("enchanted creature", "equipped creature") take
/// +1/+1 counters, and attached creatures also take -1/-1 counters. Neither declares a target: the group is picked as the effect resolves (CR 608.2c, 301.5, 303.4).</summary>
public sealed class PutCountersEffectFamily : INodeFamily<EffectDef.PutCounters>
{
    private const string FamilyId = "effect.put-counters";
    private const string Put = "put ";
    private const string On = " on ";
    private const string EachOf = "each of ";
    private const string Each = "each ";
    private const string StunSelf = "put a stun counter on it";
    private const int Largest = 5;

    public string Id => FamilyId;

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.PutCounters);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1a", "CR 122.1b", "CR 122.6", "CR 614.16", "CR 616.1"],
        Item = "Majik-Gaming/majik#6120",
        // Its claims come through PutCountersOnTargetFamily until composed lines are cited.
        Form = ProofForm.PerCardGames,
    };

    /// <summary>The C# that names a counter in a generated definition.</summary>
    internal static string SourceOf(CounterType counter) =>
        counter == CounterType.PlusOnePlusOne ? "CounterType." + nameof(CounterType.PlusOnePlusOne)
        : counter == CounterType.MinusOneMinusOne ? "CounterType." + nameof(CounterType.MinusOneMinusOne)
        : counter == CounterType.MinusZeroMinusTwo ? "CounterType." + nameof(CounterType.MinusZeroMinusTwo)
        : "CounterType." + string.Concat(counter.Name.Split(' ').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>The counter's printed name, or null for a kind a target is not given.</summary>
    internal static string? NameOf(CounterType counter) =>
        CounterWords.Of(counter) is { } row
            && (row.Kind is CounterWordKind.Size or CounterWordKind.Keyword || counter == CounterType.Shield) ? row.Word : null;

    /// <summary>The counter a printed kind names, or null for a kind a target is not given.</summary>
    internal static CounterType? CounterOf(string text) =>
        CounterWords.Of(text) is { } row && NameOf(row.Counter) is not null ? row.Counter : null;

    /// <summary>Whether the counter is a keyword counter (CR 122.1b): the permanent has the keyword while it has one.</summary>
    internal static bool IsKeyword(CounterType counter) => CounterWords.Of(counter) is { Kind: CounterWordKind.Keyword };

    internal static bool IsBoundedCounter(CounterType counter) => NameOf(counter) is not null || counter == CounterType.Stun;

    // The counters the source itself is given by a named reference: +1/+1, -1/-1 and the markers.
    private static bool NamesSource(CounterType counter) =>
        counter == CounterType.PlusOnePlusOne || counter == CounterType.MinusOneMinusOne || counter == CounterType.Loyalty
        || counter == CounterType.Shield || CounterWords.Of(counter) is { Kind: CounterWordKind.Marker };

    /// <summary>The article for one (<see cref="CounterWords.Article"/>), the word for two to five; null outside them.</summary>
    internal static string? Number(int count, string kind) =>
        count == 1 ? CounterWords.Article(kind)
        : count is > 1 and <= Largest ? LineText.NumberWord(count) : null;

    // The caller decides whether markers are permitted on the recipient. A word alone makes no claim on an ability.
    internal static (CounterType Counter, int Count)? ReadCounter(string words, bool onSource, bool bounded = false)
    {
        var parts = words.Split(' ');
        if (parts.Length < 3) return null;
        var (number, noun) = (parts[0], parts[^1]);
        var kind = string.Join(' ', parts[1..^1]);
        var counter = bounded && CounterWords.Of(kind) is { } fixedKind && IsBoundedCounter(fixedKind.Counter)
            ? fixedKind.Counter : !onSource ? CounterOf(kind)
            : CounterWords.Of(kind) is { } row && row.Counter != CounterType.Stun ? row.Counter
            : CounterWords.ForDoubling(kind)?.Counter == CounterType.Loyalty ? CounterType.Loyalty : null;
        var count = number is "a" or "an" ? 1 : LineText.NumberOf(number);
        return counter is not null && count is >= 1 and <= Largest && Number(count, kind) == number
            && noun == (count == 1 ? "counter" : "counters") ? (counter, count) : null;
    }

    internal static string? PrintCounter(CounterType counter, int count, bool onSource, bool bounded = false)
    {
        var kind = counter == CounterType.Loyalty && onSource ? CounterWords.ForDoubling(counter)?.Word
            : CounterWords.Of(counter) is { } word
            && (onSource && word.Kind == CounterWordKind.Marker || bounded && counter == CounterType.Stun)
            ? word.Word : NameOf(counter);
        return kind is not null && Number(count, kind) is { } number
            ? $"{number} {kind} {(count == 1 ? "counter" : "counters")}" : null;
    }

    public EffectDef.PutCounters? Read(Phrase phrase, IGrammar grammar) => Read(phrase, grammar, namedTargets: false);

    internal static EffectDef.PutCounters? ReadActivation(Phrase phrase, IGrammar grammar) =>
        Read(phrase, grammar, namedTargets: true);

    internal static EffectDef.PutCounters? ReadReflexive(Phrase phrase, IGrammar grammar) =>
        Read(phrase, grammar, namedTargets: true, optionalNamedTarget: true);

    private static EffectDef.PutCounters? Read(Phrase phrase, IGrammar grammar, bool namedTargets, bool optionalNamedTarget = false)
    {
        var text = phrase.Text;
        if (text.StartsWith(SupportCounters.Prefix, StringComparison.Ordinal))
            return SupportCounters.Read(phrase, grammar);
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        if (text == StunSelf)
            return EffectPhrases.Subject(grammar, phrase, "it") is Affected.ThisObject { PrintedReference: "it" } source
                ? new EffectDef.PutCounters(source, CounterType.Stun, 1) : null;
        var on = text.IndexOf(On, StringComparison.Ordinal);
        if (on <= Put.Length) return null;
        // "<number> <kind> counter(s)": the noun agrees with the number, so a node renders back to the words it was read from.
        // A kind may be two words ("double strike").
        var subject = text[(on + On.Length)..];
        var distributive = subject.StartsWith(EachOf, StringComparison.Ordinal);
        if (ReadCounter(text[Put.Length..on], onSource: true, bounded: distributive) is not { } amount) return null;
        var (counter, count) = amount;
        if ((counter == CounterType.PlusOnePlusOne || counter == CounterType.MinusZeroMinusTwo)
            && subject == "it" && phrase.Referent == Referent.TriggeringPermanent
            && EffectPhrases.Subject(grammar, phrase, subject) is Affected.TriggeringPermanent entrant)
            return new EffectDef.PutCounters(entrant, counter, count);
        if (counter == CounterType.MinusZeroMinusTwo) return null;
        // CR 201.5: "it" or a whole reference names the source; "it" after another permanent's entry is that permanent.
        // CR 306.5: this loyalty instruction reads only for the printed planeswalker itself.
        if (counter == CounterType.Loyalty
            && (phrase.Card is not { } card || !LineText.IsA(card, nameof(CardType.Planeswalker)))) return null;
        if (NamesSource(counter) && (subject is "it" or "her" || SelfReference.IsWholeReference(subject, phrase.Card))
            && EffectPhrases.Subject(grammar, phrase, subject) is Affected.ThisObject { PrintedReference: not null } self)
            return new EffectDef.PutCounters(self, counter, count);
        var marker = CounterWords.Of(counter) is { Kind: CounterWordKind.Marker };
        if (counter == CounterType.Loyalty) return null;
        if (marker ? !namedTargets : distributive ? !IsBoundedCounter(counter) : NameOf(counter) is null) return null;
        if (counter == CounterType.MinusOneMinusOne && namedTargets
            && AffectedAttachedFamily.ReadForSource(grammar, phrase, subject) is { } host)
            return new EffectDef.PutCounters(host, counter, count);
        if (counter == CounterType.PlusOnePlusOne && Untargeted(phrase, subject, grammar) is { } untargeted)
            return new EffectDef.PutCounters(untargeted, counter, count);

        var target = distributive ? subject[EachOf.Length..] : subject;
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = target }) is not { } spec
            || marker && !IsNamedCounterTarget(optionalNamedTarget ? spec with { Min = 1 } : spec)
            || distributive != (spec.Max > 1) || TargetPhraseFamily.Print(spec) != target) return null;
        // Stun counters are read on a fixed number of chosen permanents only.
        if (counter == CounterType.Stun && spec is not { Min: 0, Max: <= 10, MaximumQuantity: null }) return null;
        return new EffectDef.PutCounters(new Affected.Target(grammar.DeclareTarget(spec), distributive), counter, count);
    }

    // CR 115.1c: named marker activations announce exactly one permanent (no X, player or group).
    internal static bool IsNamedCounterTarget(TargetSpec spec) => spec is
        { Min: 1, Max: 1, MaximumQuantity: null, CountIsX: false, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } };

    // "each [group]" on the battlefield, or the creature the source is attached to. A plural group ("creatures you control")
    // is not a recipient of counters in print, and a subject beginning "each of" names targets.
    internal static Affected? Untargeted(Phrase phrase, string subject, IGrammar grammar)
    {
        if (subject is "enchanted creature" or "equipped creature")
            return grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = subject });
        if (!subject.StartsWith(Each, StringComparison.Ordinal) || subject.StartsWith(EachOf, StringComparison.Ordinal)) return null;
        return grammar.Read<Affected.Each>(NodeKind.Filter, phrase with { Text = subject }) is
            { Distributive: true, ManaValue: null, Filter: Targeting.ZoneSelector { Zone: Zones.ZoneType.Battlefield } } group ? group : null;
    }

    public string Render(EffectDef.PutCounters node, IRenderer renderer) => Render(node, renderer, namedTargets: false);

    internal static string RenderActivation(EffectDef.PutCounters node, IRenderer renderer) =>
        Render(node, renderer, namedTargets: true);

    private static string Render(EffectDef.PutCounters node, IRenderer renderer, bool namedTargets)
    {
        if (node.IsSupport) return SupportCounters.Render(node, renderer);
        if (node is { Who: Affected.ThisObject { PrintedReference: "it" }, Count: 1 } && node.Counter == CounterType.Stun)
            return StunSelf;
        var namedRecipient = node.Who is Affected.ThisObject { PrintedReference: not null }
            || namedTargets && node.Who is Affected.Target { JoinedSource: null, Distributive: false } target
                && CounterWords.Of(node.Counter) is { Kind: CounterWordKind.Marker }
                && IsNamedCounterTarget(renderer.Target(target.Slot));
        if (PrintCounter(node.Counter, node.Count, onSource: namedRecipient,
                bounded: node.Who is Affected.Target { Distributive: true }) is not { } counters)
            throw new InvalidOperationException($"{FamilyId} does not write {node}.");
        string subject;
        if (node.Who is Affected.ThisObject { PrintedReference: not null } self && NamesSource(node.Counter))
            subject = renderer.Render(NodeKind.Filter, self);
        else if (node.Who is Affected.TriggeringPermanent entrant
            && (node.Counter == CounterType.PlusOnePlusOne || node.Counter == CounterType.MinusZeroMinusTwo))
            subject = renderer.Render(NodeKind.Filter, entrant);
        else if (node.Who is Affected.Each { Distributive: true } each && node.Counter == CounterType.PlusOnePlusOne)
            subject = renderer.Render(NodeKind.Filter, each);
        else if (node.Who is Affected.AttachedHost host
            && (node.Counter == CounterType.PlusOnePlusOne || namedTargets && node.Counter == CounterType.MinusOneMinusOne))
            subject = renderer.Render(NodeKind.Filter, host);
        else if (node.Who is Affected.Target { JoinedSource: null } who)
            subject = RenderTarget(who, renderer);
        else
            throw new InvalidOperationException($"{FamilyId} does not write {node}.");
        return $"{Put}{counters}{On}{subject}";
    }

    private static string RenderTarget(Affected.Target who, IRenderer renderer)
    {
        var target = renderer.Target(who.Slot);
        if (who.Distributive != (target.Max > 1))
            throw new InvalidOperationException($"{FamilyId} cannot distribute counters over {target}.");
        return (who.Distributive ? EachOf : "") + renderer.Render(NodeKind.Filter, target);
    }
}
