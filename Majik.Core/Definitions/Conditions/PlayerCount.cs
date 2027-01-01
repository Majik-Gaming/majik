using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    public enum CountSubject { You, AnOpponent, ThatPlayer, ThePlayer, TheOpposingPlayer, EachPlayer, APlayer }
    public enum CountMeasure { Hand, Life, Poison }
    public enum CountComparison { AtLeast, AtMost, Exactly, None, ACard }

    /// <summary>A bound on public hand size, life or poison (CR 402.3, 119.1, 122.1f). Event subjects refer to the player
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

        internal bool Meets(Player? controller, Player? named, IEnumerable<Player>? seated, Card? proposedSpell = null)
        {
            switch (Who)
            {
                case CountSubject.You:
                    return Meets(controller, proposedSpell);
                case CountSubject.AnOpponent:
                    if (controller is null || seated is null) return false;
                    foreach (var player in seated)
                        if (ContextOpponents.AreOpposed(controller, player) && Meets(player, proposedSpell)) return true;
                    return false;
                case CountSubject.APlayer:
                    if (seated is not null)
                        foreach (var player in seated)
                            if (Meets(player, proposedSpell)) return true;
                    return false;
                case CountSubject.EachPlayer:
                    if (seated is not null)
                        foreach (var player in seated)
                            if (player.IsInGame && !Meets(player, proposedSpell)) return false;
                    return true;
                case CountSubject.TheOpposingPlayer:
                    return controller is not null && ContextOpponents.AreOpposed(controller, named) && Meets(named, proposedSpell);
                default:
                    return Meets(named, proposedSpell);
            }
        }

        private bool Meets(Player? player, Card? proposedSpell) => player is { IsInGame: true } && Matches(Measure switch
        {
            // CR 601.2a: the proposed spell has already left its hand in the casting view.
            CountMeasure.Hand => player.Zones.Hand.Count - (ReferenceEquals(proposedSpell?.HeldBy, player.Zones.Hand) ? 1 : 0),
            CountMeasure.Life => player.LifeTotal,
            CountMeasure.Poison => player.PoisonCounters,
            _ => throw new ArgumentOutOfRangeException(nameof(Measure)),
        });

        internal bool Meets(BoardState board, PlayerRef controller)
        {
            if (Who == CountSubject.You) return Meets(board.Find(controller));
            if (Who == CountSubject.AnOpponent)
            {
                foreach (var player in board.Players)
                    if (board.IsOpposingController(controller, player.Ref) && Meets(player)) return true;
                return false;
            }
            if (Who == CountSubject.APlayer)
            {
                foreach (var player in board.Players)
                    if (Meets(player)) return true;
                return false;
            }
            if (Who != CountSubject.EachPlayer) return false;
            foreach (var player in board.Players)
                if (player.IsInGame && !Meets(player)) return false;
            return true;
        }

        private bool Meets(BoardPlayer? player) => player is { IsInGame: true } && Matches(Measure switch
        {
            CountMeasure.Hand => player.HandSize,
            CountMeasure.Life => player.Life,
            CountMeasure.Poison => player.PoisonCounters,
            _ => throw new ArgumentOutOfRangeException(nameof(Measure)),
        });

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
