using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SkarrganHellkiteInAGameTests
{
    private const string Bears = "Grizzly Bears";

    [Theory]
    [InlineData(Bears, "{G}", "{C}", 1)]
    [InlineData(Hellkite, "{3}{R}", "{R}", 2)]
    public async Task ASpentManaRiderGivesTheCommittedSpellAnotherRiotChoice(
        string name, string otherMana, string riotMana, int choices)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var creature = (Permanent)game.Place(you, name, ZoneType.Hand);
        var castWithRiot = new List<bool>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (ReferenceEquals(cast.Spell.Card, creature))
                castWithRiot.Add(creature.HasEffectiveKeyword("Riot"));
        });
        var prompts = ObserveRiotChoices(game);
        game.AddMana(you, otherMana);
        AddRiotMana(you, riotMana);
        for (var choice = 0; choice < choices; choice++) game.Script(you).QueueYesNo(true);

        Assert.True(await game.CastAsync(you, creature));
        Assert.Equal(ZoneType.Stack, creature.Zone);
        Assert.True(Assert.Single(castWithRiot));
        Assert.True(creature.HasEffectiveKeyword("Riot"));
        Assert.Empty(prompts);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.True(creature.HasEffectiveKeyword("Riot"));
        Assert.Equal(choices, prompts.Count);
        Assert.All(prompts, payer => Assert.Same(you, payer));
        Assert.Equal(choices, creature.Counters.Count(CounterType.PlusOnePlusOne));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal(name == Hellkite, creature.HasEffectiveKeyword("Riot"));
    }

    [Fact]
    public async Task CancellingPaymentKeepsTheRiotRiderForTheNextCommittedCast()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var bears = (Permanent)game.Place(you, Bears, ZoneType.Hand);
        var forest = (Permanent)game.Place(you, "Forest");
        var casts = game.Record<SpellCastEvent>();
        var prompts = ObserveRiotChoices(game);
        AddRiotMana(you, "{C}");
        game.Script(you).QueueMana(PaymentAnswer.Cancelled);

        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(you, bears));

        Assert.Equal(ZoneType.Hand, bears.Zone);
        Assert.False(bears.HasEffectiveKeyword("Riot"));
        Assert.False(forest.IsTapped);
        Assert.Empty(casts);
        Assert.Empty(prompts);
        Assert.NotNull(Assert.Single(you.ManaPool.Units).Rider);

        game.Script(you).QueueYesNo(true);
        Assert.True(await game.CastAsync(you, bears));
        Assert.True(forest.IsTapped);
        Assert.Single(casts);
        await game.ResolveAsync();
        Assert.Same(you, Assert.Single(prompts));
        Assert.Equal(1, bears.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ACounteredSpellsRiotGrantDoesNotApplyWhenThatCardIsPutOntoTheBattlefield()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Bob;
        game.SetTurn(you);
        var bears = (Permanent)game.Place(you, Bears, ZoneType.Hand);
        var counter = game.Place(opponent, "Counterspell", ZoneType.Hand);
        var prompts = ObserveRiotChoices(game);
        game.AddMana(you, "{G}");
        AddRiotMana(you, "{C}");
        Assert.True(await game.CastAsync(you, bears));
        Assert.True(bears.HasEffectiveKeyword("Riot"));
        var spell = bears.Ref;
        game.AddMana(opponent, "{U}{U}");
        Assert.True(await game.CastAsync(opponent, counter, game.Services.Stack.Top!));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        Assert.Empty(prompts);
        await game.EnterAsync(you, bears);
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.NotEqual(spell, bears.Ref);
        Assert.Empty(prompts);
        Assert.False(bears.HasEffectiveKeyword("Riot"));
        Assert.Equal(0, bears.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static List<Player> ObserveRiotChoices(TestGame game)
    {
        var choices = new List<Player>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is YesNo choice && choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal))
                choices.Add(choice.For);
        };
        return choices;
    }

    private static void AddRiotMana(Player player, string mana)
    {
        var rider = ManaRider.AsCast("The creature spell gains riot until end of turn",
            new CostSpellFilter.Type(CardType.Creature), static spell =>
                EffectDef.GrantKeywords.GrantToCommittedSpell(spell.Controller.Game!.Services.Effects, (Permanent)spell.Card, "Riot"));
        player.AddManaToPool(ManaCost.Parse(mana), default, ManaDuration.Step, rider: rider);
    }
}
