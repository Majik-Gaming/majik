using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

/// <summary>Who a mill instruction names (CR 109.5, 101.4).</summary>
public enum Millers
{
    You,
    EachPlayer,
}

public abstract partial record EffectDef
{
    /// <summary>"Mill two cards", "each player mills a card" (CR 701.17): the named players' cards move from their libraries
    /// to their graveyards as one event (CR 101.4, 603.2c). A library with fewer cards mills what it has (CR 701.17b), and
    /// an empty one loses nobody the game until they draw (CR 704.5b). A player who has left mills nothing (CR 800.4a).</summary>
    public sealed record Mill : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        public Mill(Millers Who, QuantityDef Count)
        {
            this.Who = Who is Millers.You or Millers.EachPlayer
                ? Who
                : throw new ArgumentOutOfRangeException(nameof(Who), Who, "Who mills.");
            this.Count = Count ?? throw new ArgumentNullException(nameof(Count));
        }

        public Millers Who { get; }

        public QuantityDef Count { get; }

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            !probe.DrawsOnly && (Who == Millers.EachPlayer || ReferenceEquals(player, probe.Controller))
                ? Math.Max(0, Count.Evaluate(probe.Context())) : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Count.SourceIn(writer) is { } count ? $"new EffectDef.Mill(Millers.{Who}, {count})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            IReadOnlyList<Player> millers = Who == Millers.You
                ? [context.Controller]
                : [.. ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]).Where(player => !player.HasLost)];
            MillAction.ApplyAll(millers, count);
            return ValueTask.CompletedTask;
        }
    }
}
