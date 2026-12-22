using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Target creature you control fights target creature you don't control" or "... an opponent controls"
/// (CR 701.14a): two target slots and one <see cref="EffectDef.Fight"/> (CR 115.1, 601.2c). The loyalty frame reads
/// it as its effect; the keyword action line <see cref="FightFamily"/> gives its spell the same definition.
/// </summary>
public sealed class TargetedFightEffectFamily : INodeFamily<EffectDef.Fight>
{
    private const string Mine = "target creature you control";
    private const string Verb = " fights ";
    private const string Opposed = "target creature an opponent controls";

    public string Id => "effect.targeted-fight";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Fight);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 601.2c", "CR 608.2b", "CR 701.14"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350773634",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Fight? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Mine + Verb, StringComparison.Ordinal)
            || TheirsOf(text[(Mine + Verb).Length..], grammar) is not { } theirs
            || grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = Mine }) is not { } mine) return null;
        var first = grammar.DeclareTarget(mine);
        return new EffectDef.Fight(first, grammar.DeclareTarget(theirs));
    }

    // The shared target reader has no reading of "you don't control"; its one typed form is the named spec.
    private static TargetSpec? TheirsOf(string text, IGrammar grammar) =>
        text == TargetSpec.CreaturePermanentYouDontControl.Description ? TargetSpec.CreaturePermanentYouDontControl
            : text == Opposed ? grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(text))
            : null;

    public string Render(EffectDef.Fight node, IRenderer renderer) =>
        $"{renderer.Target(node.First).Description}{Verb}{renderer.Target(node.Second).Description}";

    /// <summary>The spell of a printed fight line: the two targets and the fight.</summary>
    internal static SpellDef? SpellOf(string theirs)
    {
        var session = Grammar.Engine.Start();
        return session.Read<EffectDef.Fight>(NodeKind.Effect, new Phrase(Mine + Verb + theirs)) is { } fight
            ? new SpellDef(new Seq<TargetSpec>(session.Targets), fight)
            : null;
    }

    /// <summary>The source of a fight's two targets, or null when they are not the two this family declares.</summary>
    internal static (string Mine, string Theirs)? Sources(IReadOnlyList<TargetSpec> targets) =>
        targets is [var mine, var theirs] && SpellOf(theirs.Description) is { } spell && spell.Targets.SequenceEqual(targets)
            && TargetSpecSource.TryWrite(mine) is { } first && TargetSpecSource.TryWrite(theirs) is { } second
                ? (first, second)
                : null;

    /// <summary>The namespaces the sources of the two targets need.</summary>
    internal static readonly string[] SourceNamespaces = ["Majik.Core.CardText.Families", "Majik.Core.Cards.Types", "Majik.Core.Targeting"];
}
