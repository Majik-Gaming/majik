using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one judge of the modes of a modal spell (CR 601.2b, 700.2): a mode is worth what its typed effect does to
/// the best legal targets now, the same in the choice as in the check before the cast. It reads only the chooser's own
/// hand and what every player sees. Not a rule of the game: every mode it passes over stays legal.
/// </summary>
public static class ModeJudge
{
    // Worth less than any effect known to do good.
    private const double Unread = 0.1;

    // Can't be chosen, loses the game, or held by the bot's own rules for a spell of these words.
    private const double Never = -1000;

    /// <summary>The <paramref name="count"/> modes to take of those <paramref name="offered"/>, best first; a further one
    /// is never added. Null when the spell has no typed modes, or too few are offered. When none does good the least bad is
    /// named: a mode that loses the game never goes before one that does nothing.</summary>
    /// <param name="holds">What the bot's rules for a spell say of a mode read as a spell of its own
    /// (<see cref="SpellDefinition.OfMode"/>): true when it would not cast that.</param>
    public static IReadOnlyList<int>? Choose(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        IReadOnlyList<int> offered, int count, Func<SpellDefinition, bool>? holds = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(offered);
        if (definition.Effect is not EffectDef.Modal modal || definition.Modes.Count != modal.Modes.Count) return null;
        var best = offered.Where(mode => (uint)mode < (uint)modal.Modes.Count)
            .Select(mode => (Mode: mode, Worth: Value(ctx, self, card, definition, modal, mode, holds)))
            .OrderByDescending(mode => mode.Worth).ThenBy(mode => mode.Mode)
            .Take(Math.Max(1, count)).Select(mode => mode.Mode).ToList();
        return best.Count >= Math.Max(1, count) ? best : null;
    }

