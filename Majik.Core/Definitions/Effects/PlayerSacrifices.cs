using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The named players each sacrifice one permanent of their choice that <paramref name="What"/> matches as it is now
    /// (CR 101.4, 110.2, 701.21a). "That spell or ability's controller" is whoever aimed, also after the spell has left the
    /// stack (CR 608.2h); a player with no such permanent sacrifices nothing.</summary>
    public sealed record PlayerSacrifices(Drawers Who, ObjectFilter What) : EffectDef
    {
        public ObjectFilter What { get; } = LiveDefinition.Supports(What) && LiveDefinition.NeedsNoSource(What)
            ? What : throw new ArgumentException("The filter must describe the permanent alone.", nameof(What));

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who && writer.Filter(What) is { } what
                ? $"new EffectDef.PlayerSacrifices({who}, {what})" : null;

        // After "becomes the target" the player who sacrifices is whoever aimed: a card of theirs, and no life.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(false, 0, -1, 0);

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            Who is Drawers.You && What is ObjectFilter.HasCardType { Type: CardType.Land }
                ? -worth.ForController(worth.Controller.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Where(land => CurrentCharacteristics.HasType(land, CardType.Land))
                    .Select(SacrificeTradePolicy.CostOfGivingUp).DefaultIfEmpty(0).Min()) : 0;

        internal override ValueTask Resolve(EffectContext context) => OpponentsSacrifice.SacrificeOfTheirChoice(context,
            Who.Resolve(context), What,
            permanent => LiveDefinition.Matches(What, new LiveScope(null, null, permanent.ActiveEffects), permanent));
    }
}
