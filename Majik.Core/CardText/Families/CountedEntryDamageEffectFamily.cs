using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "It deals X damage to any target, where X is the number of [group]." The entry trigger names the dealer
/// (CR 120.7, 603.6a), its ability chooses the target (CR 115.4, 603.3d), and the amount counts the battlefield
/// as the ability resolves (CR 107.3, 608.2h). A count clause is required to bind X.
/// </summary>
public sealed class CountedEntryDamageEffectFamily : INodeFamily<EffectDef.DealDamage>
{
    private const string Prefix = "it deals X damage to any target, where X is the number of ";

    internal static bool MayReadIn(string frame) => frame.Contains(", " + Prefix, StringComparison.Ordinal);

    public string Id => "effect.counted-entry-damage";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.DealDamage);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 107.3", "CR 115.4", "CR 120.7", "CR 603.3d", "CR 603.6a", "CR 608.2h");

    public EffectDef.DealDamage? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Referent != Referent.TriggeringPermanent || !phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)
            || AffectedGroupFamily.ReadBattlefieldCount(phrase.Text[Prefix.Length..]) is not { } group) return null;
        var slot = grammar.DeclareTarget(TargetSpec.AnyTarget());
        return new(new Affected.Target(slot), new QuantityDef.CountOf(group), new Affected.TriggeringPermanent());
    }

    public string Render(EffectDef.DealDamage node, IRenderer renderer) =>
        node is
        {
            Dealer: Affected.TriggeringPermanent, Recipient: Affected.Target { JoinedSource: null, Distributive: false } target,
            Amount: QuantityDef.CountOf { Group: var group }, Players: DamagedPlayers.None,
        } && renderer.Target(target.Slot) == TargetSpec.AnyTarget()
            && AffectedGroupFamily.PrintBattlefieldCount(group) is { } count
            ? Prefix + count
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
