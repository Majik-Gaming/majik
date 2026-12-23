using Majik.Core.Api.Tests.WholeCards;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "You draw two cards and lose 2 life." and "Target player loses 4 life and you gain 4 life." as a paragraph of an instant
/// or sorcery: every card that prints such a line is cast in a real game, and what happens is worked out here from the
/// printed words, not from the reader. The instructions are done in the order printed (CR 608.2c).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed partial class OrderedStepsSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new OrderedStepsSpellInAGameTests().EveryCard_DoesItsInstructionsInThePrintedOrder(name));

    private const string FamilyName = "ordered-steps-spell";
    private const string Mana = "BBBBBBBBBBWU";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo(
        ["Absorb Vis", "Ambition's Cost", "Ancient Craving", "Night's Whisper", "Soul Feast", "Sovereign's Bite",
            "Succumb to Temptation", "Tendrils of Agony", "Voyage Home"]);

    [GeneratedRegex(@"^(?<you>you )?(?:draw (?<d>a|two|three) cards?|(?<v>gain|lose) (?<n>\d) life)$|^(?<t>target|each) (?:player|opponent) loses (?<l>\d) life$")]
    private static partial Regex Clause();

    // What the printed words say happens to whom, in order: a drawn card, or a change of a life total.
    private static List<string> Expected(string printed, TestGame game)
    {
        var (caster, target) = (game.Alice, game.Bob);
        var text = printed.TrimEnd('.').ToLowerInvariant();
        var events = new List<string>();
        foreach (var words in text.Split([" and ", ". "], StringSplitOptions.None))
        {
            var clause = Clause().Match(words);
            clause.Success.Should().BeTrue("\"{0}\" is a clause these games play", words);
            if (clause.Groups["d"].Success)
                events.AddRange(Enumerable.Repeat($"draw {caster.Name}",
                    clause.Groups["d"].Value switch { "a" => 1, "two" => 2, _ => 3 }));
            else if (clause.Groups["t"].Success)
                events.AddRange((clause.Groups["t"].Value == "each" ? game.Players.Skip(1) : [target])
                    .Select(player => $"life {player.Name} -{clause.Groups["l"].Value}"));
            else
                events.Add($"life {caster.Name} {(clause.Groups["v"].Value == "gain" ? "+" : "-")}{clause.Groups["n"].Value}");
        }

        return events;
    }

    private static bool Targets(string name) => Family.LinesOf(name)[0].Text.StartsWith("Target", StringComparison.Ordinal);

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_DoesItsInstructionsInThePrintedOrder(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = NewGame(seats);
            var events = Watch(game);
            var damage = game.Record<DamageDealtEvent>();
            var card = await Cast(game, name, Targets(name) ? game.Bob : null);
            await game.ResolveAsync();

            events.Should().Equal(Expected(Family.LinesOf(name).Should().ContainSingle().Subject.Text, game));
            damage.Should().BeEmpty("a life loss is not damage (CR 120.3)");
            card.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    // Every such line of the pool, those of cards that are not playable yet for another line included.
    [Fact]
    public async Task EveryPoolLineOfTheFamily_DoesItsInstructionsInThePrintedOrder()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(card => card.Lines.Where(line => Family.Read(card.Card, line) is not null).Select(line => line.RecordText))
            .Distinct(StringComparer.Ordinal).ToList();
        lines.Should().Contain(line => line.Contains("Each opponent loses")).And.Contain(line => line.StartsWith("Target opponent"))
            .And.Contain(line => line.StartsWith("You gain"));
        foreach (var line in lines)
            foreach (var seats in new[] { 2, 4 })
            {
                using var game = NewGame(seats);
                var card = OrderedStepsSpellTimingTests.Built(game, char.ToLowerInvariant(line[0]) + line[1..^1]);
                if (line.Contains("arget ")) game.Script(game.Alice).QueueTargets([game.Bob]);
                (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
                var events = Watch(game);
                await game.ResolveAsync();

                events.Should().Equal(Expected(line, game), line);
            }
    }

    // CR 121.4, 704.3, 704.5a, 704.5b: state-based actions wait for the whole spell, so the player loses once, after it.
    [Theory]
    [InlineData("Night's Whisper")]
    [InlineData("Ambition's Cost")]
    [InlineData("Ancient Craving")]
    [InlineData("Succumb to Temptation")]
    public async Task AnEmptyLibraryAndTheLifeLoss_LoseTheGameOnce_AfterTheWholeSpell(string name)
    {
        using var game = new TestGame(new TestSeat(Deck: []), new TestSeat(Deck: ["Plains"]));
        game.Alice.LoseLife(18);
        var events = Watch(game);
        var lost = game.Record<PlayerLostEvent>();
        await Cast(game, name, null);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().BeLessThanOrEqualTo(0);
        events.Should().ContainSingle().Which.Should().StartWith("life Alice -", "the loss happens though nothing is drawn");
        lost.Should().ContainSingle();
    }

    // CR 603.3, 704.3: a trigger on the draws waits, and the player loses to the life loss before it goes on the stack.
    [Fact]
    public async Task ATriggerOnTheDraws_DoesNotComeBetweenTheSteps()
    {
        using var game = NewGame();
        game.Place(game.Bob, "Underworld Dreams");
        game.Alice.LoseLife(18);
        var events = Watch(game);
        await Cast(game, "Night's Whisper", null);
        await game.ResolveAsync();

        events.Should().Equal("draw Alice", "draw Alice", "life Alice -2");
        game.Alice.HasLost.Should().BeTrue();
    }

    // CR 704.3: the life is gained before the player who lost the last of theirs leaves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADrainThatKills_StillGainsTheLife(int seats)
    {
        using var game = NewGame(seats);
        game.Bob.LoseLife(19);
        var events = Watch(game);
        await Cast(game, "Soul Feast", game.Bob);
        await game.ResolveAsync();

        events.Should().Equal("life Bob -4", "life Alice +4");
        game.Alice.LifeTotal.Should().Be(24);
        game.Bob.HasLost.Should().BeTrue();
    }

    // CR 119.7, 119.8, 101.2, 614.1a, 121.2: an instruction that is prevented or replaced leaves the others as printed
    // (CR 608.2c), and a replacement of one kind of event applies to that step only.
    [Theory]
    [InlineData("no gain", "Soul Feast", "life Bob -4")]
    [InlineData("no loss", "Soul Feast", "life Alice +4")]
    [InlineData("no loss", "Night's Whisper", "draw Alice|draw Alice")]
    [InlineData("no draw", "Night's Whisper", "life Alice -2")]
    [InlineData("one draw a turn", "Night's Whisper", "draw Alice|life Alice -2")]
    [InlineData("double gain", "Soul Feast", "life Bob -4|life Alice +8")]
    [InlineData("double loss", "Soul Feast", "life Bob -8|life Alice +4")]
    [InlineData("double loss", "Night's Whisper", "draw Alice|draw Alice|life Alice -4")]
    public async Task AReplacementOrAProhibition_AppliesToItsOwnStepOnce(string change, string name, string expected)
    {
        using var game = NewGame();
        await Change(game, change);
        var events = Watch(game);
        await Cast(game, name, Targets(name) ? game.Bob : null);
        await game.ResolveAsync();

        events.Should().Equal(expected.Split('|'));
    }

    // Cards where the engine runs one. It runs no card that changes a life loss or stops every draw, so those are registered.
    private static async Task Change(TestGame game, string change)
    {
        var replacements = game.Services.Replacements;
        switch (change)
        {
            case "no gain":
                var skullcrack = game.Place(game.Alice, "Skullcrack", ZoneType.Hand);
                game.AddMana(game.Alice, "1R");
                (await game.CastAsync(game.Alice, skullcrack, game.Bob)).Should().BeTrue();
                await game.ResolveAsync();
                break;
            case "double gain":
                game.Place(game.Alice, "Boon Reflection");
                break;
            case "one draw a turn":
                game.Place(game.Bob, "Spirit of the Labyrinth");
                break;
            case "no draw":
                replacements.Register(new LambdaReplacement<DrawCardIntent>((_, _) => true, (_, _) => null));
                break;
            default:
                replacements.Register(new LambdaReplacement<LifeLossIntent>((_, _) => true,
                    (loss, _) => change == "no loss" ? null : loss with { Amount = loss.Amount * 2 }));
                break;
        }
    }

    // CR 608.2b: a spell whose every target is illegal does nothing, the life gain included.
    [Theory]
    [InlineData("Soul Feast")]
    [InlineData("Sovereign's Bite")]
    [InlineData("Absorb Vis")]
    public async Task WithItsOnlyTargetIllegal_NothingHappens(string name)
    {
        using var game = NewGame(3);
        var events = Watch(game);
        var card = await Cast(game, name, game.Bob);
        game.Place(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        events.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 800.4a, 608.2b: the target left the game.
    [Fact]
    public async Task WithItsTargetGoneFromTheGame_NothingHappens()
    {
        using var game = NewGame(3);
        await Cast(game, "Soul Feast", game.Bob);
        game.Bob.LoseLife(20);
        game.CheckStateBasedActions();
        var events = Watch(game);
        await game.ResolveAsync();

        events.Should().BeEmpty();
    }

    // CR 707.10, 109.5: a copy's "you" is the copy's controller.
    [Fact]
    public async Task ACopy_DrawsAndLosesForItsOwnController()
    {
        using var game = NewGame();
        await Cast(game, "Night's Whisper", null);
        var events = Watch(game);
        await Copy(game, game.Bob);
        await game.ResolveAsync();

        events.Should().Equal("draw Bob", "draw Bob", "life Bob -2", "draw Alice", "draw Alice", "life Alice -2");
    }

    [Fact]
    public async Task ACopyWithANewTarget_DrainsThatPlayerForTheCopysController()
    {
        using var game = NewGame(3);
        await Cast(game, "Soul Feast", game.Bob);
        var events = Watch(game);
        await Copy(game, game.Carol, game.Alice);
        await game.ResolveAsync();

        events.Should().Equal("life Alice -4", "life Carol +4", "life Bob -4", "life Alice +4");
    }

    private static async Task Copy(TestGame game, Player by, Player? newTarget = null)
    {
        var original = game.Services.Stack.Top!;
        var copier = game.Place(by, "Reverberate", ZoneType.Hand);
        game.AddMana(by, "RR");
        (await game.CastAsync(by, copier, original)).Should().BeTrue();
        if (newTarget is not null)
        {
            game.Script(by).QueueYesNo(true);
            game.Script(by).QueueTargets([newTarget]);
        }
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 10)]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static List<string> Watch(TestGame game)
    {
        var events = new List<string>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => events.Add($"draw {e.Player.Name}"));
        game.Services.EventBus.Subscribe<LifeChangedEvent>(e => events.Add($"life {e.Player.Name} {e.NewLife - e.PreviousLife:+0;-0}"));
        return events;
    }

    private static async Task<Card> Cast(TestGame game, string name, Player? target)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        if (target is not null) game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        return card;
    }
}
