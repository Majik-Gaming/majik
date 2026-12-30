using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Each player sacrifices every permanent they control that <paramref name="What"/> matches as it is now, all of them
    /// at the same time (CR 101.4, 608.2h, 701.21a). No player chooses anything, and a permanent that can't be sacrificed
    /// stays. Indestructible does not stop it (CR 702.12b).</summary>
    public sealed record EachPlayerSacrificesAll(ObjectFilter What) : EffectDef
    {
        // The filter names no source and no "you", so it reads the same for every player.
        public ObjectFilter What { get; } = LiveDefinition.Supports(What) && LiveDefinition.ReadsNoSource(What)
            ? What : throw new ArgumentException("The filter must describe the permanent alone.", nameof(What));

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Filter(What) is { } what ? $"new EffectDef.EachPlayerSacrificesAll({what})" : null;

        private bool Matches(Permanent permanent) =>
            LiveDefinition.Matches(What, new LiveScope(null, null, permanent.ActiveEffects), permanent);

        internal override BotIntent Intent => BotIntent.Wrath;

        public override RecipientChange? DescribeRecipientChange() =>
            new(new Affected.Each(Selector.Permanents(What)), Helps: false, Temporary: false);

        // CR 701.21a, 800.4a. Use the same sacrifice restrictions for the offer and for the bot's forecast.
        internal IEnumerable<Permanent> Victims(GameContext game, ICard? spell) =>
            game.AllPlayers.Where(player => !player.HasLost).SelectMany(player => SacrificeChoice.Controlled(player)
                .Where(permanent => Matches(permanent)
                    && SacrificeChoice.CanSacrifice(player, permanent, new(spell, IsCost: false))));

        internal override Func<SpellEmptinessProbe, bool> WouldChangeSpell => probe =>
            Victims(probe.Ctx, probe.Spell).Any();

        internal override ValueTask Resolve(EffectContext context)
        {
            // CR 608.2h: who sacrifices what is settled before the first permanent leaves, which can change another's colors.
            var leaving = new List<Answered<ICard?>>();
            foreach (var player in ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]))
                if (!player.HasLost)
                    foreach (var permanent in SacrificeChoice.Controlled(player))
                        if (Matches(permanent))
                            leaving.Add(new(player, permanent));
            return new ValueTask(EachPlayer.SacrificeAsync(context.Resolution, leaving));
        }
    }
}
