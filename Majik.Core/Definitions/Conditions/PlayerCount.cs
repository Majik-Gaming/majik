using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    public enum CountSubject { You, AnOpponent, ThatPlayer, ThePlayer, TheOpposingPlayer, EachPlayer }
    public enum CountMeasure { Hand, Life }
    public enum CountComparison { AtLeast, AtMost, Exactly, None, ACard }

    /// <summary>A bound on public hand size or life (CR 402.3, 119.1, 608.2h). Event subjects refer to the player
    /// carried by the firing, and opposition is relative to the ability's controller (CR 102.2–4, 109.5, 603.3a).</summary>
    public sealed record PlayerCount(CountSubject Who, CountMeasure Measure, CountComparison Comparison, int Count,
        bool InYourHand = false) : ConditionDef
    {
        internal static PlayerCount EveryHandEmpty { get; } =
            new(CountSubject.EachPlayer, CountMeasure.Hand, CountComparison.None, 0);

        internal static PlayerCount ControllerHandEmpty { get; } =
            new(CountSubject.You, CountMeasure.Hand, CountComparison.None, 0);

        internal override bool AsksTheEventObject =>
            Who is CountSubject.ThatPlayer or CountSubject.ThePlayer or CountSubject.TheOpposingPlayer;

        internal override bool AsksOnlyPlayers => !AsksTheEventObject;
        internal override ObjectFilter AsFilter() => new ObjectFilter.PlayerCount(this);

        internal override bool Holds(EffectContext context) =>
            Meets(context.Controller, context.Resolution.TriggeringPlayer, context.Scope.Players);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            firing => Meets(firing.Controller, firing.TriggeringPlayer, firing.Controller.Game?.Players);

        internal bool Meets(Player? controller, Player? named, IEnumerable<Player>? seated)
        {
            switch (Who)
            {
                case CountSubject.You:
                    return Meets(controller);
                case CountSubject.AnOpponent:
                    if (controller is null || seated is null) return false;
                    foreach (var player in seated)
                        if (ContextOpponents.AreOpposed(controller, player) && Meets(player)) return true;
                    return false;
                case CountSubject.EachPlayer:
                    if (seated is not null)
                        foreach (var player in seated)
                            if (player.IsInGame && !Meets(player)) return false;
                    return true;
                case CountSubject.TheOpposingPlayer:
                    return controller is not null && ContextOpponents.AreOpposed(controller, named) && Meets(named);
                default:
                    return Meets(named);
            }
        }

        private bool Meets(Player? player) => player is { IsInGame: true }
            && Matches(Measure == CountMeasure.Hand ? player.Zones.Hand.Count : player.LifeTotal);

        internal bool Matches(int current) => CompareCount(Comparison, Count, current);
    }

    private static bool CompareCount(CountComparison comparison, int bound, int current) => comparison switch
    {
        CountComparison.AtLeast => current >= bound,
        CountComparison.AtMost => current <= bound,
        CountComparison.Exactly => current == bound,
        CountComparison.None => current == 0,
        CountComparison.ACard => current >= 1,
        _ => false,
    };
}
