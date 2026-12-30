using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>CR 107.1a, 122.6 and 614.1a. Changes the number of counters of each kind that a player
/// places on any permanent or player. Each clause registers and applies independently (CR 616.1).</summary>
public sealed record CounterPlacementDef(TriggerPlayer Who, CounterPlacementScale Scale) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        if (Who is not (TriggerPlayer.You or TriggerPlayer.AnOpponent))
            throw new NotSupportedException($"Unsupported player for counter placement: {Who}.");
        var amount = Scale switch
        {
            CounterPlacementScale.Twice => CounterAmountChange.Twice,
            CounterPlacementScale.HalfRoundedDown => CounterAmountChange.HalfRoundedDown,
            _ => throw new NotSupportedException($"Unsupported counter scale: {Scale}."),
        };
        var source = (Cards.Permanent)context.Card;
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(CounterPlacementByPlayer.For<CounterAddIntent>(source, amount, Who), ability);
        context.Replace(CounterPlacementByPlayer.For<PlayerCounterAddIntent>(source, amount, Who), ability);
    }

    internal override string SourceIn(DefinitionSourceWriter writer) =>
        $"new CounterPlacementDef(TriggerPlayer.{Who}, CounterPlacementScale.{Scale})";
}

public enum CounterPlacementScale { Twice, HalfRoundedDown }
