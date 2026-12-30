using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The family proof of the three spell rows the wishes are made of, each played by a fixture instant that prints
/// only the row's words (CR 400.11b, 608.2n, 119.3).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TakeFromOutsideProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Take = "take-from-outside-the-game";
    private const string Exile = "exile-this-spell";
    private const string Half = "lose-half-your-life";
    private const string Host = "Instruction Fixture";

    private const string TakeWords =
        "you may reveal an artifact or enchantment card you own from outside the game and put it into your hand";
    private const string CoaxWords = "you may reveal an Eldrazi card you own from outside the game or choose a face-up "
        + "Eldrazi card you own in exile. Put that card into your hand";
    private const string ExileWords = "exile " + Host;
    private const string HalfWords = "you lose half your life, rounded up";

    [Theory]
    [InlineData(Take, TakeWords)]
    [InlineData(Take, CoaxWords)]
    [InlineData(Exile, ExileWords)]
    [InlineData(Half, HalfWords)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Take)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Exile)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Half)]
    public Task Baseline(string row, string words) => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{row};{words}", row == Exile ? Host : null));

    [Theory]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Take)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Take)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Take)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Take)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Take)]
    public async Task TheCardTakenIsTheControllersAsItResolves(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        var caster = scenario == Scenario.ThreeSeats ? game.Carol : game.Alice;
        // Replacement moves the card from exile, the one move here that passes through the zone service (CR 614.1).
        var from = scenario == Scenario.Replacement ? ZoneType.Exile : ZoneType.Sideboard;
        var words = scenario == Scenario.Replacement ? CoaxWords : TakeWords;
        var (eligible, _) = TakeFromOutsideTheGameSpellGame.CardsFor(words);
        var mine = game.Place(caster, eligible, from);
        var theirs = game.Place(game.Bob, eligible, from);
        await CastFixture(game, caster, words, scenario);

        // CR 608.2d: the cards are read as it resolves, so one that has gone is not offered.
        if (scenario == Scenario.LastKnownInformation)
        {
            game.Alice.Zones.Sideboard.RemoveCard(mine);
            mine = game.Place(caster, "Sol Ring", ZoneType.Sideboard);
        }
        if (scenario == Scenario.Replacement)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == mine && move is { FromZone: ZoneType.Exile, ToZone: ZoneType.Hand },
                (move, _) => move with { ToZone = ZoneType.Graveyard }));
        if (scenario == Scenario.Copy)
            await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);

        await game.ResolveAsync();

        Assert.Equal(scenario == Scenario.Replacement ? ZoneType.Graveyard : ZoneType.Hand, mine.Zone);
        Assert.Equal(scenario == Scenario.Copy ? ZoneType.Hand : from, theirs.Zone);
    }

    [Theory]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Exile)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Exile)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Exile)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Exile)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Exile)]
    public async Task TheCardIsExiledAsItResolves(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        var caster = scenario == Scenario.ThreeSeats ? game.Carol : game.Alice;
        var (spell, owner) = await CastFixture(game, caster, ExileWords, scenario);

        // CR 614.1: it is not put into a graveyard, so there is nothing for this to replace.
        if (scenario == Scenario.Replacement) game.Place(game.Bob, ScenarioKit.GraveyardReplacement);
        // CR 701.6a, 400.7: a countered spell goes to the graveyard; the same card cast again is exiled.
        if (scenario == Scenario.LastKnownInformation)
        {
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, owner);
            game.AddMana(caster, "C");
            Assert.True(await game.CastAsync(caster, spell));
        }
        if (scenario == Scenario.Copy)
            await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Contains(spell, owner.Zones.Exile.GetCards());
    }

    [Theory]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Half)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Half)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Half)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Half)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Half)]
    public async Task HalfIsOfTheControllersLifeAsItResolves(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        var caster = scenario == Scenario.ThreeSeats ? game.Carol : game.Alice;
        await CastFixture(game, caster, HalfWords, scenario);

        // CR 608.2h: 20 as it was cast, 17 as it resolves.
        if (scenario == Scenario.LastKnownInformation) caster.LoseLife(3);
        if (scenario == Scenario.Replacement)
            game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
                (_, _) => true, (_, _) => null, prohibition: true));
        if (scenario == Scenario.Copy)
            await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);

        await game.ResolveAsync();

        Assert.Equal(scenario switch { Scenario.LastKnownInformation => 8, Scenario.Replacement => 20, _ => 10 },
            caster.LifeTotal);
        Assert.Equal(scenario == Scenario.Copy ? 10 : 20, game.Bob.LifeTotal);
    }

    // The fixture prints only the row's words. Under ControlChange it is another player's card, cast from exile.
    private static async Task<(Card Spell, Player Owner)> CastFixture(TestGame game, Player caster, string words, Scenario scenario)
    {
        var family = new InstructionSpellFamily();
        var printed = char.ToUpperInvariant(words[0]) + words[1..] + ".";
        var host = new CardEntity { Name = Host, TypeLine = "Instant", ManaCost = "{1}", OracleText = printed };
        var reading = Assert.IsType<LineReading>(family.Read(host, printed));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var definition = CardDefinition.Instant(Host, "{1}").Spell(_ => { }, spell.Effect).Build();
        var owner = scenario == Scenario.ControlChange ? game.Bob : caster;
        var card = game.Place(owner, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(definition, owner)),
            owner == caster ? ZoneType.Hand : ZoneType.Exile);
        game.SetTurn(game.Alice);
        game.AddMana(caster, "C");
        if (owner == caster) Assert.True(await game.CastAsync(caster, card));
        else
        {
            ExilePlayPermission.Grant(card, caster, PermittedCastPrice.ItsManaCost);
            var way = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == card);
            Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Cost)));
        }

        return (card, owner);
    }
}
