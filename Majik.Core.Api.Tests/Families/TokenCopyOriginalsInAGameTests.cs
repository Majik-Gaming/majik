using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a token copy spell makes of an original that is not just its printed card (CR 707.2, 707.8, 707.9, 708.2):
/// face down, double-faced, animated, crewed, controlled for a turn, itself a copy, a commander, a Saga.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("the unusual originals of a token copy, judged by the rules and not by each card's line game")]
public sealed class TokenCopyOriginalsInAGameTests
{
    private const string Plain = "Cackling Counterpart";
    private const string Flying = "Irenicus's Vile Duplication";
    private const string NotLegendary = "Multiversal Recruitment";

    private static TestGame Game(int seats = 2)
    {
        TestSeat? Seat(int number) => seats >= number ? new TestSeat() : null;
        return new(new TestSeat(Deck: ScenarioKit.Library), Seat(2), Seat(3), dave: Seat(4));
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }

    private static Permanent[] Tokens(TestGame game) => [.. game.Players
        .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(c => c.IsToken)];

    private static async Task<Permanent> Copy(TestGame game, string spell, Permanent original)
    {
        var before = Tokens(game);
        await ScenarioKit.Cast(game, game.Alice, spell, spell == Plain ? "1UU" : "3U", original);
        await game.ResolveAsync();
        var token = Tokens(game).Except(before).Should().ContainSingle().Which;
        token.Controller.Should().BeSameAs(game.Alice);
        token.Owner.Should().BeSameAs(game.Alice, "the player who creates a token owns it (CR 111.2)");
        return token;
    }

    private static (int, int) Size(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    private static ResolutionContext Context(TestGame game) => ResolutionContext.For(game.Alice, null, null, null);

    // CR 707.2, 708.2a: the copy is a face-up 2/2 with no name, cost, colour or ability, and nothing to turn up.
    [Theory]
    [InlineData(Plain, 2)]
    [InlineData(Flying, 2)]
    [InlineData(Flying, 4)]
    public async Task AFaceDownCreature_IsCopiedAsANamelessTwoTwo(string spell, int seats)
    {
        using var game = Game(seats);
        game.Place(game.Alice, "Shivan Dragon", ZoneType.Library);
        Permanent hidden;
        using (game.Game.EnterScope())
            while (!(hidden = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!).IsFaceDown) { }

        var token = await Copy(game, spell, hidden);

        token.IsFaceDown.Should().BeFalse();
        token.GetEffectiveName().Should().BeEmpty();
        Size(token).Should().Be((2, 2));
        token.GetEffectiveManaValue().Should().Be(0);
        token.GetEffectiveSubtypes().Should().BeEmpty();
        CardColors.GetColors(token).Should().BeEmpty();
        token.HasEffectiveKeyword("Flying").Should().Be(spell == Flying);
        token.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        hidden.IsFaceDown.Should().BeTrue();
    }

    // CR 707.8a: the token has both faces, the same one up, and turns over; the exceptions hold on each (CR 707.9b).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADoubleFacedCreature_IsCopiedWithBothFaces_AndTheTokenTurnsOver(bool backUp)
    {
        using var game = Game();
        var delver = Put(game, game.Alice, "Delver of Secrets");
        if (backUp)
            using (game.Game.EnterScope()) Transforming.Transform(Context(game), delver).Should().BeTrue();

        var token = await Copy(game, Flying, delver);

        void Is(bool back)
        {
            token.GetEffectiveName().Should().Be(back ? "Insectile Aberration" : "Delver of Secrets");
            Size(token).Should().Be(back ? (3, 2) : (1, 1));
            token.HasEffectiveKeyword("Flying").Should().BeTrue();
        }
        Is(backUp);
        using (game.Game.EnterScope()) Transforming.Transform(Context(game), token).Should().BeTrue();
        Is(!backUp);
        delver.MdfcState!.IsBackFace.Should().Be(backUp, "the original did not turn");
    }

    [Theory]
    [InlineData("Birgi, God of Storytelling // Harnfel, Horn of Bounty", "Birgi, God of Storytelling")]
    [InlineData("Hanweir Garrison", "Hanweir Garrison")]
    public async Task AModalOrMeldCard_IsCopiedByTheFaceThatIsUp(string card, string name)
    {
        using var game = Game();
        var original = (Permanent)Majik.Core.Definitions.DefinitionBuild.Build(
            EmbeddedCardRepository.Shared.GetByName(card)!.Print, game.Alice);
        game.Place(game.Alice, original);

        var token = await Copy(game, NotLegendary, original);

        token.GetEffectiveName().Should().Be(name);
        token.GetEffectiveSupertypes().Should().NotContain(CardSupertype.Legendary);
        Size(token).Should().Be(Size(original));
        original.Zone.Should().Be(ZoneType.Battlefield, "one of the two is not legendary (CR 704.5j)");
    }

    // CR 707.2: "becomes a creature" is no copiable value. The token is the land, which can animate itself.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAnimatedLand_IsCopiedAsALand_AndTheTokenAnimatesItself(int seats)
    {
        using var game = Game(seats);
        var vault = Put(game, game.Alice, "Mutavault");
        async Task Animate(Permanent land)
        {
            game.AddMana(game.Alice, "1");
            (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            await game.ResolveAsync();
        }
        await Animate(vault);

        var token = await Copy(game, Flying, vault);

        token.IsEffectivelyCreature().Should().BeFalse();
        token.HasType(CardType.Land).Should().BeTrue();
        token.HasEffectiveKeyword("Flying").Should().BeTrue("the exception is a copiable value (CR 707.9a)");
        token.Abilities.OfType<ManaAbility>().Should().ContainSingle();
        await Animate(token);
        token.IsEffectivelyCreature().Should().BeTrue();
        Size(token).Should().Be((2, 2));
        token.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACrewedVehicle_IsCopiedAsAnUncrewedOne_AndTheTokenIsCrewedOnItsOwn(int seats)
    {
        using var game = Game(seats);
        var copter = Put(game, game.Alice, "Smuggler's Copter");
        Put(game, game.Alice, "Grizzly Bears");
        async Task Crew(Permanent vehicle)
        {
            (await game.ActivateAsync(game.Alice, vehicle.Abilities.OfType<ActivatedAbility>()
                .Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true))).Should().BeTrue();
            await game.ResolveAsync();
        }
        await Crew(copter);
        copter.IsEffectivelyCreature().Should().BeTrue();

        var token = await Copy(game, Plain, copter);

        token.IsEffectivelyCreature().Should().BeFalse();
        token.HasSubtype(CardSubtype.Vehicle).Should().BeTrue();
        Put(game, game.Alice, "Hill Giant");
        await Crew(token);
        token.IsEffectivelyCreature().Should().BeTrue();
        Size(token).Should().Be((3, 3));
    }

    // CR 707.2: a pump, lost abilities and a changed controller are effects on the original alone.
    [Fact]
    public async Task EffectsOnTheOriginal_AreNotCopied()
    {
        using var game = Game();
        var angel = Put(game, game.Bob, "Serra Angel");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(angel, game.Alice));
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(angel));
        }
        await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", angel);
        await game.ResolveAsync();
        Size(angel).Should().Be((7, 7));
        angel.HasEffectiveKeyword("Flying").Should().BeFalse();

