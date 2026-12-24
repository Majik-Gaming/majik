using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(MyriadKeywordFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class GoldlustTriadInAGameTests
{
    private const string Goldlust = "Goldlust Triad";
    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Mountain", 10).ToArray(),
        Commanders: ["Lathliss, Dragon Queen"]);

    public static bool Selects(CardEntity card) => card.Name == Goldlust;
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates(Goldlust, 1)]
    [Validates(Goldlust, 2)]
    [Validates(Goldlust, 3)]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Goldlust, Myriad.Keyword)]
    public async Task MyriadCopiesHitTheirOwnDefendersAndMakeTreasureForPlayerDamage(int seats, bool attackWalker)
    {
        using var game = new TestGame(Seat, Seat, seats == 4 ? Seat : null, dave: seats == 4 ? Seat : null,
            format: GameFormat.Commander);
        var attacker = game.Players[^1];
        var defender = game.Alice;
        var dragon = (Creature)game.Place(attacker, Goldlust, ZoneType.Hand);
        game.SetTurn(attacker);
        game.AddMana(attacker, "4R");
        Assert.True(await game.CastAsync(attacker, dragon));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        dragon.ClearSummoningSickness();

        var groundBlocker = game.Place(defender, new Creature("Ground blocker", "", 6, 6));
        var walker = attackWalker ? game.Place(defender, new Planeswalker("Defending walker", "", 9)) : null;
        var script = game.Script(attacker);
        script.QueueAttackers(new CombatPlan([new(dragon, (object?)walker ?? defender)]));
        for (var i = 2; i < seats; i++) script.QueueYesNo(true);

        var moves = game.Record<CardMovedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var declared = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            declared = true;
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            Assert.Equal(Myriad.Keyword, trigger.KeywordName);
            Assert.False(BlockLegality.CanBlock(groundBlocker, dragon, out var reason));
            Assert.Contains("flying", reason, StringComparison.OrdinalIgnoreCase);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(attacker);

        Assert.True(declared);
        Assert.Same(dragon, Assert.Single(attacks).Attacker);
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        foreach (var player in game.Players)
        {
            var damaged = player != attacker && (player != defender || walker is null);
            Assert.Equal(life[player] - (damaged ? 4 : 0), player.LifeTotal);
        }
        if (walker is not null) Assert.Equal(5, walker.Loyalty);

        var treasureCount = seats - (attackWalker ? 2 : 1);
        var tokens = attacker.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(treasureCount, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Treasure Token", token.Name);
            Assert.False(token.IsTapped);
            Assert.Same(attacker, token.Owner);
            Assert.Same(attacker, token.Controller);
        });
        var exiles = moves.Where(move => move.ToZone == ZoneType.Exile).ToArray();
        Assert.Equal(seats - 2, exiles.Length);
        Assert.All(exiles, move =>
        {
            Assert.True(move.Card is Creature { IsToken: true });
            Assert.Equal(Goldlust, move.Card.Name);
        });
    }
}
