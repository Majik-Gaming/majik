using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class AnnouncedXHandCastInAGameTests
{
    private const string Name = "Electrodominance";

    // CR 601.2b, 608.2c, 608.2g. Damage precedes the offer and the bound includes X.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DamageThenTheFreeSorceryOnAnotherPlayersTurn(int seats)
    {
        await PlayWholeCard(Name, seats);
    }

    internal static async Task PlayWholeCard(string name, int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Bob);
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Hand);
        var tooLarge = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            game.Bob.LifeTotal.Should().Be(17);
            choices.Should().ContainSingle().Which.Should().BeSameAs(sorcery);
            return sorcery;
        });

        await Cast(game, game.Bob, 3, name);
        await game.ResolveAsync();

        sorcery.Zone.Should().Be(ZoneType.Graveyard);
        tooLarge.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(3);
    }

    // CR 120.8, 608.2b-c. Prevention changes the damage, and removing the sole target stops the whole spell.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyAnIllegalTargetSuppressesTheOffer(bool removeTarget)
    {
        using var game = NewGame(4);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Hand);
        var offered = false;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            offered = true;
            choices.Should().ContainSingle().Which.Should().BeSameAs(sorcery);
            return sorcery;
        });

        await Cast(game, target, 3);
        if (removeTarget)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Graveyard, game.Bob);
        }
        else
            game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(3));
        await game.ResolveAsync();

        offered.Should().Be(!removeTarget);
        sorcery.Zone.Should().Be(removeTarget ? ZoneType.Hand : ZoneType.Graveyard);
        target.Zone.Should().Be(removeTarget ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 107.3b, 118.6a, 202.3e. A costless spell and an X spell both qualify at zero.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ZeroIncludesCostlessSpellsAndASecondXSpell(bool castX)
    {
        using var game = NewGame(2);
        var vision = game.Place(game.Alice, "Ancestral Vision", ZoneType.Hand);
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().BeEquivalentTo(new ICard[] { vision, ballista });
            return castX ? ballista : vision;
        });
        if (!castX) game.Script(game.Alice).QueueTargets([game.Alice]);

        await Cast(game, game.Bob, 0);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(20);
        casts.Should().HaveCount(2);
        if (castX) casts.Last().Spell.ChosenX.Should().Be(0);
        else vision.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 118.9d. A mandatory additional cost is paid even when the mana cost is waived.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFreeCastStillRequiresTheSacrifice(bool canPay)
    {
        using var game = NewGame(2);
        var rites = game.Place(game.Alice, "Village Rites", ZoneType.Hand);
        var fodder = canPay ? game.Place(game.Alice, "Grizzly Bears") : null;
        var offered = false;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            offered = true;
            choices.Should().ContainSingle().Which.Should().BeSameAs(rites);
            return rites;
        });

        await Cast(game, game.Bob, 1);
        await game.ResolveAsync();

        offered.Should().Be(canPay);
        rites.Zone.Should().Be(canPay ? ZoneType.Graveyard : ZoneType.Hand);
        if (fodder is not null) fodder.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 709.3, 712.6, 716.3. A proposed face, half or inset supplies the mana value.
    [Theory]
    [InlineData("Wear // Tear", "Tear", 1)]
    [InlineData("Bonecrusher Giant", "Stomp", 2)]
    [InlineData("Stormshriek Feral // Flush Out", "Flush Out", 2)]
    [InlineData("Birgi, God of Storytelling", "Birgi, God of Storytelling", 3)]
    public async Task ACardCanBeCastAsTheFaceWithinX(string name, string face, int x)
    {
        using var game = NewGame(2);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var target = game.Place(game.Bob, "Glorious Anthem");
        var casts = game.Record<SpellCastEvent>();
        await Cast(game, game.Bob, x);
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().ContainSingle().Which.Should().BeSameAs(card);
            return card;
        });
        // A second way would make this answer choose it. Each card has only its in-range face available.
        game.Script(game.Alice).QueueMode(1);
        if (face == "Tear") game.Script(game.Alice).QueueTargets([target]);
        if (face == "Stomp") game.Script(game.Alice).QueueTargets([game.Bob]);

        await ResolveTop(game, game.Alice);

        casts.Should().HaveCount(2);
        casts.Last().Spell.Card.Name.Should().Be(face);
        await game.ResolveAsync();
    }

    // CR 707.10. The copy's controller inherits X and chooses from their own hand.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyUsesItsControllersHandAndTheAnnouncedX(bool counterOriginal)
    {
        using var game = NewGame(4);
        var aliceCard = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var bobCard = game.Place(game.Bob, "Divination", ZoneType.Hand);
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        await Cast(game, game.Carol, 3);
        var original = game.Services.Stack.Top!;
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueTargets([original]);
        game.Script(game.Bob).QueueTargets([game.Carol]);
        (await game.CastAsync(game.Bob, copier)).Should().BeTrue();
        await ResolveTop(game, game.Bob);
        if (counterOriginal)
        {
            var counter = game.Place(game.Carol, "Counterspell", ZoneType.Hand);
            game.AddMana(game.Carol, "UU");
            (await game.CastAsync(game.Carol, counter, original)).Should().BeTrue();
            await ResolveTop(game, game.Carol);
        }

        game.Script(game.Bob).QueueFromHand(choices =>
        {
            choices.Should().ContainSingle().Which.Should().BeSameAs(bobCard);
            game.Carol.LifeTotal.Should().Be(17);
            return bobCard;
        });
        var askedAlice = false;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            askedAlice = true;
            choices.Should().ContainSingle().Which.Should().BeSameAs(aliceCard);
            game.Carol.LifeTotal.Should().Be(14);
            return null;
        });

        await game.ResolveAsync();

        bobCard.Zone.Should().Be(ZoneType.Graveyard);
        aliceCard.Zone.Should().Be(ZoneType.Hand);
        askedAlice.Should().Be(!counterOriginal);
        game.Carol.LifeTotal.Should().Be(counterOriginal ? 17 : 14);
    }

    // CR 400.7. An object that left and returned to hand cannot be cast using the old answer.
    [Fact]
    public async Task ReturningTheOfferedCardToHandInvalidatesTheAnswer()
    {
        using var game = NewGame(2);
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().ContainSingle().Which.Should().BeSameAs(card);
            using var scope = game.Game.EnterScope();
            var old = card.Ref;
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard, game.Alice);
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, game.Alice);
            card.Ref.Should().NotBe(old);
            return card;
        });

        await Cast(game, game.Bob, 2);
        await game.ResolveAsync();

        casts.Should().ContainSingle();
        card.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FortyEligibleCardsAreOfferedOnceAmongSixty(bool accept)
    {
        using var game = NewGame(2);
        var eligible = Enumerable.Range(0, 40)
            .Select(_ => game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand)).ToArray();
        for (var i = 0; i < 20; i++) game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var offers = 0;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            offers++;
            choices.Should().BeEquivalentTo(eligible);
            return accept ? eligible[^1] : null;
        });

        await Cast(game, game.Bob, 2);
        await game.ResolveAsync();

        offers.Should().Be(1);
        eligible[^1].Zone.Should().Be(accept ? ZoneType.Battlefield : ZoneType.Hand);
    }

    // CR 118.9a. Even if the caster can pay evoke, the offered free cast uses no second alternative.
    [Fact]
    public async Task TheFreeCastDoesNotEvoke()
    {
        using var game = NewGame(2);
        var drifter = game.Place(game.Alice, "Mulldrifter", ZoneType.Hand);
        await Cast(game, game.Bob, 5);
        game.AddMana(game.Alice, "CCU");
        game.Script(game.Alice).QueueFromHand(drifter);
        game.Script(game.Alice).QueueMode(1);

        await game.ResolveAsync();

        drifter.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 608.2g, 603.3. The new spell goes on the stack while the original finishes.
    [Fact]
    public async Task AFreeCounterCanTargetTheSpellBelowElectrodominance()
    {
        using var game = NewGame(2);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var counter = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var below = game.Services.Stack.Top!;
        await Cast(game, game.Bob, 2);
        game.Script(game.Alice).QueueFromHand(counter);
        game.Script(game.Alice).QueueTargets([below]);

        await ResolveTop(game, game.Alice);

        game.Alice.Zones.Graveyard.GetCards().Should().Contain(card => card.Name == Name);
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        counter.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void StrictAdmissionRequiresTheCompletedRecord(int seats)
    {
        CardPlayability.RefusedIn([Name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }

    [Fact]
    public async Task TheCasterCanConcedeWhileTheOfferIsOpen()
    {
        var table = LiveTable.Create(new Seat(Hand: [Name, "Grizzly Bears"],
            Battlefield: [.. Enumerable.Repeat("Mountain", 4)]), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var electro = table.In(table.Alice, ZoneType.Hand, Name);
        table.PreferTargets.Add(table.Bob.Id);
        Task? concession = null;
        PromptDto? retired = null;
        table.Observe = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Alice.Id || !IsHandOffer(prompt)) return;
            table.Bob.LifeTotal.Should().Be(18);
            retired = prompt;
            concession = facade.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => ReferenceEquals(prompt, retired);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(electro, x: 2)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        table.Bob.LifeTotal.Should().Be(18);
        facade.LiveStack.IsEmpty.Should().BeTrue();
    }

    // The nested fork retains the announced X, yet resolving it changes only its own stack, hand and life totals.
    [Fact]
    public async Task EachForkKeepsItsOwnHandAndAnnouncedX()
    {
        using var game = NewGame(4);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await Cast(game, game.Bob, 2);
        var original = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            copy.State.IsComplete.Should().BeTrue();
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            copy.Game.Players[0].Zones.Battlefield.GetCards().Should().Contain(card => card.Name == "Grizzly Bears");
            copy.Game.Players[1].LifeTotal.Should().Be(18);
        }

        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount).Should().Be(original);

        static SandboxGame Fork(Majik.Core.Game.Game game) =>
            SandboxGame.From(game.Players, new GameRandom(1), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueFromHand(choices => choices.Single());
                return script;
            }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task TheBotCastsAndFinishesTheOffer()
    {
        using var game = NewGame(4);
        var spell = game.Place(game.Alice, Name, ZoneType.Hand);
        var free = game.Place(game.Alice, "Divination", ZoneType.Hand);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 12));
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RRCCC");

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice), CancellationToken.None);
        var cast = action.Should().BeOfType<PriorityAction.CastSpell>().Subject;
        cast.Card.Should().BeSameAs(spell);
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        free.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20, "the bot aims the damage at another player");
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    private static bool IsHandOffer(PromptDto prompt) =>
        prompt.Label?.Contains("hand", StringComparison.OrdinalIgnoreCase) == true
        && prompt.ExpectedKinds.Contains(nameof(ChoiceCommand));


    private static Task ResolveTop(TestGame game, Player player) =>
        game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(player));


    private static TestGame NewGame(int seats) =>
        NodePilot.Table.New(deck: [.. Enumerable.Repeat("Mountain", 10)], atLeast: seats);

    private static async Task Cast(TestGame game, object target, int x, string name = Name)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "RR" + new string('C', x));
        game.Script(game.Alice).QueueX(x);
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
    }
}
