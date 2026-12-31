using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("both cast forms at two and four seats, copies with new targets, and the relevant zone changes")]
public sealed class KickedReferencesInAGameTests
{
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
