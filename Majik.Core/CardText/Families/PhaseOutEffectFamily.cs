using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One permanent instruction, bound to an existing target slot or the source (CR 115.1, 603.3d, 702.26).
/// A source and targets in the same sentence form one group. The bounds are part of the target slot.</summary>
public sealed class PhaseOutEffectFamily : INodeFamily<EffectDef.PhaseOut>
{
    private const string Singular = " phases out";
    private const string Plural = " phase out";
    private const string Join = " and ";

    /// <summary>Why no game replaces the instruction.</summary>
    internal const string NoReplacement = "CR 614.1: no card replaces phasing out; \"can't phase out\" (CR 614.17: Spatial Binding, "
        + "Ertai's Familiar) is not read (project 352985565)";

    public string Id => "effect.phase-out";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.PhaseOut);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 400.7", "CR 608.2b", "CR 702.26"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985565",
        Form = ProofForm.PerCardGames,
    };

    internal static bool HasWords(string text) =>
        text.Contains(Singular, StringComparison.Ordinal) || text.Contains(Plural, StringComparison.Ordinal);

    public EffectDef.PhaseOut? Read(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text;
        var plural = words.EndsWith(Plural, StringComparison.Ordinal);
        if (!plural && !words.EndsWith(Singular, StringComparison.Ordinal)) return null;
        var subject = words[..^(plural ? Plural.Length : Singular.Length)];
        var split = subject.IndexOf(Join, StringComparison.Ordinal);
        Affected.ThisObject? source = null;
        if (split >= 0)
        {
            source = ReadSource(phrase with { Text = subject[..split] }, grammar);
            if (source is null || !plural) return null;
            subject = subject[(split + Join.Length)..];
        }
        else if (!plural)
        {
            var named = phrase with { Text = subject };
            if (ReadSource(named, grammar) is { } self) return new(self);
            if (grammar.Read<Affected.AttachedHost>(NodeKind.Filter, named) is { } attached) return new(attached);
        }

        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = subject }) is not { } spec
            || !TakesPermanent(spec) || plural != (source is not null || spec.Max > 1)) return null;

        return new(new Affected.Target(grammar.DeclareTarget(spec), spec.Max > 1, source)
            { NoEach = spec.Max > 1 });
    }

    private static Affected.ThisObject? ReadSource(Phrase phrase, IGrammar grammar) =>
        SliceInfo.Lower(phrase.Text) == "it" && phrase.Referent == Referent.Source
            ? new Affected.ThisObject("it")
            : grammar.Read<Affected.ThisObject>(NodeKind.Filter, phrase);

    internal static bool Accepts(EffectDef.PhaseOut phase, IReadOnlyList<TargetSpec> targets)
    {
        if (phase.Who is Affected.ThisObject or Affected.AttachedHost) return targets.Count == 0;
        return phase.Who is Affected.Target { Slot: 0 } aimed && targets is [var spec] && TakesPermanent(spec)
            && aimed.Distributive == (spec.Max > 1) && aimed.NoEach == aimed.Distributive;
    }

    private static bool TakesPermanent(TargetSpec spec) => spec is
    {
        Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        SeatBinding: null, CountIsX: false, MaximumQuantity: null,
        Rules: { DistinctFromRequest: null, ControlledByRequest: null },
    };

    public string Render(EffectDef.PhaseOut node, IRenderer renderer)
    {
        if (node.Who is Affected.Target { JoinedSource: { } source } joined)
            return renderer.Render(NodeKind.Filter, source) + Join
                + renderer.Render(NodeKind.Filter, renderer.Target(joined.Slot)) + Plural;
        if (node.Who is Affected.Target target)
            return renderer.Render(NodeKind.Filter, target) + (target.Distributive ? Plural : Singular);
        if (node.Who is Affected.ThisObject or Affected.AttachedHost)
            return renderer.Render(NodeKind.Filter, node.Who) + Singular;
        throw new InvalidOperationException("The phasing instruction must name a source or target permanents.");
    }
}
