using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Steps that read the X bound by their enclosing instruction (CR 107.3f, 608.2h).</summary>
internal sealed class BoundXSteps : IStepReader
{
    private static readonly EffectDef.ModifyPt Pump = new(Affected.ThisObject.ThisCreature,
        QuantityDef.AnnouncedX, new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn);

    private static readonly EffectDef.DealDamage AttackDamage = new(new Affected.AttackedByIt(), QuantityDef.AnnouncedX);

    internal static BoundXSteps Counted { get; } = new(
        ("draw X cards", new EffectDef.Draw(QuantityDef.AnnouncedX)),
        ("you lose X life", new EffectDef.LoseLife(LifeLosers.You, QuantityDef.AnnouncedX)),
        ("each opponent loses X life", new EffectDef.LoseLife(LifeLosers.EachOpponent, QuantityDef.AnnouncedX)),
        ("each opponent loses two times X life", new EffectDef.LoseLife(LifeLosers.EachOpponent,
            new QuantityDef.Scaled(QuantityDef.AnnouncedX, 2))),
        ("you gain X life", new EffectDef.GainLife(QuantityDef.AnnouncedX)));

    internal static BoundXSteps Payment { get; } = new(
        ("this creature gets +X/+0 until end of turn", Pump),
        ("deals X damage to " + DamageRow.Attacked, AttackDamage));

    private readonly (string Words, EffectDef Step)[] _steps;

    private BoundXSteps(params (string Words, EffectDef Step)[] steps) => _steps = steps;

    internal static bool IsAttackPayment(EffectDef effect) =>
        effect is EffectDef.Instructions { Steps: [var pump, var damage], Joins: [EffectDef.StepJoin.And], Subjects.Count: 0 }
        && pump == Pump && damage == AttackDamage;

    internal static bool IsBoundLandEntry(EffectDef? step) => step is EffectDef.MayPutFromHand
    {
        What: CostSpellFilter.Type(CardType.Land), MaximumCount: QuantityDef.X, MaximumManaValue: null,
        EntersTapped: true, StampsEntry: false, EntersTappedAndAttacking: false,
    };

    private string? Words(EffectDef step) => this == Counted && IsBoundLandEntry(step)
        ? HandEntryEffectFamily.Words((EffectDef.MayPutFromHand)step)
        : _steps.FirstOrDefault(known => known.Step == step).Words;

    public EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (this == Counted && words.Text.StartsWith("you may put up to X ", StringComparison.Ordinal)
            && HandEntryEffectFamily.Read(words.Text, bindsX: true) is { } put && IsBoundLandEntry(put))
            return put;
        return _steps.FirstOrDefault(known => known.Words == words.Text).Step;
    }

    public string? Render(EffectDef step, IRenderer renderer) => Words(step);

    internal bool JoinsStep(EffectDef step) => Words(step) is not null;

    public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) => JoinsStep(step);
}
