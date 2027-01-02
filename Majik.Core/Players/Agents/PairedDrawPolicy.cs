using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots price a paired draw using public hand and library sizes and mana sources (CR 401.3, 402.3).
/// A deck-out is worth more than cards when the bot can survive (CR 704.5b).</summary>
public static class PairedDrawPolicy
{
    internal static bool? Worth(IActivatedAbility ability, GameContext ctx)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: ICard source }
            || frame.Targets is not [var spec] || Count(frame.Effect, slot: 0) is not { } count) return null;

        var self = ctx.Self;
        var mine = Expected(self, count);
        if (Decks(self, mine)) return false;

        var options = TargetEvaluator.Candidates(spec, ctx, new TargetChooser(self, source));
        var target = Best(ctx, options, count);
        if (target is null) return false;
        var theirs = Expected(target, count);
        if (MayWinBy(target, theirs)) return false;
        var table = ctx.AllPlayers.Count(player => !player.HasLost) > 2;
        var decksTarget = Decks(target, theirs);
        if (decksTarget && !table) return true;
        var spare = self.Zones.Library.Count - CommittedTakes(ctx, self);
        if (mine >= spare && self.Replacements?.SavesFromEmptyLibrary(self) != true)
            return false;
        return decksTarget || mine > 0 && (table || mine * CardValue(self) > theirs * CardValue(target));
    }

    /// <summary>The best legal opponent for a paired draw, or null when another policy should pick. The instruction is the
    /// request's own (an activation), else the one of the spell being cast, read in its chosen mode (CR 700.2c).</summary>
    public static IReadOnlyList<object>? Pick(GameContext ctx, TargetRequest request)
    {
        // Most requests name no player: no spell is read for them.
        if (request.LegalCandidates is not [Player, ..]) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(ctx, request);
        return Pick(ctx, request, effect, slot);
    }

    internal static IReadOnlyList<object>? Pick(GameContext ctx, TargetRequest request, EffectDef? effect, int slot) =>
        Count(effect, slot) is { } count && Best(ctx, request.LegalCandidates, count) is { } chosen
            ? [chosen] : null;

    private static int? Count(EffectDef? effect, int slot) =>
        effect is EffectDef.PlayersDraw
        {
            Count: QuantityDef.Fixed { Value: > 0 } amount,
            Who: Drawers.YouAnd { Others: Drawers.Target target },
            CountedByDrawer: false,
        } && target.Slot == slot ? amount.Value : null;

    private static Player? Best(GameContext ctx, IReadOnlyList<object> candidates, int count)
    {
        var self = ctx.Self;
        if (candidates is [Player { HasLost: false } only] && !ReferenceEquals(only, self)) return only;
        Player? best = null;
        var bestValue = double.PositiveInfinity;
        foreach (var candidate in candidates)
        {
            if (candidate is not Player { HasLost: false } opponent || ReferenceEquals(opponent, self)) continue;
            var draws = Expected(opponent, count);
            if (MayWinBy(opponent, draws)) continue;
            var threat = OpponentThreat.Score(self, opponent);
            var value = Decks(opponent, draws) ? -1 - threat : draws * CardValue(opponent) * (1 + threat / 20);
            if (value >= bestValue) continue;
            bestValue = value;
            best = opponent;
        }
        return best;
    }

    // Reserve library cards already committed by the defined objects on the stack.
    internal static int CommittedTakes(GameContext ctx, Player self)
    {
        if (ctx.Stack.IsEmpty) return 0;
        var taken = 0;
        foreach (var waiting in ctx.Stack.GetAll())
        {
            (EffectDef? Effect, ICard? Source, IEnumerable<object>? Targets, int X) committed = waiting switch
            {
                ActivatedAbility { Source: ICard card, Definition: ActivatedAbilityDef frame } activation =>
                    (frame.Effect, card, activation.ChosenTargets.SelectMany(slot => slot), activation.AnnouncedX ?? 0),
                Spell spell => (CastManaDrawForecast.OnStack(ctx.SpellDefinitions?.Invoke(spell.Card, spell.Controller), spell)?.Effect,
                    spell.Card, spell.ChosenTargets, spell.ChosenX ?? 0),
                TriggeredAbility { Source: ICard card, OptionalPrompt: null } trigger =>
                    (trigger.DefinedEffect, card, trigger.ChosenTargets.SelectMany(slot => slot), 0),
                _ => default,
            };
            if (committed is not { Effect: { } effect, Source: { } source, Targets: { } targets }) continue;
            var firing = waiting as TriggeredAbility;
            var probe = new LibraryTakeProbe(waiting.Controller, source, committed.X, ctx, [.. targets.OfType<Player>()])
            {
                TriggeringAmount = firing?.TriggeringAmount,
                TriggeringPlayer = firing?.TriggeringPlayer,
                TriggeringCastManaSpent = firing?.TriggeringCastManaSpent,
            };
            taken += effect.CardsTakenFromLibrary(probe, self);
        }
        return taken;
    }

    /// <summary>Whether a draw aimed at <paramref name="player"/> would take more cards than their library holds.</summary>
    internal static bool DecksTarget(EffectDef? effect, int slot, Player player) =>
        effect is EffectDef.PlayersDraw { Who: Drawers.Target target, Count: QuantityDef.Fixed { Value: > 0 } count }
        && target.Slot == slot && Decks(player, Expected(player, count.Value));

    private static double CardValue(Player player)
    {
        var lands = player.Zones.Battlefield.GetCards().Count(card => CurrentCharacteristics.HasType(card, CardType.Land));
        return (1.0 + lands) / (2 + player.Zones.Hand.Count);
    }

    // CR 608.2c, 704.5b. A later discard or life gain cannot undo a mandatory draw from an empty library.
    internal static int FixedDraws(EffectDef effect)
    {
        if (effect is EffectDef.Draw { Count: QuantityDef.Fixed amount }) return amount.Value;
        if (effect is not EffectDef.Instructions joined) return 0;
        var draws = 0;
        for (var i = 0; i < joined.Steps.Count; i++)
            if (joined.Steps[i] is EffectDef.Draw { Count: QuantityDef.Fixed count }) draws += count.Value;
        return draws;
    }

    internal static int Expected(Player player, int count, int alreadyDrawn = 0)
    {
        var replacements = player.Replacements;
        if (replacements is null) return count;
        for (var draws = 0; draws < count; draws++)
            if (replacements.Prohibits(new DrawCardIntent(player) { Ahead = alreadyDrawn + draws })) return draws;
        return count;
    }

    // A replacement takes over the draw from the empty library, and it may win the game (CR 104.2b, 614.11).
    private static bool MayWinBy(Player player, int draws) =>
        draws > player.Zones.Library.Count && player.Replacements?.SavesFromEmptyLibrary(player) == true;

    internal static bool Decks(Player player, int draws) =>
        draws > player.Zones.Library.Count && player.Replacements?.SavesFromEmptyLibrary(player) != true;
}
