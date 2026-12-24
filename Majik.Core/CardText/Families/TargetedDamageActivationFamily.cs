using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[costs]: [this source] deals N or X damage to [target].": an activation whose whole effect is damage to one chosen
/// target (CR 115.4, 602.2b, 608.2b). The source deals it, as it last existed if it has left, as a cost or later
/// (CR 113.7a, 120.7, 608.2h), so its lifelink, deathtouch, infect and colour follow it. X is the one announced with the
/// cost (CR 107.3a, 601.2b). "It" is the source only where every object a cost names is the source.
/// </summary>
/// <remarks>The frame, what is refused and the citation are <see cref="ActivatedLineFamily"/>'s. The costs are its rows,
/// <see cref="ActivationCostRows.Further"/> and an {X} mana cost where the effect deals X. Two recipients, a group, a
/// division, a second sentence and a counted X are not read.</remarks>
public sealed class TargetedDamageActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "targeted-damage-activation";

    /// <summary>The partition of "any target".</summary>
    public const string AnyTargetPartition = "any-target";

    /// <summary>The partition of a creature or planeswalker on the battlefield.</summary>
    public const string PermanentPartition = "permanent";

    /// <summary>The partition of a player or opponent, each perhaps with a planeswalker.</summary>
    public const string PlayerPartition = "player";

    private const string Deals = " deals ";
    private const string To = " damage to ";
    private const string It = "It";

    public TargetedDamageActivationFamily() : base(FamilyName, "CR 115.1a", "CR 115.4", "CR 107.3a", "CR 113.7a",
        "CR 120.1", "CR 120.3", "CR 120.7", "CR 601.2b", "CR 601.2c", "CR 601.2h", "CR 602.2b", "CR 608.2b", "CR 608.2h",
        "CR 302.6", "CR 701.21a", "CR 702.16b") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350978310",
        Form = ProofForm.Scenarios,
        Partitions = [AnyTargetPartition, PermanentPartition, PlayerPartition],
    };

    private protected override bool Candidate(string line) => line.Contains(To, StringComparison.Ordinal)
        && line.Contains(Deals, StringComparison.Ordinal) && line.Contains(": ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var at = text.LastIndexOf(To, StringComparison.Ordinal);
        if (at <= 0) return null;
        var (head, recipient) = (text[..at], text[(at + To.Length)..]);
        var split = head.LastIndexOf(Deals, StringComparison.Ordinal);
        if (split <= 0) return null;
        var (source, number) = (head[..split], head[(split + Deals.Length)..]);
        if (AmountOf(number) is not { } amount) return null;
        var target = TargetedDamageFamily.Recipients.FirstOrDefault(r => r.Phrase == recipient)?.Target
            ?? grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(recipient, phrase.Card));
        if (target is null || !IsDamageable(target)) return null;
        // The sentence's capital is the frame's: the reference is kept as the definition spells it (CR 201.5).
        if (source.StartsWith("This ", StringComparison.Ordinal)) source = SliceInfo.Lower(source);
        return new EffectDef.DealDamage(new Affected.Target(grammar.DeclareTarget(target)), amount) { PrintedSource = source };
    }

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.DealDamage
        {
            Recipient: Affected.Target chosen, Players: DamagedPlayers.None, Dealer: null, TrampleExcessToController: false,
            PrintedSource: { } source,
        } damage && AmountWords(damage.Amount) is { } amount
            ? source + Deals + amount + To + renderer.Target(chosen.Slot).Description
            : null;

    private static string? AmountWords(QuantityDef amount) =>
        amount == QuantityDef.AnnouncedX ? FixedDamagePhrase.AnnouncedX
        : amount is QuantityDef.Fixed { Value: > 0 } number ? DefinitionLiterals.Number(number.Value)
        : null;

    // A number with no leading zero, or the X.
    private static QuantityDef? AmountOf(string number) =>
        number == FixedDamagePhrase.AnnouncedX ? QuantityDef.AnnouncedX
        : int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            && number == DefinitionLiterals.Number(value) ? QuantityDef.Of(value)
        : null;

    // One required target that damage can be dealt to (CR 115.4, 120.1): "any target", a player or opponent, or a
    // battlefield phrase about creatures and planeswalkers.
    private static bool IsDamageable(TargetSpec target) =>
        PartitionOfTarget(target) is not PermanentPartition
        || target is { Min: 1, Max: 1, Rules: { DistinctFromRequest: null, ControlledByRequest: null },
                Filter: ZoneSelector { Zone: ZoneType.Battlefield } }
            && (target.Description.Contains("creature", StringComparison.Ordinal)
                || target.Description.Contains("planeswalker", StringComparison.Ordinal));

    /// <summary>Whether the words may name a player (CR 115.4): "any target", or a player or opponent.</summary>
    internal static bool MayBeAPlayer(TargetSpec target) => PartitionOfTarget(target) != PermanentPartition;

    private static string PartitionOfTarget(TargetSpec target) =>
        target == TargetSpec.AnyTarget() ? AnyTargetPartition
        : target == TargetSpec.Player() || target == TargetSpec.Opponent() || target == TargetSpec.PlayerOrPlaneswalker()
            || target == TargetSpec.OpponentOrPlaneswalker() ? PlayerPartition
        : PermanentPartition;

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || ActivationCostRows.Accepts(ActivationCostRows.Further, cost)
        || ActivationCostRows.Accepts(ActivationCostRows.AnnouncedMana, cost);

    private protected override bool Accepts(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                Targets: [var target],
                Effect: EffectDef.DealDamage
                {
                    Recipient: Affected.Target { Slot: 0, JoinedSource: null, Distributive: false },
                    Players: DamagedPlayers.None, Dealer: null, TrampleExcessToController: false, PrintedSource.Length: > 0,
                } damage,
            }
            || !IsDamageable(target)) return false;
        var announced = frame.Costs.Count(c => ActivationCostRows.Accepts(ActivationCostRows.AnnouncedMana, c));
        return damage.Amount == QuantityDef.AnnouncedX
            ? announced == 1
            : announced == 0 && damage.Amount is QuantityDef.Fixed { Value: > 0 };
    }

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => PartitionOfTarget(frame.Targets[0]);

    // CR 201.5: "it" is the source after a cost that names the source and no other object.
    private protected override bool NamesTheSource(string words, ActivatedAbilityDef frame, CardEntity card) =>
        words == It
            ? frame.Costs.Any(c => c is CostDef.SacrificeSelf or CostDef.RemoveCounters)
                && !frame.Costs.Any(c => c is CostDef.Sacrifice or CostDef.Discard)
            : base.NamesTheSource(words, frame, card);
}
