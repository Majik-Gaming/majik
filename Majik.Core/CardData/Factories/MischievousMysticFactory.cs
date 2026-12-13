using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

[CardName("Mischievous Mystic")]
public static class MischievousMysticFactory
{
    public const string CardName = "Mischievous Mystic";
    public const string Slug = "mischievous-mystic";
    public const int Power = 2;
    public const int Toughness = 1;

    private static readonly CardDefinition Definition = CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Creature Create(Player owner)
    {
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // CR 121.2, 603.2: track the player's draws independently of the permanent.
        var secondDraw = new EventTriggerCondition<CardDrawnEvent>(static (e, ability) =>
            e.Player.CardsDrawnThisTurn == 2 && ReferenceEquals(e.Player, Triggers.You(ability, ability.Controller)));
        var createFaerie = new Effect("Create a 1/1 blue Faerie creature token with flying", static ctx =>
        {
            var spec = new TokenFactory.TokenSpec("Faerie", 1, 1,
                Subtypes: [CardSubtype.Faerie], Keywords: ["Flying"], Colors: [ManaColor.Blue]);
            return TokenFactory.CreateOnBattlefieldAsync(spec, ctx.Controller, ctx);
        });
        card.AddAbility(new TriggeredAbility(card, owner, secondDraw, effects: [createFaerie]));
        return card;
    }
}
