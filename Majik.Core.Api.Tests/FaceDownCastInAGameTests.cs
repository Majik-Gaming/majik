using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[OwnCardRows("Uses the permanents as fixtures to test their effect on the price of a face-down spell.")]
public sealed class FaceDownCastInAGameTests
{
    private const string Commander = "Isamaru, Hound of Konda";

    [Theory]
    [InlineData("Canyon Lurkers", "Grizzly Bears", false)]
    [InlineData("Lumithread Field", "Mind Stone", false)]
    [InlineData("Lumithread Field", "Rancor", false)]
    [InlineData("Whetwheel", "Arcbound Worker", false)]
    [InlineData("Zoetic Cavern", "Forest", false)]
    [InlineData("Zoetic Cavern", "Forest", true)]
    public async Task ASeatCastsAndResolvesTheBlankCreatureSpell(string source, string print, bool useLandPlay)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: [source, print, "Island"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var hand = table.Facade.Seats[0].Zones.Hand.GetCards();
        var sourceCard = hand.Single(c => c.Name == source);
        var card = (Permanent)hand.Single(c => c.Name == print);
        // Use the real print's bound cost on a playable card of the same kind.
        // The pool print must still be refused, even in a proving game.
        var binding = sourceCard.Abilities.OfType<FaceDownCastAbility>().Should().ContainSingle().Which;
        card.AddAbility(binding.Definition.CreateAbility(card, card.Owner!));
        CardImplementation.IsPlayable(sourceCard, out _).Should().BeFalse();
        var island = table.Facade.Seats[0].Zones.Hand.GetCards().Single(c => c.Name == "Island");
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        StackObjectDto? offeredSpell = null;
        CardSnapshotDto? spectatorSpell = null;
        CardSnapshotDto? privateSpell = null;
        CardSnapshotDto? permanent = null;
        var sent = false;
        var landPlayed = false;
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            if (sent)
            {
                permanent ??= table.State(1).Players[0].Battlefield.Cards!.SingleOrDefault(c => c.IsFaceDown);
                return null;
            }

            if (useLandPlay && !landPlayed)
            {
                landPlayed = true;
                return new PlayLandCommand(island.InstanceId);
            }

            prompt.LegalActions!.PlayableLandIds.Contains(card.InstanceId).Should()
                .Be(source == "Zoetic Cavern" && !useLandPlay);
            prompt.LegalActions.CastableCardIds.Should().NotContain(sourceCard.InstanceId);
            var option = prompt.LegalActions.CastOptions!.Should().ContainSingle(
                o => o.CardInstanceId == card.InstanceId && o.Kind == "Morph").Subject;
            option.ManaCost.Should().Be("{3}");
            sent = true;
            return new CastSpellCommand(card.InstanceId, [], null, null, CastOptionId: option.Id);
        };
        table.Pay = (seat, _) =>
        {
            if (seat != 0) return null;
            offeredSpell = table.State(1).Stack.Single();
            privateSpell = table.State(0).Stack.Single().Card;
            var spectator = StateSnapshotter.Snapshot(table.Facade.GameId, 1, table.Facade.CurrentPhase,
                table.Facade.Seats[0], table.Facade.Seats, table.Facade.Services.Stack, table.Facade.Game.Spectator);
            spectatorSpell = spectator.Stack.Single().Card;
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        offeredSpell.Should().NotBeNull();
        offeredSpell!.IsBeingCast.Should().BeTrue();
        CheckPublic(offeredSpell.Card!, card.InstanceId);
        CheckPublic(spectatorSpell!, card.InstanceId);
        // The ordinary stack ID mixes only a few bytes of its input.
        offeredSpell.Id.ToByteArray().Skip(8).Should().NotEqual(card.InstanceId.ToByteArray().Skip(8));
        CheckPublic(permanent!, card.InstanceId);
        permanent!.InstanceId.Should().Be(offeredSpell.Card!.InstanceId);
        permanent.Counters.Should().BeEmpty("the face-down spell supplies no printed entry replacement");
        table.Prompts.Should().NotContain(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        privateSpell!.FaceDownCard!.Name.Should().Be(print);
        card.TotalManaSpentThisCast.Should().Be(3);
        foreach (var envelope in history.Where(e => e.Public.Type == nameof(SpellCastEvent)
            || e.Public.Type == nameof(CardMovedEvent) && e.Public.Payload.GetProperty("from").GetString() == "Stack"))
        {
            foreach (var viewer in table.Ids.Skip(1))
                CheckHidden((envelope.PerPlayer?.GetValueOrDefault(viewer) ?? envelope.Public).Payload, card);
            CheckHidden((envelope.Spectator ?? envelope.Public).Payload, card);
        }
    }

    [Theory]
    [InlineData("Sphere of Resistance", 3, null)]
    [InlineData("Sphere of Resistance", 4, "{4}")]
    [InlineData("Heartless Summoning", 1, "{1}")]
    [InlineData("Thalia, Guardian of Thraben", 3, "{3}")]
    [InlineData("Emerald Medallion", 3, "{3}")]
    public async Task TheOfferAndPaymentUseTheSpellCharacteristics(string modifier, int lands, string? expected)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Grizzly Bears"], Battlefield: [modifier, .. Enumerable.Repeat("Wastes", lands)]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = BindMorph(table, "Grizzly Bears");
        string? optionPrice = null;
        string? promptPrice = null;
        var asked = false;
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || asked || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            asked = true;
            var option = MorphOption(prompt, card);
            optionPrice = option?.ManaCost;
            return option is null ? null : Cast(card, option);
        };
        table.Pay = (_, prompt) =>
        {
            promptPrice = prompt.ManaPayment!.TotalCost;
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        asked.Should().BeTrue();
        optionPrice.Should().Be(expected);
        promptPrice.Should().Be(expected);
        card.TotalManaSpentThisCast.Should().Be(expected is null ? 0 : lands);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATopLibraryPermissionJudgesTheProposedCreature(bool creatures)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Forest", "Island"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = BindMorph(table, "Forest");
        var alice = table.Facade.Seats[0];
        using (table.Facade.Game.EnterRegistryScope())
            ZonePlayPermissions.Add(card, alice, new ZonePlayPermission
            {
                From = ZoneType.Library,
                Spells = creatures
                    ? static c => CurrentCharacteristics.HasType(c, CardType.Creature)
                    : static c => CurrentCharacteristics.HasType(c, CardType.Artifact),
                RevealsTop = true,
            });
        var island = alice.Zones.Hand.GetCards().Single(c => c.Name == "Island");
        var moved = false;
        var checkedOffer = false;
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            if (!moved)
            {
                moved = true;
                // The next priority window sees this card on top.
                alice.Zones.Hand.RemoveCard(card);
                alice.Zones.Library.InsertCardAt(0, card);
                return new PlayLandCommand(island.InstanceId);
            }
            if (checkedOffer) return null;
            checkedOffer = true;
            var option = MorphOption(prompt, card);
            (option is not null).Should().Be(creatures);
            return option is null ? null : Cast(card, option);
        };
        table.Pay = (_, _) =>
        {
            card.Zone.Should().Be(ZoneType.Library);
            CheckPublic(table.State(1).Stack.Single().Card!, card.InstanceId);
            table.State(0).Stack.Single().Card!.FaceDownCard!.Name.Should().Be("Forest");
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        checkedOffer.Should().BeTrue();
        card.Zone.Should().Be(creatures ? ZoneType.Battlefield : ZoneType.Library);
        if (creatures)
        {
            var movedToStack = history.Single(e => e.Public.Type == nameof(CardMovedEvent)
                && e.Public.Payload.GetProperty("from").GetString() == "Library"
                && e.Public.Payload.GetProperty("to").GetString() == "Stack");
            CheckHidden(movedToStack.Spectator!.Payload, card);
        }
    }

