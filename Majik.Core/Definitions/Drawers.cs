using Majik.Core.CardText;
using Majik.Core.CardData;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

/// <summary>Which player the printed instruction names from the event: from a damage event (CR 120.7, 608.2h), or the
/// controller of the spell or ability whose choice of targets fired the trigger (CR 603.2, 608.2h).</summary>
public enum EventPlayerWording { ThatPlayer, DamageSourceController, DamageSpellController, TargetingController, ThatOpponent }

/// <summary>The recipients of a draw: a target, an event's player, or a group (CR 115.1, 121.2c, 603.2).
/// Resolution reads the named players in turn order and skips players who have left the game (CR 800.4a).</summary>
public abstract partial record Drawers : IDefinitionData
{
    private protected Drawers() { }

    /// <summary>The players, in turn order starting with the active player (CR 121.2c).</summary>
    internal IReadOnlyList<Player> Resolve(EffectContext context)
    {
        var seats = ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]);
        return [.. Named(context, seats).Where(static player => !player.HasLost)];
    }

    private protected abstract IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats);

    internal abstract string? SourceIn(DefinitionSourceWriter writer);

    /// <summary>The player who controls the resolving spell or ability (CR 109.5).</summary>
    public sealed record You : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats) =>
            [context.Controller];

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Drawers.You()";
    }

    /// <summary>"That player": the player supplied by the event (CR 603.2), who does not need to be targeted (CR 115.1).</summary>
    public sealed record TriggeringPlayer(EventPlayerWording Wording = EventPlayerWording.ThatPlayer) : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats) =>
            context.Resolution.EventPlayer(Wording) is { } player ? [player] : [];

        internal override string SourceIn(DefinitionSourceWriter writer) => Wording == EventPlayerWording.ThatPlayer
            ? "new Drawers.TriggeringPlayer()" : $"new Drawers.TriggeringPlayer(EventPlayerWording.{Wording})";
    }

    /// <summary>The defender identified by the attack that fired the ability (CR 508.5, 113.7a).</summary>
    public sealed record DefendingPlayer : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats) =>
            context.Resolution.DefendingPlayer is { } player ? [player] : [];

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Drawers.DefendingPlayer()";
    }

    /// <summary>"Target player", "target opponent": the players chosen for target slot <paramref name="Slot"/> who are
    /// still legal as the instruction resolves (CR 608.2b). The slot's requirement says which players may be chosen.</summary>
    public sealed record Target(int Slot) : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats)
        {
            var picks = context.Targets(Slot).OfType<Player>().ToList();
            // A context with no game has no turn order to read: the players as chosen.
            return seats.Count == 0 ? picks : seats.Where(picks.Contains);
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new Drawers.Target({DefinitionLiterals.Number(Slot)})";
    }

    /// <summary>"Each player", "each opponent" (CR 102.2). Neither targets anybody (CR 115.1).</summary>
    public sealed record Each : Drawers
    {
        public Each(DamagedPlayers Group)
        {
            this.Group = Group is DamagedPlayers.Each or DamagedPlayers.Opponents
                ? Group
                : throw new ArgumentOutOfRangeException(nameof(Group), Group, "Each player or each opponent draws.");
        }

        /// <summary>The group, shared with the damage instructions that name the same players.</summary>
        public DamagedPlayers Group { get; }

        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats) =>
            Group == DamagedPlayers.Each ? seats : ContextOpponents.Of(seats, context.Controller);

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new Drawers.Each(DamagedPlayers.{Group})";
    }

    /// <summary>"Each other player": everybody but the controller of the resolving object (CR 109.5), teammates
    /// included (CR 102.2).</summary>
    public sealed record EachOtherPlayer : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats) =>
            seats.Where(player => !ReferenceEquals(player, context.Controller));

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Drawers.EachOtherPlayer()";
    }

    /// <summary>"You and target opponent": the controller of the resolving object (CR 109.5) with the players
    /// <paramref name="Others"/> names, all in turn order (CR 121.2c).</summary>
    public sealed record YouAnd(Drawers Others) : Drawers
    {
        private protected override IEnumerable<Player> Named(EffectContext context, IReadOnlyList<Player> seats)
        {
            var you = context.Controller;
            var others = Others.Resolve(context);
            // A context with no game has no turn order to read: you, then the others.
            return seats.Count == 0 ? others.Prepend(you).Distinct()
                : seats.Where(player => ReferenceEquals(player, you) || others.Contains(player));
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Others.SourceIn(writer) is { } others ? $"new Drawers.YouAnd({others})" : null;
    }
}
