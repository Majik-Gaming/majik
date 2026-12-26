using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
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
    [InlineData("Twincast", 2, 1)]
    [InlineData("Twincast", 4, 20)]
    [InlineData("Reverberate", 2, 1)]
    [InlineData("Reverberate", 4, 20)]
    public async Task TheCopyUsesTheLowerSpellAndItsControllerRetargets(string name, int seats, int intervening)
    {
        using var game = WithCopier(seats, name);

        var cast = game.Record<SpellCastEvent>();
        var copied = game.Record<SpellCopiedEvent>();
        game.SetTurn(game.Bob);
        var lower = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var interveningSpells = new List<Spell>();
        for (var i = 0; i < intervening; i++)
            interveningSpells.Add(await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U"));
        await CastCopier(game, name, lower);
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
    [InlineData("Twincast", 2)]
    [InlineData("Twincast", 4)]
    [InlineData("Reverberate", 2)]
    [InlineData("Reverberate", 4)]
    public async Task ACopyOfACopyStartsWithThatCopysTargets(string name, int seats)
    {
        using var game = WithCopier(seats, name);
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

        await CastCopier(game, name, firstCopy);
        game.Script(game.Alice).QueueTargets([]);
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        var secondCopy = stack.Top.Should().BeOfType<Spell>().Subject;
        stack.GetAll().Should().Equal(original, firstCopy, secondCopy);
        secondCopy.Controller.Should().BeSameAs(game.Alice);
        secondCopy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Bob);
        original.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData("Twincast", 2)]
    [InlineData("Twincast", 4)]
    [InlineData("Reverberate", 2)]
    [InlineData("Reverberate", 4)]
    public async Task ATargetThatWasCounteredProducesNoCopy(string name, int seats)
    {
        using var game = WithCopier(seats, name);
        game.SetTurn(game.Bob);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var unrelated = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var copied = game.Record<SpellCopiedEvent>();
        await CastCopier(game, name, original);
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
    [InlineData("Twincast", 2)]
    [InlineData("Twincast", 4)]
    [InlineData("Reverberate", 2)]
    [InlineData("Reverberate", 4)]
    public async Task WardCountersTheRetargetedXCopyAndTheCastWatcherSeesOnlyTheCast(string name, int seats)
    {
        using var game = WithCopier(seats, name);
        game.SetTurn(game.Bob);
        game.Place(game.Alice, "Murmuring Mystic");
        game.Place(game.Alice, "Witherbloom Apprentice");
        var warded = CannotBeCounteredGames.Ward(game, seats == 4 ? game.Carol : game.Bob, "Grizzly Bears");
        game.Script(game.Bob).QueueX(3);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Blaze", ZoneType.Hand), "3R", game.Alice);
        var copied = game.Record<SpellCopiedEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        await CastCopier(game, name, original);
        game.Script(game.Alice).QueueTargets([warded]);
        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();

        var copy = copied.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Subject;
        copy.ChosenX.Should().Be(3);
        copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(warded);
        countered.Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(copy);
        game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Bird Illusion Token").Should().Be(1);
        game.Alice.SpellsCastThisTurn.Should().Be(1);
        game.Alice.LifeTotal.Should().Be(19, "magecraft triggers once for the cast and once for the copy");
        game.Players.Skip(1).Should().OnlyContain(player => player.LifeTotal == 18);
        warded.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Twincast", 2)]
    [InlineData("Twincast", 4)]
    [InlineData("Reverberate", 2)]
    [InlineData("Reverberate", 4)]
    public async Task AStolenKickedSpellKeepsItsPaymentAndTarget(string name, int seats)
    {
        using var game = WithCopier(seats, name);
        game.SetTurn(game.Bob);
        var owner = seats == 4 ? game.Carol : game.Alice;
        var burst = game.Place(owner, "Burst Lightning", ZoneType.Exile);
        ExilePlayPermission.Grant(burst, game.Bob, PermittedCastPrice.ItsManaCost);
        game.AddMana(game.Bob, "4R");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var price = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(way => way.Card == burst).Cost;
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(burst, [], AlternativeCost: price,
            AdditionalCosts: [new KickerAdditionalCost(burst, ManaCost.Parse("4"))]))).Should().BeTrue();
        var original = game.Services.Stack.Top.Should().BeOfType<Spell>().Subject;
        original.Controller.Should().BeSameAs(game.Bob);
        original.TimesKicked.Should().Be(1);
        await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var copied = game.Record<SpellCopiedEvent>();
        await CastCopier(game, name, original);
        game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();

        var copy = copied.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Subject;
        copy.Controller.Should().BeSameAs(game.Alice);
        copy.TimesKicked.Should().Be(1);
        copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
        game.Alice.LifeTotal.Should().Be(12, "both the copy and the original deal kicked damage");
        owner.Zones.Graveyard.GetCards().Should().Contain(burst);
    }

    [Theory]
    [InlineData("Twincast", 2)]
    [InlineData("Twincast", 4)]
    [InlineData("Reverberate", 2)]
    [InlineData("Reverberate", 4)]
    public async Task AProhibitedTargetStillResolves(string name, int seats)
    {
        using var game = WithCopier(seats, name);
        game.SetTurn(game.Bob);
        var definition = CardDefinition.Instant("Prohibited Fixture", "{U}")
            .WithKeyword(KeywordMarkers.Uncopiable)
            .WithSpell(new SpellDef(default, new EffectDef.Draw(new QuantityDef.Fixed(1)))).Build();
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, DefinitionBuild.Build(definition, game.Bob), ZoneType.Hand), "U");
        var copied = game.Record<SpellCopiedEvent>();
        var hand = game.Bob.Zones.Hand.GetCards().Count();
        await CastCopier(game, name, original);
        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().HaveCount(hand + 1);
        original.Card.Zone.Should().Be(ZoneType.Graveyard);
        copied.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotSkipsAProhibitedSpellAndTakesTheEligibleTargetWhenPresent(bool hasEligible)
    {
        using var game = WithCopier(4, "Twincast");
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
        using var game = WithCopier(seats, "Twincast");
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

    private static Task CastCopier(TestGame game, string name, Spell original) =>
        ScenarioKit.Cast(game, game.Alice, name, name == "Twincast" ? "UU" : "RR", original);

    private static TestGame WithCopier(int seats, string name)
    {
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!,
            typeof(CopyTargetSpellInAGameTests));
        generated.Card.Should().NotBeNull("{0}'s exact printed copy instruction has a writable definition", name);
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });
    }
}
