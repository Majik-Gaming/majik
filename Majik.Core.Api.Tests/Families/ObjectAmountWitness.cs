using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Different body and mana values tell the projections apart in the printed-line games.</summary>
internal static class ObjectAmountWitness
{
    private static readonly PerGame<int> Payment = new();

    internal static void SeparateBody(TestGame game, Permanent creature)
    {
        var power = creature.GetEffectivePower();
        var toughness = creature.GetEffectiveToughness();
        var manaValue = creature.GetEffectiveManaValue();
        if (power != toughness && power != manaValue && toughness != manaValue) return;
        if (power == manaValue) power = Math.Max(power, toughness) + 1;
        if (toughness == power || toughness == manaValue) toughness = Math.Max(Math.Max(power, toughness), manaValue) + 1;
        game.Services.Effects.Register(PtEffects.BecomesPt(creature, power, toughness));
    }

    internal static int MeasurePayment(TestGame game, Card? payment)
    {
        if (payment is not Permanent creature) throw new InvalidOperationException("The game needs the creature paid as a cost.");
        SeparateBody(game, creature);
        var power = Math.Max(0, creature.GetEffectivePower());
        Payment[game] = power;
        return power;
    }

    internal static int PaidPower(TestGame game) => Payment.TryGetValue(game, out var power) ? power
        : throw new InvalidOperationException("Measure the sacrificed creature on the battlefield before paying the cost.");
}
