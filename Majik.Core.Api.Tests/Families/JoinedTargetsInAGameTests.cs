using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class JoinedTargetsInAGameTests
{
    [Theory]
    [InlineData("Target creature gets +1/+1 until end of turn. Another target creature gets -1/-1 until end of turn. Seek a card.")]
    [InlineData("Target creature gets +1/+1 until end of turn. Another target creature gets -1/-1 until end of turn. Untap that creature.")]
    [InlineData("Return target creature card from your graveyard to your hand. You gain 2 life. Draw a card. Scry 1.")]
    [InlineData("Return target creature card from your graveyard to your hand. If you do, draw a card.")]
    [InlineData("Another target creature gets +2/+2 until end of turn. Another target creature gets -2/-2 until end of turn.")]
    public void UnprovedContinuationsStayRefused(string line)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", ManaCost = "{2}{B}{G}", OracleText = line };
        Assert.Null(DefinitionGenerator.Generate(row).Card);
    }

    [Fact]
    public void ATargetMeasuredAmountCannotBeReboundAsAnIndependentStep()
    {
        QuantityDef[] amounts = [new QuantityDef.TargetPower(1), new QuantityDef.TargetPermanentManaValue(1),
            new QuantityDef.TargetSpellManaValue(1), new QuantityDef.TargetHandSize(1),
            new QuantityDef.Scaled(new QuantityDef.TargetPower(1), 2)];
        foreach (var amount in amounts)
        {
            var steps = new EffectDef.Instructions(Seq.Of<EffectDef>(
                new EffectDef.Destroy(new Affected.Target(0)), new EffectDef.DealDamage(new Affected.Target(1), amount)))
                { Joins = Seq.Of(EffectDef.StepJoin.Sentence) };
            Assert.False(JoinedTargets.Independent(steps, [TargetSpec.Creature(), TargetSpec.Creature()]));
        }
    }

    [Theory]
    [InlineData("spell")]
    [InlineData("activation")]
    [InlineData("trigger")]
    public async Task TheFirstRequestLeavesTheOnlyLegalSecondTargetAvailable(string host)
    {
        using var game = Table.New();
        var you = game.Alice;
        var needed = game.Place(you, "Craw Wurm");
        var other = game.Place(game.Bob, "Grizzly Bears");
        var first = TargetSpec.Creature();
        var second = TargetSpec.CreatureYouControl() with { Rules = first.Rules with { DistinctFromRequest = 0 } };
        var targets = Seq.Of(first, second);
        var effect = new EffectDef.DealDamage(new Affected.Target(1), QuantityDef.Of(2), new Affected.Target(0));
        var definition = host switch
        {
            "spell" => CardDefinition.Sorcery("Target fixture", "{G}").WithSpell(new SpellDef(targets, effect)),
            "activation" => CardDefinition.Artifact("Target fixture", "{1}").WithAbility(
                new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{G}")), targets, effect, TimingDef.AnyTime)),
            _ => CardDefinition.Artifact("Target fixture", "{1}").WithAbility(
                new TriggeredAbilityDef(new TriggerDef.EntersSelf(), effect, targets)),
        };
        var fixture = DefinitionBuild.Build(definition.Build(), you);
        game.Script(you).QueueTargets([other]);
        game.Script(you).QueueTargets([needed]);
        game.AddMana(you, "G");
        if (host == "spell")
        {
            game.Place(you, fixture, ZoneType.Hand);
            Assert.True(await game.CastAsync(you, fixture));
        }
        else if (host == "activation")
        {
            game.Place(you, fixture);
            Assert.True(await game.ActivateAsync(you, Assert.Single(fixture.Abilities.OfType<ActivatedAbility>())));
        }
        else await game.EnterAsync(you, Assert.IsAssignableFrom<Card>(fixture));
        await game.ResolveAsync();

        Assert.Collection(game.Script(you).TargetRequestsSeen,
            request => Assert.Same(other, Assert.Single(request.LegalCandidates)),
            request => Assert.Same(needed, Assert.Single(request.LegalCandidates)));
    }

    [Theory]
    [InlineData(EffectDef.StepJoin.And, EffectDef.StepSubject.Shared, true)]
    [InlineData(EffectDef.StepJoin.And, EffectDef.StepSubject.ExplicitGroup, false)]
    [InlineData(EffectDef.StepJoin.Sentence, EffectDef.StepSubject.Usual, false)]
    public async Task OnlyARepeatedGroupSubjectIsEvaluatedAgain(EffectDef.StepJoin join, EffectDef.StepSubject subject, bool keepsCreature)
    {
        using var game = Table.New();
        var you = game.Alice;
        var bear = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Grizzly Bears"));
        var group = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtMost(2)));
        var effects = new EffectDef.Instructions(Seq.Of<EffectDef>(
            new EffectDef.ModifyPt(group, QuantityDef.Of(1), QuantityDef.Of(1), DurationDef.UntilEndOfTurn),
            new EffectDef.GrantKeywords(group, Seq.Of(new AbilityDef.Keyword("Trample")), DurationDef.UntilEndOfTurn)))
        {
            Joins = Seq.Of(join),
            Subjects = subject != EffectDef.StepSubject.Usual ? Seq.Of(EffectDef.StepSubject.Usual, subject) : default,
        };
        var spell = game.Place(you, DefinitionBuild.Build(CardDefinition.Sorcery("Group fixture", "{G}")
            .WithSpell(new SpellDef(default, effects)).Build(), you), ZoneType.Hand);
        game.AddMana(you, "G");
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Equal(3, bear.GetEffectivePower());
        Assert.Equal(keepsCreature, bear.HasEffectiveKeyword("Trample"));
    }

    [Theory]
    [InlineData("Destroy target creature. Destroy target artifact.", false)]
    [InlineData("Target creature can't block this turn. Draw a card.", false)]
    [InlineData("Target creature gets +2/+2 until end of turn. Another target creature gets -2/-2 until end of turn.", true)]
    [InlineData("Target player loses 2 life. Destroy target creature.", false)]
    public async Task NewlyReadSpellStepsHaveTheirOwnEffects(string line, bool pumps)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var creature = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Hill Giant"));
        var artifact = game.Place(game.Bob, "Mind Stone");
        var row = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", ManaCost = "{B}", OracleText = line };
        var family = new OrderedStepsSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        var parsed = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var card = game.Place(you, DefinitionBuild.Build(CardDefinition.Sorcery("Fixture", "{B}")
            .WithSpell(parsed).Build(), you), ZoneType.Hand);
        game.AddMana(you, "B");
        var before = you.Zones.Hand.Count;
        if (line.StartsWith("Destroy", StringComparison.Ordinal))
            Assert.True(await game.CastAsync(you, card, creature, artifact));
        else if (line.StartsWith("Target player", StringComparison.Ordinal))
            Assert.True(await game.CastAsync(you, card, game.Bob, creature));
        else if (pumps)
            Assert.True(await game.CastAsync(you, card, game.Place(you, "Hill Giant"), creature));
        else Assert.True(await game.CastAsync(you, card, creature));
        await game.ResolveAsync();

        if (line.StartsWith("Destroy", StringComparison.Ordinal)) Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        if (line.Contains("Destroy target creature", StringComparison.Ordinal)) Assert.Equal(ZoneType.Graveyard, creature.Zone);
        if (line.StartsWith("Target player", StringComparison.Ordinal)) Assert.Equal(18, game.Bob.LifeTotal);
        if (pumps) Assert.Equal(1, creature.GetEffectivePower());
        if (line.Contains("can't block", StringComparison.Ordinal))
        {
            Assert.True(game.Services.Effects.HasRestriction(creature, Majik.Core.Effects.CombatRestriction.CannotBlock));
            Assert.Equal(before, you.Zones.Hand.Count);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewlyReadActivationsDrawAndPumpTheirPrintedSubject(bool targets)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var text = targets ? "{T}: Draw a card, then target creature gets +1/+1 until end of turn."
            : "{T}: Attacking Spirits get +1/+0 until end of turn, then draw a card.";
        var card = new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = text };
        var printed = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        var built = DefinitionGenerator.ReadPermanentLine(card, printed);
        Assert.NotNull(built);
        var frame = Assert.Single(built.Abilities.OfType<ActivatedAbilityDef>());
        var source = game.Place(you, DefinitionBuild.Build(CardDefinition.Artifact("Fixture", "{2}").WithAbility(frame).Build(), you));
        var spirit = CardDefinition.Creature("Spirit witness", "{1}", 2, 2).WithSubtype(CardSubtype.Spirit).Build();
        var attacker = Assert.IsAssignableFrom<Permanent>(game.Place(you, DefinitionBuild.Build(spirit, you)));
        var bystander = Assert.IsAssignableFrom<Permanent>(game.Place(you, DefinitionBuild.Build(spirit, you)));
        if (!targets)
        {
            game.SetTurn(you, StepStateType.DeclareBlockers);
            game.Game.BeginCombat(you).DeclareAttackers([new(attacker, game.Bob)]);
        }
        var draws = game.Record<CardDrawnEvent>();
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(you, ability, targets ? [attacker] : Array.Empty<object>()));
        await game.ResolveAsync();
        Assert.Single(draws, draw => draw.Player == you);
        Assert.Equal(3, attacker.GetEffectivePower());
        Assert.Equal(targets ? 3 : 2, attacker.GetEffectiveToughness());
        Assert.Equal(2, bystander.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task BadlandsRevivalCanNameOneCardTwiceOrChooseNothing(int seats, bool sameCard)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var dead = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var spell = Place(game, you, "Badlands Revival");
        game.SetTurn(you);
        game.AddMana(you, "GGGBB");
        for (var slot = 0; slot < 2; slot++) game.Script(you).QueueTargets(sameCard ? [dead] : []);
        await Announce(game, you, spell);
        Assert.All(game.Script(you).TargetRequestsSeen, req => Assert.Contains(dead, req.LegalCandidates));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(sameCard ? ZoneType.Battlefield : ZoneType.Graveyard, dead.Zone);
        Assert.Equal(sameCard ? 1 : 0, moves.Count(move => move.Card == dead));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 3)]
    public async Task LeechingBiteKeepsEachLegalTarget(int seats, int gone)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var first = (Permanent)game.Place(you, "Hill Giant");
        var second = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var spell = Place(game, you, "Leeching Bite");
        game.SetTurn(you);
        game.AddMana(you, "GG");
        game.Script(you).QueueTargets([first]);
        game.Script(you).QueueTargets([second]);
        await Announce(game, you, spell);
        Assert.Collection(game.Script(you).TargetRequestsSeen,
            request => Assert.Contains(first, request.LegalCandidates),
            request =>
            {
                Assert.EndsWith("another target creature", request.Description, StringComparison.Ordinal);
                Assert.DoesNotContain(first, request.LegalCandidates);
                Assert.Contains(second, request.LegalCandidates);
            });
        if ((gone & 1) != 0) ScenarioKit.Leave(game, first, ZoneType.Exile);
        if ((gone & 2) != 0) ScenarioKit.Leave(game, second, ZoneType.Exile);
        await game.ResolveAsync();
        if ((gone & 1) == 0) Assert.Equal(4, first.GetEffectivePower());
        if ((gone & 2) == 0) Assert.Equal(2, second.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, "Blossoming Defense", "G", 5)]
    [InlineData(4, "Cloudshift", "W", 3)]
    [InlineData(4, "Turn Against", "4R", 2)]
    public async Task AResponseCanProtectOrReplaceOneTargetWithoutStoppingTheOther(
        int seats, string response, string mana, int expectedPower)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var other = game.Players[^1];
        var first = (Permanent)game.Place(you, "Hill Giant");
        var second = (Permanent)game.Place(other, "Hill Giant");
        game.AddMana(you, "GG");
        Assert.True(await game.CastAsync(you, Place(game, you, "Leeching Bite"), first, second));

        // CR 400.7, 608.2b, 702.11b: changing controllers keeps the target's identity.
        var responder = response == "Turn Against" ? you : other;
        await ScenarioKit.Cast(game, responder, response, mana, second);
        await game.ResolveAsync();

        Assert.Equal(4, first.GetEffectivePower());
        Assert.Equal(expectedPower, second.GetEffectivePower());
        if (responder == you) Assert.Same(you, second.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EmergeFromTheCocoonGainsNoLifeWhenItsOnlyTargetLeaves(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var dead = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Script(you).QueueTargets([dead]);
        game.AddMana(you, "WWWWW");
        Assert.True(await game.CastAsync(you, Place(game, you, "Emerge from the Cocoon")));
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(dead, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(ZoneType.Exile, dead.Zone);
    }

    [Fact]
    public async Task LeechingBiteNeedsTwoDistinctCreaturesToCast()
    {
        using var game = Table.New();
        var you = game.Alice;
        game.Place(you, "Hill Giant");
        var spell = Place(game, you, "Leeching Bite");
        game.AddMana(you, "GG");
        Assert.False(await game.CastAsync(you, spell));
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    [Fact]
    public async Task ACopyCanRetargetBothStepsButStillNeedsDistinctCreatures()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var first = (Permanent)game.Place(you, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        var newFirst = (Permanent)game.Place(game.Bob, "Hill Giant");
        var newSecond = (Permanent)game.Place(game.Carol, "Hill Giant");
        game.AddMana(you, "GG");
        game.Script(you).QueueTargets([first]);
        game.Script(you).QueueTargets([second]);
        Assert.True(await game.CastAsync(you, Place(game, you, "Leeching Bite")));
        game.Script(game.Bob).QueueYesNo(true);
        await ScenarioKit.CopyAndResolve(game, game.Bob, [newFirst, newSecond]);
        Assert.Equal(4, first.GetEffectivePower());
        Assert.Equal(2, second.GetEffectivePower());
        Assert.Equal(4, newFirst.GetEffectivePower());
        Assert.Equal(2, newSecond.GetEffectivePower());
        Assert.DoesNotContain(newFirst, game.Script(game.Bob).TargetRequestsSeen[^1].LegalCandidates);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task MacabreWaltzDiscardsFromTheUpdatedHand(int seats, bool chooseCreature)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var returned = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var spare = game.Place(you, "Island", ZoneType.Hand);
        var spell = Place(game, you, "Macabre Waltz");
        game.AddMana(you, "BB");
        game.Script(you).QueueTargets(chooseCreature ? [returned] : []);
        game.Script(you).QueueFromHand(choices =>
        {
            Assert.Equal(chooseCreature, choices.Contains(returned));
            return chooseCreature ? returned : spare;
        });
        Assert.True(await game.CastAsync(you, spell));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(chooseCreature ? [ZoneType.Hand, ZoneType.Graveyard] : Array.Empty<ZoneType>(),
            moves.Where(move => move.Card == returned).Select(move => move.ToZone));
        Assert.Equal(chooseCreature ? ZoneType.Hand : ZoneType.Graveyard, spare.Zone);
    }

    [Fact]
    public void TwoDistinctTargetsInspectFortyCandidatesOncePerRequest()
    {
        using var game = Table.New();
        for (var index = 0; index < 20; index++)
        {
            game.Place(game.Alice, "Hill Giant");
            game.Place(game.Bob, "Hill Giant");
        }

        var card = Assert.IsAssignableFrom<Card>(Place(game, game.Alice, "Leeching Bite"));
        var spell = card.Definition!.Faces[0].Spell!;
        var effects = Assert.IsType<EffectDef.Instructions>(spell.Effect);
        var visits = 0;
        var value = JoinedTargetWorth.Value(effects, slot => spell.Targets[slot], game.Context(),
            new TargetChooser(game.Alice, card, SourceIsSpell: true), _ =>
            {
                visits++;
                return false;
            });

        Assert.NotNull(value);
        Assert.Equal(80, visits);
        Assert.Same(game.Alice, Assert.IsAssignableFrom<Permanent>(value.Value.Aim).Controller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachBotChoosesAnAllyToPumpAndAnOpponentToShrink(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 448, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var friendly = (Permanent)game.Place(you, "Hill Giant");
        var hostile = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var spell = Place(game, you, "Consume Strength");
        game.SetTurn(you, StepStateType.PreCombatMain);
        game.AddMana(you, "BGG");
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Equal(5, friendly.GetEffectivePower());
        Assert.Equal(1, hostile.GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RallyGrantsHasteToItsNewTokensAndTheHumansAlreadyThere(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        Permanent Human(Player owner)
        {
            var def = CardDefinition.Creature("Human witness", "{1}", 1, 1)
                .WithSubtypes(Majik.Core.Cards.Types.CardSubtype.Human).Build();
            return (Permanent)game.Place(owner, DefinitionBuild.Build(def, owner));
        }
        var existing = Human(you);
        var other = Human(game.Players[^1]);
        game.AddMana(you, "RR");
        Assert.True(await game.CastAsync(you, Place(game, you, "Rally at the Hornburg")));
        await game.ResolveAsync();
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(token => token.IsToken).ToArray();
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens.Append(existing), human => Assert.True(human.HasEffectiveKeyword("Haste")));
        Assert.False(other.HasEffectiveKeyword("Haste"));
        Assert.False(Human(you).HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task EssenceCaptureKeepsTheCounterOnItsOwnRequest(int seats, bool chooseCreature)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var friendly = (Permanent)game.Place(you, "Hill Giant");
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var creature = await ScenarioKit.Cast(game, foe, "Grizzly Bears", "GG");
        var onStack = Assert.Single(game.Services.Stack.GetAll());
        game.SetTurn(you);
        var spell = Place(game, you, "Essence Capture");
        game.AddMana(you, "UU");
        game.Script(you).QueueTargets([onStack]);
        game.Script(you).QueueTargets(chooseCreature ? [friendly] : []);
        await Announce(game, you, spell);
        if (chooseCreature) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", onStack);
        await game.ResolveAsync();
        Assert.Equal(chooseCreature ? 1 : 0, friendly.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    private static async Task Announce(TestGame game, Player player, ICard spell)
    {
        var rejected = game.Record<Majik.Core.Domain.DomainEvents.CastReversedEvent>();
        var cast = await game.CastAsync(player, spell);
        Assert.True(cast, $"{spell.Name} should cast. {string.Join(" ", rejected.Select(entry => entry.Reason))}");
    }

    private static ICard Place(TestGame game, Player player, string name, ZoneType zone = ZoneType.Hand)
    {
        var result = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return game.Place(player, DefinitionBuild.Build(result.Card.Definition, player), zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task AetherHelixReturnsTheSurvivingTarget(int seats, bool exileGraveyardCard)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var definition = Assert.IsType<CardDefinition>(
            DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName("Aether Helix")!).Card?.Definition);
        var you = game.Alice;
        var permanent = game.Place(game.Players[^1], "Hill Giant");
        var dead = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        game.AddMana(you, "UUUUG");
        game.Script(you).QueueTargets([permanent]);
        game.Script(you).QueueTargets([dead]);
        Assert.True(await game.CastAsync(you, spell));
        Assert.Collection(game.Script(you).TargetRequestsSeen,
            request => Assert.Contains(permanent, request.LegalCandidates),
            request => Assert.Contains(dead, request.LegalCandidates));

        using (game.Game.EnterScope())
        {
            var lost = exileGraveyardCard ? dead : permanent;
            game.Services.Zones.MoveCard(lost, lost.Zone, ZoneType.Exile);
        }

        await game.ResolveAsync();
        Assert.Equal(exileGraveyardCard ? ZoneType.Hand : ZoneType.Exile, permanent.Zone);
        Assert.Equal(exileGraveyardCard ? ZoneType.Exile : ZoneType.Hand, dead.Zone);
    }
}
