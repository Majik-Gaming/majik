using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ChosenSourceShieldActivationFamily.FamilyName)]
public sealed class ChosenSourceShieldActivationProofTests
{
    private static readonly ChosenSourceShieldActivationFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(Play);
    public static TheoryData<string> Cards() => Family.Cards();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task ThePaidAbilityPreventsOnlyTheChosenSource(string name) => Play(name);

    [Fact]
    public async Task TheShieldWaitsUntilItsChosenSourceHasTheRightColorAgain()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var circle = game.Place(you, "Circle of Protection: Red");
        var pinger = (Permanent)game.Place(game.Bob, "Prodigal Pyromancer");
        pinger.ClearSummoningSickness();
        var shield = Assert.Single(circle.Abilities.OfType<IActivatedAbility>());
        var ping = Assert.Single(pinger.Abilities.OfType<IActivatedAbility>());
        game.Script(you).QueueFromPile(pinger);
        game.AddMana(you, "1");
        Assert.True(await game.ActivateAsync(you, shield));
        await game.ResolveAsync();

        // Rule 609.7b checks the source again when it would deal damage.
        var blue = ColorEffects.SetColors(pinger, Selector.Source, [ManaColor.Blue]);
        game.Services.Effects.Register(blue);
        Assert.True(await game.ActivateAsync(game.Bob, ping, you));
        await game.ResolveAsync();
        Assert.Equal(19, you.LifeTotal);

        game.Services.Effects.Unregister(blue);
        pinger.Untap();
        Assert.True(await game.ActivateAsync(game.Bob, ping, you));
        await game.ResolveAsync();
        Assert.Equal(19, you.LifeTotal);
    }

    private static async Task Play(string name)
    {
        var words = Assert.Single(Family.LinesOf(name)).Text;
        var mana = words[..words.IndexOfAny([',', ':'])];
        var taps = words.Contains("{T}", StringComparison.Ordinal);
        var discards = words.Contains("Discard a card:", StringComparison.Ordinal);
        var lifePaid = words.Contains("Pay 2 life:", StringComparison.Ordinal) ? 2 : 0;
        var gains = words.Contains("You gain life", StringComparison.Ordinal);
        var filters = !words.Contains("a source of your choice would", StringComparison.Ordinal);
        var twoColors = words.Contains("black or red source", StringComparison.Ordinal);
        var linkedColor = words.Contains("the chosen color", StringComparison.Ordinal);

        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            Table.Count();
            var owner = game.Alice;
            var caster = game.Bob;
            var source = (Permanent)game.Place(owner, name, ZoneType.Hand);
            game.Script(owner).QueueChoice(_ => [seats == 2 ? ManaColor.Red : ManaColor.Blue]);
            game.AddMana(owner, source.ManaCost);
            Assert.True(await game.CastAsync(owner, source));
            await game.ResolveAsync();
            source.ChangeController(caster);
            source.ClearSummoningSickness();
            game.SetTurn(caster);

            var attacker = DamageSource(words);
            if (seats == 4 && twoColors) attacker = "Blood Artist";
            if (seats == 4 && linkedColor) attacker = "Merfolk Looter";
            var damage = game.Place(owner, attacker);
            var either = twoColors ? game.Place(owner, seats == 2 ? "Blood Artist" : "Mogg Fanatic") : null;
            var other = game.Place(owner, attacker == "Grizzly Bears" ? "Mogg Fanatic" : "Grizzly Bears");
            var ability = source.Abilities.OfType<IActivatedAbility>()
                .Single(a => ActivationZone.WorksFrom(a, ZoneType.Battlefield));
            var before = caster.LifeTotal;
            var discard = discards ? game.Place(caster, "Memnite", ZoneType.Hand) : null;
            if (discards) game.Place(owner, "Memnite", ZoneType.Hand);
            game.AddMana(owner, mana);
            Assert.False(await game.ActivateAsync(owner, ability));
            Assert.False(await game.ActivateAsync(caster, ability));
            Assert.False(source.IsTapped);
            Assert.Equal(before, caster.LifeTotal);

            game.AddMana(caster, mana);
            if (discard is not null) game.Script(caster).QueueFromHand(discard);
            game.Script(caster).QueueFromPile(options =>
            {
                Assert.Contains(damage, options);
                if (either is not null) Assert.Contains(either, options);
                if (filters) Assert.DoesNotContain(other, options);
                return damage;
            });
            var offersBefore = game.Script(caster).TargetRequestsSeen.Count;
            Assert.True(await game.ActivateAsync(caster, ability));
            Assert.Equal(taps, source.IsTapped);
            Assert.Equal(before - lifePaid, caster.LifeTotal);
            Assert.Equal(offersBefore, game.Script(caster).TargetRequestsSeen.Count);
            Assert.True(caster.ManaPool.IsEmpty);
            if (discard is not null) Assert.Equal(ZoneType.Graveyard, discard.Zone);

            // An unrelated prevention effect is waiting for the same damage event.
            game.Services.Replacements.Register(new PreventNextDamageFromChosenSourceShield(owner));
            await game.ResolveAsync();
            using var scope = game.Game.EnterScope();
            Assert.Equal(0, DamageFunnel.Deal(owner, 1, damage));
            Assert.Equal(1, DamageFunnel.Deal(caster, 1, other));
            Assert.Equal(0, DamageFunnel.Deal(caster, 3, damage));
            Assert.Equal(3, DamageFunnel.Deal(caster, 3, damage));
            Assert.Equal(before - lifePaid - 4 + (gains ? 3 : 0), caster.LifeTotal);
        }
    }

    private static string DamageSource(string words)
    {
        if (words.Contains("artifact source", StringComparison.Ordinal)) return "Ornithopter";
        if (words.Contains("land source", StringComparison.Ordinal)) return "Mountain";
        if (words.Contains("black source", StringComparison.Ordinal)) return "Blood Artist";
        if (words.Contains("blue source", StringComparison.Ordinal)) return "Merfolk Looter";
        if (words.Contains("white source", StringComparison.Ordinal)) return "Isamaru, Hound of Konda";
        if (words.Contains("red source", StringComparison.Ordinal) || words.Contains("the chosen color", StringComparison.Ordinal))
            return "Mogg Fanatic";
        return "Grizzly Bears";
    }
}
