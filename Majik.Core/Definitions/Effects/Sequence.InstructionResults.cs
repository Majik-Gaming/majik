using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    internal static InstructionResultKind? ResultOf(EffectDef? step) => step switch
    {
        LoseLife or WhereX { Then: LoseLife } => InstructionResultKind.LifeLost,
        _ => null,
    };

    public sealed partial record LoseLife
    {
        internal InstructionResult LifeLost(EffectContext context) =>
            new(InstructionResultKind.LifeLost, ResolveLoss(context, measureLoss: true));
    }

    public partial record Sequence
    {
        internal bool IsLifeLostRider() => Steps.Count == 2 && ResultOf(Steps[0]) == InstructionResultKind.LifeLost
            && RecordsResult(0, Steps[0]);

        internal int LifeLostRiderWorth(GameContext game, ICard source)
        {
            var probe = new LibraryTakeProbe(game.Self, source, 0, game, []);
            var worth = 0;
            var gain = 0;
            var ownLoss = 0;
            foreach (var seat in game.AllPlayers)
            {
                var loss = ForecastLoss(Steps[0], probe, seat);
                if (seat == game.Self) ownLoss = loss;
                gain += loss;
                worth += LifeLossWorth.For(game.Self, seat, loss);
            }
            if (OpponentThreat.TakesTheLastLife(game.Self, ownLoss - game.Self.PreviewLifeGain(gain)))
                return int.MinValue;
            return worth + LifeGainRiderPolicy.Worth(game.Self, game.Self, gain);
        }

        private static int ForecastLoss(EffectDef step, LibraryTakeProbe probe, Player player)
        {
            var amount = player.HasLost ? 0 : Math.Max(0, -step.LifeChange(probe, player));
            return amount == 0 || player.Replacements?.Prohibits(new LifeLossIntent(player, amount)) == true ? 0 : amount;
        }

        private int LifeLostRiderChange(LibraryTakeProbe probe, Player player)
        {
            var loss = ForecastLoss(Steps[0], probe, player);
            if (player != probe.Controller) return -loss;
            IEnumerable<Player> seats = probe.Game?.AllPlayers ?? probe.Controller.Game?.Players ?? [player];
            var gain = seats.Sum(seat => ForecastLoss(Steps[0], probe, seat));
            return player.PreviewLifeGain(gain) - loss;
        }

        private bool RecordsResult(int index, EffectDef step) =>
            index + 1 < Steps.Count && Steps[index + 1] is GainLife
            {
                Who: null or Drawers.You,
                Amount: QuantityDef.PreviousInstructionResult result,
            } && ResultOf(step) == result.Kind;

        private static ValueTask<InstructionResult> ResolveRecording(EffectDef step, EffectContext context) =>
            ValueTask.FromResult(step switch
            {
                LoseLife loss => loss.LifeLost(context),
                WhereX { Then: LoseLife loss } counted => loss.LifeLost(counted.Bind(context)),
                _ => throw new InvalidOperationException("This instruction does not supply a result."),
            });
    }
}
