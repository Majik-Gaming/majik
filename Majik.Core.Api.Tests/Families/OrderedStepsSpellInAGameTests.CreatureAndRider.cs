using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    [GeneratedRegex(@"^Up to (?<max>one|two|three|four) target creatures? (?:each )?gets? (?<p>[+-]\d+)/(?<t>[+-]\d+) until end of turn\. (?:(?:You gain (?<life>\d+) life)|(?:Create a (?<token>Food|Clue) token))\.$")]
    private static partial Regex OptionalCreatureBoost();

    [GeneratedRegex(@"^Target creature gets (?<p>[+-]\d+)/(?<t>[+-]\d+) until end of turn\. If you control a (?<kind>Wizard), draw a card\.$")]
    private static partial Regex ConditionalDrawAfterChange();

    [GeneratedRegex(@"^All creatures get (?<p>-\d+)/(?<t>-\d+) until end of turn\. Scry (?<scry>\d+)\.$")]
    private static partial Regex SweepThenScry();

    private static async Task ShrinksTheTableBeforeScrying(string name, int seats, Match words)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var bodies = game.Players.Select(p => (Permanent)game.Place(p, "Craw Wurm")).ToArray();
        var small = game.Players.Select(p => (Permanent)game.Place(p, "Memnite")).ToArray();
        var rock = (Permanent)game.Place(game.Bob, "Sol Ring");
        var scries = new List<KeywordActionEvent>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action != KeywordActionFamilies.Scry) return;
            // CR 608.2c, 704.4: the power changes first, while creatures with zero toughness still await state-based actions.
            Assert.All(bodies, creature => Assert.Equal((6 + PrintedNumber(words, "p"), 4 + PrintedNumber(words, "t")),
                (creature.GetEffectivePower(), creature.GetEffectiveToughness())));
            Assert.All(small, creature => Assert.True(creature.IsPresentOnBattlefield));
            scries.Add(action);
        });
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        await ScenarioKit.Cast(game, game.Alice, name, FaceCast.PoolMana(row.ManaCost));
        await game.ResolveAsync();

        var looked = Assert.Single(scries);
        Assert.Equal(PrintedNumber(words, "scry"), looked.Amount);
        Assert.Same(game.Alice, looked.Player);
        Assert.All(small, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.True(rock.IsPresentOnBattlefield);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.All(bodies, creature => Assert.Equal((6, 4), (creature.GetEffectivePower(), creature.GetEffectiveToughness())));
    }

    // CR 608.2b. The choice of zero targets is legal. When some were chosen, at least one must still be legal.
    private static async Task BoostsAndFinishesWithAnyLegalTarget(string name, int seats, Match words)
    {
        var max = words.Groups["max"].Value == "one" ? 1 : Count(words.Groups["max"].Value);
        var life = words.Groups["life"].Success ? PrintedNumber(words, "life") : 0;
        var token = words.Groups["token"].Value;
        await Play(0, 0);
        await Play(max, 0);
        await Play(max, 1);
        if (max > 1) await Play(max, max);

        async Task Play(int chosen, int removed)
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var witnesses = Enumerable.Range(0, max + 1).Select(i => (Permanent)game.Place(
                game.Players[i % game.Players.Count], "Hill Giant")).ToArray();
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, FaceCast.PoolMana(row.ManaCost));
            game.Script(caster).QueueTargets(witnesses.Take(chosen).Cast<object>().ToArray());
            Assert.True(await game.CastAsync(caster, spell));
            var request = Assert.Single(game.Script(caster).TargetRequestsSeen);
            Assert.Equal((0, max), (request.MinTargets, request.MaxTargets));
            foreach (var creature in witnesses.Take(removed)) ScenarioKit.Leave(game, creature, ZoneType.Exile);
            await game.ResolveAsync();

            var resolves = chosen == 0 || removed < chosen;
            Assert.Equal(20 + (resolves ? life : 0), caster.LifeTotal);
            if (token.Length != 0)
                Assert.Equal(resolves ? 1 : 0, caster.Zones.Battlefield.GetCards().Count(card =>
                    card is Permanent { IsToken: true } && card.HasSubtype(Enum.Parse<CardSubtype>(token))));
            for (var i = removed; i < witnesses.Length; i++)
                Assert.Equal(i < chosen ? (3 + PrintedNumber(words, "p"), 3 + PrintedNumber(words, "t")) : (3, 3),
                    (witnesses[i].GetEffectivePower(), witnesses[i].GetEffectiveToughness()));
        }
    }

    private static async Task ChangesThenChecksForDraw(string name, int seats, Match words)
    {
        foreach (var (present, leaves) in new[] { (true, false), (false, false), (true, true) })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var foe = game.Players[^1];
            var target = (Permanent)game.Place(foe, "Hill Giant");
            var decoy = (Permanent)game.Place(foe, "Hill Giant");
            game.Place(foe, "Prodigal Sorcerer");
            var drawn = game.Record<CardDrawnEvent>();
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            await ScenarioKit.Cast(game, caster, name, FaceCast.PoolMana(row.ManaCost), target);
            if (present) game.Place(caster, "Prodigal Sorcerer");
            if (leaves) ScenarioKit.Leave(game, target, ZoneType.Exile);
            await game.ResolveAsync();

            if (present && !leaves) Assert.Same(caster, Assert.Single(drawn).Player);
            else Assert.Empty(drawn);
            if (!leaves)
                Assert.Equal((3 + PrintedNumber(words, "p"), 3 + PrintedNumber(words, "t")),
                    (target.GetEffectivePower(), target.GetEffectiveToughness()));
            Assert.Equal((3, 3), (decoy.GetEffectivePower(), decoy.GetEffectiveToughness()));
        }
    }

    private static int PrintedNumber(Match words, string group) => int.Parse(words.Groups[group].Value, CultureInfo.InvariantCulture);

    // CR 608.2b–c. The chosen graveyard card is exiled before the tokens enter. If it is gone, neither step happens.
    private static async Task ExileBeforeIndependentSteps(string name, int seats, string remainder)
    {
        foreach (var leaves in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var owner = game.Players[^1];
            var target = game.Place(owner, "Grizzly Bears", ZoneType.Graveyard);
            var decoy = game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
            var created = new List<Permanent>();
            var hand = caster.Zones.Hand.Count;
            var life = caster.LifeTotal;
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { ToZone: ZoneType.Battlefield, ArrivedCard: Permanent { IsToken: true } token })
                {
                    Assert.Equal(ZoneType.Exile, target.Zone);
                    created.Add(token);
                }
            });
            await ScenarioKit.Cast(game, caster, name, FaceCast.PoolMana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost), target);
            if (leaves)
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Hand, owner);
            await game.ResolveAsync();
            Assert.Equal(leaves ? ZoneType.Hand : ZoneType.Exile, target.Zone);
            Assert.Equal(ZoneType.Graveyard, decoy.Zone);
            if (remainder == "Draw a card.")
                Assert.Equal(hand + (leaves ? 0 : 1), caster.Zones.Hand.Count);
            else
            {
                var clauses = remainder.Split(". ", 2);
                var printed = FixedCreatureTokenSpellInAGameTests.PrintedCohort.Read(clauses[0].TrimEnd('.') + ".");
                printed.Compare(caster, created, leaves ? 0 : printed.Count);
                if (clauses.Length == 2)
                    Assert.Equal(life + (leaves ? 0 : int.Parse(clauses[1].Split(' ')[2], CultureInfo.InvariantCulture)),
                        caster.LifeTotal);
            }
        }
    }
}
