using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed record ControlSpellGame(string Target, bool Temporary, bool ControlBeforeUntap,
    bool Haste, bool Counter, CardSubtype? Token, bool Scry, bool Wolf)
{
    // The result and the order of the observations come from the printed words (CR 608.2b–c).
    internal static ControlSpellGame? Read(string line)
    {
        var words = line.ToLowerInvariant();
        const string gain = "gain control of target ";
        const string untap = "untap target ";
        var first = words.StartsWith(gain, StringComparison.Ordinal);
        if (!first && !words.StartsWith(untap, StringComparison.Ordinal)) return null;
        if (!words.Contains("gain control", StringComparison.Ordinal) || !words.Contains("untap", StringComparison.Ordinal))
            return null;
        var target = words[(first ? gain.Length : untap.Length)..];
        if (target.Contains(" or vehicle", StringComparison.Ordinal)) return null;
        CardSubtype? token = words.Contains("create a blood token", StringComparison.Ordinal) ? CardSubtype.Blood
            : words.Contains("create a treasure token", StringComparison.Ordinal) ? CardSubtype.Treasure
            : words.Contains("create a tapped powerstone token", StringComparison.Ordinal) ? CardSubtype.Powerstone : null;
        return new ControlSpellGame(target,
            words.Contains("until end of turn", StringComparison.Ordinal), first,
            words.Contains("gains haste", StringComparison.Ordinal), words.Contains("+1/+1 counter", StringComparison.Ordinal),
            token, words.Contains("scry ", StringComparison.Ordinal), words.Contains("a wolf or werewolf", StringComparison.Ordinal));
    }

    internal async Task Play(string name, int seats)
    {
        await Play(name, seats, leaves: false, tapped: true, artifact: Target.StartsWith("artifact", StringComparison.Ordinal),
            wolf: Wolf);
        await Play(name, seats, leaves: true, tapped: true, artifact: Target.StartsWith("artifact", StringComparison.Ordinal));
        if (Wolf) await Play(name, seats, leaves: false, tapped: false, artifact: false);
        if (Target.StartsWith("artifact or creature", StringComparison.Ordinal))
            await Play(name, seats, leaves: false, tapped: false, artifact: false);
    }

    private async Task Play(string name, int seats, bool leaves, bool tapped, bool artifact, bool wolf = false)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var foe = game.Players[^1];
        var target = (Permanent)game.Place(foe, artifact ? "Smuggler's Copter" : wolf ? "Tundra Wolves" : "Grizzly Bears");
        var land = (Permanent)game.Place(foe, "Forest");
        var tooLarge = (Permanent)game.Place(foe, "Craw Wurm");
        var legendary = (Permanent)game.Place(foe, "Squee, Goblin Nabob");
        if (tapped) target.Tap();
        var seenUntap = new List<(bool ByCaster, int Counters)>();
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
        {
            if (e.Permanent == target)
                seenUntap.Add((target.Controller == game.Alice, target.Counters.Count(CounterType.PlusOnePlusOne)));
        });
        var scries = game.Record<KeywordActionEvent>();
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        await ScenarioKit.Cast(game, game.Alice, name, FaceCast.PoolMana(card.ManaCost), target);
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(1, request.MaxTargets);
        Assert.Contains(target, request.LegalCandidates);
        Assert.DoesNotContain(land, request.LegalCandidates);
        if (Target.StartsWith("artifact until", StringComparison.Ordinal)
            || Target.Contains("with mana value", StringComparison.Ordinal) || Target.Contains("with power", StringComparison.Ordinal))
            Assert.DoesNotContain(tooLarge, request.LegalCandidates);
        if (Target.StartsWith("nonlegendary", StringComparison.Ordinal))
            Assert.DoesNotContain(legendary, request.LegalCandidates);

        if (leaves) ScenarioKit.Leave(game, target, ZoneType.Exile);
        await game.ResolveAsync();
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToArray();
        if (leaves)
        {
            Assert.Empty(seenUntap);
            Assert.Empty(tokens);
            Assert.Empty(scries);
            return;
        }

        Assert.Same(game.Alice, target.Controller);
        Assert.Same(foe, target.Owner);
        Assert.False(target.IsTapped);
        Assert.Equal(Haste, target.HasEffectiveKeyword("Haste"));
        Assert.Equal(Counter ? 1 : 0, target.Counters.Count(CounterType.PlusOnePlusOne));
        if (tapped) Assert.Equal((ControlBeforeUntap, Counter ? 1 : 0), Assert.Single(seenUntap));
        else Assert.Empty(seenUntap);
        if (Token is { } subtype)
        {
            var token = Assert.Single(tokens);
            Assert.True(token.HasSubtype(subtype));
            Assert.Equal(subtype == CardSubtype.Powerstone, token.IsTapped);
        }
        else Assert.Empty(tokens);
        if (Scry && (!Wolf || wolf))
        {
            var scry = Assert.Single(scries);
            Assert.Equal("scry", scry.Action, ignoreCase: true);
            Assert.Equal(Wolf ? 2 : 1, scry.Amount);
            Assert.Same(game.Alice, scry.Player);
        }
        else Assert.Empty(scries);

        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(Temporary ? foe : game.Alice, target.Controller);
        Assert.False(target.HasEffectiveKeyword("Haste"));
        Assert.Equal(Counter ? 1 : 0, target.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
