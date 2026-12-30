using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class FaceCopyGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopiedAuraSpellEntersAttachedToItsTarget(bool retainCast)
    {
        var t = LiveTable.Create(new Seat(Hand: ["All That Glitters"], Battlefield: ["Plains", "Plains"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        var target = t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        t.PreferTargets.Add(target.InstanceId);
        bool copied = false;
        await t.RunAsync(t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "All That Glitters"))), _ =>
        {
            var stack = t.Bob.Game!.Services.Stack;
            if (!copied && stack.GetAll().OfType<Spell>().SingleOrDefault() is { } aura)
            {
                if (retainCast) SpellCopier.RetainCast(aura);
                SpellCopier.PushCopyOfTopSpell(stack, aura, t.Bob);
                copied = true;
            }
            return null;
        });
        t.Problems.Should().BeEmpty();
        var token = t.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        token.Enchanted.Should().BeSameAs(target);
    }

    [Theory]
    [InlineData("Silundi Vision // Silundi Isle", "Silundi Isle", false)]
    [InlineData("Birgi, God of Storytelling // Harnfel, Horn of Bounty", "Harnfel, Horn of Bounty", true)]
    public async Task TheTokenAndOriginalUseTheirOwnOppositeFace(string full, string back, bool canTurn)
    {
        var t = LiveTable.Create(new Seat(Hand: [full], Battlefield: [.. Enumerable.Repeat("Mountain", 5)]), new Seat());
        var original = t.Alice.Zones.Hand.GetCards().Single();
        var turned = new List<PermanentFaceChanged>();
        t.Alice.Game!.Services.EventBus.Subscribe<PermanentFaceChanged>(turned.Add);
        Permanent? token = null;
        bool played = false;
        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain) return null;
            if (!played)
            {
                var way = p.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == original.InstanceId && o.FaceSelection!.SequenceEqual(new[] { 1 }));
                played = true;
                return new CastSpellCommand(original.InstanceId, [], null, null, way.Id);
            }
            if (token is not null || t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
                .FirstOrDefault(card => card.Name == back) is not { } landOrArtifact) return null;
            landOrArtifact.Name.Should().Be(back);
            token = TokenFactory.CreateCopies(landOrArtifact, t.Bob).Single();
            var context = ResolutionContext.For(t.Bob, null, null, null);
            foreach (var card in new[] { landOrArtifact, token })
            {
                card.PrintedDefinition!.Faces.Count.Should().Be(2);
                var physical = card.Ref;
                var stamp = card.Timestamp;
                var count = card.MdfcState!.TransformCount;
                card.MdfcState.IsBackFace.Should().BeTrue();
                Transforming.Transform(context, card).Should().Be(canTurn);
                card.MdfcState.IsBackFace.Should().Be(!canTurn);
                Transforming.Convert(context, card).Should().Be(canTurn);
                card.MdfcState.IsBackFace.Should().BeTrue();
                card.Ref.Should().Be(physical);
                card.MdfcState.TransformCount.Should().Be(count + (canTurn ? 2 : 0));
                if (!canTurn) card.Timestamp.Should().Be(stamp);
                else card.Timestamp.Should().NotBe(stamp);
                card.Name.Should().Be(back);
            }
            return null;
        });
        t.Problems.Should().BeEmpty();
        token.Should().NotBeNull();
        turned.Should().HaveCount(canTurn ? 4 : 0);
        var visible = t.Facade.GetStateFor(t.Alice.Id)!.Players[1].Battlefield.Cards.Single(c => c.InstanceId == token!.InstanceId);
        visible.Name.Should().Be(back);
        visible.FaceStatus!.UpFaceOrdinal.Should().Be(1);
        if (!canTurn) visible.ProducedManaColors.Should().Be("U");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheBackPermanentSpellResolvesForItsOwnController(bool retainCast)
    {
        var t = LiveTable.Create(new Seat(Hand: ["Birgi, God of Storytelling // Harnfel, Horn of Bounty"],
            Battlefield: [.. Enumerable.Repeat("Mountain", 5)]), new Seat());
        var id = t.Alice.Zones.Hand.GetCards().Single().InstanceId;
        bool cast = false, copied = false;
        await t.RunAsync(p =>
        {
            if (cast || !t.IsMain || !t.AliceTurn) return null;
            cast = true;
            var way = p.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == id && o.FaceSelection!.SequenceEqual(new[] { 1 }));
            return new CastSpellCommand(id, [], null, null, way.Id);
        }, _ =>
        {
            var stack = t.Bob.Game!.Services.Stack;
            if (copied || stack.GetAll().OfType<Spell>().SingleOrDefault() is not { } spell) return null;
            copied = true;
            if (retainCast) SpellCopier.RetainCast(spell);
            SpellCopier.PushCopyOfTopSpell(stack, spell, t.Bob);
            return null;
        });
        t.Problems.Should().BeEmpty();
        copied.Should().BeTrue();
        var card = t.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.IsToken);
        card.InstanceId.Should().NotBe(id);
        card.MdfcState!.IsBackFace.Should().BeTrue();
        var visible = t.Facade.GetStateFor(t.Alice.Id)!.Players[1].Battlefield.Cards.Single(c => c.InstanceId == card.InstanceId);
        visible.Name.Should().Be("Harnfel, Horn of Bounty");
        visible.PrintedFaces.Should().HaveCount(2);
        visible.Abilities.Should().Contain(a => a.Kind == "Activated");
    }

    [Fact]
    public async Task ACopyOfTheCounteredHalfKeepsItsFaceAfterTheOtherHalfIsCast()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Wear // Tear"], Battlefield: ["Plains", "Mountain", "Mountain"]),
            new Seat(Hand: ["Remand"], Battlefield: ["Island", "Island", "Mind Stone", "Blood Moon"]));
        var card = t.In(t.Alice, ZoneType.Hand, "Wear // Tear");
        var remand = t.In(t.Bob, ZoneType.Hand, "Remand");
        var moon = t.In(t.Bob, ZoneType.Battlefield, "Blood Moon");
        var stone = t.In(t.Bob, ZoneType.Battlefield, "Mind Stone");
        var stack = t.Facade.LiveStack;
        Spell? first = null;
        Spell? copy = null;
        StackObjectDto? copiedView = null;
        bool recast = false;

        await t.RunAsync(prompt =>
        {
            if (first is not null && stack.Top is Spell current && ReferenceEquals(current.Card, card)
                && !ReferenceEquals(current, first) && copy is null)
            {
                current.Card.Name.Should().Be("Wear");
                current.SourceObject.Should().NotBe(first.SourceObject);
                SpellCopier.PushCopyOfTopSpell(stack, first, t.Bob);
                copy = (Spell)stack.Top!;
                copiedView = StateSnapshotter.SnapshotStackObjectCore(copy, t.Bob);
                copy.Card.Name.Should().Be("Tear");
                CardColors.GetColors(copy.Card).Should().Equal(ManaColor.White);
                copy.Card.Owner.Should().BeSameAs(t.Bob);
                copy.Controller.Should().BeSameAs(t.Bob);
                copy.ChosenTargets.Should().Equal(moon);
                current.Card.Name.Should().Be("Wear", "the copy never changes the later cast");

                var fork = Fork(t.Facade.Seats, stack);
                var child = Fork(fork.Game.Players, fork.State.Stack!);
                var forked = (Spell)child.State.Stack!.Top!;
                forked.Card.Should().NotBeSameAs(copy.Card);
                forked.Controller.Should().BeSameAs(child.Game.Players[1]);
                forked.Card.Owner.Should().BeSameAs(forked.Controller);
                forked.ChosenTargets.Should().Equal(forked.Controller.Zones.Battlefield.GetCards()
                    .Single(c => c.InstanceId == moon.InstanceId));
                using (child.Game.EnterScope())
                    SpellCopier.PushCopyOfTopSpell(child.State.Stack, forked, child.Game.Players[0]);
                var copiedAgain = (Spell)child.State.Stack.Top!;
                copiedAgain.Card.Name.Should().Be("Tear");
                copiedAgain.Card.Owner.Should().BeSameAs(child.Game.Players[0]);
                CardColors.GetColors(copiedAgain.Card).Should().Equal(ManaColor.White);
                Majik.Core.Rules.SpellManaValue.Of(copiedAgain).Should().Be(1);
                copiedAgain.ChosenTargets.Should().Equal(forked.ChosenTargets);
                return null;
            }
            if (recast || card.Zone != ZoneType.Hand || !t.IsMain || !t.AliceTurn) return null;
            var option = prompt.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == card.InstanceId
                && o.Label == (first is null ? "Cast Tear" : "Cast Wear"));
            if (option is null) return null;
            var target = first is null ? moon : stone;
            recast = first is not null;
            t.PreferTargets.Clear();
            t.PreferTargets.Add(target.InstanceId);
            return new CastSpellCommand(card.InstanceId, [target.InstanceId], null, null, option.Id);
        }, _ =>
        {
            if (first is not null || stack.Top is not Spell spell || !ReferenceEquals(spell.Card, card)) return null;
            spell.Card.Name.Should().Be("Tear");
            first = spell;
            SpellCopier.RetainCast(spell);
            t.PreferTargets.Clear();
            t.PreferTargets.Add(spell.Id);
            return LiveTable.Cast(remand);
        });

        t.Problems.Should().BeEmpty();
        recast.Should().BeTrue();
        copy.Should().NotBeNull();
        copiedView!.Card!.Name.Should().Be("Tear", "CR 608.2h, 707.10: copy the original occurrence");
        copiedView.Card.ManaValue.Should().Be(1);
        moon.Zone.Should().Be(ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Graveyard);

        static SandboxGame Fork(IReadOnlyList<Majik.Core.Players.Player> players, Majik.Core.Stack.Stack stack)
        {
            var fork = SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent(), stack);
            fork.State.IsComplete.Should().BeTrue();
            return fork;
        }
    }

    [Fact]
    public async Task ACopyOfADepartedFaceDownCastHasOnlyTheAnonymousFace()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Canyon Lurkers", "Grizzly Bears"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new Seat(Hand: ["Remand"], Battlefield: ["Island", "Island"]));
        var card = t.In(t.Alice, ZoneType.Hand, "Grizzly Bears");
        var morph = t.In(t.Alice, ZoneType.Hand, "Canyon Lurkers").Abilities.OfType<FaceDownCastAbility>().Single();
        card.AddAbility(morph.Definition.CreateAbility(card, t.Alice));
        var remand = t.In(t.Bob, ZoneType.Hand, "Remand");
        var stack = t.Facade.LiveStack;
        Spell? cast = null;
        var copied = false;

        await t.RunAsync(prompt =>
        {
            if (card.Zone != ZoneType.Hand) return null;
            if (cast is null)
            {
                var option = prompt.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == card.InstanceId
                    && o.Kind == "Morph");
                return option is null ? null : new CastSpellCommand(card.InstanceId, [], null, null, option.Id);
            }
            if (!copied)
            {
                copied = true;
                card.Name.Should().Be("Grizzly Bears");
                SpellCopier.PushCopyOfTopSpell(stack, cast, t.Bob);
                var copy = (Spell)stack.Top!;
                copy.CopiedAppearance.Should().BeNull();
                copy.Card.Name.Should().BeEmpty();
                foreach (var viewer in t.Facade.Seats)
                {
                    var view = StateSnapshotter.SnapshotStackObjectCore(copy, viewer).Card!;
                    view.FaceDownCard.Should().BeNull();
                    view.Power.Should().Be(2);
                    view.Toughness.Should().Be(2);
                    view.ManaValue.Should().Be(0);
                }
            }
            return null;
        }, _ =>
        {
            if (cast is not null || stack.Top is not Spell spell || !ReferenceEquals(spell.Card, card)) return null;
            cast = spell;
            SpellCopier.RetainCast(spell);
            return LiveTable.Cast(remand);
        });

        t.Problems.Should().BeEmpty();
        copied.Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Hand);
        t.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken && !p.IsFaceDown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyingThePhysicalDelverAndCopyingCloneProduceDifferentTokens(bool throughClone)
    {
        var t = LiveTable.Create(new Seat(Hand: throughClone ? ["Clone"] : [], Battlefield:
            ["Delver of Secrets", .. Enumerable.Repeat("Island", 4)], Library: [.. Enumerable.Repeat("Lightning Bolt", 12)], Wastes: 0), new Seat());
        var donor = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Delver of Secrets");
        var clone = throughClone ? (Permanent)t.In(t.Alice, ZoneType.Hand, "Clone") : null;
        t.PreferTargets.Add(donor.InstanceId);
        t.PreferNames.Add("Insectile Aberration");
        Permanent? token = null;
        bool cast = false;
        await t.RunAsync(_ =>
        {
            if (token is not null || !t.IsMain || !t.AliceTurn || donor.MdfcState?.IsBackFace != true) return null;
            if (clone is not null && !cast) { cast = true; return LiveTable.Cast(clone); }
            if (clone is not null && clone.Zone != ZoneType.Battlefield) return null;
            token = TokenFactory.CreateCopies(clone ?? donor, t.Bob).Single();
            t.Alice.Game!.Services.Zones.MoveCard(donor, ZoneType.Battlefield, ZoneType.Graveyard, t.Alice);
            var face = StateSnapshotter.SnapshotCard(token, includeImprints: false, t.Alice);
            face.Name.Should().Be("Insectile Aberration");
            face.Keywords.Should().Contain("Flying");
            var before = token.Timestamp;
            var context = ResolutionContext.For(t.Bob, null, null, null);
            Transforming.Transform(context, token).Should().Be(!throughClone);
            if (throughClone)
            {
                token.Timestamp.Should().Be(before);
                face.PrintedFaces.Should().HaveCount(1);
                face.ManaValue.Should().Be(0);
            }
            else
            {
                face.PrintedFaces.Should().HaveCount(2);
                token.Name.Should().Be("Delver of Secrets");
            }
            return null;
        }, maxTurns: 3);
        t.Problems.Should().BeEmpty();
        token.Should().NotBeNull();
    }
}
