using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// A granted triggered ability uses the stack, so it is no mana ability and gives no haste: a payment does not doubt a
/// mana creature's abilities for it, even when which permanents have it is in doubt (CR 605.1b, 613.1f).
/// </summary>
public sealed class GrantedTriggerPaymentUncertaintyTests
{
    private static readonly TriggeredAbilityDef Draws = new(new TriggerDef.AttacksSelf(),
        new EffectDef.Draw(new QuantityDef.Fixed(1)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGroupGrantedTriggerLeavesAManaCreaturesAbilitiesAndHasteKnown(bool granted)
    {
        using var game = new TestGame();
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var lord = (Permanent)game.Place(game.Alice, "Darksteel Ingot");
        // Which permanents are creatures is in doubt, so whether the grant reaches the Elf is too.
        var opaque = new ManaCharacteristics.Effect(Selector.Permanents(ObjectFilter.Any), lord.Ref, game.Alice.Ref, null,
            Sublayer.Type, CharacteristicSet.Types, CharacteristicSet.None, Opaque: true);
        if (granted)
            game.Services.Effects.Register(new DefinedStaticEffect(
                ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                    new LayerPart.Abilities(new AbilityChange.AddAbilities([Draws]))), Layer.Abilities, lord,
                grant: new AbilityGrant(GrantedAbility.Triggered(Draws))));

        var payment = new ManaCharacteristics(LegacyBoard.Capture(game.Game), Sublayer.Abilities, [opaque]);

        payment.AbilityIsKnown(elf.Ref, ManaCharacteristics.AbilityUncertainty.NonKeyword).Should().BeTrue();
        payment.AbilityIsKnown(elf.Ref, ManaCharacteristics.AbilityUncertainty.Haste).Should().BeTrue();
    }
}
