using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.NodePilot;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    private static CardDefinition Definition(string name)
    {
        var generated = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return generated.Card!.Definition;
    }

    [Theory]
    [InlineData(2, true, 0)]
    [InlineData(4, true, 0)]
    [InlineData(2, true, 2)]
    [InlineData(4, true, 2)]
    [InlineData(2, false, 0)]
    [InlineData(4, false, 0)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = UntapSourceRow.Partition)]
    public async Task CrabUntapsOnlyItselfOrLosesOneStunCounter(int seats, bool tapped, int stun)
    {
        const string name = "Horseshoe Crab";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = Definition(name),
        });
        var crab = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, name));
        var other = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"));
        other.Tap();
        if (tapped) crab.Tap();
        if (stun > 0) crab.Counters.Add(CounterType.Stun, stun);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        var untaps = game.Record<PermanentUntappedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crab.Abilities.OfType<ActivatedAbility>())));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(tapped, crab.IsTapped);
        await game.ResolveAsync();

        Assert.Equal(stun > 0, crab.IsTapped);
        Assert.Equal(Math.Max(0, stun - 1), crab.Counters.Count(CounterType.Stun));
        Assert.True(other.IsTapped);
        Assert.Equal(tapped && stun == 0 ? 1 : 0, untaps.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ASourceUntapDeliversOneUntapWithOtherPermanentsInPlay(int others)
    {
        using var game = new TestGame();
        var crab = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Horseshoe Crab"));
        crab.Tap();
        var bystanders = Enumerable.Range(0, others).Select(_ =>
        {
            var permanent = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"));
            permanent.Tap();
            return permanent;
        }).ToArray();
        game.AddMana(game.Alice, "U");
        var untaps = game.Record<PermanentUntappedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crab.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.False(crab.IsTapped);
        Assert.Single(untaps);
        Assert.All(bystanders, permanent => Assert.True(permanent.IsTapped));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APhasedOutSourceKeepsItsTapStatus(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var crab = (Permanent)game.Place(game.Alice, "Horseshoe Crab");
        var incarnation = crab.Ref;
        crab.Tap();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        var untaps = game.Record<PermanentUntappedEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crab.Abilities.OfType<ActivatedAbility>())));

        await ScenarioKit.Cast(game, game.Alice, "Slip Out the Back", "U", crab);
        await game.ResolveAsync();

        Assert.True(crab.IsPhasedOut);
        Assert.Equal(incarnation, crab.Ref);
        Assert.True(crab.IsTapped);
        Assert.Empty(untaps);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily("line.simple-activation", Scenario.LastKnownInformation, Partition = UntapSourceRow.Partition)]
    public async Task AStolenCrabUntapsButABlinkedCrabIsAnotherObject(bool blink)
    {
        const string name = "Horseshoe Crab";
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var crab = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, name));
        crab.Tap();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crab.Abilities.OfType<ActivatedAbility>())));

        using (game.Game.EnterScope())
        {
            if (blink)
            {
                game.Services.Zones.MoveCard(crab, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
                game.Services.Zones.MoveCard(crab, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
                crab.Tap();
            }
            else crab.ChangeController(game.Bob);
        }
        await game.ResolveAsync();
        Assert.Equal(blink, crab.IsTapped);
    }

    [Theory]
    [InlineData("Creature", "{U}: Untap this creature, then draw a card.")]
    [InlineData("Creature", "{U}: Untap this artifact.")]
    [InlineData("Creature", "{U}: Untap another creature.")]
    [InlineData("Creature", "{U}: Untap it.")]
    [InlineData("Creature", "Sacrifice this creature: Untap this creature.")]
    [InlineData("Instant", "Untap this permanent.")]
    [InlineData("Creature", "{T}: Attacking Spirits get +1/+0 until end of turn, then draw a card.")]
    [InlineData("Creature", "{U}: This creature can't be blocked this turn and gains flying.")]
    [InlineData("Creature", "{T}: Target attacking creature gains protection from red until end of turn.")]
    public void AnUnboundSourceOrAnUnreadRiderIsRefused(string type, string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = type, OracleText = text };
        if (type == "Instant") Assert.Null(new InstructionSpellFamily().Read(card, text));
        else Assert.Null(DefinitionGenerator.ReadPermanentLine(card, Assert.Single(PrintedLines.Of(card), line => line.Number == 1)));
    }
}