    [Fact]
    public async Task CancellationReturnsThePrintWithoutPublishingAReveal()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Mind Stone"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = BindMorph(table, "Mind Stone");
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var sent = false;
        var paid = false;
        var objectBefore = card.Ref;
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || sent || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            sent = true;
            return Cast(card, MorphOption(prompt, card)!);
        };
        table.Pay = (_, _) =>
        {
            paid = true;
            CheckPublic(table.State(2).Stack.Single().Card!, card.InstanceId);
            return new CancelCastCommand();
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        paid.Should().BeTrue();
        card.Ref.Should().Be(objectBefore);
        card.Zone.Should().Be(ZoneType.Hand);
        card.Name.Should().Be("Mind Stone");
        card.FaceDownId.Should().BeNull();
        card.CastFace.Should().BeNull();
        table.Facade.Seats[0].Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
        history.Should().NotContain(e => e.Public.Type == nameof(SpellCastEvent) || e.Public.Type == nameof(CardRevealedEvent));
        var reversal = history.Single(e => e.Public.Type == nameof(CardMovedEvent)
            && e.Public.Payload.GetProperty("from").GetString() == "Stack");
        foreach (var viewer in table.Ids.Skip(1))
            CheckHidden(reversal.PerPlayer![viewer].Payload, card);
        CheckHidden(reversal.Spectator!.Payload, card);
    }

    [Fact]
    public async Task ACreatureCounterspellCanCounterItAndRevealsThePrintWithTheAlias()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Mind Stone"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander, Hand: ["Essence Scatter"], Battlefield: ["Island", "Island"]), new WireSeat(Commander));
        var card = BindMorph(table, "Mind Stone");
        var counter = table.Facade.Seats[1].Zones.Hand.GetCards().Single();
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        Guid? alias = null;
        var sent = false;
        table.Act = (seat, prompt) =>
        {
            if (seat == 0 && !sent && table.Facade.CurrentPhase == StepStateType.PreCombatMain)
            {
                sent = true;
                return Cast(card, MorphOption(prompt, card)!);
            }
            if (seat != 1 || alias.HasValue || table.State(1).Stack.SingleOrDefault()?.Card is not { IsFaceDown: true } spell)
                return null;
            var stackEntry = table.State(1).Stack.Single();
            alias = spell.InstanceId;
            table.PreferTargets.Add(stackEntry.Id);
            var option = prompt.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == counter.InstanceId);
            return new CastSpellCommand(counter.InstanceId, [], null, null, CastOptionId: option.Id);
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        alias.Should().NotBeNull();
        card.Zone.Should().Be(ZoneType.Graveyard);
        var reveals = history.Select(e => e.Spectator ?? e.Public).Where(e =>
            e.Payload.TryGetProperty("revealedCardId", out var id) && id.GetGuid() == card.InstanceId);
        var reveal = reveals.Should().ContainSingle().Which;
        reveal.Payload.GetProperty("cardId").GetGuid().Should().Be(alias!.Value);
        reveal.Payload.GetProperty("revealedName").GetString().Should().Be("Mind Stone");
    }

    [Fact]
    public async Task AGameForkKeepsItsPrintButARulesCopyHasNoPrintToLookAt()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Mind Stone"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = BindMorph(table, "Mind Stone");
        var stack = table.Facade.Services.Stack;
        var sent = false;
        var copied = false;
        table.Act = (seat, prompt) =>
        {
            if (seat == 0 && !sent && table.Facade.CurrentPhase == StepStateType.PreCombatMain)
            {
                sent = true;
                return Cast(card, MorphOption(prompt, card)!);
            }
            if (seat == 0 && sent && !copied && stack.Top is Majik.Core.Spells.Spell original)
            {
                copied = true;
                var alias = card.FaceDownId;
                var fork = GameStateCloner.Clone(table.Facade.Seats, stack, table.Facade.Services.TurnState);
                fork.IsComplete.Should().BeTrue();
                var forkedCard = (Permanent)fork.CardMap[card.InstanceId];
                forkedCard.Should().NotBeSameAs(card);
                forkedCard.IsFaceDown.Should().BeTrue();
                forkedCard.FaceDownId.Should().Be(alias);
                forkedCard.PrintedName.Should().Be("Mind Stone");
                fork.Stack!.GetAll().OfType<Majik.Core.Spells.Spell>().Single().Program.Should().NotBeNull();
                var cast = table.Facade.Services.TurnState.SpellsCast.Should().ContainSingle().Which;
                cast.Traits.Should().Be(SpellCastTraits.Creature);
                SpellCopier.PushCopyOfTopSpell(stack, original, table.Facade.Seats[1]);
                var copy = (Majik.Core.Spells.Spell)stack.Top!;
                copy.Card.InstanceId.Should().NotBe(card.InstanceId);
                copy.Card.Abilities.OfType<FaceDownCastAbility>().Should().BeEmpty();
                StateSnapshotter.SnapshotCard(copy.Card, table.Facade.Seats[1]).FaceDownCard.Should().BeNull();
            }
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        copied.Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Battlefield);
        var token = table.Facade.Seats[1].Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle().Which;
        token.IsToken.Should().BeTrue();
        token.IsFaceDown.Should().BeFalse();
        CardNames.Of(token).Should().BeEmpty();
        token.GetEffectivePower().Should().Be(2);
        token.GetEffectiveToughness().Should().Be(2);
    }

    [Fact]
    public void DryRunsLeaveTheOriginalIntactAndAFreeResolvingCastCannotUseMorph()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var cavern = GameFixture(game, "Forest");
        var bear = GameFixture(game, "Grizzly Bears");
        var unbound = game.Place(alice, "Mind Stone", ZoneType.Hand);
        game.AddMana(alice, "GGG");
        var context = game.Context(alice);
        var ids = (DeterministicIdSource)game.Game.IdSource!;
        var cursor = ids.LiveCursor;
        var incarnation = cavern.Ref;

        var options = PriorityLegalActions.Build(context);
        options.CastOptions!.Where(o => o.CardInstanceId == bear.InstanceId).Select(o => o.Kind)
            .Should().BeEquivalentTo("Normal", "Morph");
        (options.CastOptions ?? []).Should().NotContain(o => o.CardInstanceId == unbound.InstanceId && o.Kind == "Morph");
        var botChoice = OfferedPriorityActions.For(context).OfType<PriorityAction.CastSpell>()
            .Single(c => c.Card == bear && c.AlternativeCost is FaceDownCastCost);
        var recorded = BotDecisionCodec.EncodePriority(botChoice);
        var decoded = (PriorityAction.CastSpell)BotDecisionCodec.DecodePriority(recorded, context, alice);
        decoded.Card.Should().BeSameAs(bear);
        decoded.AlternativeCost.Should().BeOfType<FaceDownCastCost>();
        ResolvingCasts.Ways(cavern, alice, EffectCast.PayingItsCosts, context, layers: null, out _)
            .Should().ContainSingle(o => o.Kind == "Morph");
        ResolvingCasts.Ways(cavern, alice, EffectCast.WithoutPaying(), context, layers: null, out _)
            .Should().BeEmpty();

        ids.LiveCursor.Should().Be(cursor);
        cavern.Ref.Should().Be(incarnation);
        cavern.CastFace.Should().BeNull();
        cavern.Name.Should().Be("Forest");
        cavern.IsFaceDown.Should().BeFalse();
        cavern.FaceDownId.Should().BeNull();
        alice.ManaPool.Counts.Total.Should().Be(3);
        game.Services.Stack.BeingCast.Should().BeEmpty();
    }

    [Fact]
    public async Task RestoringAProposalRebuildsThePrivatePrintAndTheSamePublicAlias()
    {
        const int seed = 641;
        using var idScope = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var cancel = new CancellationTokenSource();
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var physical = (Permanent)original.Alice.Zones.Hand.GetCards().Single();

        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed), ct: cancel.Token);
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync(cancel.Token).AsTask().WaitAsync(HangGuard.Bound);
                if (prompt.ManaPayment is not null) break;
                var option = MorphOption(prompt, physical);
                GameCommand command = option is not null ? Cast(physical, option)
                    : prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(Keep: true)
                    : new PassPriorityCommand();
                await original.SubmitAsync(command with { PlayerId = prompt.PlayerId });
            }

            var save = original.SaveSnapshot();
            var hidden = original.GetStateFor(original.Bob.Id)!.Stack.Single();
            CheckPublic(hidden.Card!, physical.InstanceId);

            using var restored = await GameFacade.FromSnapshot(save, Position, ct: cancel.Token).WaitAsync(HangGuard.Bound);
            var observer = restored.GetStateFor(restored.Bob.Id)!.Stack.Single();
            var controller = restored.GetStateFor(restored.Alice.Id)!.Stack.Single();
            CheckPublic(observer.Card!, physical.InstanceId);
            observer.Id.Should().Be(hidden.Id);
            observer.Card!.InstanceId.Should().Be(hidden.Card!.InstanceId);
            controller.Card!.FaceDownCard!.Name.Should().Be("Mind Stone");
        }
        finally
        {
            await cancel.CancelAsync();
        }

        static GameFacade Position()
        {
            var repo = EmbeddedCardRepository.Shared;
            ICard Shell(string name) => DeckCardShellBuilder.Build(repo.GetByName(name)!);
            var facade = GameFacade.Create(new GameSetup([
                new SeatSetup("Alice", [Shell("Mind Stone"), .. Enumerable.Repeat("Wastes", 23).Select(Shell)]),
                new SeatSetup("Bob", Enumerable.Repeat("Wastes", 24).Select(Shell).ToArray()),
            ], repo, new GameOptions()));
            var alice = facade.Alice;
            var placed = alice.Zones.Library.GetCards().Take(4).Cast<Permanent>().ToArray();
            var spell = placed[0];
            facade.Game.Place(alice, spell, ZoneType.Hand);
            AddMorph(spell);
            foreach (var land in placed.Skip(1)) facade.Game.Place(alice, land, ZoneType.Battlefield);
            return facade;
        }
    }

    /// <summary>CR 708.4, 708.5, 734.1 — nothing any other seat or a spectator is sent names the print:
    /// every event, prompt and state from the offer to the end of the turn.</summary>
    [Theory]
    [InlineData(ZoneType.Hand, false)]
    [InlineData(ZoneType.Hand, true)]
    [InlineData(ZoneType.Exile, false)]
    [InlineData(ZoneType.Exile, true)]
    public async Task NothingAnotherSeatIsSentNamesThePrint(ZoneType from, bool cancel)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Hill Giant"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = BindMorph(table, "Hill Giant");
        var alice = table.Facade.Seats[0];
        if (from == ZoneType.Exile)
        {
            // CR 406.3 — exiled face down, and only its owner may look at it and cast it.
            table.Facade.Services.Zones.ExileFaceDown(card, ZoneType.Hand, [alice], alice);
            card.GrantRuntimeExileCast(alice, PermittedCastPrice.ItsManaCost);
        }
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var seen = new List<string>();
        var sent = false;
        var paid = false;
        void Look()
        {
            foreach (var seat in new[] { 1, 2 }) seen.Add(JsonSerializer.Serialize(table.State(seat)));
            seen.Add(JsonSerializer.Serialize(StateSnapshotter.Snapshot(table.Facade.GameId, 1, table.Facade.CurrentPhase,
                alice, table.Facade.Seats, table.Facade.Services.Stack, table.Facade.Game.Spectator)));
        }
        table.Act = (seat, prompt) =>
        {
            Look();
            if (seat != 0 || sent || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            sent = true;
            return Cast(card, MorphOption(prompt, card)!);
        };
        table.Pay = (_, _) =>
        {
            paid = true;
            Look();
            return cancel ? new CancelCastCommand() : null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        paid.Should().BeTrue();
        card.Zone.Should().Be(cancel ? from : ZoneType.Battlefield);
        card.IsExiledFaceDown.Should().Be(cancel && from == ZoneType.Exile);
        seen.AddRange(history.SelectMany(e => table.Ids.Skip(1)
            .Select(v => e.PerPlayer?.GetValueOrDefault(v) ?? e.Public).Append(e.Spectator ?? e.Public)
            .Select(shown => $"{shown.Type} {shown.Payload.GetRawText()}")));
        seen.AddRange(table.Prompts.Where(p => p.PlayerId != alice.Id).Select(p => JsonSerializer.Serialize(p)));
        seen.Should().NotBeEmpty();
        seen.Where(text => text.Contains("Hill Giant", StringComparison.Ordinal)
            || text.Contains(card.InstanceId.ToString(), StringComparison.Ordinal)).Should().BeEmpty();
    }

    /// <summary>CR 601.3e, 118.9d — a permission is judged on the face-down spell (mana value 0), a
    /// cancelled cast leaves it unused, and the cast uses it up.</summary>
    [Fact]
    public async Task AOnceEachTurnGraveyardPermissionCastsItFaceDownOnce()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Hill Giant", "Craw Wurm"],
                Battlefield: ["Lurrus of the Dream-Den", .. Enumerable.Repeat("Wastes", 6)]),
            new WireSeat(Commander), new WireSeat(Commander));
        var giant = BindMorph(table, "Hill Giant");
        var wurm = BindMorph(table, "Craw Wurm");
        foreach (var card in new[] { giant, wurm }) table.Facade.Game.Place(card.Owner!, card, ZoneType.Graveyard);
        var offers = new List<(bool Giant, bool Wurm)>();
        var kinds = new HashSet<string>();
        var cancelled = false;
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || table.Facade.CurrentPhase != StepStateType.PreCombatMain
                || !table.Facade.Services.Stack.IsEmpty || offers.Count == 3) return null;
            offers.Add((MorphOption(prompt, giant) is not null, MorphOption(prompt, wurm) is not null));
            kinds.UnionWith((prompt.LegalActions?.CastOptions ?? []).Select(o => o.Kind));
            return MorphOption(prompt, giant) is { } option ? Cast(giant, option) : null;
        };
        table.Pay = (_, _) =>
        {
            if (cancelled) return null;
            cancelled = true;
            return new CancelCastCommand();
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        kinds.Should().Equal("Morph");
        offers.Should().Equal((true, true), (true, true), (false, false));
        giant.Zone.Should().Be(ZoneType.Battlefield);
        giant.IsFaceDown.Should().BeTrue();
        wurm.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 903.8, 601.2f — the tax is added to the {3}.</summary>
    [Fact]
    public async Task ACommanderIsCastFaceDownForThreeAndItsTax()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Battlefield: [.. Enumerable.Repeat("Wastes", 5)]),
            new WireSeat(Commander), new WireSeat(Commander));
        var alice = table.Facade.Seats[0];
        var card = (Permanent)alice.Zones.Command.GetCards().Single();
        AddMorph(card);
        table.Facade.Game.Commanders.NoteCastFromCommandZone(card, alice);
        string? price = null;
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || price is not null || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            var option = MorphOption(prompt, card)!;
            price = option.ManaCost;
            return Cast(card, option);
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        price.Should().Be("{5}");
        card.TotalManaSpentThisCast.Should().Be(5);
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.IsFaceDown.Should().BeTrue();
    }

    /// <summary>CR 708.9 — countered to its owner's hand, it is still revealed, once, to every seat.</summary>
    [Fact]
    public async Task ACounterToTheHandRevealsThePrint()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Hill Giant"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(Commander, Hand: ["Remand"], Battlefield: ["Island", "Island"]), new WireSeat(Commander));
        var card = BindMorph(table, "Hill Giant");
        var counter = table.Facade.Seats[1].Zones.Hand.GetCards().Single();
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var sent = false;
        var answered = false;
        ZoneType? landed = null;
        table.Act = (seat, prompt) =>
        {
            if (seat == 0 && !sent && table.Facade.CurrentPhase == StepStateType.PreCombatMain)
            {
                sent = true;
                return Cast(card, MorphOption(prompt, card)!);
            }
            if (answered && table.Facade.Services.Stack.IsEmpty) landed ??= card.Zone;
            if (seat != 1 || answered || table.State(1).Stack.SingleOrDefault()?.Card is not { IsFaceDown: true }) return null;
            answered = true;
            table.PreferTargets.Add(table.State(1).Stack.Single().Id);
            var option = prompt.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == counter.InstanceId);
            return new CastSpellCommand(counter.InstanceId, [], null, null, CastOptionId: option.Id);
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        landed.Should().Be(ZoneType.Hand);
        card.IsFaceDown.Should().BeFalse();
        card.CastFace.Should().BeNull();
        foreach (var viewer in table.Ids.Skip(1))
            history.Select(e => (e.PerPlayer?.GetValueOrDefault(viewer) ?? e.Public).Payload)
                .Count(p => p.TryGetProperty("revealedName", out var name) && name.GetString() == "Hill Giant").Should().Be(1);
    }

    private static Permanent GameFixture(TestGame game, string print)
    {
        var card = (Permanent)game.Place(game.Alice, print, ZoneType.Hand);
        AddMorph(card);
        return card;
    }

    private static Permanent BindMorph(WireTable table, string print)
    {
        var card = (Permanent)table.Facade.Seats[0].Zones.Hand.GetCards().Single(c => c.Name == print);
        AddMorph(card);
        return card;
    }

    private static void AddMorph(Permanent card)
    {
        var definition = new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}"));
        card.AddAbility(definition.CreateAbility(card, card.Owner!));
    }

    private static CastOptionDto? MorphOption(PromptDto prompt, Card card) =>
        (prompt.LegalActions?.CastOptions ?? []).SingleOrDefault(o => o.CardInstanceId == card.InstanceId && o.Kind == "Morph");

    private static CastSpellCommand Cast(Card card, CastOptionDto option) =>
        new(card.InstanceId, [], null, null, CastOptionId: option.Id);

    private static void CheckPublic(CardSnapshotDto shown, Guid physicalId)
    {
        shown.IsFaceDown.Should().BeTrue();
        shown.InstanceId.Should().NotBe(physicalId);
        shown.Types.Should().Equal("Creature");
        shown.ManaCost.Should().BeEmpty();
        shown.ManaValue.Should().Be(0);
        shown.Power.Should().Be(2);
        shown.Toughness.Should().Be(2);
        shown.FaceDownCard.Should().BeNull();
        shown.Abilities.Should().BeEmpty();
        shown.Subtypes.Should().BeEmpty();
        shown.Supertypes.Should().BeEmpty();
        shown.Colors.Should().BeEmpty();
    }

    private static void CheckHidden(JsonElement payload, Card card) =>
        payload.GetRawText().Should().NotContain(card.PrintedName).And.NotContain(card.InstanceId.ToString());
}
