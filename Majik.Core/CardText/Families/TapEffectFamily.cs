using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Tap target ..." or "Tap all ...": the permanents are determined once and change together
/// (CR 608.2b, 608.2f, 608.2h, 701.26a). A group may name a target player without targeting any member.</summary>
public sealed class TapEffectFamily : INodeFamily<EffectDef.Tap>
{
    private const string Verb = "tap ";
    private const string YourGroup = " " + ControllerPhrase.Yours;
    private const string PlayerGroup = " target player controls";
    private const string OpponentGroup = " target opponent controls";

    public string Id => "effect.tap";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Tap);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 608.2b", "CR 608.2f", "CR 608.2h", "CR 701.26a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Tap? Read(Phrase phrase, IGrammar grammar) =>
        ReadGroup(phrase, grammar) ?? (((Affected?)TapWords.Read(phrase, Verb, grammar)
            ?? TapWords.ReadSource(phrase, Verb, grammar)) is { } who ? new EffectDef.Tap(who) : null);

    public string Render(EffectDef.Tap node, IRenderer renderer) =>
        node.Who is Affected.ThisObject ? Verb + renderer.Render(NodeKind.Filter, node.Who)
            : GroupWords(node.Who, renderer.Target) ?? TapWords.Write(node.Who, Verb, renderer);

    internal static EffectDef.Tap? ReadGroup(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("tap all ", StringComparison.OrdinalIgnoreCase)
            && !phrase.Text.StartsWith("tap each ", StringComparison.OrdinalIgnoreCase)) return null;
        var words = phrase.Text[Verb.Length..];
        foreach (var (rider, target) in TargetRiders)
        {
            if (!words.Contains(rider, StringComparison.Ordinal)) continue;
            return AffectedGroupFamily.ReadSweepGroup(words.Replace(rider, YourGroup, StringComparison.Ordinal), phrase.Card)
                is { } controlled ? new EffectDef.Tap(new Affected.ControlledByTarget(controlled, grammar.DeclareTarget(target))) : null;
        }
        return AffectedGroupFamily.ReadSweepGroup(words, phrase.Card) is { } group ? new EffectDef.Tap(group) : null;
    }

    private static readonly (string Rider, TargetSpec Target)[] TargetRiders =
        [(PlayerGroup, TargetSpec.Player()), (OpponentGroup, TargetSpec.Opponent())];

    internal static string? StandaloneGroupWords(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        if (effect is not EffectDef.Tap tap) return null;
        if (tap.Who is Affected.Each each && targets.Count == 0) return GroupWords(each, _ => null);
        return tap.Who is Affected.ControlledByTarget { Slot: 0 } group && targets.Count == 1
            ? GroupWords(group, _ => targets[0]) : null;
    }

    internal static string? GroupWords(Affected who, Func<int, TargetSpec?> targetOf)
    {
        if (who is Affected.Each each && AffectedGroupFamily.PrintSweepGroup(each) is { } words) return Verb + words;
        if (who is not Affected.ControlledByTarget { Group: var group, Slot: var slot }
            || AffectedGroupFamily.PrintSweepGroup(group) is not { } controlled
            || !controlled.Contains(YourGroup, StringComparison.Ordinal)) return null;
        var target = targetOf(slot);
        foreach (var (rider, spec) in TargetRiders)
            if (target == spec) return Verb + controlled.Replace(YourGroup, rider, StringComparison.Ordinal);
        return null;
    }
}
