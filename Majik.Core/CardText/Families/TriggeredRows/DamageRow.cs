using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[this source] deals N or X damage to [recipient]" (CR 120.1, 120.7): the source deals it, as it last existed if it has
/// left (CR 113.7a, 608.2h). The recipient is a chosen target (CR 115.4, 603.3d, 608.2b), "you" (CR 109.5), "that player"
/// after an event that names one, or "defending player" after an attack (CR 508.5). "You may have it deal ..." is the same
/// instruction, chosen as the ability resolves (CR 603.5). X is the one announced for the source's spell, and only its own
/// entry hands it over (CR 107.3m). A defined X, a second recipient, a division and an amount of "that much" are not read.
/// </summary>
internal sealed class DamageRow : TriggerInstructionRow
{
    private const string You = "you";
    private const string ThatPlayer = "that player";
    private const string DefendingPlayer = "defending player";
    private const string AnyTarget = "any target";
    private const string Have = "have ";
    private const string Deals = " deals ";
    private const string Deal = " deal ";
    private const string To = " damage to ";
    private const string X = "X";

    internal override string Id => "damage";

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var damage = (EffectDef.DealDamage)effect;
        var needs = Named(damage.PrintedSource, TriggerOffer.Source);
        if (damage.Recipient is Affected.TriggeringPlayer) needs |= TriggerOffer.Player;
        if (damage.Players == DamagedPlayers.DefendingPlayer) needs |= TriggerOffer.DefendingPlayer;
        if (damage.Amount == QuantityDef.AnnouncedX) needs |= TriggerOffer.AnnouncedX;
        return needs;
    }

    internal override bool Records(EffectDef effect) => effect is EffectDef.DealDamage;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Dealer: null, TrampleExcessToController: false, PrintedSource.Length: > 0,
    } damage
        && (damage.Amount == QuantityDef.AnnouncedX || damage.Amount is QuantityDef.Fixed { Value: > 0 })
        && damage switch
        {
            { Recipient: Affected.Target { Slot: 0, JoinedSource: null, Distributive: false }, Players: DamagedPlayers.None } => true,
            { Recipient: Affected.TriggeringPlayer, Players: DamagedPlayers.None } => true,
            { Recipient: null, Players: DamagedPlayers.You or DamagedPlayers.DefendingPlayer } => true,
            _ => false,
        };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        ((EffectDef.DealDamage)effect).Recipient is Affected.Target
            ? targets is [var target] && IsDamageable(target)
            : targets.Count == 0;

    // CR 603.5: the target was chosen as the ability was put on the stack.
    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.DealDamage { Recipient: Affected.Target, Amount: QuantityDef.Fixed };

    internal override string OptionalWords(string words)
    {
        var at = words.IndexOf(Deals, StringComparison.Ordinal);
        return Have + words[..at] + Deal + words[(at + Deals.Length)..];
    }

    // One target, or "up to one", that damage can be dealt to (CR 120.1, 115.4). A phrase with another rule, more targets
    // or a filter the words about creatures and planeswalkers do not give has no game.
    private static bool IsDamageable(TargetSpec target) =>
        target == TargetSpec.AnyTarget() || target == TargetSpec.Player() || target == TargetSpec.Opponent()
        || target == TargetSpec.PlayerOrPlaneswalker() || target == TargetSpec.OpponentOrPlaneswalker()
        || target is
        {
            Min: 0 or 1, Max: 1, Rules: { DistinctFromRequest: null, ControlledByRequest: null },
            Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        } && (target.Description.Contains("creature", StringComparison.Ordinal)
            || target.Description.Contains("planeswalker", StringComparison.Ordinal));

    /// <summary>Whether the words may bind X: the announced one, which no "where X is" defines (CR 107.3m).</summary>
    internal static bool MayBindX(string frame) =>
        !frame.Contains("where X is", StringComparison.Ordinal)
        && (frame.Contains(Deals + X + To, StringComparison.Ordinal) || frame.Contains(Deal + X + To, StringComparison.Ordinal));

    internal static bool ReadsAnnouncedX(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.DealDamage { Amount: var amount } && amount == QuantityDef.AnnouncedX
        && WatchedEventPartition.Matches(frame);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        var at = text.IndexOf(To, StringComparison.Ordinal);
        if (at <= 0) return null;
        var (head, recipient) = (text[..at], text[(at + To.Length)..]);
        // "have it deal 2" after "you may", "it deals 2" otherwise: the frame prints back which.
        var have = head.StartsWith(Have, StringComparison.Ordinal);
        if (have) head = head[Have.Length..];
        var verb = have ? Deal : Deals;
        var split = head.LastIndexOf(verb, StringComparison.Ordinal);
        if (split <= 0) return null;
        var (source, number) = (head[..split], head[(split + verb.Length)..]);
        // "it" is the source only after the source's own event (CR 603.2).
        var named = source == "it" ? phrase.Referent == Referent.Source : SelfReference.IsWholeReference(source, phrase.Card);
        if (!named || AmountOf(number) is not { } amount) return null;

        if (recipient == You) return new EffectDef.DealDamage(DamagedPlayers.You, amount) { PrintedSource = source };
        if (recipient == DefendingPlayer)
            return new EffectDef.DealDamage(DamagedPlayers.DefendingPlayer, amount) { PrintedSource = source };
        if (recipient == ThatPlayer)
            return new EffectDef.DealDamage(new Affected.TriggeringPlayer(), amount) { PrintedSource = source };
        var target = recipient == AnyTarget ? TargetSpec.AnyTarget()
            : session.Read<TargetSpec>(NodeKind.Filter, new Phrase(recipient, phrase.Card));
        return target is not null && IsDamageable(target)
            ? new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(target)), amount) { PrintedSource = source }
            : null;
    }

    private static QuantityDef? AmountOf(string number) =>
        number == X ? QuantityDef.AnnouncedX
        : int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            && number == DefinitionLiterals.Number(amount) ? QuantityDef.Of(amount)
        : null;

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var damage = (EffectDef.DealDamage)effect;
        var amount = damage.Amount is QuantityDef.Fixed fixedAmount ? DefinitionLiterals.Number(fixedAmount.Value) : X;
        var recipient = damage switch
        {
            { Players: DamagedPlayers.You } => You,
            { Players: DamagedPlayers.DefendingPlayer } => DefendingPlayer,
            { Recipient: Affected.TriggeringPlayer } => ThatPlayer,
            { Recipient: Affected.Target chosen } => renderer.Target(chosen.Slot).Description,
            _ => throw new InvalidOperationException("The damage does not have a supported printed form."),
        };
        return damage.PrintedSource + Deals + amount + To + recipient;
    }
}
