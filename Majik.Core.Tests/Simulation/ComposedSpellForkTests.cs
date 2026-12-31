using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

[Trait("Category", "Guard")]
public sealed class ComposedSpellForkTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ASpellCopyGivesItsTokenThePrintedMaxSpeedAbility(bool departed, bool triggered)
    {
        using var game = new TestGame(carol: new());
        var name = triggered ? "Risen Necroregent" : "Walking Sarcophagus";
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, triggered ? "4B" : "2");
        Assert.True(await game.CastAsync(game.Alice, card));
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        SpeedRules.Change(game.Alice, 4);
        SpeedRules.Change(game.Bob, 3);
        SpellCopier.RetainCast(original);
        if (departed) Assert.True(OracleSpellBinder.CounterSpell(stack, original));
        SpellCopier.PushCopyOfTopSpell(stack, original, game.Bob);
        var fork = StackForkKnownGapsTests.Fork(game.Game);
        Assert.True(fork.State.IsComplete);

        await game.ResolveAsync();
        await CheckToken(game.Game, game.Bob, game.ResolveAsync);
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync();
            await CheckToken(fork.Game, fork.State.PlayerFor(game.Bob), () => fork.Driver.PriorityRoundAsync());
        }

        async Task CheckToken(Majik.Core.Game.Game live, Majik.Core.Players.Player controller, Func<Task> resolve)
        {
            var token = Assert.Single(controller.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken && p.Name == name);
            Assert.True(token.HasEffectiveKeyword(SpeedRules.MaxSpeed));
            Assert.Single(token.Abilities.OfType<ConditionalSelfGrant>(), SpeedRules.IsMaxSpeedGrant);
            if (triggered)
            {
                EndStep();
                Assert.Equal(0, live.Services.Triggers.PendingCount);
                SpeedRules.Change(controller, 1);
                EndStep();
                Assert.Equal(1, live.Services.Triggers.PendingCount);
                live.Services.Triggers.PutPendingTriggersOnStack(controller);
                await resolve();
                var zombie = Assert.Single(controller.Zones.Battlefield.CardsView.OfType<Permanent>(),
                    p => p.IsToken && p != token);
                Assert.Equal((2, 2), (zombie.GetEffectivePower(), zombie.GetEffectiveToughness()));
            }
            else
            {
                Assert.Equal((2, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                SpeedRules.Change(controller, 1);
                Assert.Equal((3, 3), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            }

            void EndStep() => live.Services.Triggers.EvaluateTriggers(new StepStartedEvent(StepStateType.End, controller));
        }
    }

    [Theory]
    [InlineData(false, "Essence Scatter", true)]
    [InlineData(true, "Essence Scatter", true)]
    [InlineData(false, "Negate", false)]
    [InlineData(true, "Negate", false)]
    public async Task RetainedGristCopyKeepsItsOffBattlefieldCharacteristics(bool departed, string counter, bool legal)
    {
        using var game = new TestGame(carol: new());
        var grist = game.Place(game.Alice, "Grist, the Hunger Tide", ZoneType.Hand);
        game.AddMana(game.Alice, "1BG");
        Assert.True(await game.CastAsync(game.Alice, grist));
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        SpellCopier.RetainCast(original);
        using (game.Game.EnterScope())
        {
            if (departed) Assert.True(OracleSpellBinder.CounterSpell(stack, original));
            SpellCopier.PushCopyOfTopSpell(stack, original, game.Alice);
        }

        var copy = Assert.IsType<Spell>(stack.Top);
        var fork = StackForkKnownGapsTests.Fork(game.Game);
        var nested = StackForkKnownGapsTests.Fork(fork.Game);
        var local = Assert.IsType<Spell>(nested.State.Stack!.Top);
        Assert.NotSame(copy.Card, local.Card);

        var counterspell = game.Place(game.Bob, counter, ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        Assert.Equal(legal, await game.CastAsync(game.Bob, counterspell, copy));
        foreach (var spell in new[] { copy, local })
        {
            var card = Assert.IsAssignableFrom<Permanent>(spell.Card);
            Assert.True(CurrentCharacteristics.HasType(card, CardType.Creature));
            Assert.True(CurrentCharacteristics.HasType(card, CardType.Planeswalker));
            Assert.True(CurrentCharacteristics.HasSubtype(card, CardSubtype.Insect));
            Assert.Equal(1, card.PowerAsSpell(spell.Controller));
            Assert.Equal(1, card.OffBattlefieldToughness);
        }
        Assert.True(fork.State.IsComplete);
        Assert.True(nested.State.IsComplete);

        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context());
        if (!legal)
        {
            var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsToken);
            Assert.True(CurrentCharacteristics.IsPlaneswalkerOnBattlefield(token));
            Assert.False(CurrentCharacteristics.IsCreatureOnBattlefield(token));
            Assert.False(CurrentCharacteristics.HasSubtype(token, CardSubtype.Insect));
        }
    }

    [Fact]
    public void RetainedWholeSpellCopiesMatchPlainCopiesAcrossImplementedCards()
    {
        foreach (var name in ImplementedCardNames.All)
        {
            if (EmbeddedCardRepository.Shared.GetByName(name) is null) continue;
            using var game = new TestGame();
            using var scope = game.Game.EnterScope();
            var card = (Card)game.Game.CreateCard(game.Alice, name);
            // Lands are never spells. A split spell always has a selected half or both halves.
            if (CurrentCharacteristics.HasType(card, CardType.Land) || card.SplitSpec is not null) continue;
            var original = game.PushSpell(game.Alice, card);
            original.SourceObject ??= card.Ref;
            var stack = game.Services.Stack;
            SpellCopier.PushCopyOfTopSpell(stack, original);
            var plain = Assert.IsType<Spell>(stack.Top);
            SpellCopier.RetainCast(original);
            SpellCopier.PushCopyOfTopSpell(stack, original);
            var retained = Assert.IsType<Spell>(stack.Top);

            Assert.NotSame(plain.Card, retained.Card);
            Assert.Equal(Shape(plain), Shape(retained));
        }

        static string[] Shape(Spell spell)
        {
            var card = spell.Card;
            var permanent = card as Permanent;
            return
            [
                card.Name, card.ManaCost, $"Mana value: {SpellManaValue.Of(spell)}",
                $"Types: {string.Join(",", CurrentCharacteristics.Types(card).Order())}",
                $"Subtypes: {string.Join(",", CurrentCharacteristics.Subtypes(card).Order())}",
                $"Supertypes: {string.Join(",", card.Supertypes.Order())}",
                $"Colors: {string.Join(",", CardColors.GetColors(card).Order())}",
                $"Creature: {card is Creature}", $"Permanent: {permanent is not null}",
                $"Size: {permanent?.CardPowerAndToughness()}",
                $"Spell power: {permanent?.PowerAsSpell(spell.Controller)}",
                $"Off-battlefield toughness: {(card as Card)?.OffBattlefieldToughness}",
                $"Keywords: {string.Join(",", card.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>().Select(k => (k.Keyword, k.Arg)).Distinct().Order())}",
            ];
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SternScoldingCanCounterACopyOfARetainedCreatureSpell(bool departed)
    {
        using var game = new TestGame(carol: new());
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        Assert.True(await game.CastAsync(game.Alice, bears));
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        SpellCopier.RetainCast(original);
        using (game.Game.EnterScope())
        {
            if (departed) Assert.True(OracleSpellBinder.CounterSpell(stack, original));
            SpellCopier.PushCopyOfTopSpell(stack, original, game.Alice);
        }

        var copy = Assert.IsType<Spell>(stack.Top);
        var scolding = game.Place(game.Bob, "Stern Scolding", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        Assert.True(await game.CastAsync(game.Bob, scolding, copy));
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context());
        Assert.DoesNotContain(copy, stack.GetAll());
        Assert.Same(departed ? null : original, stack.Top);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedTarmogoyfCopyReadsItsOwnGamesGraveyards(bool departed)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var stone = game.Place(game.Bob, "Mind Stone");
        var goyf = game.Place(game.Alice, "Tarmogoyf", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        Assert.True(await game.CastAsync(game.Alice, goyf));
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        SpellCopier.RetainCast(original);
        using (game.Game.EnterScope())
        {
            if (departed) Assert.True(OracleSpellBinder.CounterSpell(stack, original));
            SpellCopier.PushCopyOfTopSpell(stack, original, game.Alice);
        }

        var copy = Assert.IsType<Spell>(stack.Top);
        var creature = Assert.IsAssignableFrom<Creature>(copy.Card);
        Assert.Equal((3, 4), creature.CardPowerAndToughness());
        Assert.Equal(3, creature.PowerAsSpell(game.Alice));

        var fork = StackForkKnownGapsTests.Fork(game.Game);
        Assert.True(fork.State.IsComplete);
        var local = Assert.IsType<Spell>(fork.State.Stack!.Top);
        var localCreature = Assert.IsAssignableFrom<Creature>(local.Card);
        Assert.NotSame(creature, localCreature);
        Assert.Equal((3, 4), localCreature.CardPowerAndToughness());

        var localBob = fork.Game.Players[1];
        var localStone = Assert.Single(localBob.Zones.Battlefield.GetCards(), c => c.InstanceId == stone.InstanceId);
        using (fork.Game.EnterScope())
            fork.Game.Services.Zones.MoveCard(localStone, ZoneType.Battlefield, ZoneType.Graveyard, localBob);
        Assert.Equal((4, 5), localCreature.CardPowerAndToughness());
        Assert.Equal(4, localCreature.PowerAsSpell(local.Controller));
        Assert.Equal((3, 4), creature.CardPowerAndToughness());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainingAModalBackSpellKeepsItsFaceAndTargetLegality(bool departed)
    {
        using var game = new TestGame(carol: new());
        var birgi = game.Place(game.Alice, "Birgi, God of Storytelling", ZoneType.Hand);
        game.AddMana(game.Alice, "4R");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(birgi, [], MdfcBackFace: true)));
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        var announcedCost = original.Card.ManaCost;
        SpellCopier.RetainCast(original);
        using (game.Game.EnterScope())
        {
            if (departed) Assert.True(OracleSpellBinder.CounterSpell(stack, original));
            SpellCopier.PushCopyOfTopSpell(stack, original, game.Alice);
        }

        var copy = Assert.IsType<Spell>(stack.Top);
        Assert.Equal("Harnfel, Horn of Bounty", copy.Card.Name);
        Assert.Equal(announcedCost, copy.Card.ManaCost);
        Assert.True(copy.Card.HasType(CardType.Artifact));
        Assert.False(copy.Card.HasType(CardType.Creature));

        var scatter = game.Place(game.Bob, "Essence Scatter", ZoneType.Hand);
        var negate = game.Place(game.Bob, "Negate", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.False(await game.CastAsync(game.Bob, scatter, copy));
        Assert.True(await game.CastAsync(game.Bob, negate, copy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FusedCopy_KeepsOneRetargetAndTheOtherTargetsOldIncarnation(bool retainCast)
    {
        using var live = new TestGame(carol: new());
        var wear = live.Place(live.Alice, "Wear // Tear", ZoneType.Hand);
        var twincast = live.Place(live.Bob, "Twincast", ZoneType.Hand);
        var artifact = live.Place(live.Bob, "Mind Stone");
        var replacement = live.Place(live.Carol, "Ornithopter");
        var enchantment = live.Place(live.Carol, "Blood Moon");
        live.AddMana(live.Alice, "1RW");
        live.Script(live.Alice).QueueModes(0, 1);
        live.Script(live.Alice).QueueTargets([artifact]);
        live.Script(live.Alice).QueueTargets([enchantment]);
        var fuse = new SplitCardCastCost(Majik.Core.Game.SplitCards.For(wear)!, fused: true);
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(wear, [], AlternativeCost: fuse)),
            string.Join("; ", live.Script(live.Alice).ActionsReversed));
        var stack = live.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        if (retainCast) SpellCopier.RetainCast(original);
        live.AddMana(live.Bob, "UU");
        Assert.True(await live.CastAsync(live.Bob, twincast, original));
        live.Script(live.Bob).QueueTargets([replacement]);
        live.Script(live.Bob).QueueTargets([]);
        await live.Services.Resolver.ResolveTopAsync(stack, live.Script, live.Context());

        var copy = Assert.IsType<Spell>(stack.Top);
        Assert.True(copy.IsCopy);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Same(live.Bob, copy.Controller);
        // CR 707.10: a split half keeps its values from the cast, asked for or not.
        Assert.NotNull(copy.RetainedCopyValues);
        Assert.Equal(new object[] { replacement, enchantment }, copy.ChosenTargets);
        Assert.Equal(new object[] { artifact, enchantment }, original.ChosenTargets);
        live.Leave(enchantment, ZoneType.Exile);
        live.Services.Zones.MoveCard(enchantment, ZoneType.Exile, ZoneType.Battlefield, live.Carol);
        Assert.True(stack.Remove(original));
        live.Services.Zones.MoveCard(wear, ZoneType.Stack, ZoneType.Graveyard, live.Alice);

        // CR 400.7, 608.2b, 702.102d, 707.10: copy choices survive the original;
        // the second half can't destroy a new object.
        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            var restored = Assert.IsType<Spell>(branch.Game.Services.Stack.Top);
            Assert.Equal(copy.Id, restored.Id);
            Assert.Equal(stack.TopEntryId, branch.Game.Services.Stack.TopEntryId);
            Assert.NotNull(copy.Program);
            Assert.Same(copy.Program, restored.Program);
            Assert.Same(branch.Game.Players[1], restored.Controller);
            Assert.True(restored.IsTargetLegal(0));
            Assert.False(restored.IsTargetLegal(1));
            Assert.NotSame(copy.RetargetRequests, restored.RetargetRequests);
            Assert.Empty(GameGraph.Of(restored.RetargetRequests).SharedWith(GameGraph.Of(live.Game)));
            await Continue(branch);
            Assert.Equal(ZoneType.Graveyard, branch.State.CardMap[replacement.InstanceId].Zone);
            Assert.Equal(ZoneType.Battlefield, branch.State.CardMap[artifact.InstanceId].Zone);
            Assert.Equal(ZoneType.Battlefield, branch.State.CardMap[enchantment.InstanceId].Zone);
            Assert.Equal(ZoneType.Graveyard, branch.State.CardMap[wear.InstanceId].Zone);
        }

        Assert.Equal(ZoneType.Battlefield, replacement.Zone);
        await live.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, replacement.Zone);
        Assert.Equal(ZoneType.Battlefield, enchantment.Zone);
    }

    [Fact]
    public async Task AdventureOriginal_GrantsTheForkCasterTheCreatureFaceFromExile()
    {
        using var live = new TestGame(carol: new());
        var giant = live.Place(live.Alice, "Bonecrusher Giant", ZoneType.Hand);
        live.AddMana(live.Alice, "1R");
        live.Script(live.Alice).QueueTargets([live.Carol]);
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!))));

        // CR 716.3d: exiling the Adventure also grants permission to cast the creature.
        var fork = StackForkKnownGapsTests.Fork(live.Game);
        await Continue(fork);
        var exiled = Assert.IsAssignableFrom<Card>(fork.State.CardMap[giant.InstanceId]);
        Assert.Equal(ZoneType.Exile, exiled.Zone);
        Assert.Same(fork.State.PlayerFor(live.Alice), exiled.RuntimeExileCastAllowedCaster);
        Assert.Equal(ZoneType.Stack, giant.Zone);
        Assert.Null(giant.RuntimeExileCastAllowedCaster);
        await live.ResolveAsync();
        Assert.Same(live.Alice, giant.RuntimeExileCastAllowedCaster);
        Assert.Equal(giant.RuntimeExileCastCost, exiled.RuntimeExileCastCost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdventureCopyOfCopy_UsesSelectedFaceAfterOriginalExiles(bool retainCast)
    {
        using var live = new TestGame(carol: new());
        live.Game.ObserveCard = static (card, _) => new Observation(card.Name);
        var giant = live.Place(live.Alice, "Bonecrusher Giant", ZoneType.Hand);
        live.AddMana(live.Alice, "1R");
        live.Script(live.Alice).QueueTargets([live.Carol]);
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!))));
        var stack = live.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        if (retainCast) SpellCopier.RetainCast(original);
        SpellCopier.PushCopyOfTopSpell(stack, original, live.Bob);
        var first = Assert.IsType<Spell>(stack.Top);
        SpellCopier.PushCopyOfTopSpell(stack, first, live.Carol);
        var second = Assert.IsType<Spell>(stack.Top);

        // CR 716.3d: only the card can exile to take the Adventure.
        Assert.True(stack.Remove(original));
        live.Services.Zones.MoveCard(giant, ZoneType.Stack, ZoneType.Exile, live.Alice);
        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var copies = fork.Game.Services.Stack.GetAll().Cast<Spell>().ToArray();
        Assert.Equal(new[] { first.Id, second.Id }, copies.Select(s => s.Id));
        var appearance = Assert.IsType<Observation>(first.CopiedAppearance);
        Assert.Equal("Stomp", appearance.Name);
        Assert.All(copies, copy =>
        {
            Assert.Same(appearance, copy.CopiedAppearance);
            if (retainCast) Assert.Equal("Stomp", copy.Card.Name);
        });
        await Continue(fork);

        Assert.Equal(16, fork.State.PlayerFor(live.Carol).LifeTotal);
        Assert.Equal(ZoneType.Exile, fork.State.CardMap[giant.InstanceId].Zone);
        Assert.Equal(20, live.Carol.LifeTotal);
    }

    [Theory]
    [InlineData("Grizzly Bears", "1G", false)]
    [InlineData("Pacifism", "1W", true)]
    public async Task PermanentCopy_EntersAsOneTokenUnderTheCopyController(string name, string mana, bool aura)
    {
        using var live = new TestGame(carol: new());
        var target = (Permanent)live.Place(live.Carol, "Hill Giant");
        var card = live.Place(live.Alice, name, ZoneType.Hand);
        live.AddMana(live.Alice, mana);
        Assert.True(await live.CastAsync(live.Alice, card, aura ? [target] : []));
        var stack = live.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        SpellCopier.PushCopyOfTopSpell(stack, original, live.Bob);

        // CR 608.3, 707.10 and 111.12: both spells resolve; only the copy becomes a token.
        var fork = StackForkKnownGapsTests.Fork(live.Game);
        Assert.Empty(GameGraph.Of(fork.Game).SharedWith(GameGraph.Of(live.Game)));
        await Continue(fork);
        var token = Assert.IsAssignableFrom<Permanent>(Assert.Single(fork.State.PlayerFor(live.Bob)
            .Zones.Battlefield.GetCards(), c => c.Name == name));
        Assert.True(token.IsToken);
        Assert.Same(fork.State.PlayerFor(live.Bob), token.Controller);
        Assert.False(((Permanent)fork.State.CardMap[card.InstanceId]).IsToken);
        Assert.Equal(ZoneType.Battlefield, fork.State.CardMap[card.InstanceId].Zone);
        if (aura)
            Assert.Same(fork.State.CardMap[target.InstanceId], token.Enchanted);
        Assert.Equal(ZoneType.Stack, card.Zone);
    }

    [Fact]
    public async Task SplitRightHalf_UsesOnlyItsOwnEffect()
    {
        using var live = new TestGame(carol: new());
        var wear = live.Place(live.Alice, "Wear // Tear", ZoneType.Hand);
        var artifact = live.Place(live.Bob, "Mind Stone");
        var enchantment = live.Place(live.Carol, "Blood Moon");
        live.AddMana(live.Alice, "W");
        live.Script(live.Alice).QueueTargets([enchantment]);
        var tear = new SplitCardCastCost(Majik.Core.Game.SplitCards.For(wear)!, fused: false);
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(wear, [], AlternativeCost: tear)));

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        Assert.Equal("Tear", Assert.IsType<Spell>(fork.Game.Services.Stack.Top).Card.Name);
        await Continue(fork);
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[enchantment.InstanceId].Zone);
        Assert.Equal(ZoneType.Battlefield, fork.State.CardMap[artifact.InstanceId].Zone);
    }

    [Fact]
    public async Task ModalBack_EntersAsTheFaceThatWasCast()
    {
        using var live = new TestGame(carol: new());
        var birgi = live.Place(live.Alice, "Birgi, God of Storytelling", ZoneType.Hand);
        live.AddMana(live.Alice, "4R");
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(birgi, [], MdfcBackFace: true)));

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        await Continue(fork);
        const string back = "Harnfel, Horn of Bounty";
        Assert.Contains(fork.State.PlayerFor(live.Alice).Zones.Battlefield.GetCards(), card => card.Name == back);
        Assert.DoesNotContain(live.Alice.Zones.Battlefield.GetCards(), card => card.Name == back);
    }

    private sealed record Observation(string Name) : ICardObservation;

    private static async Task Continue(SandboxGame branch)
    {
        Assert.Empty(branch.State.StackCopyIssues);
        using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
        Assert.True(branch.Game.Services.Stack.IsEmpty);
    }
}
