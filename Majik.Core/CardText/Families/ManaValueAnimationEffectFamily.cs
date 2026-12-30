using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Animate the chosen artifact at its mana value at resolution (CR 202.3, 608.2h, 611.2c, 613.4b).</summary>
public sealed class ManaValueAnimationEffectFamily : INodeFamily<EffectDef.AnimatePermanent>
{
    private const string Duration = "until your next turn, ";
    private const string Form = " becomes an artifact creature with power and toughness each equal to its mana value";
    private const string TargetWords = "up to one target noncreature artifact";

    public string Id => "effect.animate-at-mana-value";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.AnimatePermanent);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 202.3", "CR 608.2h", "CR 611.2c", "CR 613.4b"],
        Form = ProofForm.PerCardGames,
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360843916",
    };

    public EffectDef.AnimatePermanent? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Duration, StringComparison.Ordinal) || !text.EndsWith(Form, StringComparison.Ordinal)
            || text.Length <= Duration.Length + Form.Length
            || grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = text[Duration.Length..^Form.Length] }) is not { } target
            || !IsTarget(target)) return null;
        return new(new Affected.Target(grammar.DeclareTarget(target)), 0, 0, default, default, default,
            SizeFromManaValue: true, UntilYourNextTurn: true);
    }

    internal static bool Accepts(EffectDef.AnimatePermanent node, TargetSpec target) =>
        node is { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }, Power: 0, Toughness: 0,
            Subtypes.Count: 0, Colors.Count: 0, Keywords.Count: 0, SizeFromManaValue: true, UntilYourNextTurn: true }
        && IsTarget(target);

    private static bool IsTarget(TargetSpec target) => target is
        { Min: 0, Max: 1, Filter: ZoneSelector { Filter: ObjectFilter.And }, Description: TargetWords }
        && TargetPhraseFamily.Print(target) == TargetWords;

    public string Render(EffectDef.AnimatePermanent node, IRenderer renderer) =>
        Duration + TargetPhraseFamily.Print(renderer.Target(((Affected.Target)node.Who).Slot)) + Form;
}
