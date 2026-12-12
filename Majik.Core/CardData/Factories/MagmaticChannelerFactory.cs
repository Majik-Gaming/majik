using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 602.2b and 613.4c — a graveyard-dependent modifier and an activated exile-play permission.</summary>
[CardName("Magmatic Channeler")]
public static class MagmaticChannelerFactory
{
    public const string CardName = "Magmatic Channeler";
    public const string PrintedManaCost = "{1}{R}";
    public const int Power = 1;
    public const int Toughness = 3;
    public const int ExileCount = 2;
    public const int GraveyardThreshold = 4;
    public const int PumpPower = 3;
    public const int PumpToughness = 1;

    public static Creature Create(CardBuildContext ctx) => Create(ctx.Owner);
    public static Creature Create(Player owner) => Create(owner, eventBus: null);

    internal static Creature Create(Player owner, IEventBus? eventBus)
    {
        var card = new Creature(CardName, PrintedManaCost, Power, Toughness,
            subtypes: [CardSubtype.Human, CardSubtype.Wizard]);
        Permanent source = card;
        card.SetOwner(owner);
        card.SetController(owner);
        card.DefinePowerToughnessModifier(new PowerToughnessModifier(
            static ctx => IsPumpActive(ctx.You) ? PumpPower : 0,
            static ctx => IsPumpActive(ctx.You) ? PumpToughness : 0));

        var dig = new Effect("Exile the top two cards and choose one to play this turn",
            ctx => DigAsync(ctx.You(ctx.Source ?? source), ctx, eventBus));
        card.AddAbility(new ActivatedAbility(card, owner,
            costs: [AdditionalCost.Tap(card), new DiscardACardCost()], effects: [dig], rebindSafe: true));
        return card;
    }

    private static async ValueTask DigAsync(Player player, ResolutionContext ctx, IEventBus? eventBus)
    {
        var top = player.Zones.Library.GetCards().Take(ExileCount).ToArray();
        await Fx.MoveToExileAsync(top, ctx).ConfigureAwait(false);
        var exiled = top.Where(card => card.Zone == ZoneType.Exile).ToArray();
        if (exiled.Length == 0) return;

        var chosen = ctx.Decisions.IsSeated(player)
            ? await ctx.Decisions.FromLookedAtAsync(player, ctx.Game, exiled, exiled,
                "card to play this turn", ctx.Ct, mayDecline: false).ConfigureAwait(false)
            : exiled[0];

        if (chosen is Card card)
            ExilePlayPermission.GrantUntil(card, player, card.ManaCostValue, ExilePlayExpiry.EndOfTurn,
                ResolvingGame.EventBus(ctx, eventBus));
    }

    public static bool IsPumpActive(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        if (controller.Zones?.Graveyard == null) return false;

        var count = 0;
        foreach (var c in controller.Zones.Graveyard.GetCards())
        {
            if (c.HasType(CardType.Instant) || c.HasType(CardType.Sorcery))
            {
                count++;
                if (count >= GraveyardThreshold) return true;
            }
        }
        return false;
    }
}
