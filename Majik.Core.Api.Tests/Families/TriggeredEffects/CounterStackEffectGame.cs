using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CounterStackEffectGame : TriggeredEffectGame
{
    private readonly PerGame<Func<bool>> _countered = new();
    internal override string Id => "counter-stack";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "counter target spell");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.StartsWith("counter target ", StringComparison.Ordinal)
        && !effect.Contains(" unless ", StringComparison.Ordinal)
        && (effect.EndsWith(" spell", StringComparison.Ordinal) || effect == "counter target activated ability")
        && (trigger == "When ~ enters" || trigger == "When this creature enters")
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var foe = game.Players.First(p => p != you);
        if (words.OwnWords == "counter target activated ability")
        {
            var dragon = (Permanent)game.Place(foe, CounterAbilityGame.PumpSource);
            var power = dragon.GetEffectivePower();
            var entry = CounterAbilityGame.Pump(game, foe, dragon).GetAwaiter().GetResult();
            game.Script(you).QueueTargets([entry]);
            _countered[game] = () => dragon.GetEffectivePower() == power;
        }
        else
        {
            var spell = CounterSpellGame.Offer(game, you, foe, words.OwnWords)!;
            var events = game.Record<SpellCounteredEvent>();
            game.Script(you).QueueTargets([spell]);
            _countered[game] = () => events.Any(e => ReferenceEquals(e.CounteredSpell, spell));
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.Equal(firings > 0, _countered[game]());
        SameSeats(was, now);
    }

    internal static async Task<bool?> PlayForInventory(string name, bool sourceLeaves)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name) is null || EmbeddedCardRepository.Shared.GetByName(name) is not { } card)
            return null;
        var reader = new CounterStackEffectGame();
        var entry = PrintedLines.Of(card).Select(line => line.Text.Split(", ", 2))
            .Where(parts => parts.Length == 2)
            .Select(parts => reader.Read(parts[0], parts[1].TrimEnd('.'))).FirstOrDefault(words => words is not null);
        if (entry is null) return null;

        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        reader.Arrange(game, you, entry, () => source);
        await CannotBeCounteredGames.Cast(game, you, source, source.ManaCost);
        await CounterAbilityGame.ResolveTop(game);
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        if (sourceLeaves) game.Leave(source, ZoneType.Hand);
        await game.ResolveAsync();
        return reader._countered[game]();
    }
}
