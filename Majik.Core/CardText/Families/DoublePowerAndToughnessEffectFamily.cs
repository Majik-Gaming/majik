using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Double the power and toughness of each creature you control until end of turn (CR 701.10a-c).</summary>
public sealed class DoublePowerAndToughnessEffectFamily : INodeFamily<EffectDef.DoublePowerAndToughness>
{
    private const string Prefix = "double the power and toughness of ";
    private const string Group = "each creature you control";
    private const string Duration = " until end of turn";
    private const string Double = "double ";
    private const string Power = "'s power" + Duration;

    public string Id => "effect.double-power-and-toughness";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.DoublePowerAndToughness);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 701.10a", "CR 701.10b", "CR 701.10c", "CR 613.4c");

    internal static bool IsTeam(Affected who) =>
        who is Affected.Each { Distributive: true, SourceReference: null, ManaValue: null } group
        && group.Filter == Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl);

    public EffectDef.DoublePowerAndToughness? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Prefix + Group + Duration
        && EffectPhrases.Subject(grammar, phrase, Group) is Affected.Each who && IsTeam(who) ? new(who)
        : phrase.Text.Length > Double.Length + Power.Length && phrase.Text.StartsWith(Double, StringComparison.Ordinal)
            && phrase.Text.EndsWith(Power, StringComparison.Ordinal)
            && EffectPhrases.Subject(grammar, phrase, phrase.Text[Double.Length..^Power.Length]) is Affected.ThisObject self
                ? new(self) { PowerOnly = true } : null;

    public string Render(EffectDef.DoublePowerAndToughness node, IRenderer renderer) =>
        node.PowerOnly ? Double + renderer.Render(NodeKind.Filter, node.Who) + Power
            : Prefix + renderer.Render(NodeKind.Filter, node.Who) + Duration;
}
