using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("where a bot aims the copies, and whose they are when another player owns the card")]
public sealed class StormResolutionInAGameTests
{
    [Theory]
    [InlineData("none", 3)]
    [InlineData("spell", 2)]
    [InlineData("trigger", 1)]
    public async Task AstralSteelCountsAcrossSeatsAndRetargetsAfterTheSpellLeaves(string countered, int resolutions)
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(alice);
        var first = (Creature)game.Place(alice, "Hill Giant");
        var second = (Creature)game.Place(bob, "Hill Giant");
        var third = (Creature)game.Place(carol, "Hill Giant");
        var bolt = await ScenarioKit.Cast(game, carol, "Lightning Bolt", "R", alice);
        await ScenarioKit.Cast(game, alice, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(20, alice.LifeTotal);

        var casts = game.Record<SpellCastEvent>();
        var copies = game.Record<SpellCopiedEvent>();
        var steel = await ScenarioKit.Cast(game, alice, "Astral Steel", "2W", first);
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>());
        StormKeywordProofTests.PutTriggersOnStack(game);
        var storm = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
        if (countered == "trigger")
            await ScenarioKit.Cast(game, bob, "Tale's End", "1U", storm);
        else
        {
            if (countered == "spell")
                await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
            else
                await ScenarioKit.Cast(game, bob, "Lightning Bolt", "R", carol);
            game.Script(alice).QueueTargets([second]);
            game.Script(alice).QueueTargets([third]);
        }

        await game.ResolveAsync();

