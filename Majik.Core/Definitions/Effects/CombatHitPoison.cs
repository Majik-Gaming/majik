using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The player hit gets the poison counters specified by the ability (CR 122.1, 704.5c).</summary>
    public sealed record CombatHitPoison(bool Additional = false) : EffectDef
    {
        internal int Count => Additional ? 1 : 2;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            Additional ? "new EffectDef.CombatHitPoison(Additional: true)" : "new EffectDef.CombatHitPoison()";

        internal override int AttackInstructionValue(in AttackInstructionWorth worth)
        {
            if (worth.NamedPlayer is not { } player || player.Replacements?.Prohibits(
                new PlayerCounterAddIntent(player, CounterType.Poison, Count) { PutBy = worth.Controller, ByEffect = true }) == true) return 0;
            var value = player.PoisonCounters + Count >= Player.LethalPoisonCounters ? SacrificeGain.Win : Count * 2;
            return CardData.ContextOpponents.AreOpposed(worth.Actor, player) ? value : -value;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Resolution.TriggeringPlayer is { IsInGame: true } player)
                player.AddPoisonCounters(Count, context.Controller);
            return ValueTask.CompletedTask;
        }
    }
}
