using System.Diagnostics;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class OrdinalSpellCastInAGameTests(ITestOutputHelper output)
{
    private const string Second = "Whenever you cast your second spell each turn";
    private const string Third = "Whenever you cast your third spell each turn";
    private const string OpponentSecond = "Whenever an opponent casts their second spell each turn";
    private const string AnySecond = "Whenever a player casts their second spell each turn";
    private const string FirstInstantOrSorcery = "Whenever you cast your first instant or sorcery spell each turn";
    private const string SecondNoncreature = "Whenever you cast your second noncreature spell each turn";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SecondCastCountsTheSpellBeforeTheSourceEntered(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();

        Source(game, game.Alice, Second);
        Source(game, game.Alice, Third, "you gain 3 life");
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);

        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(25);

        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(25);
    }

    // CR 601.2i, 707.10: a countered spell was cast, and a copy put onto the stack was not.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEarlierCounteredSpellCountsButItsCopyDoesNot(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob);
        Source(game, game.Alice, OpponentSecond);
        var first = await Cast(game, game.Bob, "Fog");
        var spell = game.Services.Stack.GetAll().OfType<StackSpell>().Single();
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Bob);
        await Cast(game, game.Alice, "Counterspell", spell);
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);

        await Cast(game, game.Bob, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReversedCastLeavesTheOrdinalForTheNextSpell(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, Second);
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Place(game.Alice, "Mountain");
        var cancelled = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, cancelled, game.Bob));
        cancelled.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(20);

        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    // CR 702.34a, 702.85a: the origin of a completed cast and the way it was paid do not affect its ordinal.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlashbackAndACascadeCastFromExileCount(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, Second);
        Source(game, game.Alice, Third, "you gain 3 life");

        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        var thinkTwice = game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        await CastWay(game, thinkTwice, option => option.Alternative is FlashbackAlternativeCost, "2U");
        await game.ResolveAsync();
        thinkTwice.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(20);

        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(true);
        await Cast(game, game.Alice, "Shardless Agent");
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.CardsView.Should().Contain(card => card.Name == "Grizzly Bears");
        game.Alice.LifeTotal.Should().Be(25);
    }

    // CR 709.4, 716.3b: split, Adventure and Omen casts count as the part that was announced.
    [Theory]
    [InlineData(2, "Fire // Ice")]
    [InlineData(4, "Fire // Ice")]
    [InlineData(2, "Brazen Borrower")]
    [InlineData(4, "Brazen Borrower")]
    [InlineData(2, "Whirlwing Stormbrood // Dynamic Soar")]
    [InlineData(4, "Whirlwing Stormbrood // Dynamic Soar")]
    public async Task OnlyTheAnnouncedSpellFaceCounts(int seats, string name)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, FirstInstantOrSorcery);
        Source(game, game.Alice, "Whenever you cast your second instant or sorcery spell each turn", "you gain 3 life");
        var creature = await Cast(game, game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20);

        var foe = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        if (name == "Fire // Ice")
            await CastWay(game, card, option => option.Id == "split-right", "1U", foe);
        else if (name == "Brazen Borrower")
            await CastWay(game, card, option => option.Alternative is AdventureAlternativeCost, "1U", foe);
        else
            await CastWay(game, card, option => option.Alternative is AdventureAlternativeCost, "3GG", creature);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);

        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(25);
    }

    // CR 601.2i, 613.1d: a permanent that gains a type after the cast cannot change that cast's recorded kind.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATypeChangeAfterTheCastDoesNotRewriteHistory(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, SecondNoncreature);
        var grist = await Cast(game, game.Alice, "Grist, the Hunger Tide");
        CurrentCharacteristics.HasType(grist, CardType.Creature).Should().BeTrue("Grist's static ability applies on the stack");
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(grist, CardType.Creature).Should().BeFalse("Grist is a planeswalker on the battlefield");

        var relic = (Permanent)await Cast(game, game.Alice, "Guardian Idol");
        await game.ResolveAsync();
        var animate = relic.EffectiveAbilities.OfType<IActivatedAbility>().Single(ability => ability is not IManaAbility);
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, animate));
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(relic, CardType.Creature).Should().BeTrue();

        await Cast(game, game.Alice, "Ornithopter");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20);
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    // CR 708.4: a spell cast face down is a creature spell with no name or color, whatever its card is.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFaceDownCastIsASpellButNotANoncreatureSpell(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, SecondNoncreature);
        Source(game, game.Alice, Third, "you gain 3 life");
        await Cast(game, game.Alice, "Guardian Idol");
        await game.ResolveAsync();

        var relic = (Permanent)game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        relic.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(relic, game.Alice));
        game.AddMana(game.Alice, "3");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(relic, [], AlternativeCost: FaceDownCastCost.Of(relic))));
        await game.ResolveAsync();
        relic.IsFaceDown.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20);

        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(25, "the third spell is the second noncreature spell");
    }

    // CR 603.2, 603.3: more spells cast while the trigger waits neither fire it again nor take it away.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SpellsCastInResponseLeaveTheWaitingFiringAlone(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Lotho, Corrupt Shirriff");
        foreach (var caster in game.Players)
        {
            for (var n = 0; n < 4; n++)
            {
                await Cast(game, caster, "Fog");
                using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            }
        }

        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().HaveCount(seats).And.OnlyContain(firing => firing.Controller == game.Alice);
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(game.Players.Select(player => player == game.Alice ? 20 - seats : 20));
        game.Alice.Zones.Battlefield.CardsView.Count(card => card.HasSubtype(CardSubtype.Treasure)).Should().Be(seats);
    }

    // CR 113.7a, 603.6a: Oji's enters ability resolves although Oji left, and the second spell may be the one that returns it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OjiGainsLifeAndScriesAfterLeavingWithTheTriggerWaiting(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var stolen = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        foreach (var name in new[] { "Forest", "Island" }) game.Place(game.Alice, name, ZoneType.Library);
        game.Script(game.Alice).QueueScryDecision(new(game.Alice.Zones.Library.GetCards().Take(1).ToArray(), game.Alice.Zones.Library.GetCards().Skip(1).ToArray()));
        var top = game.Alice.Zones.Library.GetCards().First();

        var oji = await Cast(game, game.Alice, "Oji, the Exquisite Blade");
        var before = stolen.Ref;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => PriorityAction.Pass);
        var boomerang = game.Place(game.Alice, "Boomerang", ZoneType.Hand);
        var acted = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.GetAll().Should().ContainSingle().Which.Should().BeOfType<TriggeredAbility>("Oji's enters ability waits");
            game.AddMana(game.Alice, "UU");
            game.Script(game.Alice).QueueTargets([oji]);
            game.Script(game.Alice).QueueTargets([stolen]);
            acted = true;
            return new PriorityAction.CastSpell(boomerang, []);
        });
        await game.ResolveAsync();

        acted.Should().BeTrue();
        oji.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(22);
        game.Alice.Zones.Library.GetCards().Last().Should().BeSameAs(top, "the scry was made");
        stolen.Controller.Should().BeSameAs(game.Bob, "the exiled creature returns under its owner's control");
        stolen.Ref.Should().NotBe(before);
        stolen.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedSourceAndAStolenSourceUseTheirCurrentControllers(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = Source(game, game.Alice, Second);
        await Cast(game, game.Alice, "Fog");
        await Cast(game, game.Bob, "Fog");
        await Cast(game, game.Alice, "Fog");
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Script(game.Bob).QueueFromPile(source);
        var copy = await game.EnterAsync(game.Bob, "Clone");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);

        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(20);
        await Cast(game, game.Bob, "Fog");
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        copy.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(22);
        game.Bob.LifeTotal.Should().Be(24);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceWithoutAbilitiesDoesNotSeeTheQualifyingCast(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = Source(game, game.Alice, Second);
        game.Place(game.Bob, "Island", ZoneType.Library);
        await Cast(game, game.Alice, "Fog");
        await Cast(game, game.Bob, "Dress Down");
        await game.ResolveAsync();
        source.EffectiveAbilities.Should().BeEmpty();
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnExtraTurnStartsWithASeparateCount(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        Source(game, game.Alice, Second);
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);

        using (game.Game.EnterScope()) game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        foreach (var _ in Enumerable.Range(0, 2))
        {
            var fog = game.Place(game.Alice, "Fog", ZoneType.Hand);
            game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                game.AddMana(game.Alice, "G");
                return new PriorityAction.CastSpell(fog, []);
            });
        }
        await game.PlayOnAsync(game.Alice, 1, 2);
        game.Alice.LifeTotal.Should().Be(24);
    }

    [Fact]
    public async Task SeparateCastersAndTwoSourcesStackInTurnOrder()
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        Source(game, game.Bob, AnySecond);
        Source(game, game.Alice, OpponentSecond, "this creature deals 1 damage to that player");
        var casters = game.Players.Skip(2).ToArray();
        foreach (var caster in casters) await Cast(game, caster, "Fog");
        game.Services.Triggers.PendingCount.Should().Be(0);

        foreach (var caster in casters)
        {
            await Cast(game, caster, "Fog");
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(firing => firing.Controller)
                .Should().Equal(game.Alice, game.Bob);
            await game.ResolveAsync();
            caster.LifeTotal.Should().Be(19);
        }
        game.Bob.LifeTotal.Should().Be(24);

        // "A player" includes the listener's controller as well as the other seats.
        await Cast(game, game.Bob, "Fog");
        await Cast(game, game.Bob, "Fog");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(25);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ForkAndNestedForkKeepTheWaitingOrdinalFiring(int seats, bool stacked)
    {
        using var game = Table(seats);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        Source(game, game.Alice, AnySecond, "this creature deals 1 damage to that player");
        await Cast(game, caster, "Fog");
        await Cast(game, caster, "Fog");
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(caster);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, fork.Game.Services.Cards);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        nested.State.Players[^1].LifeTotal.Should().Be(19);
        fork.State.Players[^1].LifeTotal.Should().Be(20);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        fork.State.Players[^1].LifeTotal.Should().Be(19);
        caster.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondCastInANestedForkUsesTheCopiedFirstCast(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, SecondNoncreature);
        await Cast(game, game.Alice, "Fog");
        await game.ResolveAsync();
        var held = game.Place(game.Alice, "Fog", ZoneType.Hand);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, fork.Game.Services.Cards);
        using (nested.Driver.Open())
        {
            var you = nested.State.Players[0];
            StartingMana.AddManaToPool(you, ManaCost.Parse("G"));
            Assert.True(await nested.Driver.ActAsync(you, new PriorityAction.CastSpell(nested.State.CardMap[held.InstanceId], [])));
            await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        }

        nested.State.Players[0].LifeTotal.Should().Be(22);
        fork.State.Players[0].LifeTotal.Should().Be(20);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBotAnswersTheChoiceOnlyForTheQualifyingCast(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Mountain", ZoneType.Library);
        Source(game, game.Alice, OpponentSecond, "you may draw a card");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "boros-energy", seed: 1));
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        for (var n = 1; n <= 3; n++)
        {
            await Cast(game, game.Bob, "Fog");
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);
            decisions.Entries.Count(entry => entry.Decision is YesNo && entry.Decision.For == game.Alice)
                .Should().Be(n >= 2 ? 1 : 0);
        }

        var choice = decisions.Entries.Single(entry => entry.Decision is YesNo && entry.Decision.For == game.Alice);
        choice.Origin.Should().Be(AnswerOrigin.Decider);
        game.Alice.Zones.Library.Count.Should().Be(choice.Answer is true ? 1 : 2);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFourthNoncreatureCastSkipsCreatureSpells(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        Source(game, game.Alice, "Whenever you cast your fourth noncreature spell each turn");
        for (var n = 1; n <= 5; n++)
        {
            await Cast(game, game.Alice, "Ornithopter");
            await game.ResolveAsync();
            game.Alice.LifeTotal.Should().Be(n > 4 ? 22 : 20);
            await Cast(game, game.Alice, "Fog");
            await game.ResolveAsync();
            game.Alice.LifeTotal.Should().Be(n >= 4 ? 22 : 20);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    public async Task ALongTurnStillFiresEachRegistrationExactlyOnce(int listeners)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        for (var i = 0; i < listeners; i++)
            Source(game, game.Alice, i % 2 == 0 ? Second : SecondNoncreature);

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        var spell = CastSpells.Kinds["a"].Match;
        for (var cast = 0; cast < 100; cast++)
        {
            await CastSpells.Cast(game, game.Alice, CastSpells.Hold(game, game.Alice, spell));
            await game.ResolveAsync();
        }

        output.WriteLine($"{listeners} listeners, 100 casts: {process.TotalProcessorTime - cpu:g} CPU, "
            + $"{GC.GetTotalAllocatedBytes(precise: true) - bytes:N0} bytes allocated process-wide");
        game.Alice.LifeTotal.Should().Be(20 + 2 * listeners);
    }

    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Permanent Source(TestGame game, Player owner, string head, string instruction = "you gain 2 life")
    {
        var frame = TriggerProductGame.Frame(head, instruction);
        var definition = CardDefinition.Creature("Fixture Ordinal", "{2}{W}", 3, 2).WithAbility(frame);
        return (Permanent)game.Place(owner, DefinitionBuild.Build(definition.Build(), owner));
    }

    private static async Task<Card> Cast(TestGame game, Player caster, string name, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, card.ManaCost);
        Assert.True(await game.CastAsync(caster, card, targets), name);
        return card;
    }

    private static async Task CastWay(TestGame game, Card card, Func<CastOption, bool> choose, string mana, params object[] targets)
    {
        var caster = game.Alice;
        game.AddMana(caster, mana);
        CastOption option;
        using (game.Game.EnterScope()) option = CastOptions.Candidates(caster, game.Context(caster)).Single(o => o.Card == card && choose(o));
        foreach (var target in targets) game.Script(caster).QueueTargets([target]);
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)), card.Name);
    }
}
