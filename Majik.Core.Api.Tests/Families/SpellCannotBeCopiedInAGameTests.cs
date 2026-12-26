using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed class SpellCannotBeCopiedInAGameTests
{
    private const string FamilyName = SpellCannotBeCopiedFamily.FamilyName;
    private const string FixtureName = "Copy Prohibition Fixture";
    private const string Line = "This spell can't be copied.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    // Until the other instructions are ready, these games prove the static line on a fixture.
    public static IPlaysLine LineGame => CardLineGame.OfCard(
        _ => throw new InvalidOperationException("The copy prohibition has no whole-card game yet."), canPlay: _ => false);

    [Theory]
    [InlineData("Choreographed Sparks", 2)]
    [InlineData("Choreographed Sparks", 4)]
    [InlineData("Display of Power", 2)]
    [InlineData("Display of Power", 4)]
    [InlineData("See Double", 2)]
    [InlineData("See Double", 4)]
    public Task ASpellWithTheLineCannotBeCopied(string name, int seats)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = FamilyRegistry.LineFamily(FamilyName);
        var reading = family.Read(printed, PrintedLines.Of(printed).Single(line => line.Text == Line));
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(Line);
        CardImplementation.RefusalOf(name).Should().NotBeNull("the other printed lines require their own proof");
        return Play(printed.ManaCost!, seats, family.TryRender(reading!));
    }

    [Fact]
    public Task TheSameGameWithoutTheLineMakesACopy() =>
        Play("{1}{R}{R}", 4, prohibition: null);

    [Theory]
    [InlineData("This spell can't be copied if you cast it from exile.")]
    [InlineData("Other spells can't be copied.")]
    [InlineData("Choose one \u2014\n\u2022 This spell can't be copied.")]
    public void OnlyTheStandaloneProhibitionIsRead(string text)
    {
        var card = new CardEntity { Name = "Fixture", ManaCost = "{R}", TypeLine = "Instant", OracleText = text };
        var family = FamilyRegistry.LineFamily(FamilyName);
        PrintedLines.Of(card).Should().OnlyContain(line => family.Read(card, line) == null);
    }

    [Fact]
    public async Task ConcedingDuringRetargetDoesNotPlaceOrAnnounceACopy()
    {
        using var game = Table(seats: 4);
        game.SetTurn(game.Bob);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Carol);
        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", original);

        var asked = false;
        game.Script(game.Alice).OtherTargets = _ =>
        {
            asked = true;
            game.Game.Leave(game.Alice, LeaveReason.Conceded);
            return [game.Bob];
        };
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));

        asked.Should().BeTrue();
        game.Alice.IsInGame.Should().BeFalse();
        copies.Should().BeEmpty();
        game.Services.Stack.GetAll().Should().Equal(original);
    }

    [Fact]
    public async Task TheCapturedSpellKeepsItsProhibitionAfterLeavingAndInNestedForks()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var original = await CastFixture(game, "{R}", Line);
        using var scope = game.Game.EnterScope();
        SpellCopier.RetainCast(original);

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { fork, nested })
        {
            copy.State.IsComplete.Should().BeTrue();
            var stack = copy.State.Stack!;
            var copiedCast = stack.Top.Should().BeOfType<Spell>().Subject;
            SpellCopier.PushCopyOfTopSpell(stack, copiedCast, copy.State.Players[0]);
            stack.GetAll().Should().Equal(copiedCast);
        }

        await ScenarioKit.Cast(game, game.Alice, "Counterspell", "UU", original);
        await game.ResolveAsync();
        original.Card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
        var context = ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null);
        var placed = await SpellCopier.TryPushCopyAsync(context, game.Services.Stack, original,
            SpellCopyTargetPolicy.Keep, game.Alice);
        placed.Should().BeFalse();
        game.Services.Stack.GetAll().Should().BeEmpty();

        static SandboxGame Fork(Majik.Core.Game.Game game) =>
            SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    // CR 101.2, 702.40a. Storm copies several times: none is made, asked about or seen by "whenever you cast or copy".
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task StormMakesNoCopyOfASpellThatCannotBeCopied(int seats, bool prohibited)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Archmage Emeritus");
        await ShockBob(game, times: 2);
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        var copies = game.Record<SpellCopiedEvent>();
        var grapeshot = game.Place(game.Alice, "Grapeshot", ZoneType.Hand);
        if (prohibited) grapeshot.AddAbility(new KeywordAbility(KeywordMarkers.Uncopiable, grapeshot, game.Alice));
        await CannotBeCounteredGames.Cast(game, game.Alice, grapeshot, "1R", game.Bob);
        var storm = game.Script(game.Alice);
        storm.OtherTargets = _ => [game.Bob];
        var promptsBefore = storm.TargetRequestsSeen.Count;

        await game.ResolveAsync();

        var made = prohibited ? 0 : 2;
        copies.Should().HaveCount(made);
        storm.TargetRequestsSeen.Should().HaveCount(promptsBefore + made);
        game.Bob.LifeTotal.Should().Be(16 - 1 - made);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(hand + 1 + made, "one draw for the cast and one for each copy");
    }

    // CR 800.4a. The controller leaves at the second of three copies: no copy and no question comes after that.
    [Fact]
    public async Task ConcedingDuringStormStopsTheCopiesThatAreLeft()
    {
        using var game = Table(seats: 4);
        game.SetTurn(game.Alice);
        await ShockBob(game, times: 3);
        var copies = game.Record<SpellCopiedEvent>();
        await CannotBeCounteredGames.Cast(game, game.Alice, game.Place(game.Alice, "Grapeshot", ZoneType.Hand), "1R", game.Bob);
        var asked = 0;
        game.Script(game.Alice).OtherTargets = _ =>
        {
            if (++asked == 2) game.Game.Leave(game.Alice, LeaveReason.Conceded);
            return [game.Bob];
        };

        await game.ResolveAsync();

        asked.Should().Be(2);
        copies.Should().ContainSingle();
        game.Bob.LifeTotal.Should().Be(14, "her spells left the game with her");
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 708.2a, 708.4. A face-down spell has none of its card's abilities, so it can be copied.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFaceDownSpellDoesNotHaveTheProhibition(bool faceDown)
    {
        using var game = Table(seats: 2);
        game.SetTurn(game.Bob);
        var card = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        card.AddAbility(new KeywordAbility(KeywordMarkers.Uncopiable, card, game.Bob));
        card.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(card, game.Bob));
        game.AddMana(game.Bob, faceDown ? "3" : "1G");
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [],
            AlternativeCost: faceDown ? FaceDownCastCost.Of(card) : null))).Should().BeTrue();
        var copies = game.Record<SpellCopiedEvent>();

        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Spell)game.Services.Stack.Top!, game.Alice);

        copies.Should().HaveCount(faceDown ? 1 : 0);
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task ShockBob(TestGame game, int times)
    {
        for (var i = 0; i < times; i++)
        {
            await CannotBeCounteredGames.Cast(game, game.Alice, game.Place(game.Alice, "Shock", ZoneType.Hand), "R", game.Bob);
            await game.ResolveAsync();
        }
    }

    internal static async Task FixtureRejectsRemoval()
    {
        await Play("{R}", 2, Line);
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != FixtureName) return definition;
            var face = definition.Faces[0];
            var abilities = new Seq<Majik.Core.Layers.AbilityDef>(face.Abilities.Where(
                ability => ability is not Majik.Core.Layers.AbilityDef.Keyword { Name: KeywordMarkers.Uncopiable }));
            abilities.Count.Should().Be(face.Abilities.Count - 1);
            return new CardDefinition(definition.Name, definition.Layout, Seq.Of(new FaceDef(face.Printed, abilities, face.Spell)));
        });
        Func<Task> game = () => Play("{R}", 2, Line);
        (await game.Should().ThrowAsync<Xunit.Sdk.XunitException>()).Which.Message.Should()
            .Contain("the cast's prohibition blocks a copy");
    }

    private static async Task Play(string cost, int seats, string? prohibition)
    {
        var canCopy = prohibition is null;
        using var game = Table(seats);
        game.SetTurn(game.Bob);
        var original = await CastFixture(game, cost, prohibition);
        var copies = game.Record<SpellCopiedEvent>();
        var stack = game.Services.Stack;

        if (!canCopy)
        {
            SpellCopier.PushCopyOfTopSpell(stack, original, game.Alice);
            stack.GetAll().Should().Equal([original], "the cast's prohibition blocks a copy");
        }

        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", original);
        var copier = game.Script(game.Alice);
        copier.OtherTargets = _ => [game.Bob];
        var promptsBefore = copier.TargetRequestsSeen.Count;
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        copier.TargetRequestsSeen.Should().HaveCount(promptsBefore + (canCopy ? 1 : 0));
        copies.Should().HaveCount(canCopy ? 1 : 0);
        if (canCopy)
        {
            stack.GetAll().Should().Equal(original, copies.Single().Spell);
            await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));
            game.Bob.LifeTotal.Should().Be(18);
        }
        stack.GetAll().Should().Equal(original);
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));
        game.Alice.LifeTotal.Should().Be(18);
    }

    private static async Task<Spell> CastFixture(TestGame game, string cost, string? prohibition)
    {
        // Generate a single-line prohibition on a spell with a target that could be changed.
        var damage = $"{FixtureName} deals 2 damage to any target.";
        var generated = DefinitionGenerator.Generate(new CardEntity
        {
            Name = FixtureName,
            Layout = "normal",
            TypeLine = "Instant",
            ManaCost = cost,
            OracleText = prohibition is null ? damage : prohibition + "\n" + damage,
        });
        generated.Card.Should().NotBeNull(string.Join(", ", generated.Refusals));
        if (prohibition is not null)
            DefinitionSource.Write(generated.Card!).Should().Contain(".WithKeyword(KeywordMarkers.Uncopiable)");
        var card = game.Place(game.Bob, DefinitionBuild.Build(generated.Card!.Definition, game.Bob), ZoneType.Hand);
        return await CannotBeCounteredGames.Cast(game, game.Bob, card, SpellLines.Mana(cost), game.Alice);
    }
}
