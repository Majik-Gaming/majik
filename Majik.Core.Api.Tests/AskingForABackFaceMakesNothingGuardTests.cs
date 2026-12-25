using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6031, step 1 — asking what a card could be cast as puts no object in the game (CR 712.6a: a card outside the
/// stack and the battlefield has its front face only), for every modal card of the pool. An object made to answer
/// would be one a player who may not see the card could count.
/// </summary>
[Trait("Category", "Guard")]
public sealed class AskingForABackFaceMakesNothingGuardTests
{
    private sealed class CountedIds : IDeterministicIdSource
    {
        public int Made { get; private set; }

        public Guid NextId()
        {
            Made++;
            return Guid.NewGuid();
        }
    }

    public static TheoryData<string> ModalCards()
    {
        var cards = new TheoryData<string>();
        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
            if (EmbeddedCardRepository.Shared.GetByName(name) is { Layout: "modal_dfc" }) cards.Add(name);
        return cards;
    }

    [Theory]
    [MemberData(nameof(ModalCards))]
    public void AskingForABackFace_MakesNothing(string name)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var services = game.Services;
        var before = Registered(services);
        var ids = new CountedIds();

        using (DeterministicIdScope.Push(ids))
        {
            CastFaces.BackFace(card, game.Alice);
            CastFaces.AnyFaceMeets(card, game.Alice, _ => false);
        }

        ids.Made.Should().Be(0, "nothing is made to answer a question about a card");
        Registered(services).Should().Be(before);
    }

    private static (int Triggers, int Effects, int Replacements, int Handlers) Registered(GameServices services) =>
        (services.Triggers.RegisteredCount, services.Effects.EffectCount, services.Replacements.Count,
            ((EventBus)services.EventBus).HandlerCount);
}
