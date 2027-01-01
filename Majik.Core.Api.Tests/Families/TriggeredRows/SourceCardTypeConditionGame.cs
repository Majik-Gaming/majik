using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceCardTypeConditionGame : TriggerConditionGame
{
    private const string EnchantmentText = "this permanent is an enchantment";
    private const string CreatureText = "this permanent is a creature";

    internal override string Id => "source-card-type";
    internal override IReadOnlyList<string> Texts => [EnchantmentText, CreatureText];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(card => card.Name == TriggerConditionsInAGameTests.SourceName);
        var isEnchantment = (text == EnchantmentText) == met;
        // CR 603.4: a new type-changing effect can turn either condition over while the ability waits.
        game.Services.Effects.Register(isEnchantment
            ? TypeEffects.Becomes(source, CardType.Enchantment, [], untilEndOfTurn: false)
            : TypeEffects.Becomes(source, CardType.Creature, [CardSubtype.Bear], untilEndOfTurn: false));
    }
}
