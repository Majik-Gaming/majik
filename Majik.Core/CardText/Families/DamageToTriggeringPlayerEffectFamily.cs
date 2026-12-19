using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"[This source] deals 3 damage to that player" after a trigger that names the player (CR 120, 608.2h).</summary>
public sealed class DamageToTriggeringPlayerEffectFamily : INodeFamily<EffectDef.DealDamage>
{
    private const string Suffix = " deals 3 damage to that player";

    public string Id => "effect.damage-to-triggering-player";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.DealDamage);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 120", "CR 608.2h");

    public EffectDef.DealDamage? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (phrase.Referent != Referent.TriggeringPlayer || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var self = text[..^Suffix.Length];
        return SelfReference.IsWholeReference(self, phrase.Card)
            ? new(new Affected.TriggeringPlayer(), QuantityDef.Of(3)) { PrintedSource = self }
            : null;
    }

    public string Render(EffectDef.DealDamage node, IRenderer renderer) => node is
        { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed { Value: 3 }, PrintedSource: { } self,
          Players: DamagedPlayers.None }
        ? self + Suffix
        : throw new InvalidOperationException("The damage does not have this printed form.");
}
