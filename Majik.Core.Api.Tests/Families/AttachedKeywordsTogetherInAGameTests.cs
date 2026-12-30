using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Wards, protections and exalted from several cards at once, at four seats: phased out and back, copied and forked.</summary>
public sealed class AttachedKeywordsTogetherInAGameTests
{
    private static TestGame FourSeats() => new(carol: new(), dave: new());

    private static Permanent On(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static Permanent Wear(TestGame game, string name, Permanent host)
    {
        var attachment = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            var aura = attachment.HasSubtype(CardSubtype.Aura);
            game.Services.Zones.MoveCard(attachment, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
                auraEntry: aura ? AuraEntry.AttachedTo(host) : null);
            if (!aura) attachment.AttachTo(host);
        }
        game.CheckStateBasedActions();
        return attachment;
    }

    private static int?[] Wards(Permanent card) =>
        [.. card.Abilities.OfType<KeywordAbility>().Where(k => k.Keyword == "Ward").Select(k => k.Arg).Order()];

    private static int Triggers(Permanent card, string keyword) =>
        card.Abilities.OfType<TriggeredAbility>().Count(t => t.KeywordName == keyword);

    private static string[] Protections(Permanent card) =>
        [.. card.Abilities.OfType<ProtectionAbility>().Select(a => a.Quality).Order(StringComparer.Ordinal)];

    /// <summary>CR 702.26g, 702.21a: the attachments phase out and in with the creature, each gives its abilities once,
    /// and a card exiled "until this Aura leaves" stays exiled, since a phased-out Aura has not left.</summary>
    [Fact]
    public async Task ACreatureThatPhasesOutAndIn_HasEachAttachedAbilityOnce()
    {
        using var game = FourSeats();
        var host = On(game, game.Alice, "Grizzly Bears");
        var stone = On(game, game.Carol, "Mind Stone");
        game.Script(game.Alice).OtherTargets = _ => [stone];
        Permanent[] attached =
        [
            Wear(game, "Sheltered by Ghosts", host), Wear(game, "Spirit Mantle", host),
            Wear(game, "Winged Boots", host), Wear(game, "Strength of Isolation", host),
        ];
        await game.ResolveAsync();
        void HasEverything()
        {
            Assert.Equal((5, 5), (host.GetEffectivePower(), host.GetEffectiveToughness()));
            Assert.Equal([2, 4], Wards(host));
            Assert.Equal(2, Triggers(host, "Ward"));
            Assert.Equal(["black", "creatures"], Protections(host));
            Assert.True(host.HasEffectiveKeyword("Lifelink"));
            Assert.True(host.HasEffectiveKeyword("Flying"));
            Assert.Equal(ZoneType.Exile, stone.Zone);
        }

        HasEverything();
        using (game.Game.EnterScope()) PhaseGroups.Apply([host], []);
        game.CheckStateBasedActions();
        Assert.All(attached, card => Assert.True(card.IsPhasedOut, card.Name));
        Assert.Equal(ZoneType.Exile, stone.Zone);
        using (game.Game.EnterScope()) PhaseGroups.Apply([], [host]);
        game.CheckStateBasedActions();

        Assert.All(attached, card => Assert.Same(host, card.AttachedTo));
        HasEverything();
        var bolt = game.Place(game.Players[3], "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Players[3], "R");
        Assert.True(await game.CastAsync(game.Players[3], bolt, host));
        await game.ResolveAsync();
        Assert.Equal(0, host.MarkedDamage);
    }

    /// <summary>CR 702.21a: each ward is a trigger with a price of its own, and one unpaid price counters the spell.</summary>
    [Theory]
    [InlineData("BBRRR", true)]
    [InlineData("BBRR", false)]
    public async Task TwoWards_AreTwoPrices(string mana, bool dies)
    {
        using var game = FourSeats();
        var host = On(game, game.Alice, "Grizzly Bears");
        Wear(game, "Crystal Carapace", host);
        Wear(game, "Super Strength", host);
        Assert.Equal([1, 2], Wards(host));
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        var blade = game.Place(game.Carol, "Doom Blade", ZoneType.Hand);
        game.AddMana(game.Carol, mana);
        game.Script(game.Carol).QueueYesNo(true);
        game.Script(game.Carol).QueueYesNo(true);

        Assert.True(await game.CastAsync(game.Carol, blade, host));
        await game.ResolveAsync();

        Assert.Equal(2, fired.Count(e => e.Ability is TriggeredAbility { KeywordName: "Ward" }));
        Assert.Equal(dies ? ZoneType.Graveyard : ZoneType.Battlefield, host.Zone);
        Assert.Equal(dies ? 0 : 1, countered.Count);
    }

    /// <summary>CR 707.2, 702.83a: the copy has each printed ability once and grants exalted once more, in a fork too.</summary>
    [Theory]
    [InlineData("Akroma, Angel of Wrath", 0)]
    [InlineData("Sublime Archangel", 1)]
    public async Task AClone_HasEachAbilityOnce_AlsoInAFork(string name, int exalted)
    {
        using var game = FourSeats();
        var original = On(game, game.Carol, name);
        var bears = On(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");

        Assert.Equal(name, clone.GetEffectiveName());
        Assert.Equal(game.Services.Effects.EffectiveKeywords(original).Order(), game.Services.Effects.EffectiveKeywords(clone).Order());
        var fork = GameStateCloner.Clone(game.Game.Players);
        foreach (var (table, copy, other) in new[]
                 {
                     (game.Game, clone, bears),
                     (fork.Players[0].Game!, (Permanent)fork.CardMap[clone.InstanceId], (Permanent)fork.CardMap[bears.InstanceId]),
                 })
        {
            using var scope = table.EnterScope();
            Assert.Equal(Protections(original), Protections(copy));
            Assert.Equal(exalted, Triggers(copy, "Exalted"));
            Assert.Equal(exalted, Triggers(other, "Exalted"));
            Assert.Equal(exalted > 0, other.HasEffectiveKeyword("Exalted"));
        }

        game.Leave(clone, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        Assert.Equal(0, Triggers(bears, "Exalted"));
    }
}
