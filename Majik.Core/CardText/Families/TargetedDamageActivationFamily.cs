using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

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

    private const string It = "It";

    public TargetedDamageActivationFamily() : base(FamilyName, "CR 115.1a", "CR 115.4", "CR 107.3a", "CR 113.7a",
        "CR 120.1", "CR 120.3", "CR 120.7", "CR 601.2b", "CR 601.2c", "CR 601.2h", "CR 602.2b", "CR 608.2b", "CR 608.2h",
        "CR 302.6", "CR 701.21a", "CR 702.16b") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350978310",
        Form = ProofForm.Scenarios,
        Partitions = [AnyTargetPartition, PermanentPartition, PlayerPartition],
    };

    private protected override bool Candidate(string line) => (line.Contains(SourceDamagePhrase.To, StringComparison.Ordinal)
        || line.Contains(SourceDamagePhrase.ObjectDamage, StringComparison.Ordinal))
        && line.Contains(SourceDamagePhrase.Deals, StringComparison.Ordinal) && line.Contains(": ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar)
    {
        if (SourceDamagePhrase.Read(phrase.Text, sourcePower: true, card: phrase.Card) is not var (source, amount, recipient)
            || SourceDamagePhrase.TargetOf(recipient, phrase.Card, grammar, upToOne: false) is not { } target) return null;
        // The sentence's capital is the frame's: the reference is kept as the definition spells it (CR 201.5).
        if (source.StartsWith("This ", StringComparison.Ordinal)) source = SliceInfo.Lower(source);
        return new EffectDef.DealDamage(new Affected.Target(grammar.DeclareTarget(target)), amount) { PrintedSource = source };
    }

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.DealDamage
        {
            Recipient: Affected.Target chosen, Players: DamagedPlayers.None, Dealer: null, TrampleExcessToController: false,
            PrintedSource: { } source,
        } damage
            ? SourceDamagePhrase.Print(source, damage.Amount, renderer.Target(chosen.Slot).Description, sourcePower: true)
            : null;

    private static string PartitionOfTarget(TargetSpec target) =>
        target == TargetSpec.AnyTarget() ? AnyTargetPartition
        : SourceDamagePhrase.MayBeAPlayer(target) ? PlayerPartition
        : PermanentPartition;

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || ActivationCostRows.Accepts(ActivationCostRows.Further, cost)
        || ActivationCostRows.Accepts(ActivationCostRows.AnnouncedMana, cost);

    private protected override bool AcceptsCondition(ConditionDef condition) => true;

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
            || !SourceDamagePhrase.IsDamageable(target, upToOne: false)) return false;
        var announced = frame.Costs.Count(c => ActivationCostRows.Accepts(ActivationCostRows.AnnouncedMana, c));
        return damage.Amount == QuantityDef.AnnouncedX
            ? announced == 1
            : announced == 0 && (damage.Amount is QuantityDef.Fixed { Value: > 0 } or QuantityDef.SourcePower or QuantityDef.SourceToughness
                || damage.Amount is QuantityDef.SacrificedPower && ObjectAmountCosts.PaysOneCreature(frame.Costs)
                || damage.Amount is QuantityDef.SacrificedManaValue && ObjectAmountCosts.PaysOneArtifact(frame.Costs));
    }

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => PartitionOfTarget(frame.Targets[0]);

    private protected override bool NamesTheSource(string words, ActivatedAbilityDef frame, CardEntity card) =>
        words == It ? ItIsTheSource(frame) : base.NamesTheSource(words, frame, card);
}
