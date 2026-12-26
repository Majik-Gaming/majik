using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticGoadReleasedCardsInAGameTests
{
    private const string Shiny = "Shiny Impetus";
    private const string Coercive = "Coercive Impetus";
    private const string Koloth = "Koloth, Tribble Hunter";

    internal static bool SelectsAura(string name) => name is Shiny or Coercive;

    [Theory]
    [InlineData(Shiny, 2)]
    [InlineData(Shiny, 4)]
    [InlineData(Coercive, 2)]
    [InlineData(Coercive, 4)]
    [Validates(Shiny, 1), Validates(Shiny, 2), Validates(Shiny, 3)]
    [Validates(Coercive, 1), Validates(Coercive, 2), Validates(Coercive, 3)]
    public async Task AStolenAuraGoadsAndRewardsItsCurrentController(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island"]), bob: new(Deck: ["Swamp", "Mountain"]),
            carol: seats == 4 ? new(Deck: ["Forest", "Island"]) : null, dave: seats == 4 ? new() : null);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var thief = seats == 4 ? game.Carol : game.Bob;
        game.SetTurn(game.Alice);
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, name == Shiny ? "{2}{R}" : "{2}{B}");
        var cast = await game.CastAsync(game.Alice, aura, host);
        Assert.True(cast, string.Join(Environment.NewLine, game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        Assert.Same(host, aura.AttachedTo);
        var bonus = name == Shiny ? 2 : 1;
        Assert.Equal(2 + bonus, host.GetEffectivePower());
        Assert.Equal(2 + bonus, host.GetEffectiveToughness());
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(host));

        game.Services.Effects.Register(ControlEffects.Gain(aura, thief));
        Assert.Equal([thief.Id], game.Game.GoaderIdsInTurnOrder(host));
        var events = game.Record<CreatureAttacksEvent>();
        var opponent = game.Alice;
        var thiefLife = thief.LifeTotal;
        var before = thief.Zones.Hand.CardsView.Count;
        host.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, opponent)]));

        await game.RunTurnAsync(game.Bob, turn: 2);

        Assert.Same(host, Assert.Single(events).Attacker);
        Assert.Equal(20 - 2 - bonus, opponent.LifeTotal);
        if (name == Shiny)
        {
            var treasure = Assert.Single(thief.Zones.Battlefield.CardsView, c => c.Name == "Treasure Token");
            Assert.Same(thief, treasure.Controller);
            Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, c => c.Name == "Treasure Token");
        }
        else
        {
            Assert.Equal(thiefLife - 1, thief.LifeTotal);
            Assert.Equal(before + (thief == game.Bob ? 2 : 1), thief.Zones.Hand.CardsView.Count);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Koloth, 1), Validates(Koloth, 2)]
    public async Task KolothCreatesTokensThatCannotBlockForEverySeatAndGoadsAllTribbles(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var member = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var body = TypeEffects.AddSubtype(member, CardSubtype.Tribble);
        game.Services.Effects.Register(body);
        var koloth = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Koloth, "3R"));
        await game.ResolveAsync();
        Assert.Equal(3, member.GetEffectivePower());
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(member));

        var batches = game.Record<CardsMovedTogetherEvent>();
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
        var batch = Assert.Single(batches, e => e.Moves.Moves.Any(move => move.Card is Permanent { IsToken: true }));
        Assert.Equal(seats * 2, batch.Moves.Moves.Count(move => move.ToZone == ZoneType.Battlefield));

        var tribbles = game.Players.SelectMany(seat =>
        {
            var tokens = seat.Zones.Battlefield.CardsView.OfType<Creature>().Where(c => c.IsToken).ToArray();
            Assert.Equal(2, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Same(seat, token.Owner);
                Assert.Same(seat, token.Controller);
                Assert.Equal("Tribble Token", token.Name);
                Assert.Contains(CardSubtype.Tribble, token.Subtypes);
                Assert.Equal(ManaColor.White, Assert.Single(token.GetEffectiveColors()));
                Assert.Equal((2, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasCantBlock(token));
                Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(token));
            });
            return tokens;
        }).ToArray();

        game.Services.Effects.Unregister(body);
        Assert.Equal(2, member.GetEffectivePower());
        Assert.Null(game.Game.GoaderIdsInTurnOrder(member));
        game.Leave(koloth, ZoneType.Exile);
        Assert.All(tribbles, token =>
        {
            Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.True(CombatAbilities.HasCantBlock(token));
            Assert.Null(game.Game.GoaderIdsInTurnOrder(token));
        });
    }
}
