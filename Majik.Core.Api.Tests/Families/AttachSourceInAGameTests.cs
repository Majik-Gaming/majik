using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachSourceInAGameTests
{
    [Fact]
    public async Task CelebrationRejectsTheWrongControllersTargetsWithoutAnIllegalAnswer()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Bespoke Battlegarb")!;
        var reading = Assert.Single(PrintedLines.Of(card).Select(line => new TriggeredLineFamily().Read(card, line))
            .OfType<LineReading>(), line => line.Parameters.Contains("Celebration", StringComparison.Ordinal));
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        var mutant = Assert.Single(runner.Mutations(reading).OfType<LineReading>(), line =>
            line.Parameters.Contains("target creature an opponent controls", StringComparison.Ordinal));
        Assert.True(await runner.Kills(reading, mutant));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task StolenBatAttachesToTheCreatureItsTriggerChose(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = WithGeneratedCard("Baseball Bat");
        game.Place(game.Alice, "Glorious Anthem");
        var decoy = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var owner = seats == 2 ? game.Alice : game.Carol;
        var bat = (Permanent)game.Place(owner, "Baseball Bat", ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bat, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        game.Script(game.Alice).QueueTargets([chosen]);
        Assert.True(await StackWaiting(game));

        bat.ChangeController(game.Bob);
        await game.ResolveAsync();

        Assert.Same(chosen, bat.AttachedTo);
        Assert.Contains(bat, chosen.Attachments);
        Assert.Empty(decoy.Attachments);
        Assert.Same(owner, bat.Owner);
        Assert.Same(game.Bob, bat.Controller);
        Assert.Equal(4, chosen.GetEffectivePower());
        Assert.Equal(3, decoy.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task LegendaryEntryOffersYesOrNoAndMovesOnlyToThatEntrant(int seats, bool accept)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = WithGeneratedCard("Hero's Blade");
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Alice, "Hero's Blade");
        blade.AttachTo(old);
        var was = blade.Timestamp;
        game.Script(game.Alice).OtherTargets = _ => throw new InvalidOperationException("The entrant was never targeted.");
        game.Script(game.Alice).QueueYesNo(accept);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Isamaru, Hound of Konda");
        await game.ResolveAsync();

        Assert.Same(accept ? entrant : old, blade.AttachedTo);
        Assert.Equal(accept, blade.Timestamp != was);
        Assert.Equal(accept ? 5 : 2, entrant.GetEffectivePower());
        Assert.Equal(accept ? 2 : 5, old.GetEffectivePower());
    }

    [Fact]
    public async Task UntargetedMoveMayReachAnOpponentsHexproofWarrior()
    {
        using var game = WithGeneratedCard("Obsidian Battle-Axe");
        var axe = (Permanent)game.Place(game.Alice, "Obsidian Battle-Axe");
        var foe = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Hexproof Warrior", "", 2, 2)
            .WithSubtype(CardSubtype.Warrior).WithKeyword("Hexproof").Build(), game.Bob);
        game.Script(game.Alice).QueueYesNo(true);
        await game.EnterAsync(game.Bob, foe);
        await game.ResolveAsync();

        Assert.Same(foe, axe.AttachedTo);
        Assert.Same(game.Alice, axe.Controller);
        Assert.Same(game.Bob, foe.Controller);
    }

    [Fact]
    public async Task OpposingEntrantsCanWearTheBonusesAndEquipCanBringTheGearBack()
    {
        using var game = new TestGame();
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var cloak = (Permanent)game.Place(game.Alice, "Cloak and Dagger");
        var axe = (Permanent)game.Place(game.Alice, "Obsidian Battle-Axe");
        var faith = (Permanent)game.Place(game.Alice, "Shielded by Faith");
        faith.AttachTo(old);
        for (var i = 0; i < 3; i++) game.Script(game.Alice).QueueYesNo(true);
        var entrant = (Permanent)await game.EnterAsync(game.Bob, "Universal Automaton");
        await game.ResolveAsync();

        Assert.Equal(5, entrant.GetEffectivePower());
        Assert.True(CombatAbilities.HasIndestructible(entrant));
        Assert.All(new[] { cloak, axe, faith }, attachment =>
        {
            Assert.Same(entrant, attachment.AttachedTo);
            Assert.Same(game.Alice, attachment.Controller);
        });

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "6");
        // Cloak and Dagger gives the host shroud, so equip it last (CR 702.18a).
        foreach (var equipment in new[] { axe, cloak })
        {
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(equipment.Abilities.OfType<EquipActivatedAbility>()), old));
            await game.ResolveAsync();
            Assert.Same(old, equipment.AttachedTo);
        }
        Assert.Equal(1, entrant.GetEffectivePower());
        Assert.Equal(6, old.GetEffectivePower());
        Assert.Same(faith, Assert.Single(entrant.Attachments));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttachmentsFollowTheirOwnerAndLoseABearerWhoLeaves(bool attachmentOwnerLeaves)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var owner = attachmentOwnerLeaves ? game.Carol : game.Alice;
        var equipment = (Permanent)game.Place(owner, "Obsidian Battle-Axe");
        var aura = (Permanent)game.Place(owner, "Shielded by Faith");
        equipment.ChangeController(game.Alice);
        aura.ChangeController(game.Alice);
        equipment.AttachTo(host);
        aura.AttachTo(host);
        Assert.Equal(4, host.GetEffectivePower());
        Assert.True(CombatAbilities.HasIndestructible(host));

        var concession = game.Game.ConcedeWhenNextChecked(attachmentOwnerLeaves ? owner : game.Bob);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        if (attachmentOwnerLeaves)
        {
            Assert.False(equipment.IsPresentOnBattlefield);
            Assert.False(aura.IsPresentOnBattlefield);
            Assert.Empty(host.Attachments);
            Assert.Equal(2, host.GetEffectivePower());
            Assert.False(CombatAbilities.HasIndestructible(host));
        }
        else
        {
            Assert.False(host.IsPresentOnBattlefield);
            Assert.True(equipment.IsPresentOnBattlefield);
            Assert.Null(equipment.AttachedTo);
            Assert.Contains(aura, game.Alice.Zones.Graveyard.CardsView);
        }
    }

    [Fact]
    public async Task AStackedTriggerCannotAttachToAnEntrantWhoseOwnerLeaves()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Alice, "Obsidian Battle-Axe");
        equipment.AttachTo(old);
        var entrant = (Permanent)game.Place(game.Carol, "Universal Automaton", ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(entrant, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        Assert.True(await StackWaiting(game));
        game.Script(game.Alice).QueueYesNo(true);

        var departure = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        Assert.False(entrant.IsPresentOnBattlefield);
        Assert.Same(old, equipment.AttachedTo);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
    }

    [Fact]
    public async Task CopyOfTheTriggerMovesTheSameEquipmentToTheSameEntrant()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = WithGeneratedCard("Hero's Blade");
        var blade = (Permanent)game.Place(game.Alice, "Hero's Blade");
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Isamaru, Hound of Konda");
        Assert.True(await StackWaiting(game));

        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        using (game.Game.EnterScope())
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Alice, game.Services.EventBus);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();

        Assert.Same(entrant, blade.AttachedTo);
        Assert.Same(blade, Assert.Single(entrant.Attachments));
    }

    [Fact]
    public async Task CopyOfThePermanentMovesWithoutMovingTheOriginal()
    {
        using var game = WithGeneratedCard("Baseball Bat");
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bat = (Permanent)game.Place(game.Alice, "Baseball Bat");
        bat.AttachTo(old);
        var stamp = bat.Timestamp;
        game.Script(game.Alice).QueueTargets([chosen]);

        var copy = await DeckCardBehaviour.BuildContextAurasInAGameTests.CopyToken(game, bat);

        Assert.Same(chosen, copy.AttachedTo);
        Assert.Same(bat, Assert.Single(old.Attachments));
        Assert.Equal(stamp, bat.Timestamp);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EquipChoosesOnceEvenIfTheEquipmentIsStolen(bool stealTarget)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        equipment.AttachTo(old);
        game.AddMana(game.Alice, "{1}");
        var equip = Assert.Single(equipment.Abilities.OfType<EquipActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, equip, chosen));
        equipment.ChangeController(game.Bob);
        if (stealTarget) chosen.ChangeController(game.Bob);
        var stamp = equipment.Timestamp;
        await game.ResolveAsync();

        Assert.Same(stealTarget ? old : chosen, equipment.AttachedTo);
        Assert.Equal(stealTarget, equipment.Timestamp == stamp);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IllegalMoveKeepsTheOldBearer(bool blinkSource)
    {
        using var game = WithGeneratedCard("Baseball Bat");
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bat = (Permanent)await game.EnterAsync(game.Alice, "Baseball Bat");
        bat.AttachTo(old);
        game.Script(game.Alice).QueueTargets([chosen]);
        Assert.True(await StackWaiting(game));

        if (blinkSource)
        {
            game.Leave(bat, ZoneType.Exile);
            await game.EnterAsync(game.Alice, bat);
            // The new Bat has its own trigger; remove that firing so the old one is tested on its own.
            game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0));
        }
        else
            chosen.AddAbility(new ProtectionAbility("artifacts"));
        var stamp = bat.Timestamp;
        await game.ResolveAsync();

        Assert.Same(blinkSource ? null : old, bat.AttachedTo);
        Assert.Equal(stamp, bat.Timestamp);
        Assert.Empty(chosen.Attachments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhasingEitherParticipantKeepsTheOldAttachment(bool phaseSource)
    {
        using var game = WithGeneratedCard("Baseball Bat");
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bat = (Permanent)await game.EnterAsync(game.Alice, "Baseball Bat");
        bat.AttachTo(old);
        game.Script(game.Alice).QueueTargets([chosen]);
        Assert.True(await StackWaiting(game));

        var phased = phaseSource ? bat : chosen;
        PhaseGroups.Apply([phased], []);
        var stamp = bat.Timestamp;
        await game.ResolveAsync();
        PhaseGroups.Apply([], [phased]);

        Assert.Same(old, bat.AttachedTo);
        Assert.Empty(chosen.Attachments);
        Assert.Equal(stamp, bat.Timestamp);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ConvertedEquipmentCastsAttachesAndMovesItsBonus(int seats, bool maul)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var name = maul ? "Maul of the Skyclaves" : "Sai of the Shinobi";
        var equipment = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, maul ? "{2}{W}" : "{1}");
        if (maul) game.Script(game.Alice).QueueTargets([first]);
        Assert.True(await game.CastAsync(game.Alice, equipment));
        await game.ResolveAsync();
        if (!maul)
        {
            Assert.Null(equipment.AttachedTo);
            game.Script(game.Alice).QueueYesNo(true);
            first = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
            await game.ResolveAsync();
        }
        var next = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Assert.Same(first, equipment.AttachedTo);
        Assert.Equal(maul ? 4 : 3, first.GetEffectivePower());
        Assert.Equal(maul, CombatAbilities.HasFlying(first));
        Assert.Equal(maul, CombatAbilities.HasFirstStrike(first));

        var equip = Assert.Single(equipment.Abilities.OfType<EquipActivatedAbility>());
        game.AddMana(game.Alice, maul ? "{2}{W}{W}" : "{2}");
        Assert.True(await game.ActivateAsync(game.Alice, equip, next));
        await game.ResolveAsync();

        Assert.Same(next, equipment.AttachedTo);
        Assert.Equal(2, first.GetEffectivePower());
        Assert.False(CombatAbilities.HasFlying(first));
        Assert.False(CombatAbilities.HasFirstStrike(first));
        Assert.Equal(maul ? 4 : 3, next.GetEffectivePower());
        Assert.Equal(maul, CombatAbilities.HasFlying(next));
        Assert.Equal(maul, CombatAbilities.HasFirstStrike(next));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WingsMoveOnlyWhenTheOfferIsPaid(bool canPay, bool accept)
    {
        using var game = WithGeneratedCard("Brilliant Wings");
        game.SetTurn(game.Alice);
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var wings = (Permanent)game.Place(game.Alice, "Brilliant Wings", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{W}");
        Assert.True(await game.CastAsync(game.Alice, wings, old));
        await game.ResolveAsync();
        Assert.Same(old, wings.AttachedTo);

        if (canPay) game.AddMana(game.Alice, "{1}");
        if (canPay) game.Script(game.Alice).QueueYesNo(accept);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        var moved = canPay && accept;
        Assert.Same(moved ? entrant : old, wings.AttachedTo);
        Assert.Equal(moved, CombatAbilities.HasFlying(entrant));
        Assert.Equal(!moved, CombatAbilities.HasFlying(old));
    }

    [Fact]
    public async Task TheOffersNameTheAttachmentAndEachEntrant()
    {
        using var game = new TestGame();
        var wings = (Permanent)game.Place(game.Alice, "Brilliant Wings");
        wings.AttachTo((Permanent)game.Place(game.Alice, "Grizzly Bears"));
        game.Place(game.Alice, "Forest");
        var entrants = new[] { "Hill Giant", "Craw Wurm" }
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(entrants.Select(card => new ZoneMove(card, ZoneType.Battlefield)).ToArray(),
                ResolutionContext.For(game.Alice, null, null, chosenTargets: null));
        var offers = new List<string>();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = question => { offers.Add(question); return false; };
        await game.ResolveAsync();
        Assert.Equal(["Brilliant Wings: pay {1} to attach Brilliant Wings to Craw Wurm?",
            "Brilliant Wings: pay {1} to attach Brilliant Wings to Hill Giant?"], offers.Order());

        // CR 708.2a. A face-down creature has no name to show.
        game.Leave(wings, ZoneType.Exile);
        game.Place(game.Alice, "Stormrider Rig");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{3}");
        var hidden = (Permanent)game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var morph = Assert.Single(game.Place(game.Alice, "Canyon Lurkers", ZoneType.Exile).Abilities.OfType<FaceDownCastAbility>());
        hidden.AddAbility(morph.Definition.CreateAbility(hidden, game.Alice));
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(hidden, [], AlternativeCost: Costs.FaceDownCastCost.Of(hidden))));
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal("Attach Stormrider Rig to the face-down creature?", Assert.Single(game.Script(game.Alice).YesNoAsked));
        Assert.Equal(3, hidden.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CelebrationMayChooseNothingOrItsCurrentBearer(bool chooseCurrent)
    {
        using var game = WithGeneratedCard("Bespoke Battlegarb");
        game.SetTurn(game.Alice);
        var wearer = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var garb = (Permanent)await game.EnterAsync(game.Alice, "Bespoke Battlegarb");
        garb.AttachTo(wearer);
        var was = garb.Timestamp;
        var offers = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            offers++;
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            return chooseCurrent ? [wearer] : [];
        };
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(1, offers);
        Assert.Same(wearer, garb.AttachedTo);
        Assert.Equal(was, garb.Timestamp);
    }

    [Fact]
    public async Task TheEntrantSurvivesTheForkAndCanBeDeclinedThere()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = WithGeneratedCard("Hero's Blade");
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Alice, "Hero's Blade");
        blade.AttachTo(old);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Isamaru, Hound of Konda");
        Assert.True(await StackWaiting(game));

        var fork = SandboxGame.From(game.Players, new GameRandom(70), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var copy = (Permanent)fork.State.CardMap[blade.InstanceId];
        var copiedEntrant = (Permanent)fork.State.CardMap[entrant.InstanceId];
        var firing = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        Assert.Same(copiedEntrant, firing.TriggeringObject?.Card);
        Assert.Empty(firing.ChosenTargets);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Same(fork.State.CardMap[old.InstanceId], copy.AttachedTo);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Same(entrant, blade.AttachedTo);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(100, true)]
    public async Task ACreatureBatchSuppliesOneExactEntrantPerFiring(int count, bool reverse)
    {
        using var game = WithGeneratedCard("Ronin Warclub");
        var club = (Permanent)game.Place(game.Alice, "Ronin Warclub");
        var entrants = Enumerable.Range(0, count)
            .Select(_ => game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand)).ToArray();
        using (game.Game.EnterScope())
        {
            var context = ResolutionContext.For(game.Alice, null, null, chosenTargets: null);
            await game.Services.Zones.MoveCardsToAsync(entrants.Select(card => new ZoneMove(card, ZoneType.Battlefield)).ToArray(),
                context);
        }

        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        Assert.Equal(entrants, firings.Select(firing => firing.TriggeringObject?.Card));
        Assert.All(firings, firing => Assert.Empty(firing.TargetRequests));
        game.Script(game.Alice).QueueTriggerOrder(waiting => reverse ? waiting.Reverse().ToArray() : waiting);
        await game.ResolveAsync();
        // The first firing put on the stack resolves last (CR 603.3b, 608.1).
        Assert.Same(reverse ? entrants.LastOrDefault() : entrants.FirstOrDefault(), club.AttachedTo);
    }

    [Fact]
    public async Task AnUnequippableDwarfIsStillALegalTarget()
    {
        using var game = WithGeneratedCard("Dwarven Mattock");
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var dwarf = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Artifact("Kindred Relic", "")
            .WithType(CardType.Kindred).WithSubtype(CardSubtype.Dwarf).Build(), game.Alice));
        var mattock = (Permanent)await game.EnterAsync(game.Alice, "Dwarven Mattock");
        mattock.AttachTo(old);
        game.Script(game.Alice).OtherTargets = offer =>
        {
            Assert.Contains(dwarf, offer.LegalCandidates);
            return [dwarf];
        };
        Assert.True(await StackWaiting(game));
        var stamp = mattock.Timestamp;
        await game.ResolveAsync();

        Assert.Equal(stamp, mattock.Timestamp);
        Assert.Same(old, mattock.AttachedTo);
    }

    [Theory]
    [InlineData("When Fixture Bat enters, attach it to target creature you control.", true)]
    [InlineData("When Fixture Bat enters, attach it to target creature you control and draw a card.", false)]
    [InlineData("When Fixture Bat enters, attach this Equipment to that creature.", false)]
    [InlineData("Whenever one or more creatures enter, you may attach this Equipment to it.", false)]
    public void ReaderUsesOnlyTheSourceAndBearerTheWordsName(string text, bool reads)
    {
        var card = new CardEntity
        {
            Name = "Fixture Bat", Layout = "normal", TypeLine = "Artifact — Equipment", ManaCost = "{2}", OracleText = text,
        };
        var result = DefinitionGenerator.Generate(card);
        Assert.True(reads == (result.Card is not null), string.Join("; ", result.Refusals));
    }

    private static TestGame WithGeneratedCard(string name)
    {
        var result = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        var card = Assert.IsType<GeneratedCard>(result.Card);
        return new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = card.Definition });
    }

    private static Task<bool> StackWaiting(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)),
        game.Context());
}
