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

    // Loses the game.
    private const double Fatal = -1000;

    /// <summary>The <paramref name="count"/> modes to take of those <paramref name="offered"/>, best first; a further one
    /// is never added. Null when the spell has no typed modes.</summary>
    public static IReadOnlyList<int>? Choose(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        IReadOnlyList<int> offered, int count)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(offered);
        if (definition.Effect is not EffectDef.Modal modal || definition.Modes.Count != modal.Modes.Count) return null;
        var valued = offered.Where(mode => (uint)mode < (uint)modal.Modes.Count)
            .Select(mode => (Mode: mode, Worth: Value(ctx, self, card, modal.Modes[mode])))
            .OrderByDescending(mode => mode.Worth).ThenBy(mode => mode.Mode)
            .ToList();
        // Nothing worth doing: the caller's own answer stands, and the cast is held before it.
        var best = valued.Where(mode => mode.Worth > 0).Take(Math.Max(1, count)).Select(mode => mode.Mode).ToList();
        return best.Count >= Math.Max(1, count) ? best : null;
    }

    /// <summary>The choice for the spell <paramref name="self"/> is casting now; null when it is casting no modal spell
    /// with these modes.</summary>
    public static IReadOnlyList<int>? Choose(GameContext ctx, Player self, IReadOnlyList<string> modes,
        IReadOnlyList<int> offered, int count)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(modes);
        if (ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, self)) is not { } cast
            || ctx.SpellDefinitions?.Invoke(cast.Card, self) is not { } definition
            || !definition.Modes.SequenceEqual(modes)) return null;
        return Choose(ctx, self, cast.Card, definition, offered, count);
    }

    /// <summary>Whether some mode does <paramref name="self"/> good; true for a spell with no typed modes.</summary>
    public static bool Worthwhile(GameContext ctx, Player self, ICard card, SpellDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Effect is not EffectDef.Modal modal
            || modal.Modes.Any(mode => Value(ctx, self, card, mode) > 0);
    }

    private static double Value(GameContext ctx, Player self, ICard card, ModeDef mode)
    {
        var chooser = new TargetChooser(self, card, SourceIsSpell: true);
        var pools = new List<IReadOnlyList<object>>(mode.Targets.Count);
        foreach (var spec in mode.Targets)
        {
            var pool = TargetEvaluator.Candidates(spec, ctx, chooser).ToList();
            // CR 700.2a — a mode without its targets can't be chosen.
            if (pool.Count < spec.Min) return Fatal;
            pools.Add(pool);
        }

        var probe = new LibraryTakeProbe(self, card, 0, ctx, [self]);
        if (mode.Effect.CardsTakenFromLibrary(probe, self) > self.Zones.Library.Count) return Fatal;
        var life = mode.Effect.TakesLife() ? mode.Effect.LifeChange(probe, self) : 0;
        if (life < 0 && self.LifeTotal + life <= 0) return Fatal;
        return Of(ctx, self, mode.Effect, mode.Targets, pools) + life * 0.05;
    }

    private static double Of(GameContext ctx, Player self, EffectDef effect, Seq<TargetSpec> specs,
        List<IReadOnlyList<object>> pools)
    {
        if (effect is EffectDef.Sequence sequence)
            return sequence.Steps.Sum(step => Of(ctx, self, step, specs, pools));
        if (effect is EffectDef.Instructions instructions)
            return instructions.Steps.Sum(step => Of(ctx, self, step, specs, pools));
        switch (effect)
        {
            case EffectDef.Draw draw:
                return draw.Count is QuantityDef.Fixed cards ? cards.Value : 1;
            case EffectDef.CreateCreatureTokens or EffectDef.CreatePredefinedTokens:
                return 1;
            case EffectDef.GainLife:
                return self.LifeTotal <= 8 ? 1 : 0.3;
        }

        var change = effect.DescribeRecipientChange();
        if (change is { Who: Affected.Each each, Helps: var helpsAll })
        {
            var total = 0.0;
            foreach (var player in ctx.AllPlayers)
                foreach (var held in player.Zones.Battlefield.CardsView)
                    if (held is Permanent permanent && each.Includes(permanent, self))
                        total += Signed(permanent, self, helpsAll);
            return total + Players(ctx, self, effect);
        }

        if (change is { Who: Affected.Target target, Helps: var helps } && target.Slot < pools.Count)
        {
            var best = pools[target.Slot].Count == 0 ? 0
                : pools[target.Slot].Max(candidate => Signed(candidate, self, helps));
            return specs[target.Slot].Min == 0 ? Math.Max(0, best) : best;
        }

        if (effect is EffectDef.DealDamage) return Players(ctx, self, effect);
        return Unread;
    }

    // Damage to players beside or instead of permanents (CR 120.1).
    private static double Players(GameContext ctx, Player self, EffectDef effect) => effect is not EffectDef.DealDamage damage
        ? 0
        : damage.Players switch
        {
            DamagedPlayers.Opponents => 0.5 * (ctx.AllPlayers.Count - 1),
            DamagedPlayers.Each => 0.5 * (ctx.AllPlayers.Count - 2),
            _ => 0,
        };

    // Good when an effect that helps reaches the bot's own, or one that harms reaches another's.
    private static double Signed(object candidate, Player self, bool helps)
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
            worth += SpellManaValueOf(permanent) * 0.2;
            if (CurrentTypes.IsCreature(permanent)) worth += permanent.GetEffectivePower() * 0.2;
        }

        return own == helps ? worth : -worth;
    }

    private static int SpellManaValueOf(Permanent permanent) => Majik.Core.Rules.SpellManaValue.Of(permanent);
}