        Assert.Equal(resolutions > 1 ? 2 : 0, copies.Count);
        Assert.Equal(2, casts.Count);
        Assert.Equal(ZoneType.Graveyard, steel.Zone);
        Assert.Equal((countered == "spell" ? 3 : 4, countered == "spell" ? 3 : 5), (first.Power, first.Toughness));
        Assert.Equal((resolutions == 1 ? 3 : 4, resolutions == 1 ? 3 : 5), (second.Power, second.Toughness));
        Assert.Equal((second.Power, second.Toughness), (third.Power, third.Toughness));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(100)]
    public async Task EachPrintedInstanceCopiesTheSameCastHistory(int prior)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        for (var i = 0; i < prior; i++)
        {
            await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
            await game.ResolveAsync();
        }
        var fixture = CardDefinition.Sorcery("Double Storm", "{G}")
            .WithKeyword("Storm").WithKeyword("Storm")
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build();
        var spell = game.Place(alice, DefinitionBuild.Build(fixture, alice), ZoneType.Hand);
        var copies = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        game.AddMana(alice, "G");
        Assert.True(await game.CastAsync(alice, spell));
        StormKeywordProofTests.PutTriggersOnStack(game);
        Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(t => t.KeywordName == "Storm"));
        await game.ResolveAsync();

        Assert.Equal(prior * 2, copies.Count);
        Assert.Equal(21 + prior * 2, alice.LifeTotal);
        Assert.Single(casts);
    }

    [Fact]
    public async Task CastsFromGraveyardAndFaceDownCountButALandPlayDoesNot()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var land = game.Place(alice, "Mountain", ZoneType.Hand);
        Assert.True(await game.ActAsync(alice, new PriorityAction.PlayLand(land)));

        var bear = (Permanent)game.Place(alice, "Grizzly Bears", ZoneType.Hand);
        bear.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(bear, alice));
        game.AddMana(alice, "3");
        Assert.True(await game.ActAsync(alice, new PriorityAction.CastSpell(bear, [], AlternativeCost: FaceDownCastCost.Of(bear))));
        await game.ResolveAsync();
        Assert.True(bear.IsFaceDown);

        game.Place(bob, "Island", ZoneType.Library);
        var draw = game.Place(bob, "Think Twice", ZoneType.Graveyard);
        game.AddMana(bob, "2U");
        var way = CastOptions.Candidates(bob, game.Context(bob)).Single(o => ReferenceEquals(o.Card, draw));
        Assert.True(await game.ActAsync(bob, new PriorityAction.CastSpell(draw, [], AlternativeCost: way.Alternative)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, draw.Zone);

        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, alice, "Grapeshot", "1R", bob);
        game.Script(alice).QueueTargets([]);
        game.Script(alice).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(2, copies.Count);
        Assert.Equal(17, bob.LifeTotal);
    }

    [Fact]
    public async Task ABotCastsLethalGrapeshotAndAimsTwentyCopiesAtItsOpponent()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat);
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        for (var i = 0; i < 20; i++)
        {
            var bauble = await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
            await game.ResolveAsync();
            game.Leave(bauble, ZoneType.Graveyard);
        }

        game.Place(alice, "Grapeshot", ZoneType.Hand);
        game.AddMana(alice, "1R");
        game.SetAgent(alice, Majik.Bot.BotSeat.Create(alice, "Burn", seed: 1));
        var copies = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();

        Assert.Equal(20, copies.Count);
        Assert.All(copies, copy => Assert.Same(bob, Assert.Single(((Spell)copy.Spell).ChosenTargets)));
        Assert.Equal("Grapeshot", Assert.Single(casts).Spell.Card.Name);
        Assert.True(bob.HasLost);
    }

    /// <summary>CR 112.2, 603.3a, 707.10: storm and cascade of a card another player owns are the caster's.</summary>
    [Theory]
    [InlineData("Chatterstorm", 2)]
    [InlineData("Chatterstorm", 4)]
    [InlineData("Bloodbraid Elf", 2)]
    public async Task ACastTriggerOfAnotherPlayersCardIsTheCasters(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, "Grizzly Bears", ZoneType.Library);
        game.Place(bob, "Forest", ZoneType.Library);
        var card = game.Place(bob, name, ZoneType.Library);
        game.SetTurn(alice);
        for (var i = 0; i < 2; i++)
        {
            await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
            await game.ResolveAsync();
        }
        game.Services.EventBus.Publish(new CombatDamageDealtEvent((Permanent)game.Place(alice, "Fallen Shinobi"), bob, 5));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);

        var copies = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        game.Script(alice).QueueYesNo(true);
        var way = CastOptions.Candidates(alice, game.Context(alice)).First(o => ReferenceEquals(o.Card, card));
        Assert.True(await game.ActAsync(alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative)));
        await game.ResolveAsync();

        Assert.All(copies, copy => Assert.Same(alice, copy.Spell.Controller));
        Assert.All(casts, cast => Assert.Same(alice, cast.Spell.Controller));
        Assert.Equal(name == "Chatterstorm" ? (2, 1) : (0, 2), (copies.Count, casts.Count));
        Assert.Equal(name == "Chatterstorm" ? 3 : 0, alice.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsToken: true }));
        Assert.DoesNotContain(bob.Zones.Battlefield.GetCards(), c => c is Creature);
    }

    /// <summary>A copy that would only repeat what the copies before it do goes to the next target worth having.</summary>
    [Theory]
    [InlineData("Volcanic Awakening", "4RR", "Mountain,Island,Swamp", 3)]
    [InlineData("Temporal Fissure", "4U", "Hill Giant,Grizzly Bears", 2)]
    [InlineData("Scattershot", "2R", "Grizzly Bears,Grizzly Bears", 2)]
    [InlineData("Reaping the Graves", "2B", "", 2)]
    public async Task ABotSpreadsCopiesThatWouldRepeatEachOther(string name, string mana, string board, int taken)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat);
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var theirs = board.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(card => game.Place(bob, card)).ToArray();
        var graves = new[] { "Grizzly Bears", "Hill Giant" }.Select(card => game.Place(alice, card, ZoneType.Graveyard)).ToArray();
        var own = game.Place(alice, "Hill Giant");
        for (var i = 0; i < 3; i++)
        {
            await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
            await game.ResolveAsync();
        }
        game.Place(alice, name, ZoneType.Hand);
        game.AddMana(alice, mana);
        game.SetAgent(alice, Majik.Bot.BotSeat.Create(alice, "Burn", seed: 1));
        var copies = game.Record<SpellCopiedEvent>();

        await game.ResolveAsync();

        Assert.Equal(3, copies.Count);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(taken, theirs.Count(card => card.Zone != ZoneType.Battlefield)
            + (theirs.Length == 0 ? graves.Count(card => card.Zone != ZoneType.Graveyard) : 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChatterstormCopiesAndOriginalEachCreateDoubledTokens(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        await ScenarioKit.PutReplacement(game, alice, "Doubling Season");
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", alice);
        await game.ResolveAsync();

        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, alice, "Chatterstorm", "1G");
        await game.ResolveAsync();

        Assert.Equal(2, copies.Count);
        var squirrels = alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.IsToken).ToArray();
        Assert.Equal(6, squirrels.Length);
        Assert.All(squirrels, squirrel => Assert.Equal(("Squirrel Token", 1, 1), (squirrel.Name, squirrel.Power, squirrel.Toughness)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WeatherTheStormUsesAOneShotReplacementOnlyOnce(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        var replacement = new DoubleNextGain(alice);
        game.Services.Replacements.Register(replacement);
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", alice);
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, alice, "Weather the Storm", "1G");
        await game.ResolveAsync();

        Assert.Equal(20 - 3 + 6 + 3 + 3, alice.LifeTotal);
        Assert.DoesNotContain(replacement, game.Services.Replacements.Registered<LifeGainIntent>());
    }

    internal static async Task PlaysGroundBlockRestriction(string name)
    {
        using var game = Table.New();
        var alice = game.Alice;
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var copyTarget = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var flyer = (Permanent)game.Place(game.Bob, "Storm Crow");
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();

        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        await ScenarioKit.Cast(game, alice, name, SpellLines.Mana(card.ManaCost), first);
        var offer = Assert.Single(game.Script(alice).TargetRequestsSeen);
        Assert.DoesNotContain(flyer, offer.LegalCandidates);
        game.Script(alice).QueueTargets([copyTarget]);
        await game.ResolveAsync();

        Assert.False(BlockLegality.CanBlock(first, attacker, out _, game.Services.Effects));
        Assert.False(BlockLegality.CanBlock(copyTarget, attacker, out _, game.Services.Effects));
        Assert.True(BlockLegality.CanBlock(flyer, attacker, out _, game.Services.Effects));
    }

    private sealed class DoubleNextGain(Player a) : IReplacementEffect<LifeGainIntent>
    {
        public bool OneShot => true;
        public object? Tag => null;
        public bool Applies(LifeGainIntent intent, IReadOnlyList<object> history) => ReferenceEquals(intent.Target, a);
        public LifeGainIntent Replace(LifeGainIntent intent, IReadOnlyList<object> history) =>
            intent with { Amount = 2 * intent.Amount };
    }
}