    /// <summary>The choice for the spell <paramref name="self"/> is casting now; null when it is casting no modal spell
    /// with these modes. <paramref name="holds"/> is also told the cast.</summary>
    public static IReadOnlyList<int>? Choose(GameContext ctx, Player self, IReadOnlyList<string> modes,
        IReadOnlyList<int> offered, int count, Func<CastInProgress, SpellDefinition, bool>? holds = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(modes);
        if (ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, self)) is not { } cast
            || ctx.SpellDefinitions?.Invoke(cast.Card, self) is not { } definition
            || !definition.Modes.SequenceEqual(modes)) return null;
        return Choose(ctx, self, cast.Card, definition, offered, count,
            holds is null ? null : mode => holds(cast, mode));
    }

    /// <summary>Whether some mode does <paramref name="self"/> good; true for a spell with no typed modes.</summary>
    /// <param name="holds">See <see cref="Choose(GameContext, Player, ICard, SpellDefinition, IReadOnlyList{int}, int, Func{SpellDefinition, bool})"/>.</param>
    /// <param name="forTheCast">The cast itself is worth something (prowess): a mode that does nothing is enough, one that
    /// harms is not.</param>
    public static bool Worthwhile(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        Func<SpellDefinition, bool>? holds = null, bool forTheCast = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Effect is not EffectDef.Modal modal
            || Enumerable.Range(0, modal.Modes.Count).Any(mode =>
                Value(ctx, self, card, definition, modal, mode, holds) is var worth && (worth > 0 || (forTheCast && worth >= 0)));
    }

    private static double Value(GameContext ctx, Player self, ICard card, SpellDefinition definition, EffectDef.Modal modal,
        int index, Func<SpellDefinition, bool>? holds)
    {
        var mode = modal.Modes[index];
        var chooser = new TargetChooser(self, card, SourceIsSpell: true);
        var pools = new List<IReadOnlyList<object>>(mode.Targets.Count);
        foreach (var spec in mode.Targets)
        {
            var pool = TargetEvaluator.Candidates(spec, ctx, chooser).ToList();
            // CR 700.2a — a mode without its targets can't be chosen.
            if (pool.Count < spec.Min) return Never;
            pools.Add(pool);
        }

        var probe = new LibraryTakeProbe(self, card, 0, ctx, [self]);
        if (mode.Effect.CardsTakenFromLibrary(probe, self) > self.Zones.Library.Count) return Never;
        var life = mode.Effect.TakesLife() ? mode.Effect.LifeChange(probe, self) : 0;
        if (life < 0 && self.LifeTotal + life <= 0) return Never;
        // The bots' one judge of a cast, asked of the mode as a spell of its own.
        var asSpell = definition.OfMode(index);
        if (LifeLossRule.RefusesCast(ctx, self, card, asSpell, free: false) || holds?.Invoke(asSpell) == true
            || TurnChangePolicy.HoldsSpell(asSpell, card, self, ctx)) return Never;
        var worth = mode.Effect.ModeWorth(new View(ctx, self, mode.Targets, pools)) + life * 0.05;
        // A harm that reaches nothing at all is on no side: it does nothing.
        return worth != 0 && CastJudge.OnlyReachesTheWrongSide(asSpell, card, ctx) ? Never : worth;
    }

    /// <summary>What an effect's worth is read from (<see cref="EffectDef.ModeWorth"/>).</summary>
    internal sealed class View(GameContext ctx, Player self, Seq<TargetSpec> specs, List<IReadOnlyList<object>> pools)
    {
        /// <summary>The worth of an effect the judge does not read.</summary>
        public double Unread => ModeJudge.Unread;

        /// <summary>A card drawn or a token made is worth one each; life only when it is short.</summary>
        public double GainedLife => self.LifeTotal <= 8 ? 1 : 0.3;

        /// <summary>The worth of what <paramref name="effect"/> does to the permanents it reaches; null when it names no
        /// group and no target.</summary>
        public double? Recipients(EffectDef effect)
        {
            var change = effect.DescribeRecipientChange();
            if (change is { Who: Affected.Each each } all)
            {
                var total = 0.0;
                foreach (var player in ctx.AllPlayers)
                    foreach (var held in player.Zones.Battlefield.CardsView)
                        if (held is Permanent permanent && each.Includes(permanent, self))
                            total += Signed(permanent, self, all);
                return total;
            }

            if (change is not { Who: Affected.Target target } one || target.Slot >= pools.Count) return null;
            var best = pools[target.Slot].Count == 0 ? 0 : pools[target.Slot].Max(candidate => Signed(candidate, self, one));
            return specs[target.Slot].Min == 0 ? Math.Max(0, best) : best;
        }

        /// <summary>Damage to players beside or instead of permanents (CR 120.1).</summary>
        public double Players(DamagedPlayers players) => players switch
        {
            DamagedPlayers.Opponents => 0.5 * (ctx.AllPlayers.Count - 1),
            DamagedPlayers.Each => 0.5 * (ctx.AllPlayers.Count - 2),
            _ => 0,
        };
    }

    // Good when an effect that helps reaches the bot's own, or one that harms reaches another's.
    private static double Signed(object candidate, Player self, EffectDef.RecipientChange change)
    {
        var own = candidate switch
        {
            Player player => ReferenceEquals(player, self),
            ICard held => ReferenceEquals(held.Controller ?? held.Owner, self),
            IStackObject waiting => ReferenceEquals(waiting.Controller, self),
            _ => false,
        };
        var worth = 1.0;
        if (candidate is Permanent permanent)
        {
            worth += CurrentCharacteristics.ManaValue(permanent) * 0.2;
            if (CurrentTypes.IsCreature(permanent)) worth += permanent.GetEffectivePower() * 0.2;
            worth *= Extent(permanent, change);
        }

        return own == change.Helps ? worth : -worth;
    }

    // How much of the permanent the change is worth: a creature that lives through the damage or the shrinking is hardly
    // hurt (CR 704.5f-g), and what ends with the turn is less than what stays.
    private static double Extent(Permanent permanent, EffectDef.RecipientChange change)
    {
        if (CurrentTypes.IsCreature(permanent) && (change.Damage is > 0 || change.Shrink > 0))
            return permanent.GetEffectiveToughness() - permanent.MarkedDamage > (change.Damage ?? 0) + change.Shrink ? 0.1 : 1;
        return change.Temporary ? 0.3 : 1;
    }

    private static int SpellManaValueOf(Permanent permanent) => Majik.Core.Rules.SpellManaValue.Of(permanent);
}
