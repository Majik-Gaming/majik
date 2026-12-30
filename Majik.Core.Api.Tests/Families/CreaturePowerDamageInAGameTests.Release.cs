using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreaturePowerDamageInAGameTests
{
    private static readonly WholeLineFamily PowerDamage = FamilyRegistry.LineFamily(CreaturePowerDamageFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedCard);

    public static TheoryData<string> Cards() => PowerDamage.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task ThePrintedSpellUsesItsTwoLegalSlotsAndTheDealersCurrentPower(string name) => PlayPrintedCard(name);

    private static async Task PlayPrintedCard(string name)
    {
        var line = Assert.Single(PowerDamage.LinesOf(name));
        var mana = SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);
        if (line.Reading.Parameters.StartsWith("recipient;", StringComparison.Ordinal))
        {
            await PlayNamedRecipient(name, line.Text, mana);
            return;
        }
        var planeswalker = line.Text.Contains("or planeswalker", StringComparison.Ordinal);
        foreach (var (recipientLeaves, dealerLeaves, steal) in new[]
        {
            (false, false, false), (true, false, false), (false, true, false), (true, true, false), (false, false, true),
        })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var caster = game.Players[^1];
            game.SetTurn(caster);
            var dealer = (Permanent)game.Place(caster, "Grizzly Bears");
            var creature = (Permanent)game.Place(game.Alice, "Wall of Stone");
            var walker = (Permanent)await game.EnterAsync(game.Alice, "Liliana of the Veil");
            var own = (Permanent)game.Place(caster, "Memnite");
            var recipient = planeswalker && !recipientLeaves ? walker : creature;
            var loyalty = walker.Counters.Count(CounterType.Loyalty);
            var hits = game.Record<DamageDealtEvent>();
            var spell = await ScenarioKit.Cast(game, caster, name, mana, dealer, recipient);

            var offers = game.Script(caster).TargetRequestsSeen;
            Assert.Equal(2, offers.Count);
            offers[0].LegalCandidates.Should().BeEquivalentTo([dealer, own]);
            offers[1].LegalCandidates.Should().BeEquivalentTo(planeswalker ? new[] { creature, walker } : new[] { creature });
            Assert.Empty(hits);

            // CR 608.2b, 608.2h: a dealer must still be legal and its power is determined on resolution.
            game.Services.Effects.Register(PtEffects.BecomesPt(dealer, 3, 4));
            if (steal) game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Alice));
            if (recipientLeaves) game.Leave(recipient, ZoneType.Exile);
            if (dealerLeaves) game.Leave(dealer, ZoneType.Exile);

            await game.ResolveAsync();

            var legal = !recipientLeaves && !dealerLeaves && !steal;
            if (!legal) Assert.Empty(hits);
            else AssertHit(hits, dealer, recipient, 3);
            Assert.Equal(loyalty - (planeswalker && legal ? 3 : 0), walker.Counters.Count(CounterType.Loyalty));
            Assert.Equal(0, dealer.MarkedDamage);
            Assert.Equal(0, own.MarkedDamage);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = CreaturePowerDamageFamily.RecipientPartition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = CreaturePowerDamageFamily.RecipientPartition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = CreaturePowerDamageFamily.RecipientPartition)]
    public async Task TheNamedRecipientAndDealerBothStayLegalAtThreeSeats()
    {
        using var seats = Table.SeatAtLeast(3);
        await PlayPrintedCard("Fall of the Hammer");
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = CreaturePowerDamageFamily.RecipientPartition)]
    public async Task ADealerThatChangesControlNoLongerFillsTheSlot()
    {
        using var game = new TestGame();
        var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var victim = (Permanent)game.Place(game.Bob, "Wall of Stone");
        await ScenarioKit.Cast(game, game.Alice, "Soul's Fire", "{2}{R}", dealer, victim);
        var prompts = game.Script(game.Alice).TargetRequestsSeen;
        Assert.Equal("target creature you control (deals the damage)", prompts[0].Description);
        Assert.Equal("any target (takes the damage)", prompts[1].Description);
        game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Bob));
        await game.ResolveAsync();
        Assert.Equal(0, victim.MarkedDamage);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = CreaturePowerDamageFamily.RecipientPartition)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = CreaturePowerDamageFamily.RecipientPartition)]
    public async Task ACopyRetargetsTheDealerAndBothHitsCanBeDoubled()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Furnace of Rath");
        var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var hits = game.Record<DamageDealtEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Soul's Fire", "{2}{R}", dealer, game.Bob);
        game.Script(game.Alice).QueueTargets([second]);
        game.Script(game.Alice).QueueTargets([]);
        await Services.SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
            Decisions.AgentDecisions.Of(game.Script(game.Alice)), game.Context(game.Alice), game.Alice);
        await game.ResolveAsync();
        Assert.Collection(hits, copy => Assert.Equal(((Card)second, 6), (copy.SourceCard, copy.Amount)),
            original => Assert.Equal(((Card)dealer, 4), (original.SourceCard, original.Amount)));
    }

    private static async Task PlayNamedRecipient(string name, string line, string mana)
    {
        foreach (var (dealerLeaves, recipientLeaves) in new[] { (false, false), (true, false), (false, true) })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var caster = game.Players[^1];
            game.SetTurn(caster);
            var dealer = (Permanent)game.Place(caster, "Grizzly Bears");
            game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
            var spare = (Permanent)game.Place(caster, "Rumbling Baloth");
            var ground = (Permanent)game.Place(game.Alice, "Wall of Stone");
            var flying = (Permanent)game.Place(game.Alice, "Wall of Air");
            var words = line[(line.IndexOf("its power to ", StringComparison.Ordinal) + "its power to ".Length)..^1];
            var namesPlayer = words is "target player" or "any target";
            object recipient = namesPlayer && !recipientLeaves ? game.Alice
                : words.Contains("with flying", StringComparison.Ordinal) ? flying : ground;
            if (words == "target player" && recipientLeaves) continue;
            var intended = words switch
            {
                "target player" => game.Players.Cast<object>().ToArray(),
                "any target" => [.. game.Players, dealer, spare, ground, flying],
                "target creature with flying" => [flying],
                "another target creature" => [spare, ground, flying],
                _ => new object[] { ground, flying },
            };
            var hits = game.Record<DamageDealtEvent>();
            await ScenarioKit.Cast(game, caster, name, mana, dealer, recipient);
            game.Script(caster).TargetRequestsSeen[^2].LegalCandidates.Should().BeEquivalentTo([dealer, spare]);
            game.Script(caster).TargetRequestsSeen[^1].LegalCandidates.Should().BeEquivalentTo(intended);
            var startingLife = caster.LifeTotal;
            game.Services.Effects.Register(PtEffects.BecomesPt(dealer, 3, 4));
            if (recipientLeaves) game.Leave((Permanent)recipient, ZoneType.Exile);
            if (dealerLeaves) game.Leave(dealer, ZoneType.Exile);
            await game.ResolveAsync();
            if (dealerLeaves || recipientLeaves)
            {
                Assert.Empty(hits);
                Assert.Equal(startingLife, caster.LifeTotal);
            }
            else
            {
                var hit = Assert.Single(hits);
                Assert.Same(dealer, hit.SourceCard);
                Assert.Same(recipient, hit.TargetCard ?? (object?)hit.TargetPlayer);
                Assert.Equal(3, hit.Amount);
                Assert.Equal(startingLife + 3, caster.LifeTotal);
            }
        }
    }
}
