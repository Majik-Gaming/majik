using System.Linq;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #350947752 slice 4 — "Whenever you cast or copy an instant or sorcery spell" (CR 601.2i, 603.2, 707.10, 707.12): the new
/// cards played whole at two and four seats with a real copying spell, and what is and is not a cast or a copy of yours.
/// </summary>
[OwnCardRows("each new card under a real copying spell, Twincast: its own cast and the copy both trigger it")]
public sealed class CastOrCopyTriggerRulesTests
{
    private const string Source = "Fixture Listener";

    private static TestGame New(int seats = 4) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Card Held(TestGame game, Player owner, CardDefinitionBuilder definition) =>
        (Card)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner), ZoneType.Hand);

    private static Card Trick(TestGame game, Player owner) =>
        Held(game, owner, CardDefinition.Instant("Fixture Trick", "{R}").WithKeyword("Flash")
            .WithSpell(new SpellDef(default, new EffectDef.GainLife(new QuantityDef.Fixed(0)))));

    private static Permanent Listener(TestGame game, Player owner, string head = "Whenever you cast or copy an instant or sorcery spell")
    {
        var card = CardDefinition.Creature(Source, "", 2, 8)
            .WithAbility(TriggerProductGame.Frame(head, "you gain 1 life"));
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
    }

    private static async Task<Card> Cast(TestGame game, Player player, Card card, params object[] targets)
    {
        game.AddMana(player, card.ManaCost);
        (await game.CastAsync(player, card, targets)).Should().BeTrue(card.Name + " is cast (CR 601.2)");
        return card;
    }

    private static Majik.Core.Spells.Spell SpellOf(TestGame game, Card card) =>
        game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(spell => spell.Card == card && !spell.IsCopy);

    private static void Copy(TestGame game, Card card, Player controller)
    {
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, SpellOf(game, card), controller);
    }

    // CR 707.10: your instant (cast), your Twincast (cast) and Twincast's copy of the instant: three triggers.
    private static async Task CastThenTwincast(TestGame game)
    {
        var trick = await Cast(game, game.Alice, Trick(game, game.Alice));
        var twincast = (Card)game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(false);
        await Cast(game, game.Alice, twincast, SpellOf(game, trick));
        await game.ResolveAsync();
    }

    public static TheoryData<string, int> WholeCards()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in new[]
                 {
                     "Archmage Emeritus", "Storm-Kiln Artist", "Clever Lumimancer", "Eager First-Year", "Lorehold Pledgemage",
                     "Quandrix Pledgemage", "Witherbloom Apprentice", "Witherbloom Pledgemage",
                 })
        foreach (var seats in new[] { 2, 4 })
            data.Add(card, seats);
        return data;
    }

    [Theory]
    [MemberData(nameof(WholeCards))]
    public async Task EachNewCard_DoesEveryLineOfItsOwn(string name, int seats)
    {
        using var game = New(seats);
        var source = (Creature)game.Place(game.Alice, name);
        foreach (var _ in Enumerable.Range(0, 4)) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        var printed = game.Services.Effects.Compute(source);
        var (power, toughness, hand) = (printed.Power, printed.Toughness, game.Alice.Zones.Hand.GetCards().Count());

        await CastThenTwincast(game);

        var now = game.Services.Effects.Compute(source);
        var treasures = game.Alice.Zones.Battlefield.GetCards().Count(card => card.HasSubtype(CardSubtype.Treasure));
        switch (name)
        {
            case "Archmage Emeritus":
                game.Alice.Zones.Hand.GetCards().Count().Should().Be(hand + 3);
                break;
            case "Storm-Kiln Artist":
                treasures.Should().Be(3);
                now.Power.Should().Be(power + 3, "+1/+0 for each artifact you control");
                now.Toughness.Should().Be(toughness);
                break;
            case "Clever Lumimancer":
                (now.Power, now.Toughness).Should().Be((power + 6, toughness + 6));
                break;
            case "Eager First-Year":
                (now.Power, now.Toughness).Should().Be((power + 3, toughness));
                break;
            case "Lorehold Pledgemage":
                (now.Power, now.Toughness).Should().Be((power + 3, toughness));
                now.Keywords.Should().Contain("First strike");
                break;
            case "Quandrix Pledgemage":
                (now.Power, now.Toughness).Should().Be((power + 3, toughness + 3));
                break;
            case "Witherbloom Apprentice":
                game.Alice.LifeTotal.Should().Be(23);
                game.Players.Skip(1).Should().OnlyContain(seat => seat.LifeTotal == 17);
                break;
            case "Witherbloom Pledgemage":
                game.Alice.LifeTotal.Should().Be(23);
                break;
        }
    }

    // CR 707.10: copying a spell you do not control makes a copy of yours; its caster's source sees the cast alone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAnOpponentsSpell_IsYours(int seats)
    {
        using var game = New(seats);
        Listener(game, game.Alice);
        Listener(game, game.Bob);
        game.SetTurn(game.Alice);
        var theirs = await Cast(game, game.Bob, Trick(game, game.Bob));
        var twincast = (Card)game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(false);
        await Cast(game, game.Alice, twincast, SpellOf(game, theirs));
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22, "her Twincast and her copy");
        game.Bob.LifeTotal.Should().Be(21, "his cast; the copy is not his");
    }

    // CR 601.2i, 707.10: only the spell is cast; several copies at once trigger once each and add nothing to the turn's count.
    [Fact]
    public async Task SeveralCopies_TriggerOnceEach_AndAreNotCast()
    {
        using var game = New();
        Listener(game, game.Alice);
        Listener(game, game.Carol, "Whenever you cast an instant or sorcery spell");
        game.SetTurn(game.Alice);
        var trick = await Cast(game, game.Alice, Trick(game, game.Alice));
        Copy(game, trick, game.Alice);
        Copy(game, trick, game.Alice);
        Copy(game, trick, game.Carol);

        game.Alice.SpellsCastThisTurn.Should().Be(1);
        game.Carol.SpellsCastThisTurn.Should().Be(0);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(23);
        game.Carol.LifeTotal.Should().Be(20, "a copy under her control is not cast");
    }

    // CR 702.40a, 707.10: storm puts its copies on the stack without casting them.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Storm_TriggersForTheCastAndForEachCopy(int seats)
    {
        using var game = New(seats);
        Listener(game, game.Alice);
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, Trick(game, game.Alice));
        await Cast(game, game.Alice, Trick(game, game.Alice));
        await game.ResolveAsync();
        var grapeshot = (Card)game.Place(game.Alice, "Grapeshot", ZoneType.Hand);
        await Cast(game, game.Alice, grapeshot, game.Bob);
        // CR 707.10c: each storm copy may have new targets.
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        game.Alice.SpellsCastThisTurn.Should().Be(3);
        game.Alice.LifeTotal.Should().Be(20 + 2 + 3, "two earlier casts, Grapeshot and its two copies");
        game.Bob.LifeTotal.Should().Be(17);
    }

    // CR 603.3a: a waiting ability stays its controller's; the new controller has the next one, a copy's too.
    [Fact]
    public async Task AStolenSource_SeesItsNewControllersCopies()
    {
        using var game = New();
        var source = Listener(game, game.Alice);
        game.SetTurn(game.Alice);
        var trick = await Cast(game, game.Alice, Trick(game, game.Alice));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Copy(game, trick, game.Alice);
        Copy(game, trick, game.Bob);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21, "the ability of her cast; her copy is not seen");
        game.Bob.LifeTotal.Should().Be(21);
    }

    // CR 113.7a: a source that left still resolves what it triggered for a copy.
    [Fact]
    public async Task ASourceThatLeft_StillResolves()
    {
        using var game = New();
        var source = Listener(game, game.Alice);
        game.SetTurn(game.Alice);
        var trick = await Cast(game, game.Alice, Trick(game, game.Alice));
        Copy(game, trick, game.Alice);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
    }

    // CR 603.3b, 707.2: two sources of one player trigger once each for the cast and once each for the copy.
    [Fact]
    public async Task TwoSources_TriggerOnceEach()
    {
        using var game = New();
        Listener(game, game.Alice);
        Listener(game, game.Alice);
        game.SetTurn(game.Alice);
        var trick = await Cast(game, game.Alice, Trick(game, game.Alice));
        Copy(game, trick, game.Alice);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(24);
    }

    // A creature spell is neither an instant nor a sorcery, copied or cast.
    [Fact]
    public async Task ACopyOfACreatureSpell_DoesNotTrigger()
    {
        using var game = New();
        Listener(game, game.Alice);
        game.SetTurn(game.Alice);
        var bear = await Cast(game, game.Alice, Held(game, game.Alice, CardDefinition.Creature("Fixture Bear", "{G}", 2, 2)));
        Copy(game, bear, game.Alice);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
    }

    // The search's copy of the game carries the ability a copy triggered, waiting or stacked (CR 603.2, 603.3a).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGame_CarriesTheAbility(bool stacked)
    {
        using var game = New();
        Listener(game, game.Alice);
        game.SetTurn(game.Alice);
        var trick = await Cast(game, game.Alice, Trick(game, game.Alice));
        Copy(game, trick, game.Alice);
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, liveStack: game.Services.Stack,
            liveTurnState: game.Services.TurnState, cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        fork.State.Players[0].LifeTotal.Should().Be(22);
        game.Alice.LifeTotal.Should().Be(20);
    }
}
