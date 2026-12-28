using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

public sealed class CastSpellPowerInAGameTests
{
    [Theory]
    [InlineData(false, 27)]
    [InlineData(true, 26)]
    public async Task TheSequenceReadsTheFourthSeatsHandOrTheExactDepartedPower(bool countered, int life)
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster, drawFirst: true);
        var card = await BorrowAsync(game, caster);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(game.Bob, card.Owner);
        Assert.Same(caster, spell.Controller);
        Assert.Equal(card.Ref, spell.SourceObject);
        var castRef = card.Ref;
        card.SetController(game.Carol);

        if (countered)
        {
            Fx.Counter(game.Services.Stack, spell);
            Assert.Equal(5, game.Game.LastKnown(castRef)!.CastSpellPower);
        }

        await game.ResolveAsync();

        Assert.Equal(life, caster.LifeTotal);
        Assert.Equal(6, caster.Zones.Hand.Count);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone);
        Assert.Equal(countered ? 5 : 6, game.Game.LastKnown(castRef)!.CastSpellPower);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WaitingAndStackedForksUseTheirOwnSeatsOrTheirCopiedDeparture(bool stacked, bool departed)
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster);
        var card = await BorrowAsync(game, caster);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        if (departed) Fx.Counter(game.Services.Stack, spell);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(caster);

        var fork = Copy(game.Game, game.Services.Stack);
        var nested = Copy(fork.Game, fork.Game.Services.Stack);
        var sibling = Copy(game.Game, game.Services.Stack);

        Draw(nested, 2);
        Draw(sibling, 1);
        await Resolve(nested);
        await Resolve(sibling);
        await Resolve(fork);

        Assert.Equal(departed ? 25 : 27, nested.Game.Players[3].LifeTotal);
        Assert.Equal(departed ? 25 : 26, sibling.Game.Players[3].LifeTotal);
        Assert.Equal(25, fork.Game.Players[3].LifeTotal);
        Assert.Equal(20, caster.LifeTotal);
        Assert.Equal(5, caster.Zones.Hand.Count);
        Assert.Equal(departed ? ZoneType.Graveyard : ZoneType.Stack, card.Zone);

        static void Draw(SandboxGame copy, int count)
        {
            using var scope = copy.UncheckedDriver.Open();
            Fx.DrawCardsForTests(copy.Game.Players[3], count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASelectedStackWithoutTheLiveCastReportsTheFiring(bool stacked)
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster);
        await BorrowAsync(game, caster);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(caster);

        using var empty = new TestGame();
        var selected = empty.Services.Stack;
        if (stacked) OntoTheStack.Put(selected, game.Services.Stack.Top!, events: null);
        var omitted = Copy(game.Game, selected);
        var nested = Copy(omitted.Game, omitted.Game.Services.Stack);
        foreach (var copy in new[] { omitted, nested })
        {
            Assert.False(copy.State.IsComplete);
            Assert.Empty(copy.Game.Services.Stack.GetAll());
            Assert.Equal(0, copy.Game.Services.Triggers.PendingCount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubstituteNoncopyCannotSupplyTheLiveCastDuringADeferredCounter(bool stacked)
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster);
        var card = await BorrowAsync(game, caster);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        var named = card.Ref;
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(caster);

        using var empty = new TestGame();
        var selected = empty.Services.Stack;
        var other = new Spell(card, caster) { Program = original.Program };
        OntoTheStack.Put(selected, other, events: null);
        Assert.NotEqual(original.Id, other.Id);
        Assert.Equal(original.SourceObject, other.SourceObject);
        Assert.False(other.IsCopy);
        if (stacked) OntoTheStack.Put(selected, game.Services.Stack.Top!, events: null);

        using (game.Services.Zones.Simultaneously())
        {
            Fx.Counter(game.Services.Stack, original);
            Assert.DoesNotContain(original, game.Services.Stack.GetAll());
            Assert.Equal(ZoneType.Stack, card.Zone);
            Assert.Null(game.Game.LastKnown(named));

            var fork = Copy(game.Game, selected);

            Assert.False(fork.State.IsComplete);
            if (stacked)
                Assert.Equal(StackCopyReason.UnmappedOperand, Assert.Single(fork.State.StackCopyIssues).Reasons);
            else
                Assert.Equal(StackCopyReason.UnmappedOperand, Assert.Single(fork.State.OccurrenceIssues).Reasons);
            Assert.Equal(0, fork.Game.Services.Triggers.PendingCount);
            Assert.Equal(other.Id, Assert.IsType<Spell>(Assert.Single(fork.Game.Services.Stack.GetAll())).Id);
        }

        Assert.Equal(5, game.Game.LastKnown(named)!.CastSpellPower);
        var departed = Copy(game.Game, game.Services.Stack);
        await Resolve(departed);
        Assert.Equal(25, departed.Game.Players[3].LifeTotal);
    }

    [Fact]
    public async Task ACopyOfTheSpellCannotStandInForItsOriginalInAFork()
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster);
        await BorrowAsync(game, caster);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!);
        var copySpell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copySpell.IsCopy);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);

        using var empty = new TestGame();
        OntoTheStack.Put(empty.Services.Stack, copySpell, events: null);
        var fork = Copy(game.Game, empty.Services.Stack);

        Assert.False(fork.State.IsComplete);
        Assert.Equal(0, fork.Game.Services.Triggers.PendingCount);
        Assert.True(Assert.IsType<Spell>(fork.Game.Services.Stack.Top).IsCopy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoFiringsUseSeparateIncarnationsWhenTheCardIsRecastByAnotherPlayer(bool counterSecondCast)
    {
        using var game = Table();
        var first = game.Players[3];
        var second = game.Carol;
        AddReader(game, first);
        AddReader(game, second);
        var card = await BorrowAsync(game, first, "Faerie Mastermind");
        var firstRef = card.Ref;
        Fx.Counter(game.Services.Stack, Assert.IsType<Spell>(game.Services.Stack.Top));
        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);

        game.SetTurn(second);
        for (var i = 0; i < 3; i++) game.Place(second, "Forest", ZoneType.Hand);
        await CastFromExile(game, second, card);
        var secondRef = card.Ref;
        Assert.NotEqual(firstRef, secondRef);
        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Concat(game.Services.Stack.GetAll().OfType<TriggeredAbility>()).ToArray();
        Assert.Equal(2, firings.Length);
        Assert.Contains(firings, f => f.TriggeringObject?.Object == firstRef && f.Firing.CastSpell?.Controller == first);
        Assert.Contains(firings, f => f.TriggeringObject?.Object == secondRef && f.Firing.CastSpell?.Controller == second);
        if (counterSecondCast)
        {
            Fx.Counter(game.Services.Stack, Assert.IsType<Spell>(game.Services.Stack.Top));
            Assert.Equal(secondRef, card.Memory!.LatestCast(card.InstanceId)!.Ref);
        }

        var fork = Copy(game.Game, game.Services.Stack);
        await Resolve(fork);
        await game.ResolveAsync();

        Assert.Equal(25, first.LifeTotal);
        Assert.Equal(23, second.LifeTotal);
        Assert.Equal(25, fork.Game.Players[3].LifeTotal);
        Assert.Equal(23, fork.Game.Players[2].LifeTotal);
        Assert.Equal(5, game.Game.LastKnown(firstRef)!.CastSpellPower);
        Assert.Equal(3, game.Game.LastKnown(secondRef)!.CastSpellPower);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFaceDownCastReadsItsStackFaceEvenAfterTheCardIsRevealed(bool countered)
    {
        using var game = Table();
        AddReader(game, game.Alice);
        game.SetTurn(game.Alice);
        var card = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        card.SetPrintedPowerToughness(6, 6);
        card.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(card, game.Alice));
        game.AddMana(game.Alice, "3");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: FaceDownCastCost.Of(card))));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        if (countered) Fx.Counter(game.Services.Stack, spell);

        await game.ResolveAsync();

        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(2, game.Game.LastKnown(spell.SourceObject!.Value)!.CastSpellPower);
        if (countered)
        {
            Assert.False(card.IsFaceDown);
            Assert.Equal(6, card.PowerAsSpell(game.Alice));
        }
    }

    [Fact]
    public async Task TwoMovesFreezeBeforeEitherMemberChangesTheHand()
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster);
        var card = await BorrowAsync(game, caster);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var refOnStack = card.Ref;
        var incoming = game.Place(caster, "Swamp", ZoneType.Graveyard);

        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(incoming, ZoneType.Graveyard, ZoneType.Hand);
            Fx.Counter(game.Services.Stack, spell);
        }

        Assert.Equal(6, caster.Zones.Hand.Count);
        Assert.Equal(5, game.Game.LastKnown(refOnStack)!.CastSpellPower);
        await game.ResolveAsync();
        Assert.Equal(25, caster.LifeTotal);
    }

    [Fact]
    public async Task TheDirectZoneSetterFreezesBeforeItsIncarnationChanges()
    {
        using var game = Table();
        var caster = game.Players[3];
        AddReader(game, caster);
        var card = await BorrowAsync(game, caster);
        var refOnStack = card.Ref;

        Assert.IsType<Spell>(game.Services.Stack.Pop());
        card.ChangeZone(ZoneType.None, enchant: null);
        Fx.DrawCardsForTests(caster, 1);
        card.SetPrintedPowerToughness(9, 9);
        Assert.Equal(5, game.Game.LastKnown(refOnStack)!.CastSpellPower);
        await game.ResolveAsync();
        Assert.Equal(25, caster.LifeTotal);
    }

    [Fact]
    public async Task ARegularDrawTriggerDoesNotTrackThePowerOfItsSpell()
    {
        using var game = Table();
        var caster = game.Players[3];
        game.Place(caster, "Beast Whisperer");
        var card = await BorrowAsync(game, caster);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Null(firing.Firing.CastSpell);
        Assert.Null(firing.TriggeringObject);

        Fx.Counter(game.Services.Stack, spell);
        Assert.Null(game.Game.LastKnown(spell.SourceObject!.Value)!.CastSpellPower);
        await game.ResolveAsync();
        Assert.Equal(6, caster.Zones.Hand.Count);
    }

    private static TestGame Table() => new(carol: new(), dave: new(Deck: ["Island", "Island", "Island", "Island"]));

    private static void AddReader(TestGame game, Player caster, bool drawFirst = false)
    {
        var bearer = (Permanent)game.Game.CreateCard(caster, "Elvish Mystic");
        CastSpellPowerProbe.Attach(bearer, caster, drawFirst);
        game.Place(caster, bearer);
    }

    private static async Task<Permanent> BorrowAsync(TestGame game, Player caster, string name = "Grizzly Bears")
    {
        game.SetTurn(caster);
        for (var i = 0; i < 5; i++) game.Place(caster, "Forest", ZoneType.Hand);
        var card = (Permanent)game.Place(game.Bob, name, ZoneType.Exile);
        CastSpellPowerProbe.UseHandSize(card);
        await CastFromExile(game, caster, card);
        return card;
    }

    private static async Task CastFromExile(TestGame game, Player caster, Permanent card)
    {
        card.GrantRuntimeExileCast(caster, PermittedCastPrice.WithoutPayingItsManaCost);
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("Borrowed spell", card.RuntimeExileCastCost!))));
    }

    private static SandboxGame Copy(Majik.Core.Game.Game game, Majik.Core.Stack.Stack stack) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static async Task Resolve(SandboxGame copy)
    {
        Assert.True(copy.State.IsComplete);
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
    }
}
