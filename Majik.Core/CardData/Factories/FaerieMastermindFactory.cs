using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.CardData.Factories;

[CardName("Faerie Mastermind")]
public static class FaerieMastermindFactory
{
    public const string CardName = "Faerie Mastermind";
    public const string Slug = "faerie-mastermind";
    public const string ActivatedCost = "{3}{U}";
    public const int Power = 2;
    public const int Toughness = 1;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.AddAbility(new KeywordAbility("Flash", card, owner));
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // CR 121.2, 603.2: the draw history includes draws before this object entered.
        var secondDraw = new EventTriggerCondition<CardDrawnEvent>(static (e, ability) =>
            e.Player.CardsDrawnThisTurn == 2 && !e.Player.HasLost
            && !ReferenceEquals(e.Player, Triggers.You(ability, ability.Controller)));
        card.AddAbility(new TriggeredAbility(card, owner, secondDraw, effects:
        [
            new Effect("Draw a card", static async ctx => await Fx.DrawCardsAsync(ctx.Controller, 1, ctx)),
        ]));

        // CR 121.2c: for an instruction to several players, the active player draws first.
        var drawAll = new Effect("Each player draws a card", static async ctx =>
        {
            if (ctx.Game is not { } game) return;
            foreach (var player in ApnapOrdering.Players(game))
                await Fx.DrawCardsAsync(player, 1, ctx);
        });
        card.AddAbility(new ActivatedAbility(card, owner, costs: [new ManaCostCost(ActivatedCost)], effects: [drawAll]));
        return card;
    }
}
