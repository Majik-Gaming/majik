using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Arranges the public objects and checks the resolved instructions of composed loyalty lines.</summary>
internal static class LoyaltyAdditionalGame
{
    internal static (Action Check, int ExtraLoyalty)? Arrange(TestGame game, Player controller, Permanent walker, EffectDef effect)
    {
        var opponent = game.Players.First(player => player != controller);
        return effect switch
        {
            EffectDef.RepeatWhile
            {
                Before: EffectDef.CreateCreatureTokens token, OnMatch: EffectDef.PutCounters counters,
            } => Mill(game, controller, token, counters.Count),
            EffectDef.WhenYouDo { Action: EffectDef.SacrificeOne } => Sacrifice(game, controller, opponent),
            EffectDef.LoseLife => LifeLoss(game, controller, walker),
            EffectDef.AnimatePermanent => Animate(game, controller, opponent),
            EffectDef.TakeFromOutsideTheGame => Wish(game, controller),
            _ => null,
        };
    }

    private static (Action, int) Mill(TestGame game, Player controller, EffectDef.CreateCreatureTokens token, int counters)
    {
        var changeling = game.Place(controller, "Universal Automaton", ZoneType.Library);
        var land = game.Place(controller, "Forest", ZoneType.Library);
        var library = (Zone)controller.Zones.Library;
        library.ReorderLibraryTop([changeling, land, .. library.CardsView.Where(card => card != changeling && card != land)]);
        return (() =>
        {
            changeling.Zone.Should().Be(ZoneType.Graveyard);
            land.Zone.Should().Be(ZoneType.Graveyard);
            var tokens = controller.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.IsEffectivelyCreature()).ToList();
            tokens.Should().HaveCount(2);
            foreach (var made in tokens)
            {
                made.Subtypes.Should().BeEquivalentTo(token.Subtypes);
                (made.GetEffectivePower(), made.GetEffectiveToughness()).Should().Be((token.Power, token.Toughness));
                CardColors.GetColors(made).Should().BeEquivalentTo(token.Colors);
            }
        }, counters);
    }

    private static (Action, int) Sacrifice(TestGame game, Player controller, Player opponent)
    {
        var fodder = game.Place(controller, "Grizzly Bears");
        var victim = game.Place(opponent, "Grizzly Bears");
        game.Script(controller).QueueYesNo(true);
        game.Script(controller).OtherTargets = ask =>
        {
            fodder.Zone.Should().Be(ZoneType.Graveyard);
            ask.LegalCandidates.Should().Contain(victim).And.NotContain(fodder);
            return [victim];
        };
        return (() =>
        {
            fodder.Zone.Should().Be(ZoneType.Graveyard);
            victim.Zone.Should().Be(ZoneType.Graveyard);
        }, 0);
    }

    private static (Action, int) LifeLoss(TestGame game, Player controller, Permanent walker)
    {
        var life = game.Players.Select(player => (Player: player, player.LifeTotal)).ToArray();
        game.Place(controller, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(controller, "Forest", ZoneType.Graveyard);
        return (() =>
        {
            var lost = walker.Zone == ZoneType.Graveyard && walker.Owner == controller
                && walker.HasType(Majik.Core.Cards.Types.CardType.Creature) ? 2 : 1;
            foreach (var (player, before) in life)
                player.LifeTotal.Should().Be(player == controller ? before : before - lost);
        }, 0);
    }

    private static (Action, int) Animate(TestGame game, Player controller, Player opponent)
    {
        var artifact = (Permanent)game.Place(opponent, "Mind Stone");
        game.Script(controller).QueueTargets([artifact]);
        return (() =>
        {
            artifact.IsEffectivelyCreature().Should().BeTrue();
            (artifact.GetEffectivePower(), artifact.GetEffectiveToughness()).Should().Be((2, 2));
        }, 0);
    }

    private static (Action, int) Wish(TestGame game, Player controller)
    {
        var card = game.Place(controller, "Mind Stone", ZoneType.Exile);
        game.Script(controller).QueueFromPile(card);
        return (() => card.Zone.Should().Be(ZoneType.Hand), 0);
    }
}
