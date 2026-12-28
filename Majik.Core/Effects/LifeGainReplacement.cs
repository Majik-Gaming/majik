using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.CardData;

namespace Majik.Core.Effects;

/// <summary>The arithmetic of a standing replacement of one gain (CR 119.10, 614.1a).</summary>
public enum LifeGainChange
{
    Multiply,
    Add,
    GainNone,
    LoseInstead,
}

internal sealed class LifeGainReplacement(
    Permanent source, LifeGainReplacementDef definition, IAbility? ability = null)
    : IReplacementEffect<LifeGainIntent>, IReplacementSource
{
    public ICard Source => source;
    public bool OneShot => false;
    public object Tag => (this, source.Ref);
    internal LifeGainChange Change => definition.Change;
    internal int Number => definition.Number;

    public bool Applies(LifeGainIntent intent, IReadOnlyList<object> history) =>
        intent.Amount > 0 && !intent.Target.HasLost && source.IsPresentOnBattlefield
        && !source.IsFaceDown && (ability is null || source.HasAttachedAbility(ability))
        && source.Controller is { HasLost: false } controller
        && (definition.Whose switch
        {
            TriggerPlayer.You => ReferenceEquals(controller, intent.Target),
            TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(controller, intent.Target),
            TriggerPlayer.APlayer => true,
            _ => false,
        })
        && (definition.WhileLifeAtMost is not { } limit || controller.LifeTotal <= limit);

    public LifeGainIntent Replace(LifeGainIntent intent, IReadOnlyList<object> history) =>
        intent with { Amount = Change switch
        {
            LifeGainChange.Multiply => Bounded((long)intent.Amount * Number),
            LifeGainChange.Add => Bounded((long)intent.Amount + Number),
            LifeGainChange.GainNone => 0,
            LifeGainChange.LoseInstead => -intent.Amount,
            _ => throw new ArgumentOutOfRangeException(nameof(definition)),
        } };

    internal static int Bounded(long amount) => (int)Math.Min(int.MaxValue, amount);
}
