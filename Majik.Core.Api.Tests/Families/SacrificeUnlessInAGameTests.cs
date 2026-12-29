using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[WholeCards.OwnCardRows("Checks the whole-line reader and proves that increasing the offered mana changes the game.")]
public sealed class SacrificeUnlessInAGameTests
{
    [Theory]
    [InlineData("Rupture Spire", 2)]
    [InlineData("Albino Troll", 1)]
    [InlineData("Drifter il-Dal", 2)]
    public void ReadsWholePrintedLine(string name, int number)
    {
        var card = Assert.Single(AbilityCatalog.Pool(), card => card.Name == name);
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == number);
        Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(card, line) is not null);
    }

    [Theory]
    [InlineData("Land", "When this land enters, sacrifice it unless you pay {1}.", true)]
    [InlineData("Land", "When this land enters, sacrifice it unless you pay {X}.", false)]
    [InlineData("Land", "When this land enters, sacrifice it unless you pay 2 life.", false)]
    [InlineData("Land", "When this land enters, sacrifice it unless you pay {1} for each land you control.", false)]
    [InlineData("Land", "When this land enters, sacrifice it unless any player pays {1}.", false)]
    [InlineData("Land", "When this land enters, sacrifice a creature unless you pay {1}.", false)]
    [InlineData("Land", "When this land enters, tap it unless you pay {1}.", false)]
    [InlineData("Land", "At the beginning of each player's upkeep, sacrifice this land unless you pay {1}.", false)]
    [InlineData("Land", "At the beginning of your end step, sacrifice this land unless you pay {1}.", false)]
    [InlineData("Creature — Insect", "Echo {2}{G}", true)]
    [InlineData("Creature — Insect", "Echo {X}", false)]
    [InlineData("Creature — Insect", "Echo—Discard a card.", false)]
    [InlineData("Instant", "Echo {R}", false)]
    public void OnlyAFixedManaPriceForTheSourceIsRead(string type, string text, bool read)
    {
        var row = new CardEntity { Name = "Probe", TypeLine = type, OracleText = text };
        if (type.StartsWith("Creature", StringComparison.Ordinal)) (row.Power, row.Toughness) = ("1", "1");
        var line = Assert.Single(PrintedLines.Of(row), line => line.Number == 1);
        Assert.Equal(read ? 1 : 0, DefinitionGenerator.Readers.Count(reader => reader.Read(row, line) is not null));
    }

    // CR 118.12a. A refusal is worded and valued by the instruction that follows it.
    [Fact]
    public void AnInstructionThatDoesNotSayWhatIsLostCannotFollowARefusal()
    {
        var price = new CostDef.Mana("{1}");
        Assert.Throws<ArgumentException>(() => new EffectDef.MayPay(price, otherwise: new EffectDef.BecomeMonarch()));
        Assert.Throws<ArgumentNullException>(() => new EffectDef.MayPay(price, then: null, otherwise: null));
        Assert.NotNull(new EffectDef.MayPay(price, otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject("it"))));
    }

    [Theory]
    [InlineData("Archway Commons", 2, "{2}")]
    [InlineData("Melancholy", 4, "{1}{B}")]
    public async Task TheProofRejectsAnOfferForOneMoreMana(string name, int number, string changedPrice)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == number);
        var reading = new TriggeredLineFamily().Read(card, line)!;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutant = Assert.Single(runner.Mutations(reading).OfType<LineReading>(),
            candidate => candidate.Parameters.EndsWith($"unless you pay {changedPrice}.", StringComparison.Ordinal));
        Assert.True(await runner.Kills(reading, mutant));
    }

    [Theory]
    [InlineData("Chromium", "{W}{U}{B}", true, "Plains", "Island", "Swamp")]
    [InlineData("Chromium", "{W}{U}{B}", false, "Plains", "Island", "Swamp")]
    [InlineData("Citanul Centaurs", "{3}{G}", true, "Forest", "Wastes", "Wastes", "Wastes")]
    [InlineData("Citanul Centaurs", "{3}{G}", false, "Forest", "Wastes", "Wastes", "Wastes")]
    [InlineData("Drifter il-Dal", "{U}", true, "Island")]
    [InlineData("Drifter il-Dal", "{U}", false, "Island")]
    public async Task ThePrintedUpkeepPaymentIsThePriceOfKeepingTheCreature(
        string name, string price, bool pay, params string[] lands)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, name);
        var sources = lands.Select(land => (Permanent)game.Place(game.Alice, land)).ToArray();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var questions = new List<string>();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = question =>
        {
            questions.Add(question);
            return pay;
        };
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal($"{name}: pay {price} or sacrifice {name}?", Assert.Single(questions));
        Assert.All(sources, land => Assert.Equal(pay, land.IsTapped));
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        if (pay) Assert.Empty(sacrifices);
        else
        {
            var sacrifice = Assert.Single(sacrifices);
            Assert.Same(source, sacrifice.SacrificedCard);
            Assert.Same(game.Alice, sacrifice.SacrificingPlayer);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesKeywordMechanism(Majik.Core.Abilities.KeywordEnforcement.BinderTrigger, "Mogg War Marshal", "Echo")]
    public async Task PaidEchoAsksTheNewController(int seats)
    {
        var owner = new Seat(Hand: ["Mogg War Marshal"], Battlefield: ["Mountain", "Mountain"]);
        var thief = new Seat(Hand: ["Sower of Temptation"], Battlefield: ["Island", "Island", "Island", "Island", "Mountain"]);
        var table = seats == 2 ? LiveTable.Create(owner, thief) : LiveTable.Create(owner, thief, new Seat(), new Seat());
        var marshal = table.In(table.Alice, ZoneType.Hand, "Mogg War Marshal");
        var sower = table.In(table.Bob, ZoneType.Hand, "Sower of Temptation");
        var paid = false;
        var stole = false;
        GameCommand? Bob(PromptDto prompt)
        {
            if (!paid || stole || table.Facade.ActivePlayerId != table.Bob.Id || !table.IsMain
                || table.StackCount > 0 || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return null;
            stole = true;
            table.PreferTargets.Add(marshal.InstanceId);
            return LiveTable.Cast(sower);
        }

        table.Observe = prompt =>
        {
            if (prompt.YesNoView?.Question.Contains("sacrifice Mogg War Marshal", StringComparison.Ordinal) != true) return;
            table.YesNoAnswer = prompt.PlayerId == table.Alice.Id;
            paid |= table.YesNoAnswer;
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(marshal)), Bob, maxTurns: 2 * seats + 2);

        Assert.Empty(table.Problems);
        Assert.True(stole);
        Assert.Equal([table.Alice.Id, table.Bob.Id], table.Prompts
            .Where(p => p.YesNoView?.Question.Contains("sacrifice Mogg War Marshal", StringComparison.Ordinal) == true)
            .Select(p => p.PlayerId));
        Assert.Contains(marshal, table.Alice.Zones.Graveyard.GetCards());
        Assert.Single(table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>(),
            card => card.IsToken && card.HasSubtype(CardSubtype.Goblin));
    }
}
