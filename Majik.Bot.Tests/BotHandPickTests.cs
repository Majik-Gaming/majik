using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Spells;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 348886374: a bot picking a card of its own hand to cast free or to put onto the battlefield takes
/// the best one that is worth it, not the first, and declines when none is (both bots, real games).</summary>
[Trait("Category", "Guard")]
public sealed class BotHandPickTests
{
    public static TheoryData<bool, int> Bots => new() { { true, 2 }, { true, 4 }, { false, 2 }, { false, 4 } };

    private static TestGame Seated(bool clientBot, int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)]);
        var game = new TestGame(alice: deck, carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default"))
                : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task CastExpertiseAsync(TestGame game)
    {
        var spell = game.Place(game.Alice, "Rishkar's Expertise", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
    }

    /// <summary>Sram's Expertise makes its tokens first, so the bot always has creatures a removal could hit.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task SramsExpertise_DeclinesMurderOnItsOwnTokens_AndAimsItAtAnOpponents(bool clientBot, int seats)
    {
        foreach (var opposed in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            var theirs = opposed ? game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield) : null;
            var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
            var spell = game.Place(game.Alice, "Sram's Expertise", ZoneType.Hand);
            game.AddMana(game.Alice, "2WW");

            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();

            game.Alice.Zones.Battlefield.GetCards().Should().HaveCount(3);
            if (theirs is null) murder.Zone.Should().Be(ZoneType.Hand);
            else theirs.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    private static async Task SneakInAsync(TestGame game)
    {
        var sneak = game.Place(game.Alice, "Sneak Attack", ZoneType.Battlefield);
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, sneak.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeCast_TakesTheStrongerCreature_NotTheFirst(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var weak = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var strong = game.Place(game.Alice, "Centaur Courser", ZoneType.Hand);

        await CastExpertiseAsync(game);

        strong.Zone.Should().Be(ZoneType.Battlefield);
        weak.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeCast_DeclinesMurder_WhenOnlyItsOwnCreatureCouldDie(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        await CastExpertiseAsync(game);

        own.Zone.Should().Be(ZoneType.Battlefield);
        murder.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeCast_AimsMurderAtAnOpposingCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        await CastExpertiseAsync(game);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
        murder.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeCast_PassesOverARemovalItWouldNotCast_ForACreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Memnite", ZoneType.Hand);

        await CastExpertiseAsync(game);

        creature.Zone.Should().Be(ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
        murder.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task APutIntoPlay_TakesTheStrongerCreature_NotTheFirst(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var weak = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var strong = game.Place(game.Alice, "Centaur Courser", ZoneType.Hand);
        await SneakInAsync(game);

        strong.Zone.Should().Be(ZoneType.Battlefield);
        weak.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A creature whose entry could only destroy or damage the bot's own side is not put in over a plain one.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task APutIntoPlay_HoldsACreatureWhoseEntryCouldOnlyHitItsOwn(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var kavu = game.Place(game.Alice, "Flametongue Kavu", ZoneType.Hand);
        var plain = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await SneakInAsync(game);

        plain.Zone.Should().Be(ZoneType.Battlefield);
        kavu.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>CR 107.3b, 704.5f: put in or cast free, its X is 0 and it would die. The pick is asked directly: the
    /// engine's bot may still cast such a card for X = 0 at priority, which is another rule.</summary>
    [Theory]
    [InlineData(true, BotIntent.CheatIntoPlay)]
    [InlineData(true, BotIntent.CardAdvantage)]
    [InlineData(false, BotIntent.CheatIntoPlay)]
    [InlineData(false, BotIntent.CardAdvantage)]
    public async Task AnXCreatureThatWouldDie_IsNotPicked(bool clientBot, BotIntent intent)
    {
        using var game = Seated(clientBot, seats: 2);
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        IPlayerAgent bot = clientBot ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent();

        (await bot.ChooseFromHandAsync(game.Alice, [ballista], optional: true, intent)).Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnImprint_TakesTheStrongerInstant_NotTheFirstNorAnXSpell(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var weak = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var strong = game.Place(game.Alice, "Lightning Strike", ZoneType.Hand);

        await game.EnterAsync(game.Alice, "Isochron Scepter");
        await game.ResolveAsync();

        strong.Zone.Should().Be(ZoneType.Exile);
        weak.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>Two free votes, but the X creature would die: only the other goes in.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SeveralPutIntoPlay_LeaveTheXCreatureInHand(bool clientBot)
    {
        using var game = Seated(clientBot, seats: 4);
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Selvala's Stampede", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        var moves = game.Record<CardMovedEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        // The bears cannot have been cast: no mana is left.
        bears.Zone.Should().Be(ZoneType.Battlefield);
        moves.Where(move => move.Card == ballista).Should().NotContain(move =>
            move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Battlefield);
    }

    /// <summary>No rule prefers one land over another, so the first is put in.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task GrowthSpiral_PutsInTheFirstLand(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var first = game.Place(game.Alice, "Island", ZoneType.Hand);
        var second = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var spiral = game.Place(game.Alice, "Growth Spiral", ZoneType.Hand);
        game.AddMana(game.Alice, "GU");
        var moves = game.Record<CardMovedEvent>();

        (await game.CastAsync(game.Alice, spiral)).Should().BeTrue();
        await game.ResolveAsync();

        // The other may be played as the turn's land afterwards.
        moves.First(move => (move.Card == first || move.Card == second) && move.ToZone == ZoneType.Battlefield)
            .Card.Should().Be(first);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task StoneforgeMystic_PutsInTheCostlierEquipment_NotTheFirst(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var cheap = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
        var strong = game.Place(game.Alice, "Sword of Fire and Ice", ZoneType.Hand);
        var mystic = game.Place(game.Alice, "Stoneforge Mystic", ZoneType.Battlefield);
        game.AddMana(game.Alice, "1W");
        var moves = game.Record<CardMovedEvent>();

        (await game.ActivateAsync(game.Alice, mystic.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        moves.Should().Contain(move => move.Card == strong && move.ToZone == ZoneType.Battlefield);
        moves.Should().NotContain(move => move.Card == cheap && move.ToZone == ZoneType.Battlefield
            && move.FromZone == ZoneType.Hand);
    }

    /// <summary>Whole games at the start of which every deck holds the free cast, a removal and creatures.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task WholeGames_EndCleanly(bool clientBot, int seats)
    {
        string[] cards =
        [
            .. Enumerable.Repeat("Forest", 12), .. Enumerable.Repeat("Swamp", 8), .. Enumerable.Repeat("Rishkar's Expertise", 8),
            .. Enumerable.Repeat("Murder", 4), .. Enumerable.Repeat("Centaur Courser", 6), .. Enumerable.Repeat("Memnite", 4),
        ];
        var seat = new TestSeat(Deck: cards);
        var expertises = 0;
        for (var seed = 1; seed <= 4; seed++)
        {
            using var game = new TestGame(alice: seat, bob: seat, carol: seats > 2 ? seat : null,
                dave: seats > 3 ? seat : null, seed: seed);
            foreach (var player in game.Players)
                game.SetAgent(player, clientBot
                    ? new BotPlayerAgent(player, new BotConfig("Default"))
                    : new HeuristicBotAgent());
            using var faults = Majik.Core.Game.EngineDiagnostics.Collect();
            var cast = game.Record<SpellCastEvent>();
            var destroyed = new List<(Majik.Core.Spells.Spell Murder, Permanent Target)>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
            {
                if (e.Spell is Majik.Core.Spells.Spell { Card.Name: "Murder", WasFreeCast: true } murder && murder.ChosenTargets is [Permanent aimed])
                    destroyed.Add((murder, aimed));
            });

            var result = await game.PlayFromStartAsync(turns: 14 * seats);

            result.Should().NotBeNull();
            faults.Faults.Should().BeEmpty();
            destroyed.Should().OnlyContain(pair => pair.Target.Controller != pair.Murder.Controller);
            expertises += cast.Count(e => e.Spell.Card.Name == "Rishkar's Expertise");
        }

        expertises.Should().BeGreaterThan(0);
    }
}
