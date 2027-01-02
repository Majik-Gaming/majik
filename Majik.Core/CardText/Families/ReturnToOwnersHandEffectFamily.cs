using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "return target creature to its owner's hand", "return up to two target creatures to their owners' hands" (CR 400.3): the
/// chosen targets go to their owners' hands together. A group without targets is not read here, and neither is a card in
/// another zone.
/// </summary>
public sealed class ReturnToOwnersHandEffectFamily : INodeFamily<EffectDef.ReturnToOwnersHand>
{
    private const string Verb = "return ";
    private const string One = " to its owner's hand";
    private const string Many = " to their owners' hands";
    private const string SharedOwner = " to their owner's hand";

    internal static bool HasReturnWords(string text) =>
        text.StartsWith("Return ", StringComparison.Ordinal)
        && (text.EndsWith(One + ".", StringComparison.Ordinal) || text.EndsWith(Many + ".", StringComparison.Ordinal)
            || text.EndsWith(SharedOwner + ".", StringComparison.Ordinal));

    public string Id => "effect.return-to-owners-hand";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.ReturnToOwnersHand);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 400.3", "CR 608.2b", "CR 608.2c"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984824",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ReturnToOwnersHand? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        if (text == ReturnHostRow.Together && AffectedAttachedFamily.Offers(phrase.Card, Attachment.Enchanted))
            return new EffectDef.ReturnToOwnersHand(ReturnHostRow.HostAndAura);
        // "Their owner's hand" is printed where the targets are yours, and is read only there.
        var shared = text.EndsWith(SharedOwner, StringComparison.Ordinal);
        var several = shared || text.EndsWith(Many, StringComparison.Ordinal);
        var suffix = shared ? SharedOwner : several ? Many : One;
        if (!text.EndsWith(suffix, StringComparison.Ordinal) || text.Length <= Verb.Length + suffix.Length) return null;
        var subject = text[Verb.Length..^suffix.Length];
        if (!several && AffectedAttachedFamily.ReadForSource(grammar, phrase, subject) is { } host)
            return new EffectDef.ReturnToOwnersHand(host);
        if (shared && !subject.EndsWith(" you control", StringComparison.Ordinal)
            || RemovalPhrase.ReadTarget(phrase, subject, grammar, exactX: true) is not { } spec
            || spec.Max > 1 != several || !ReadsCount(spec)) return null;
        return new EffectDef.ReturnToOwnersHand(RemovalPhrase.Declare(grammar, spec)) { OneOwner = shared };
    }

    internal static bool ReadsCount(Targeting.TargetSpec spec) =>
        (spec.Min == spec.Max || spec.Max > 1 && spec.Min == 0 || spec is { Min: 1, Max: 2 })
        && (!spec.CountIsX || spec.Description == "X target nonland permanents");

    public string Render(EffectDef.ReturnToOwnersHand node, IRenderer renderer)
    {
        if (node.Who is Affected.AttachedHost host) return Verb + renderer.Render(NodeKind.Filter, host) + One;
        if (ReturnHostRow.IncludesAura(node.Who)) return ReturnHostRow.Together;
        var (targets, several) = RemovalPhrase.Write(node.Who, renderer);
        return Verb + targets + (!several ? One : node.OneOwner ? SharedOwner : Many);
    }
}
