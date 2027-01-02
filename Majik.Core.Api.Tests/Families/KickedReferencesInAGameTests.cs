using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("both cast forms at two and four seats, copies with new targets, and the relevant zone changes")]
public sealed class KickedReferencesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void BothTableSizesAdmitAllSixCards(int seats) =>
        Assert.Empty(CardPlayability.RefusedIn(
            ["Divine Resilience", "Josu Vess, Lich Knight", "Orim's Thunder", "Skyclave Relic", "Stall for Time",
                "Zuko's Conviction"],
            EmbeddedCardRepository.Shared, seats));

    [Theory]
    [InlineData(2, false, false, false)]
    [InlineData(2, true, false, false)]
    [InlineData(4, true, false, false)]
    [InlineData(4, true, false, true)]
    [InlineData(4, true, true, false)]
    [InlineData(4, true, true, true)]
    public async Task AnotherTargetIsDistinctAndExistsOnlyWhenKicked(int seats, bool kicked, bool firstLeaves, bool riderLeaves)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (caster, foe) = (game.Alice, game.Players[^1]);
        var first = game.Place(foe, "Hill Giant");
        var second = kicked ? game.Place(foe, "Grizzly Bears") : null;
        var card = PlaceSpell(game, "Jilt");
        game.SetTurn(caster);
        game.AddMana(caster, card.ManaCost);
        if (kicked)
            game.AddMana(caster, Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card)).KickerCost.ToBraceString());

        game.Script(caster).QueueTargets([first]);
        if (second is not null) game.Script(caster).QueueTargets([second]);
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : [])));

        var requests = game.Script(caster).TargetRequestsSeen;
        Assert.Equal(kicked ? 2 : 1, requests.Count);
        if (second is not null)
        {
            Assert.DoesNotContain(first, requests[1].LegalCandidates);
            Assert.Contains(second, requests[1].LegalCandidates);
            if (riderLeaves) ScenarioKit.Leave(game, second, ZoneType.Exile);
        }

        if (firstLeaves) ScenarioKit.Leave(game, first, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(firstLeaves ? ZoneType.Exile : ZoneType.Hand, first.Zone);
        if (second is not null)
            Assert.Equal(riderLeaves ? ZoneType.Exile : ZoneType.Graveyard, second.Zone);
    }

    // CR 608.2b, 608.2h: a legal artifact contributes its last mana value even after the first step destroys it.
    [Theory]
    [InlineData(2, false, false, false)]
    [InlineData(2, true, false, false)]
    [InlineData(4, true, false, false)]
    [InlineData(4, true, true, false)]
    [InlineData(4, true, false, true)]
    [InlineData(4, true, true, true)]
    public async Task DamageUsesTheLegalFirstTargetsLastManaValue(
        int seats, bool kicked, bool artifactLeaves, bool creatureLeaves)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (you, foe) = (game.Alice, game.Players[^1]);
        var artifact = game.Place(foe, "Icy Manipulator");
        var creature = game.Place(foe, "Hill Giant");
        var hits = game.Record<DamageDealtEvent>();
        var card = (Card)game.Place(you, "Orim's Thunder", ZoneType.Hand);
        var kicker = PrintedCastCosts.Kicker(card)!;
        game.SetTurn(you);
        game.AddMana(you, card.ManaCost);
        game.Script(you).QueueTargets([artifact]);
        if (kicked)
        {
            game.AddMana(you, kicker.KickerCost.ToBraceString());
            game.Script(you).QueueTargets([creature]);
        }

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: kicked ? [kicker] : [])));
        Assert.Equal(kicked ? 2 : 1, game.Script(you).TargetRequestsSeen.Count);
        if (artifactLeaves) ScenarioKit.Leave(game, artifact, ZoneType.Exile);
        if (creatureLeaves) ScenarioKit.Leave(game, creature, ZoneType.Exile);
        await game.ResolveAsync();

        var hitsCreature = kicked && !artifactLeaves && !creatureLeaves;
        Assert.Equal(artifactLeaves ? ZoneType.Exile : ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(creatureLeaves ? ZoneType.Exile : hitsCreature ? ZoneType.Graveyard : ZoneType.Battlefield, creature.Zone);
        Assert.Equal(hitsCreature ? 4 : 0, hits.Where(hit => hit.TargetCard == creature).Sum(hit => hit.Amount));
    }

    // CR 115.10, 608.2c: "that player" and "that creature" are what the first sentence targeted. The line is read here, so a
    // reading that asked for a target of its own would show in the requests and in who is affected.
    [Theory]
    [InlineData("Aggressive Sabotage")]
    [InlineData("Hypnotic Cloud")]
    [InlineData("Gift of Growth")]
    [InlineData("Shell Shield")]
    [InlineData("Vampire's Bite")]
    public async Task APronounTakesNoTargetOfItsOwn(string name)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var (you, foe) = (game.Alice, game.Players[^1]);
        var named = (Permanent)game.Place(you, "Hill Giant");
        var other = (Permanent)game.Place(you, "Hill Giant");
        foreach (var player in game.Players)
            foreach (var held in new[] { "Forest", "Island", "Swamp", "Plains", "Mountain" }) game.Place(player, held, ZoneType.Hand);
        var card = PlaceSpell(game, name);
        var ofPlayer = Assert.Single(game.Context(you).SpellDefinitions!(card, you)!.TargetRequests).Spec == TargetSpec.Player();
        var kicker = PrintedCastCosts.Kicker(card)!;
        game.SetTurn(you);
        game.AddMana(you, card.ManaCost);
        game.AddMana(you, kicker.KickerCost.ToBraceString());
        game.Script(you).QueueTargets([ofPlayer ? foe : named]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        Assert.Single(game.Script(you).TargetRequestsSeen);
        await game.ResolveAsync();

        Assert.Equal(name switch { "Hypnotic Cloud" => (2, 20), "Aggressive Sabotage" => (3, 17), _ => (5, 20) },
            (foe.Zones.Hand.Count, foe.LifeTotal));
        Assert.All(game.Players.Where(player => player != foe), player => Assert.Equal((5, 20), (player.Zones.Hand.Count, player.LifeTotal)));
        Assert.Equal(name switch { "Gift of Growth" => (7, 7), "Shell Shield" => (3, 6), "Vampire's Bite" => (6, 3), _ => (3, 3) },
            (named.GetEffectivePower(), named.GetEffectiveToughness()));
        Assert.Equal(name == "Shell Shield", named.HasEffectiveKeyword("Hexproof"));
        Assert.Equal(name == "Vampire's Bite", named.HasEffectiveKeyword("Lifelink"));
        Assert.Equal((3, 3), (other.GetEffectivePower(), other.GetEffectiveToughness()));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Aggressive Sabotage")]
    [InlineData("Blood Beckoning")]
    [InlineData("Fight with Fire")]
    [InlineData("Fires of Victory")]
    [InlineData("Gift of Growth")]
    [InlineData("Heroic Charge")]
    [InlineData("Hypnotic Cloud")]
    [InlineData("Jilt")]
    [InlineData("Joint Exploration")]
    [InlineData("Probe")]
    [InlineData("Savage Offensive")]
    [InlineData("Shell Shield")]
    [InlineData("Tolarian Geyser")]
    [InlineData("Urborg Repossession")]
    [InlineData("Vampire's Bite")]
    [InlineData("Divine Resilience")]
    [InlineData("Orim's Thunder")]
    [InlineData(KickedSpellGame.Stall)]
    [InlineData("Zuko's Conviction")]
    public async Task EachPrintedFormResolvesAtTwoAndFourSeats(string name)
    {
        var scenarios = new KickedSpellGame();
        await scenarios.Play(name, Variant.Plain, 2);
        await scenarios.Play(name, Variant.Plain, 4);
        await scenarios.Play(name, Variant.Copy, 4);
        await scenarios.Play(name, Variant.ControlChange, 4);
        await scenarios.Play(name, Variant.Plain, 4, restInPeace: true);
    }

    [Theory]
    [InlineData("Urborg Repossession", false, false)]
    [InlineData("Urborg Repossession", true, false)]
    [InlineData("Urborg Repossession", false, true)]
    [InlineData("Urborg Repossession", true, true)]
    [InlineData("Blood Beckoning", false, true)]
    [InlineData("Blood Beckoning", true, true)]
    public async Task ASeededBotUsesKickerOnlyWhenTheRiderCanHelp(string name, bool shipped, bool kickerHasTargets)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 71, dave: seat);
        var you = game.Alice;
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());

        var spell = game.Place(you, name, ZoneType.Hand);
        var creature = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var extra = kickerHasTargets ? game.Place(you, "Hill Giant", ZoneType.Graveyard) : null;
        foreach (var land in new[] { "Swamp", "Forest", "Forest", "Forest" }) game.Place(you, land);
        game.SetTurn(you, turn: 2);
        var casts = game.Record<SpellCastEvent>();

        var result = await game.PlayOnAsync(you, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);

        Assert.True(result.TurnsPlayed > 0);
        var cast = Assert.Single(casts, item => item.Spell.Card == spell);
        Assert.Equal(kickerHasTargets, Assert.IsType<StackSpell>(cast.Spell).WasKicked);
        Assert.NotEqual(ZoneType.Graveyard, creature.Zone);
        if (extra is not null) Assert.NotEqual(ZoneType.Graveyard, extra.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DivineResilienceCanAnnounceZeroTargetsWhenKicked(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var spell = (Card)game.Place(you, "Divine Resilience", ZoneType.Hand);
        var leftAlone = (Permanent)game.Place(you, "Hill Giant");
        var price = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(spell));
        game.AddMana(you, spell.ManaCost);
        game.AddMana(you, price.KickerCost.ToBraceString());
        game.Script(you).QueueTargets([]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AdditionalCosts: [price])));
        Assert.Equal(0, Assert.Single(game.Script(you).TargetRequestsSeen).MinTargets);
        await game.ResolveAsync();
        Assert.False(leftAlone.HasEffectiveKeyword("Indestructible"));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(false, "Icy Manipulator", true, true, true)]
    [InlineData(true, "Icy Manipulator", true, true, true)]
    [InlineData(false, "Sol Ring", true, true, false)]
    [InlineData(true, "Sol Ring", true, true, false)]
    [InlineData(false, "Icy Manipulator", false, true, false)]
    [InlineData(true, "Icy Manipulator", false, true, false)]
    [InlineData(false, "Icy Manipulator", true, false, false)]
    [InlineData(true, "Icy Manipulator", true, false, false)]
    public async Task BothBotsValueTheExtraDamage(bool shipped, string artifact, bool hasCreature, bool canPay, bool expectsKick)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 71, dave: seat);
        var (you, foe) = (game.Alice, game.Bob);
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());

        var spell = game.Place(you, "Orim's Thunder", ZoneType.Hand);
        var first = game.Place(foe, artifact);
        var second = hasCreature ? game.Place(foe, "Hill Giant") : null;
        foreach (var land in new[] { "Plains", "Forest", "Forest" }) game.Place(you, land);
        if (canPay) game.Place(you, "Mountain");
        game.SetTurn(you, turn: 2);
        var casts = game.Record<SpellCastEvent>();

        await game.PlayOnAsync(you, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);

        var cast = Assert.Single(casts, item => item.Spell.Card == spell);
        Assert.Equal(expectsKick, Assert.IsType<StackSpell>(cast.Spell).WasKicked);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        if (second is not null)
            Assert.Equal(expectsKick ? ZoneType.Graveyard : ZoneType.Battlefield, second.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsKickStallOnlyForOpposingCreatures(bool shipped, bool hasOpponentCreature)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 71, dave: seat);
        var (you, foe) = (game.Alice, game.Bob);
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());

        var spell = game.Place(you, KickedSpellGame.Stall, ZoneType.Hand);
        var own = (Permanent)game.Place(you, "Hill Giant");
        var opposing = hasOpponentCreature ? (Permanent)game.Place(foe, "Hill Giant") : null;
        foreach (var land in new[] { "Plains", "Island", "Forest", "Forest", "Forest" }) game.Place(you, land);
        game.SetTurn(you, turn: 2);
        var casts = game.Record<SpellCastEvent>();

        await game.PlayOnAsync(you, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);

        var cast = Assert.Single(casts, item => item.Spell.Card == spell);
        Assert.Equal(hasOpponentCreature, Assert.IsType<StackSpell>(cast.Spell).WasKicked);
        Assert.Equal(0, own.Counters.Count(CounterType.Stun));
        if (opposing is not null) Assert.Equal(1, opposing.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheDamageForecastVisitsEachCandidateOncePerRequest(int creatures)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var artifact = game.Place(game.Bob, "Icy Manipulator");
        for (var index = 0; index < creatures; index++)
            game.Place(game.Bob, "Hill Giant");
        var card = (Card)game.Place(caster, "Orim's Thunder", ZoneType.Hand);
        var spell = card.Definition!.Faces[0].Spell!.Kicked!;
        var effect = Assert.IsType<EffectDef.Instructions>(spell.Effect);
        var visits = 0;

        var result = JoinedTargetWorth.Value(effect, slot => spell.Targets[slot], game.Context(),
            new TargetChooser(caster, card, SourceIsSpell: true), _ =>
            {
                visits++;
                return false;
            });

        Assert.Equal(1 + creatures, visits);
        Assert.Same(creatures == 0 ? null : artifact, result!.Value.Aim);
    }

    // CR 115.1, 608.2c: the mana value is no part of the target. The spell is cast at anything and looks at it as it resolves.
    [Theory]
    [InlineData("Overload", false)]
    [InlineData("Overload", true)]
    [InlineData("Prohibit", false)]
    [InlineData("Prohibit", true)]
    public async Task ATooExpensiveObjectIsALegalTargetAndStays(string name, bool kicked)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
            var (you, foe) = (game.Alice, game.Players[^1]);
            var big = game.Place(foe, name == "Overload" ? "Wurmcoil Engine" : "Craw Wurm", name == "Overload" ? ZoneType.Battlefield : ZoneType.Hand);
            if (name == "Prohibit") game.PushSpell(foe, big);
            var target = name == "Overload" ? (object)big : game.Services.Stack.Top!;
            var spell = (Card)game.Place(you, name, ZoneType.Hand);
            var kicker = PrintedCastCosts.Kicker(spell)!;
            game.SetTurn(you);
            game.AddMana(you, spell.ManaCost!);
            if (kicked) game.AddMana(you, kicker.KickerCost.ToBraceString());
            game.Script(you).QueueTargets([target]);

            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AdditionalCosts: kicked ? [kicker] : [])));
            Assert.Contains(target, Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates);
            await game.ResolveAsync();

            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            Assert.Equal(ZoneType.Battlefield, big.Zone);
        }
    }

    private static Card PlaceSpell(TestGame game, string name)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = PrintedLines.Of(printed).Where(line => line.Number > 0).ToArray();
        var reading = Assert.Single(lines, line => !line.Text.StartsWith("Kicker ", StringComparison.Ordinal));
        var family = new InstructionSpellFamily();
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(Assert.IsType<LineReading>(family.Read(printed, reading))));
        var builder = CardDefinition.Instant("Kicked Reference Fixture", printed.ManaCost!)
            .WithAbility(new KickerDef(Assert.Single(lines, line => line.Text.StartsWith("Kicker ", StringComparison.Ordinal)).Text[7..]));
        builder.Spell(targets => { foreach (var target in spell.Targets) targets.Target(target); },
            spell.Effect, spell.Kicked, spell.Wording);
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice), ZoneType.Hand);
    }
}
