using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays fixed copy scenarios and named cards; CopyTargetSpellProofTests covers the partition inventory.")]
public sealed class CopyTargetSpellInAGameTests
{
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 20)]
    public async Task TwincastCopiesTheLowerSpellAndItsControllerRetargets(int seats, int intervening)
    {
        using var game = WithTwincast(seats);

        var cast = game.Record<SpellCastEvent>();
        var copied = game.Record<SpellCopiedEvent>();
        game.SetTurn(game.Bob);
        var lower = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var interveningSpells = new List<Spell>();
        for (var i = 0; i < intervening; i++)
            interveningSpells.Add(await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U"));
        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", lower);
        var newTarget = seats > 2 ? game.Carol : game.Bob;
        game.Script(game.Alice).QueueTargets([newTarget]);

        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        var copy = stack.Top.Should().BeOfType<Spell>().Subject;
        stack.GetAll().Should().Equal([lower, .. interveningSpells, copy]);
        copy.IsCopy.Should().BeTrue();
        copy.Controller.Should().BeSameAs(game.Alice);
        copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(newTarget);
        lower.Controller.Should().BeSameAs(game.Bob);
        lower.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
        cast.Should().HaveCount(intervening + 2);
        copied.Should().ContainSingle().Which.Spell.Should().BeSameAs(copy);

        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));
        newTarget.LifeTotal.Should().Be(18);
        game.Alice.LifeTotal.Should().Be(20);
        stack.Top.Should().BeSameAs(interveningSpells[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfACopyStartsWithThatCopysTargets(int seats)
    {
        using var game = WithTwincast(seats);
        game.SetTurn(game.Bob);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var stack = game.Services.Stack;
        using var scope = game.Game.EnterScope();
        game.Script(game.Bob).QueueTargets([game.Bob]);
        var resolution = Majik.Core.Abilities.ResolutionContext.For(game.Bob,
            game.Script(game.Bob), game.Context(game.Bob), null);
        await SpellCopier.PushCopyAsync(resolution, stack, original);
        var firstCopy = stack.Top.Should().BeOfType<Spell>().Subject;
        firstCopy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Bob);

        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", firstCopy);
        game.Script(game.Alice).QueueTargets([]);
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        var secondCopy = stack.Top.Should().BeOfType<Spell>().Subject;
        stack.GetAll().Should().Equal(original, firstCopy, secondCopy);
        secondCopy.Controller.Should().BeSameAs(game.Alice);
        secondCopy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Bob);
        original.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetThatWasCounteredProducesNoCopy(int seats)
    {
        using var game = WithTwincast(seats);
        game.SetTurn(game.Bob);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var unrelated = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var copied = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", original);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        copied.Should().BeEmpty();
        stack.GetAll().Should().Equal(unrelated);
        original.Card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotSkipsAProhibitedSpellAndTakesTheEligibleTargetWhenPresent(bool hasEligible)
    {
        using var game = WithTwincast(4);
        game.SetTurn(game.Bob);
        var twincast = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        if (hasEligible)
            await CannotBeCounteredGames.Cast(game, game.Bob,
                game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var protectedSpell = CardDefinition.Instant("Prohibited Fixture", "{U}")
            .WithKeyword(KeywordMarkers.Uncopiable)
            .WithSpell(new SpellDef(default, new EffectDef.Draw(new QuantityDef.Fixed(1)))).Build();
        await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, DefinitionBuild.Build(protectedSpell, game.Bob), ZoneType.Hand), "U");
        var copied = game.Record<SpellCopiedEvent>();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, "heuristic"));

        await game.ResolveAsync();

        copied.Should().HaveCount(hasEligible ? 1 : 0);
        if (hasEligible)
        {
            var copy = copied.Single().Spell.Should().BeOfType<Spell>().Subject;
            copy.Card.Name.Should().Be("Shock");
            copy.Controller.Should().BeSameAs(game.Alice);
        }
        twincast.Zone.Should().Be(hasEligible ? ZoneType.Graveyard : ZoneType.Hand);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Fact]
    public void AControlledStackTargetRoundTrips()
    {
        const string words = "target instant or sorcery spell you control";
        var spec = StackTargetPhrase.Read(words);
        spec.Should().NotBeNull();
        StackTargetPhrase.Print(spec!).Should().Be(words);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RetargetingPreservesTheAnnouncedDivision(int seats)
    {
        using var game = WithTwincast(seats);
        game.SetTurn(game.Bob);
        var arc = game.Place(game.Bob, "Arc Lightning", ZoneType.Hand);
        game.AddMana(game.Bob, "2R");
        game.Script(game.Bob).QueueTargets([game.Bob, game.Alice]);
        game.Script(game.Bob).QueueDamageDivision(1, 2);
        (await game.CastAsync(game.Bob, arc)).Should().BeTrue();
        var stack = game.Services.Stack;
        var original = stack.Top.Should().BeOfType<Spell>().Subject;
        var replacement = seats > 2 ? (object)game.Carol : game.Place(game.Bob, "Grizzly Bears", ZoneType.Battlefield);
        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", original);
        game.Script(game.Alice).QueueTargets([]);
        game.Script(game.Alice).QueueTargets([replacement]);

        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        var copy = stack.Top.Should().BeOfType<Spell>().Subject;
        copy.ChosenDamageDivision!.Select(share => (share.Target, share.Amount))
            .Should().Equal(((object)game.Bob, 1), (replacement, 2));
        original.ChosenDamageDivision!.Select(share => (share.Target, share.Amount))
            .Should().Equal(((object)game.Bob, 1), ((object)game.Alice, 2));

        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));
        game.Bob.LifeTotal.Should().Be(19);
        game.Alice.LifeTotal.Should().Be(20);
        game.CheckStateBasedActions();
        if (replacement is Player player) player.LifeTotal.Should().Be(18);
        else ((ICard)replacement).Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TheInstructionWithoutARiderKeepsTargetsWithoutAsking()
    {
        const string name = "Fixed Copy Fixture";
        var generated = DefinitionGenerator.Generate(new CardEntity
        {
            Name = name, Layout = "normal", TypeLine = "Instant", ManaCost = "{U}",
            OracleText = "Copy target instant or sorcery spell.",
        });
        generated.Card.Should().NotBeNull(string.Join(", ", generated.Refusals));
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var fixture = game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, game.Alice, fixture, "U", original);
        var prompts = game.Script(game.Alice).TargetRequestsSeen.Count;
        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        var copy = stack.Top.Should().BeOfType<Spell>().Subject;
        copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
        game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(prompts);
    }

    [Theory]
    [InlineData("Twincast", 2)]
    [InlineData("Twincast", 4)]
    [InlineData("Reverberate", 2)]
    [InlineData("Reverberate", 4)]
    public async Task TheConvertedCardWorksWhole(string name, int seats)
    {
        NamedCardFactory.DeclaredDefinitionOf(name).Should().NotBeNull();
        CardImplementation.RefusalOf(name).Should().BeNull();
        if (seats == 4) await WholeCards.WholeCards.PlayAtFourSeats(name);
        else await WholeCards.WholeCards.Play(name);
    }

    private static TestGame WithTwincast(int seats)
    {
        const string name = "Twincast";
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!,
            typeof(CopyTargetSpellInAGameTests));
        generated.Card.Should().NotBeNull("Twincast's exact printed copy instruction has a writable definition");
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });
    }
}
