using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class CounterThenCastInAGameTests
{
    internal const string Dragon = "Transcendent Dragon";

    [Fact]
    public void ThePrintedDragonGenerates()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Dragon)!;
        var result = DefinitionGenerator.Generate(row);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
    }

    [Theory]
    [InlineData("if you cast it, ", "")]
    [InlineData("you cast it", "it was cast")]
    [InlineData("target spell", "target spell you don't control")]
    [InlineData("target spell", "target triggered ability")]
    [InlineData("countered this way", "countered this turn")]
    [InlineData("exile it instead of", "exile it after")]
    [InlineData("you may cast", "cast")]
    [InlineData("without paying its mana cost", "this turn")]
    public void TheReaderRequiresTheEntireInstruction(string oldWords, string newWords)
    {
        const string head = CounterThenCastInstructionGame.Head;
        const string words = CounterThenCastInstructionGame.WordsWithCondition;
        var frame = TriggerProductGame.Frame(head, words);
        Assert.Equal("counter-then-cast", TriggerProduct.InstructionOf(frame.Effect)?.Id);
        var changed = TriggerProductGame.TryFrame(head, words.Replace(oldWords, newWords, StringComparison.Ordinal));
        Assert.True(changed is null || TriggeredLineFamily.ProofOf(changed) is null);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task FlashAndFlyingBesideTheCounterAndCast(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var original = await ScenarioKit.Cast(game, foe, "Shock", "R", game.Alice);
        var aimedAt = Assert.IsType<Spell>(game.Services.Stack.Top);
        var casts = game.Record<SpellCastEvent>();
        var counters = game.Record<SpellCounteredEvent>();
        var dragon = await CastSource(game, aimedAt);
        Assert.True(CombatAbilities.HasFlying(dragon));
        Assert.Contains(aimedAt, game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates);
        var script = game.Script(game.Alice);
        script.OtherOptionalAnswer = () =>
        {
            Assert.Contains("Shock", Assert.Single(script.YesNoAsked));
            Assert.IsType<TriggeredAbility>(game.Services.Stack.CurrentlyResolving);
            Assert.Same(original, Assert.Single(foe.Zones.Exile.GetCards()));
            return true;
        };
        game.Script(game.Alice).QueueTargets([foe]);
        await CounterAbilityGame.ResolveTop(game);

        Assert.Same(aimedAt, Assert.Single(counters).CounteredSpell);
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(original, cast.Card);
        Assert.Same(game.Alice, cast.Controller);
        Assert.Same(foe, original.Owner);
        Assert.Equal(0, cast.ManaSpent.Total);
        Assert.Same(cast, casts[^1].Spell);
        var life = foe.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(life - 2, foe.LifeTotal);
        Assert.Same(original, Assert.Single(foe.Zones.Graveyard.GetCards()));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task TheTriggerNeedsBothACastAndALegalTarget(bool cast)
    {
        using var game = new TestGame();
        if (cast)
        {
            await CastSource(game, null);
            Assert.Empty(game.Services.Stack.GetAll());
        }
        else
        {
            await ScenarioKit.Cast(game, game.Bob, "Shock", "R", game.Alice);
            var original = game.Services.Stack.Top;
            game.Enter(game.Alice, Dragon);
            await CounterAbilityGame.PutPending(game, game.Alice);
            Assert.Same(original, Assert.Single(game.Services.Stack.GetAll()));
        }
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
    }

    [Theory, InlineData("leave"), InlineData("steal"), InlineData("blink")]
    public async Task TheTriggerKeepsItsControllerAfterTheDragonChanges(string change)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var bear = await ScenarioKit.Cast(game, game.Bob, "Grizzly Bears", "1G");
        var dragon = await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));
        if (change == "steal")
            dragon.ChangeController(game.Players[^1]);
        else
        {
            game.Leave(dragon, ZoneType.Exile);
            if (change == "blink")
                game.Services.Zones.MoveCard(dragon, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        game.Script(game.Alice).QueueYesNo(true);
        await CounterAbilityGame.ResolveTop(game);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(bear, spell.Card);
        Assert.Same(game.Alice, spell.Controller);
        await game.ResolveAsync();
        Assert.Contains(bear, game.Alice.Zones.Battlefield.GetCards());
        Assert.Same(game.Bob, bear.Owner);
    }

    private static async Task<Permanent> CastSource(TestGame game, Spell? target)
    {
        var dragon = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, Dragon, "4UU"));
        if (target is not null) game.Script(game.Alice).QueueTargets([target]);
        await CounterAbilityGame.ResolveTop(game);
        await CounterAbilityGame.PutPending(game, game.Alice);
        return dragon;
    }
}
