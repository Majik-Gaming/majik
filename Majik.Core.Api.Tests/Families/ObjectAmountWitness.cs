using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Different body and mana values tell the projections apart in the printed-line games.</summary>
internal static class ObjectAmountWitness
{
    private static readonly PerGame<(int Power, int ManaValue)> Payment = new();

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
        Assert.True(payment is Permanent, "No creature is there to sacrifice, though the line reads the sacrificed creature's power.");
        var creature = (Permanent)payment!;
        SeparateBody(game, creature);
        var power = Math.Max(0, creature.GetEffectivePower());
        Payment[game] = (power, creature.GetEffectiveManaValue());
        return power;
    }

    /// <summary>The power measured before the cost was paid. A reading that lost its sacrifice fails here as an assertion.</summary>
    internal static int PaidPower(TestGame game) => Paid(game).Power;

    internal static int PaidManaValue(TestGame game) => Paid(game).ManaValue;

    private static (int Power, int ManaValue) Paid(TestGame game)
    {
        Assert.True(Payment.TryGetValue(game, out var amount), "No creature was measured as it was sacrificed.");
        return amount;
    }
}
