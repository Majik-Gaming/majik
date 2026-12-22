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
    private const string Mine = "target creature you control fights ";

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
        var text = phrase.Text;
        if (!text.StartsWith(Mine, StringComparison.Ordinal) && !text.StartsWith("Target creature you control fights ", StringComparison.Ordinal))
            return null;
        var other = SliceInfo.Lower(text[Mine.Length..]);
        var theirs = other == TargetSpec.CreaturePermanentYouDontControl.Description ? TargetSpec.CreaturePermanentYouDontControl
            : other == TargetSpec.CreaturePermanentAnOpponentControls.Description ? TargetSpec.CreaturePermanentAnOpponentControls
            : null;
        if (theirs is null) return null;
        var first = grammar.DeclareTarget(TargetSpec.CreaturePermanentYouControl);
        return new EffectDef.Fight(first, grammar.DeclareTarget(theirs));
    }

    public string Render(EffectDef.Fight node, IRenderer renderer) =>
        $"{renderer.Target(node.First).Description} fights {renderer.Target(node.Second).Description}";

    /// <summary>The spell of a printed fight line: the two targets and the fight.</summary>
    internal static SpellDef? SpellOf(string theirs)
    {
        var second = theirs == TargetSpec.CreaturePermanentYouDontControl.Description ? TargetSpec.CreaturePermanentYouDontControl
            : theirs == TargetSpec.CreaturePermanentAnOpponentControls.Description ? TargetSpec.CreaturePermanentAnOpponentControls
            : null;
        return second is null
            ? null
            : new SpellDef(Seq.Of(TargetSpec.CreaturePermanentYouControl, second), new EffectDef.Fight(0, 1));
    }

    /// <summary>The source of a fight's two targets, or null when they are not the two this family declares.</summary>
    internal static (string Mine, string Theirs)? Sources(IReadOnlyList<TargetSpec> targets) =>
        targets is [var mine, var theirs] && mine == TargetSpec.CreaturePermanentYouControl
            ? theirs == TargetSpec.CreaturePermanentYouDontControl
                ? ("TargetSpec.CreaturePermanentYouControl", "TargetSpec.CreaturePermanentYouDontControl")
                : theirs == TargetSpec.CreaturePermanentAnOpponentControls
                    ? ("TargetSpec.CreaturePermanentYouControl", "TargetSpec.CreaturePermanentAnOpponentControls")
                    : null
            : null;
}
