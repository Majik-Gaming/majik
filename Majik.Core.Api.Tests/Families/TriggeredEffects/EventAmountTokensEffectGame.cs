using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The words name one batch sized by a combat hit (CR 120.4b, 510.2, 603.2c, 614.16).</summary>
internal sealed partial class EventAmountTokensEffectGame : TriggeredEffectGame
{
    private const string Prefix = "create that many ";
    private const string ToPlayer = " deals combat damage to a player";
    private const string ToOpponent = " deals combat damage to an opponent";

    internal override string Id => "combat-damage-tokens";

    internal override (string Trigger, string Effect) Example =>
        ("Whenever ~" + ToPlayer, Prefix + "1/1 white Monk creature tokens with prowess");

    [GeneratedRegex(@"^(?<tapped>tapped )?(?<kind>Blood|Treasure) tokens$")]
    private static partial Regex Predefined();

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (!effect.StartsWith(Prefix, StringComparison.Ordinal) || !trigger.StartsWith("Whenever ", StringComparison.Ordinal))
            return null;
        var ending = trigger.EndsWith(ToPlayer, StringComparison.Ordinal) ? ToPlayer
            : trigger.EndsWith(ToOpponent, StringComparison.Ordinal) ? ToOpponent : null;
        if (ending is null) return null;
        var subject = trigger["Whenever ".Length..^ending.Length];
        var batch = "create two " + effect[Prefix.Length..];
        var quoted = QuotedTokenEvidence.Read(batch);
        var creature = quoted?.Token ?? TriggeredCreatureToken.Read(batch);
        var predefined = Predefined().Match(effect[Prefix.Length..]);
        if (creature is null && !predefined.Success) return null;
        var evidence = new EventTokenEvidence(subject, creature, predefined.Groups["kind"].Value, predefined.Groups["tapped"].Success)
        { Quote = quoted };
        var host = subject is "equipped creature" or "enchanted creature" ? subject : "~";
        return new(trigger, host, 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, EventTokens = evidence };
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var evidence = words.EventTokens!;
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.TargetPlayer is not null && Qualifies(hit)) evidence.Hits.Add(hit.Amount);
        });

        bool Qualifies(CombatDamageDealtEvent hit)
        {
            if (evidence.Subject is "~" or "this creature") return hit.Source == source();
            if (evidence.Subject is "equipped creature" or "enchanted creature") return hit.Source == source()?.AttachedTo;
            if (hit.Source.Controller != you) return false;
            if (evidence.Subject == "a creature you control") return true;
            const string suffix = " you control";
            return evidence.Subject.StartsWith("a ", StringComparison.Ordinal)
                && evidence.Subject.EndsWith(suffix, StringComparison.Ordinal)
                && Enum.TryParse<CardSubtype>(evidence.Subject[2..^suffix.Length], out var subtype)
                && hit.Source.GetEffectiveSubtypes().Contains(subtype);
        }
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.EventTokens!.Before = Tokens(game).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var evidence = words.EventTokens!;
        Assert.Equal(firings, evidence.Hits.Count);
        var damage = evidence.Hits.Sum();
        Assert.True(damage > 0);
        var created = Tokens(game).Where(token => !evidence.Before.Contains(token)).ToArray();
        Assert.Equal(damage * (words.Doubler == you ? 2 : 1), created.Length);
        SameSeats(was, now);
        if (evidence.Quote is { } quote) quote.Check(you, created, created.Length);
        else if (evidence.Creature is { } creature) creature.Compare(you, created, created.Length);
        var creaturesEnterTapped = evidence.Creature is not null && game.Players.Any(seat => seat != you
            && seat.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
        Assert.All(created, token =>
        {
            Assert.Same(you, token.Controller);
            Assert.Same(you, token.Owner);
            Assert.Equal(evidence.Tapped || creaturesEnterTapped, token.IsTapped);
            if (evidence.Creature is null)
            {
                Assert.Equal(evidence.Kind + " Token", token.Name);
                Assert.Equal([CardType.Artifact], CurrentCharacteristics.Types(token));
                Assert.Equal([Enum.Parse<CardSubtype>(evidence.Kind)], token.GetEffectiveSubtypes());
            }
        });

    }

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);
}

internal sealed record EventTokenEvidence(string Subject, TriggeredCreatureToken? Creature, string Kind, bool Tapped)
{
    internal QuotedTokenEvidence? Quote { get; init; }
    internal List<int> Hits { get; } = [];
    internal HashSet<Permanent> Before { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal EventTokenEvidence? EventTokens { get; init; }
}
