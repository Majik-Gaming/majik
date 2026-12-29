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
}
