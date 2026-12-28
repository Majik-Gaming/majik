using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DiscoverEffectGame : TriggeredEffectGame
{
    private const string Prefix = "discover ";
    private const string Hit = "Discovery witness";
    private const string Miss = "Over the discover limit";
    private const string CastEntry = "When ~ enters, if you cast it, ";

    internal override string Id => "discover";
    internal override (string Trigger, string Effect) Example => ("When ~ dies", "discover 3");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Amount(effect) is not null ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    private static int? Amount(string words) => words.StartsWith(Prefix, StringComparison.Ordinal)
        && int.TryParse(words.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        ? amount : null;

    internal static int? CastEntryAmount(string line) => line.StartsWith(CastEntry, StringComparison.Ordinal)
        ? Amount(line[CastEntry.Length..^1]) : null;

    internal static async Task PlayCastEntry(TestGame game, Player you, int amount, Card card,
        bool doubled = false, bool sourceLeaves = false, bool copy = false, bool changeControl = false)
    {
        var foe = game.Players.First(seat => seat != you);
        game.SetTurn(you);
        Stock(game, you, amount);
        var completed = game.Record<KeywordActionEvent>();
        game.Enter(you, card);
        await game.ResolveAsync();
        Assert.Empty(completed);
        game.Leave(card, ZoneType.Hand);
        game.AddMana(you, card.ManaCost);
        if (doubled) game.Place(you, "Panharmonicon");
        Assert.True(await game.CastAsync(you, card));
        using (game.Game.EnterScope())
        {
            if (copy)
            {
                // CR 707.10: a spell copy that becomes a token was never cast.
                SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, foe);
                await ResolveTop();
                Assert.Equal(0, game.Services.Triggers.PendingCount);
            }
            await ResolveTop();
        }
        if (sourceLeaves) game.Leave(card, ZoneType.Exile);
        if (changeControl) card.ChangeController(foe);
        await game.ResolveAsync();

        Assert.Equal(doubled ? 2 : 1, completed.Count);
        Assert.All(completed, entry =>
        {
            Assert.Same(you, entry.Player);
            Assert.Equal(amount, entry.Amount);
            Assert.Equal(Hit, Assert.Single(entry.Objects).Name);
        });

        Task ResolveTop() => game.Services.Resolver.ResolveTopAsync(game.Services.Stack,
            player => game.Script(player), game.Context());
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        Stock(game, you, Amount(words.OwnWords!)!.Value);

    internal static void Stock(TestGame game, Player you, int amount)
    {
        Card Make(string name, int value) => (Card)DefinitionBuild.Build(
            CardDefinition.Artifact(name, "{" + value.ToString(CultureInfo.InvariantCulture) + "}").Build(), you);

        // Leave enough qualifying cards for the draws that trigger Data and for a doubled trigger. An over-limit
        // card at the front of the cohort witnesses that discovery skips it (CR 701.57a).
        for (var i = 0; i < 8; i++)
        {
            Top(Make(Hit, amount));
            if (amount < int.MaxValue) Top(Make(Miss, amount + 1));
        }
        game.Script(you).OtherOptionalAnswer = () => false;

        void Top(Card card)
        {
            game.Place(you, card, ZoneType.Library);
            you.Zones.Library.RemoveCard(card);
            you.Zones.Library.InsertCardAt(0, card);
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        // CR 118.12: the game of a paid line queues "yes" for its payments, and one of them may answer "cast it?".
        var paid = words is not { Pays: null, TapsToPay: null, SacrificesToPay: null };
        static int Hits(IReadOnlyList<string> names) => names.Count(name => name == Hit);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var taken = game.Players[seat] == you ? firings : 0;
            var held = Hits(now[seat].Hand) - Hits(was[seat].Hand);
            var cast = Hits(now[seat].Battlefield) - Hits(was[seat].Battlefield);
            Assert.Equal(taken, held + cast);
            if (!paid) Assert.Equal(0, cast);
            Assert.Equal(was[seat].Hand.Count + held, now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - taken, now[seat].Library);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
