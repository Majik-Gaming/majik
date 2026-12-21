using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Damage that names the triggering event's player or uses its permanent as the dealer (CR 120.7, 608.2h).</summary>
public sealed class TriggeredDamageEffectFamily : INodeFamily<EffectDef.DealDamage>
{
    private const string PlayerSuffix = " deals 3 damage to that player";
    private const string CountPrefix = "it deals X damage to any target, where X is the number of ";
    private const string PowerDamage = "it deals damage equal to its power to any target";
    private const string ItDeals = "it deals ";
    private const string ToItsController = " damage to its controller";

    internal static bool MayBindX(string frame) => frame.Contains(", " + CountPrefix, StringComparison.Ordinal);

    public string Id => "effect.triggered-damage";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.DealDamage);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 107.3", "CR 115.4", "CR 120.7", "CR 603.3d",
        "CR 603.6a", "CR 608.2h");

    public EffectDef.DealDamage? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (phrase.Referent == Referent.TriggeringPlayer && text.EndsWith(PlayerSuffix, StringComparison.Ordinal))
        {
            var self = text[..^PlayerSuffix.Length];
            return SelfReference.IsWholeReference(self, phrase.Card)
                ? new(new Affected.TriggeringPlayer(), QuantityDef.Of(3)) { PrintedSource = self }
                : null;
        }

        if (phrase.Referent != Referent.TriggeringPermanent) return null;
        if (ReadControllerDamage(text) is { } own) return own;
        QuantityDef amount;
        if (text == PowerDamage)
            amount = new QuantityDef.TriggeringCreaturePower();
        else if (text.StartsWith(CountPrefix, StringComparison.Ordinal)
            && AffectedGroupFamily.ReadBattlefieldCount(text[CountPrefix.Length..]) is { } group)
            amount = new QuantityDef.CountOf(group);
        else return null;

        var slot = grammar.DeclareTarget(TargetSpec.AnyTarget());
        return new(new Affected.Target(slot), amount, new Affected.TriggeringPermanent());
    }

    // CR 109.5, 120.1: the permanent the event names is both the dealer and whose controller is dealt the damage.
    private static EffectDef.DealDamage? ReadControllerDamage(string text)
    {
        if (text.Length <= ItDeals.Length + ToItsController.Length || !text.StartsWith(ItDeals, StringComparison.Ordinal)
            || !text.EndsWith(ToItsController, StringComparison.Ordinal)
            || !int.TryParse(text.AsSpan(ItDeals.Length, text.Length - ItDeals.Length - ToItsController.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0)
            return null;
        return new(new Affected.TriggeringPermanentController(), QuantityDef.Of(amount), new Affected.TriggeringPermanent());
    }

    public string Render(EffectDef.DealDamage node, IRenderer renderer)
    {
        if (node is { Dealer: Affected.TriggeringPermanent, Recipient: Affected.TriggeringPermanentController,
                Amount: QuantityDef.Fixed { Value: > 0 } dealt, Players: DamagedPlayers.None, PrintedSource: null,
                TrampleExcessToController: false })
            return ItDeals + dealt.Value.ToString(CultureInfo.InvariantCulture) + ToItsController;

        if (node is { Dealer: null, Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed { Value: 3 },
                Players: DamagedPlayers.None, PrintedSource: { } self })
            return self + PlayerSuffix;

        if (node is { Dealer: null, Recipient: null, Amount: QuantityDef.Fixed { Value: > 0 } amount,
                Players: DamagedPlayers.OpponentsExceptTriggeringPlayer, PrintedSource: { } source })
            return source + " deals " + DefinitionLiterals.Number(amount.Value) + " damage to each other opponent";

        if (node is { Dealer: Affected.TriggeringPermanent, Recipient: Affected.Target { JoinedSource: null, Distributive: false } target,
                Players: DamagedPlayers.None, PrintedSource: null, TrampleExcessToController: false }
            && renderer.Target(target.Slot) == TargetSpec.AnyTarget())
        {
            if (node.Amount is QuantityDef.TriggeringCreaturePower) return PowerDamage;
            if (node.Amount is QuantityDef.CountOf { Group: var group }
                && AffectedGroupFamily.PrintBattlefieldCount(group) is { } count)
                return CountPrefix + count;
        }

        throw new InvalidOperationException("The damage does not have a supported printed form.");
    }
}