        var token = await Copy(game, Plain, angel);

        Size(token).Should().Be((4, 4));
        token.HasEffectiveKeyword("Flying").Should().BeTrue();
        token.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        await game.RunTurnAsync(game.Alice, turn: 1);
        angel.Controller.Should().BeSameAs(game.Bob);
        token.Controller.Should().BeSameAs(game.Alice, "the token is hers for good");
    }

    // CR 608.2b: "you control" is asked again as the spell resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOriginalAnotherPlayerTookInResponse_MakesNoToken(int seats)
    {
        using var game = Game(seats);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, Flying, "3U", bears);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(bears, game.Bob));

        await game.ResolveAsync();

        Tokens(game).Should().BeEmpty();
    }

    // CR 107.3m, 707.2: X was announced for the original, not for the token.
    [Fact]
    public async Task ACreatureCastForX_IsCopiedWithXZero()
    {
        using var game = Game();
        var ballista = (Permanent)game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Alice, ballista, 3, "6");
        await game.ResolveAsync();
        Size(ballista).Should().Be((3, 3));
        var entered = game.Record<CardMovedEvent>();

        await ScenarioKit.Cast(game, game.Alice, Plain, "1UU", ballista);
        await game.ResolveAsync();

        entered.Should().Contain(m => m.ToZone == ZoneType.Battlefield && m.Card is Permanent && ((Permanent)m.Card).IsToken);
        Tokens(game).Should().BeEmpty("a 0/0 with no counter dies (CR 704.5f)");
    }

    // CR 707.2: a token was not kicked, so it has neither the counters nor the trample.
    [Fact]
    public async Task AKickedCreature_IsCopiedUnkicked()
    {
        using var game = Game();
        var titan = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Hand);
        game.AddMana(game.Alice, titan.ManaCost + titan.PrintedKickerCost!.ToBraceString());
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(titan, [], AdditionalCosts: [PrintedCastCosts.Kicker(titan)!])))
            .Should().BeTrue();
        await game.ResolveAsync();
        Size((Permanent)titan).Should().Be((5, 5));

        var token = await Copy(game, Plain, (Permanent)titan);

        Size(token).Should().Be((2, 2));
        token.HasEffectiveKeyword("Trample").Should().BeFalse();
    }

    // CR 707.2, 707.9b: what the original became as it entered is copied, its own exceptions included.
    [Fact]
    public async Task ACreatureThatEnteredAsACopy_IsCopiedAsThatCopy()
    {
        using var game = Game();
        var maw = Put(game, game.Alice, "Colossal Dreadmaw");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromBattlefield(maw);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Deceptive Frostkite");
        copy.GetEffectiveName().Should().Be("Colossal Dreadmaw");

        var token = await Copy(game, NotLegendary, copy);

        token.GetEffectiveName().Should().Be("Colossal Dreadmaw");
        Size(token).Should().Be((6, 6));
        token.HasEffectiveKeyword("Flying").Should().BeTrue();
        token.HasEffectiveKeyword("Trample").Should().BeTrue();
        token.GetEffectiveSubtypes().Should().Contain(CardSubtype.Dragon);
    }

    // CR 707.2: a token that is no card is copied by what made it, and a 1/1 copy stays 1/1.
    [Fact]
    public async Task ATokenThatIsNoCard_AndAOneOneCopy_AreCopiedAsTheyAre()
    {
        using var game = Game();
        Permanent soldier, small;
        using (game.Game.EnterScope())
        {
            soldier = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec("Soldier", 1, 1, [CardSubtype.Soldier],
                ["Vigilance"], [ValueObjects.ManaColor.White]), game.Alice, game.Services.Zones);
            small = TokenFactory.CreateCopies(Put(game, game.Alice, "Serra Angel"), game.Alice,
                except: new CopyExceptions(PowerToughness: (1, 1))).Single();
        }

        var first = await Copy(game, Flying, soldier);
        var second = await Copy(game, Plain, small);

        first.GetEffectiveName().Should().Be("Soldier");
        Size(first).Should().Be((1, 1));
        CardColors.GetColors(first).Should().Equal(ValueObjects.ManaColor.White);
        (first.HasEffectiveKeyword("Vigilance"), first.HasEffectiveKeyword("Flying")).Should().Be((true, true));
        second.GetEffectiveName().Should().Be("Serra Angel");
        Size(second).Should().Be((1, 1));
    }

    // CR 707.6, 614.12a: the token's controller makes the choice anew as it enters.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AsTheTokenEnters_ItsControllerChoosesAnew(int seats)
    {
        var alice = new Seat(Hand: [NotLegendary], Battlefield: ["Plague Engineer", .. Enumerable.Repeat("Island", 4)]);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Plague Engineer").InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, NotLegendary))));

        table.Problems.Should().BeEmpty();
        table.ChoiceSkips.Should().BeEmpty();
        table.Prompts.Where(p => (p.Label ?? "").Contains("choose a creature type", StringComparison.Ordinal))
            .Should().ContainSingle().Which.PlayerId.Should().Be(table.Alice.Id);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken);
    }

    // CR 702.155a, 707.2, 714.3a: Bello makes the Saga a creature, so the spell may name it. The token is the Saga: its
    // chapter is asked for, it has those lore counters, and it has flying.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAnimatedSaga_IsCopiedAsASaga_WhichAsksForItsChapter(int seats)
    {
        const string war = "The Elder Dragon War";
        var alice = new Seat(Hand: [Flying],
            Battlefield: ["Bello, Bard of the Brambles", war, .. Enumerable.Repeat("Island", 4)]);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, war).InstanceId);
        table.ModeAnswer = 1;
        (int Lore, bool Flying, bool Creature, (int, int) Size)? seen = null;

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Flying)),
            () =>
            {
                var token = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
                seen = (token.SagaState!.LoreCounters, token.HasEffectiveKeyword("Flying"), token.IsEffectivelyCreature(), Size(token));
                return null;
            }));

        table.Problems.Should().BeEmpty();
        table.ChoiceSkips.Should().BeEmpty();
        table.Prompts.Where(p => p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true)
            .Should().ContainSingle().Which.PlayerId.Should().Be(table.Alice.Id);
        seen.Should().Be((2, true, true, (4, 4)));
    }

    // CR 903.3, 704.5j: a token copy of a commander is no commander, and beside it unless both are legendary.
    [Theory]
    [InlineData(NotLegendary, 2, 2)]
    [InlineData(NotLegendary, 4, 2)]
    [InlineData(Flying, 4, 2)]
    [InlineData(Plain, 4, 1)]
    public async Task ACommander_IsCopiedAsNoCommander(string spell, int seats, int stay)
    {
        const string name = "Isamaru, Hound of Konda";
        TestSeat? Seat(int number) => seats >= number ? new TestSeat(Commanders: [name]) : null;
        using var game = new TestGame(new TestSeat(Commanders: [name]), Seat(2), Seat(3), dave: Seat(4), format: GameFormat.Commander);
        var commander = (Permanent)game.CommandersOf(game.Alice)[0];
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Alice);
        var entered = game.Record<CardMovedEvent>();

        await ScenarioKit.Cast(game, game.Alice, spell, spell == Plain ? "1UU" : "3U", commander);
        await game.ResolveAsync();

        var token = entered.Where(m => m.ToZone == ZoneType.Battlefield).Select(m => m.Card).OfType<Permanent>()
            .Should().ContainSingle().Which;
        game.Game.Commanders.IsCommander(token).Should().BeFalse();
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == name).Should().Be(stay);
    }
}
