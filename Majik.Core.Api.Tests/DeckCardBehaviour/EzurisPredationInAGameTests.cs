using System.Collections.Immutable;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CreateTokensThatFightFamily.FamilyName)]
public sealed class EzurisPredationInAGameTests
{
    internal const string Predation = "Ezuri's Predation";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Predation;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Predation, 0)]
    [Validates(Predation, 1)]
    public async Task AStockSpellPairsItsEnteredTokensWithTheOpposingCreatures(bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var opposing = new List<Permanent> { (Permanent)game.Place(game.Bob, "Slippery Bogle") };
        if (fourSeats)
        {
            opposing.Add((Permanent)game.Place(game.Carol, "Hill Giant"));
            opposing.Add((Permanent)game.Place(game.Players[3], "Leatherback Baloth"));
        }
        var land = game.Place(game.Bob, "Forest");
        var moves = game.Record<CardMovedEvent>();
        var damage = game.Record<DamageDealtEvent>();
        var fights = game.Record<KeywordActionEvent>();
        var seen = new List<int[]>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add(opposing.Select(card => card.MarkedDamage).ToArray()));

        if (fourSeats)
        {
            game.Script(game.Alice).QueueFromPile(opposing[2]);
            game.Script(game.Alice).QueueFromPile(opposing[0]);
        }
        game.Script(game.Alice).QueueFromPile(_ => throw new InvalidOperationException("The remaining pair is forced."));
        var spell = await Cast(game, game.Alice);
        Assert.Equal("{5}{G}{G}{G}", spell.ManaCost);
        Assert.True(CurrentTypes.HasType(spell, CardType.Sorcery));
        await game.ResolveAsync();

        var tokens = Entries(moves);
        Assert.Equal(opposing.Count, tokens.Length);
        if (fourSeats)
        {
            var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
            Assert.NotNull(entries[0].Simultaneous);
            Assert.All(entries, move => Assert.Same(entries[0].Simultaneous, move.Simultaneous));
        }
        Assert.All(tokens, token =>
        {
            Assert.Equal("Phyrexian Beast Token", token.Name);
            Assert.Equal(4, token.Power);
            Assert.Equal(4, token.Toughness);
            Assert.Contains(ManaColor.Green, token.GetEffectiveColors());
            Assert.True(token.HasSubtype(CardSubtype.Phyrexian) && token.HasSubtype(CardSubtype.Beast));
            Assert.Same(game.Alice, token.Controller ?? token.Owner);
        });
        Assert.Equal(opposing.Count, fights.Count);
        Assert.Equal(fourSeats ? new[] { opposing[2], opposing[0], opposing[1] } : opposing.ToArray(),
            fights.Select(fight => Assert.IsAssignableFrom<Permanent>(fight.Objects[1])).ToArray());
        Assert.Equal(tokens, fights.Select(fight => Assert.IsType<Creature>(fight.Objects[0])).ToArray());
        Assert.Equal(opposing.Count * 2, damage.Count);
        Assert.Equal(damage.Count, seen.Count);
        Assert.All(seen, marked => Assert.All(marked, amount => Assert.Equal(4, amount)));
        Assert.All(damage, hit => Assert.NotEqual(DamageType.Combat, hit.DamageType));
        Assert.Equal(ZoneType.Battlefield, mine.Zone);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task ChangedCreationAndDivertedEntryOnlyFightWithActualEntrants(int created, bool divert)
    {
        using var game = new TestGame(playersGame: true);
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Hill Giant");
        if (created == 4) game.Place(game.Alice, "Parallel Lives");
        else game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Spec.Name == "Phyrexian Beast Token", (intent, _) => intent with { Count = created }));
        if (divert) game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Battlefield && intent.Card is Permanent { IsToken: true },
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true));
        var moves = game.Record<CardMovedEvent>();
        var fights = game.Record<KeywordActionEvent>();
        var script = game.Script(game.Alice);
        if (created == 4)
        {
            script.QueueFromPile(options => options[^1]);
            script.QueueFromPile(options => options[^1]);
        }
        else if (created > 0) script.QueueFromPile(second);
        script.QueueFromPile(_ => throw new InvalidOperationException("There is no further choice."));

        await Cast(game, game.Alice);
        await game.ResolveAsync();

        var tokens = Entries(moves);
        Assert.Equal(created - (divert ? 1 : 0), tokens.Length);
        Assert.Equal(Math.Min(2, tokens.Length), fights.Count);
        if (created == 4)
        {
            Assert.Equal(new ICard[] { tokens[3], tokens[2] }, fights.Select(fight => fight.Objects[0]));
            Assert.Equal(new[] { 0, 0, 3, 2 }, tokens.Select(token => token.Damage));
            Assert.Equal(ZoneType.Graveyard, first.Zone);
        }
        else
        {
            Assert.Equal(ZoneType.Battlefield, first.Zone);
            if (tokens.Length > 0) Assert.Same(second, Assert.Single(fights).Objects[1]);
        }
        Assert.Equal(tokens.Length == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, second.Zone);
    }

    [Fact]
    public async Task NeitherABlinkedObjectNorANewOpposingCreatureWasInTheOriginalGroup()
    {
        using var game = new TestGame(playersGame: true);
        var original = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var staying = game.Place(game.Bob, "Hill Giant");
        var late = game.Place(game.Bob, "Slippery Bogle", ZoneType.Hand);
        var originalRef = original.Ref;
        var moves = game.Record<CardMovedEvent>();
        var fights = game.Record<KeywordActionEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>((_, _) => true, (intent, _) =>
        {
            game.Services.Zones.MoveCard(original, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(original, ZoneType.Exile, ZoneType.Battlefield);
            game.Services.Zones.MoveCard(late, ZoneType.Hand, ZoneType.Battlefield);
            return intent;
        }));

        await Cast(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(2, Entries(moves).Length);
        Assert.Same(staying, Assert.Single(fights).Objects[1]);
        Assert.NotEqual(originalRef, original.Ref);
        Assert.Equal(ZoneType.Battlefield, original.Zone);
        Assert.Equal(ZoneType.Battlefield, late.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyOpponentsDetermineTokenCount(bool hasOpposingCreature)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2);
        using var game = new TestGame(carol: new TestSeat(), playersGame: true, seatTeams: teams);
        var ours = game.Place(game.Alice, "Grizzly Bears");
        var ally = game.Place(game.Bob, "Hill Giant");
        var opposing = game.Place(game.Carol, hasOpposingCreature ? "Slippery Bogle" : "Forest");
        var moves = game.Record<CardMovedEvent>();
        var fights = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueFromPile(_ => throw new InvalidOperationException("No fight choice is needed."));

        await Cast(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, ours.Zone);
        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        if (hasOpposingCreature)
        {
            Assert.Same(opposing, Assert.Single(fights).Objects[1]);
            Assert.Single(Entries(moves));
        }
        else
        {
            Assert.Equal(ZoneType.Battlefield, opposing.Zone);
            Assert.Empty(Entries(moves));
            Assert.Empty(fights);
        }
    }

    [Fact]
    public async Task ACopiedSpellAndAForkUseTheirOwnResolvingOpponentsAndTokens()
    {
        using var live = new TestGame(playersGame: true);
        var ours = live.Place(live.Alice, "Grizzly Bears");
        var theirs = live.Place(live.Bob, "Hill Giant");
        await Cast(live, live.Alice);
        SpellCopier.PushCopyOfTopSpell(live.Services.Stack, live.Services.Stack.Top!, live.Bob);

        var fork = SandboxGame.From(live.Players, new GameRandom(348921392), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var moves = new List<CardMovedEvent>();
        fork.Game.Services.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var alice = fork.Game.Players[0];
        var bob = fork.Game.Players[1];
        Assert.Contains(fork.State.CardMap[ours.InstanceId], alice.Zones.Graveyard.GetCards());
        Assert.Contains(fork.State.CardMap[theirs.InstanceId], bob.Zones.Graveyard.GetCards());
        Assert.Single(alice.Zones.Battlefield.CardsView.OfType<Creature>(), token => token.IsToken);
        Assert.Equal(new[] { bob, alice, alice }, Entries(moves).Select(token => token.Owner));
        Assert.Empty(bob.Zones.Battlefield.CardsView);
        Assert.Equal(ZoneType.Battlefield, ours.Zone);
        Assert.Equal(ZoneType.Battlefield, theirs.Zone);
        Assert.Equal(2, live.Services.Stack.Count);
    }

    private static Creature[] Entries(IEnumerable<CardMovedEvent> moves) => moves
        .Where(move => move.ToZone == ZoneType.Battlefield).Select(move => move.ArrivedCard)
        .OfType<Creature>().Where(card => card.IsToken).ToArray();

    private static async Task<Card> Cast(TestGame game, Player caster)
    {
        var card = (Card)game.Place(caster, Predation, ZoneType.Hand);
        game.AddMana(caster, "{5}{G}{G}{G}");
        Assert.True(await game.CastAsync(caster, card));
        return card;
    }
}
