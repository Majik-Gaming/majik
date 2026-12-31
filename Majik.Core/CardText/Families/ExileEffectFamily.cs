using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"exile target nonland permanent" (CR 406, 701.13a): the chosen targets are exiled together. "exile all black
/// creatures" and "exile each ..." name a group without targets (<see cref="AffectedGroupFamily.ReadInstructionGroup"/>),
/// picked as the instruction is done (CR 608.2c, 608.2h). The source's departure can end either exile (CR 610.3). "exile that
/// creature" after an event about one other permanent is that object, while it is still the same one (CR 400.7).</summary>
public sealed class ExileEffectFamily : INodeFamily<EffectDef.Exile>
{
    private const string Verb = "exile ";
    private const string ThatCreature = "that creature";

    private const string Until = " until ";
    private const string Leaves = " leaves the battlefield";

    public string Id => "effect.exile";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Exile);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 406.1", "CR 603.10a", "CR 608.2b", "CR 608.2c", "CR 610.3", "CR 701.13a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Exile? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var words = text[Verb.Length..];
        if (words == "enchanted creature")
            return new EffectDef.Exile(new Affected.AttachedHost(Attachment.Enchanted));
        if (words == ThatCreature)
            return phrase.Referent == Referent.TriggeringPermanent
                ? new EffectDef.Exile(new Affected.TriggeringPermanent(ThatCreature)) : null;
        string? source = null;
        var until = words.IndexOf(Until, StringComparison.Ordinal);
        if (until >= 0)
        {
            if (!words.EndsWith(Leaves, StringComparison.Ordinal)
                || until + Until.Length >= words.Length - Leaves.Length
                || phrase.Card is { } face && (LineText.IsA(face, "Instant") || LineText.IsA(face, "Sorcery"))) return null;
            source = words[(until + Until.Length)..^Leaves.Length];
            if (!SelfReference.IsWholeReference(source, phrase.Card)
                && !(source == "it" && phrase.Referent == Referent.Source)) return null;
            words = words[..until];
        }
        // The duration reads sweep groups, including bounds and opposing controllers. Plain exile
        // keeps the instruction spelling used by its spell and trigger rows.
        Affected? who = RemovalPhrase.NamesAGroup(words)
            ? source is null ? AffectedGroupFamily.ReadInstructionGroup(words, phrase.Card)
                : AffectedGroupFamily.ReadSweepGroup(words, phrase.Card)
            : source is not null && words == TargetSpec.CreatureDefendingPlayerControls.Description
                ? new Affected.Target(grammar.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls))
                : source is null && AffectedAttachedFamily.ReadForSource(grammar, phrase, words) is { } attached
                    ? attached : RemovalPhrase.Read(phrase, words, grammar, exactX: true);
        return who is null ? null : new EffectDef.Exile(who) { UntilSourceLeaves = source };
    }

    public string Render(EffectDef.Exile node, IRenderer renderer) =>
        Verb + WhoWords(node, renderer) + (node.UntilSourceLeaves is { } self ? Until + self + Leaves : "");

    private static string WhoWords(EffectDef.Exile node, IRenderer renderer) =>
        node.Who is Affected.Each group ? GroupWords(group, node)
        : node.Who is Affected.TriggeringPermanent { PrintedReference: ThatCreature } ? ThatCreature
        : node.Who is Affected.AttachedHost host ? renderer.Render(NodeKind.Filter, host)
        : RemovalPhrase.Write(node.Who, renderer).Text;

    private static string GroupWords(Affected.Each group, EffectDef.Exile node) =>
        (node.UntilSourceLeaves is null ? AffectedGroupFamily.PrintInstructionGroup(group) : AffectedGroupFamily.PrintSweepGroup(group))
        ?? throw new InvalidOperationException($"Exile has no words for {group}.");
}
