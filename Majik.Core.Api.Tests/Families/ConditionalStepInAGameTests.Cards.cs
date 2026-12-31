using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays focused game scenarios and supplies the activation family's line game.")]
[PlaysFamily(ActivatedConditionalStepsFamily.FamilyName)]
public sealed partial class ConditionalStepInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame => new CardLineGame((name, lines) =>
        lines.Any(line => line.Text.Contains(" counters on creatures this way, ", StringComparison.Ordinal))
            ? ActivatedCounterFollowUpInAGameTests.Plays(name)
            : new ConditionalStepInAGameTests().AnActivationChecksTheBattlefieldAfterItsSourceWasSacrificed(name));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Ivory Crane Netsuke", 7, 4, 0)]
    [InlineData("Convalescence", 10, 1, 0)]
    [InlineData("Convalescent Care", 5, 3, 1)]
    public async Task UpkeepConditionsAreCheckedAtTheEventAndAgainOnResolution(
        string name, int threshold, int gain, int draw)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var (before, after) in new[] { (true, true), (true, false), (false, true) })
        {
            using var game = Board(seats);
            var you = game.Alice;
            game.Place(you, name);
            var byHand = gain == 4;
            Set(before);
            game.SetTurn(you);
            int life = 0, hand = 0;
            game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                Assert.Equal(before ? 1 : 0, game.Services.Stack.Count);
                Set(after);
                life = you.LifeTotal;
                hand = you.Zones.Hand.Count;
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Equal(life + (before && after ? gain : 0), you.LifeTotal);
            Assert.Equal(hand + (before && after ? draw : 0), you.Zones.Hand.Count);

            void Set(bool met)
            {
                if (!byHand)
                    you.LifeTotal = met ? threshold : threshold + 1;
                else if (you.Zones.Hand.Count < threshold && met)
                    FillHand(game, you, threshold - you.Zones.Hand.Count);
                else if (you.Zones.Hand.Count >= threshold && !met)
                {
                    using var scope = game.Game.EnterScope();
                    game.Services.Zones.MoveCard(you.Zones.Hand.CardsView[0], ZoneType.Hand, ZoneType.Graveyard, you);
                }
            }
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Imaginary Pet")]
    [InlineData("Razor Pendulum")]
    public async Task PublicCountsHaveBothOutcomes(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var met in new[] { false, true })
        {
            using var game = Board(seats);
            var source = game.Place(game.Alice, name);
            var self = name == "Imaginary Pet";
            var active = self ? game.Alice : game.Players[^1];
            active.LifeTotal = met ? 5 : 6;
            if (met) FillHand(game, active, 1);
            game.SetTurn(active);
            await game.BeginStepAsync(self ? StepStateType.Upkeep : StepStateType.End);
            Assert.Equal(self && met ? ZoneType.Hand : ZoneType.Battlefield, source.Zone);
            Assert.Equal(self || !met ? (met ? 5 : 6) : 3, active.LifeTotal);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Scalding Tongs", 3, 4)]
    [InlineData("Thumbscrews", 5, 4)]
    public async Task AnUpkeepHandCountGatesTheTargetedDamage(string name, int eligible, int ineligible)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var met in new[] { false, true })
        {
            using var game = Board(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            game.Place(you, name);
            FillHand(game, you, met ? eligible : ineligible);
            game.SetTurn(you);
            game.Script(you).QueueTargets([foe]);
            var before = foe.LifeTotal;
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Equal(before - (met ? 1 : 0), foe.LifeTotal);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Hero in Training", true, 2)]
    [InlineData("Oil-Gorger Troll", false, 3)]
    public async Task AnEntryWithTwoStepsAlwaysExecutesItsFirstStep(string name, bool drawFirst, int gain)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var met in new[] { false, true })
        {
            using var game = Board(seats);
            var you = game.Alice;
            if (met && drawFirst) game.Place(you, "Hero in Training");
            if (met && !drawFirst)
                ((Permanent)game.Place(you, "Island")).Counters.Add(CounterType.Oil, 1);
            var before = you.LifeTotal;
            game.SetTurn(you);
            await game.EnterAsync(you, name);
            await game.ResolveAsync();
            Assert.Equal(drawFirst || met ? 1 : 0, you.Zones.Hand.Count);
            Assert.Equal(before + (!drawFirst || met ? gain : 0), you.LifeTotal);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Scroll of Avacyn")]
    public async Task AnActivationChecksTheBattlefieldAfterItsSourceWasSacrificed(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var suppliesAngel in new[] { false, true })
        {
            using var game = Board(seats);
            var you = game.Alice;
            var scroll = game.Place(you, name);
            var before = you.LifeTotal;
            game.SetTurn(you);
            game.AddMana(you, "C");
            Assert.True(await game.ActivateAsync(you, Assert.Single(scroll.Abilities.OfType<IActivatedAbility>())));
            Assert.Equal(ZoneType.Graveyard, scroll.Zone);
            if (suppliesAngel) game.Place(you, "Serra Angel");
            await game.ResolveAsync();
            Assert.Single(you.Zones.Hand.CardsView);
            Assert.Equal(before + (suppliesAngel ? 5 : 0), you.LifeTotal);
        }
    }

    internal static int DrawsBeforeAnArtifactCheck(string? text)
    {
        const string discard = ". If you control no artifacts, discard a card.";
        if (text is null || !text.EndsWith(discard, StringComparison.Ordinal)) return 0;
        return text[..^discard.Length] switch
        {
            "Draw two cards" => 2,
            "Draw three cards" => 3,
            _ => 0,
        };
    }

    private static async Task DrawThenCheckForArtifacts(string name, int seats, int count)
    {
        foreach (var keepsArtifact in new[] { false, true })
        {
            using var game = Board(seats);
            var you = game.Alice;
            var other = game.Players[^1];
            var discard = game.Place(you, "Island", ZoneType.Hand);
            game.Place(other, "Sol Ring");
            var initialArtifact = keepsArtifact ? null : game.Place(you, "Sol Ring");
            var entity = EmbeddedCardRepository.Shared.GetByName(name)!;
            var spell = game.Place(you, name, ZoneType.Hand);
            game.SetTurn(you);
            game.AddMana(you, entity.ManaCost!);
            game.Script(you).QueueFromHand(discard);
            var cards = you.Zones.Library.GetCards().Take(count).ToArray();
            var draws = game.Record<CardDrawnEvent>();
            var discards = game.Record<DiscardedEvent>();
            Assert.True(await game.CastAsync(you, spell));
            // CR 608.2c: check control while resolving the instruction, after the draw and after this response.
            if (initialArtifact is null) await game.EnterAsync(you, "Sol Ring");
            else game.Leave(initialArtifact, ZoneType.Graveyard);
            await game.ResolveAsync();

            Assert.Equal(cards, draws.Where(draw => draw.Player == you).Select(draw => draw.Card));
            Assert.All(cards, card => Assert.Equal(ZoneType.Hand, card.Zone));
            if (keepsArtifact) Assert.Empty(discards);
            else Assert.Same(discard, Assert.Single(discards).Card);
        }
    }

    private static async Task ReturnCreatureThenCheckForArtifact(CardEntity printed, int seats)
    {
        foreach (var (artifactArrives, targetLeaves) in new[] { (true, false), (false, false), (true, true) })
        {
            using var game = Board(seats);
            var you = game.Alice;
            var dead = game.Place(you, "Hill Giant", ZoneType.Graveyard);
            var spell = game.Place(you, printed.Name, ZoneType.Hand);
            var artifact = artifactArrives ? null : game.Place(you, "Mind Stone");
            game.Place(game.Bob, "Mind Stone");
            var top = you.Zones.Library.GetCards().First();
            game.AddMana(you, printed.ManaCost!);
            Assert.True(await game.CastAsync(you, spell, dead));

            if (artifact is null)
                await game.EnterAsync(you, "Mind Stone");
            else
                game.Leave(artifact, ZoneType.Graveyard);
            if (targetLeaves)
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(dead, ZoneType.Graveyard, ZoneType.Exile);

            // CR 608.2b–c: the target gates the spell, then the condition sees the current board.
            var drawn = game.Record<CardDrawnEvent>();
            await game.ResolveAsync();
            Assert.Equal(targetLeaves ? ZoneType.Exile : ZoneType.Hand, dead.Zone);
            if (artifactArrives && !targetLeaves)
            {
                var draw = Assert.Single(drawn);
                Assert.Same(you, draw.Player);
                Assert.Same(top, draw.Card);
            }
            else
                Assert.Empty(drawn);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheArtifactCheckGameRejectsAnAbsentDrawOrTheWrongDrawer(bool removeDraw)
    {
        const string name = "Resourceful Return";
        await PlayConditionalSpell(name, 2);

        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            var spell = face.Spell!;
            var steps = Assert.IsType<EffectDef.Instructions>(spell.Effect).Steps;
            var draw = Assert.IsType<EffectDef.Conditional>(steps[1]);
            var changed = removeDraw ? steps[0] : new EffectDef.Sequence(Seq.Of(steps[0],
                draw with { Then = new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Opponents), new QuantityDef.Fixed(1)) }));
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, face.Abilities,
                new SpellDef(spell.Targets, changed))), definition.DefinitionKey);
        });

        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => PlayConditionalSpell(name, 2));
    }

    internal static async Task PlayConditionalSpell(string name, int seats)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (printed.OracleText == "Return target creature card from your graveyard to your hand. If you control an artifact, draw a card.")
        {
            await ReturnCreatureThenCheckForArtifact(printed, seats);
            return;
        }
        if (DrawsBeforeAnArtifactCheck(printed.OracleText) is > 0 and var count)
        {
            await DrawThenCheckForArtifacts(name, seats, count);
            return;
        }
        foreach (var met in new[] { false, true })
        {
            using var game = Board(seats);
            var you = game.Alice;
            var foe = game.Bob;
            var targetCreature = (Permanent)game.Place(foe, "Grizzly Bears");
            var targetArtifact = game.Place(foe, "Sol Ring");
            var (kind, target) = name switch
            {
                "Calming Verse" => ("Land", null),
                "Failed Fording" => ("Desert", (object?)targetArtifact),
                "Giant's Ire" => ("Giant", (object)foe),
                "Peppersmoke" => ("Faerie", targetCreature),
                "Rabbit Response" => ("Rabbit", null),
                "Rootgrapple" => ("Treefolk", targetArtifact),
                "Sage's Dousing" => ("Wizard", CounterSpellGame.Offer(game, you, foe, "Counter target spell")),
                "Strength of Arms" => ("Equipment", targetCreature),
                "Surge of Thoughtweft" => ("Kithkin", null),
                "Taken by Nightmares" => ("Enchantment", targetCreature),
                "Temporal Machinations" => ("Artifact", targetCreature),
                _ => throw new InvalidOperationException($"Missing fixture for {name}."),
            };
            var ownCreature = game.Place(you, "Grizzly Bears");
            var ownEnchantment = name == "Calming Verse" ? game.Place(you, "Fevered Visions") : null;
            var foeEnchantment = name == "Calming Verse" ? game.Place(foe, "Fevered Visions") : null;
            if (met) game.Place(you, kind switch
            {
                "Land" => "Forest",
                "Desert" => "Desert",
                "Enchantment" => "Fevered Visions",
                "Giant" => "Hill Giant",
                "Faerie" => "Faerie Seer",
                "Kithkin" => "Goldmeadow Stalwart",
                "Rabbit" => "Vizzerdrix",
                "Treefolk" => "Treefolk Harbinger",
                "Wizard" => "Prodigal Sorcerer",
                "Equipment" => "Bonesplitter",
                _ => "Sol Ring",
            });
            var top = you.Zones.Library.CardsView.Take(2).ToArray();
            var before = foe.LifeTotal;
            game.SetTurn(you);
            game.AddMana(you, "WWUUBBRRGGGCCCC");
            if (met && name == "Failed Fording") game.Script(you).QueueSurveilDecision(new([top[0]], []));
            if (met && name is "Taken by Nightmares" or "Rabbit Response") game.Script(you).QueueScryDecision(new(top, []));
            var spell = game.Place(you, name, ZoneType.Hand);
            Assert.True(await game.CastAsync(you, spell, target is null ? [] : [target]));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            var makesToken = name == "Strength of Arms";
            var draws = name is "Giant's Ire" or "Peppersmoke" or "Rootgrapple" or "Sage's Dousing"
                or "Surge of Thoughtweft" or "Temporal Machinations";
            Assert.Equal(met && draws ? 1 : 0, you.Zones.Hand.Count);
            Assert.Equal(met && makesToken ? 1 : 0, you.Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true }));
            switch (name)
            {
                case "Calming Verse":
                    Assert.Equal(ZoneType.Graveyard, foeEnchantment!.Zone);
                    Assert.Equal(met ? ZoneType.Graveyard : ZoneType.Battlefield, ownEnchantment!.Zone);
                    break;
                case "Failed Fording":
                    Assert.Equal(ZoneType.Hand, targetArtifact.Zone);
                    Assert.Equal(met ? ZoneType.Graveyard : ZoneType.Library, top[0].Zone);
                    break;
                case "Giant's Ire": Assert.Equal(before - 4, foe.LifeTotal); break;
                case "Peppersmoke": Assert.Equal(1, targetCreature.GetEffectivePower()); break;
                case "Sage's Dousing":
                    Assert.Equal(ZoneType.Graveyard, ((Majik.Core.Spells.ISpell)target!).Card.Zone);
                    break;
                case "Rabbit Response":
                    Assert.Equal((4, 3), (((Permanent)ownCreature).GetEffectivePower(), ((Permanent)ownCreature).GetEffectiveToughness()));
                    Assert.Equal(2, targetCreature.GetEffectivePower());
                    Assert.Equal(!met, you.Zones.Library.CardsView[0] == top[0]);
                    break;
                case "Rootgrapple": Assert.Equal(ZoneType.Graveyard, targetArtifact.Zone); break;
                case "Strength of Arms": Assert.Equal(4, targetCreature.GetEffectivePower()); break;
                case "Surge of Thoughtweft": Assert.Equal(3, ((Permanent)ownCreature).GetEffectivePower()); break;
                case "Taken by Nightmares":
                    Assert.Equal(ZoneType.Exile, targetCreature.Zone);
                    Assert.Equal(!met, you.Zones.Library.CardsView[0] == top[0]);
                    break;
                case "Temporal Machinations": Assert.Equal(ZoneType.Hand, targetCreature.Zone); break;
            }
        }
    }
}
