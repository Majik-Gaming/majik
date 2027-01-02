using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CountedDamageEffectGame : TriggeredEffectGame
{
    private sealed record Witness(CountDamageWords Printed, Player Controller, Func<Permanent?> Source,
        object? Target, List<DamageDealtEvent> Hits, List<CreatureAttacksEvent>? Attacks)
    {
        public object[] Recipients { get; set; } = [];
        public int Amount { get; set; }
        public int? DepartingPower { get; set; }
        public int Before { get; set; }
        public Player? Lifelink { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, Witness> _games = [];
    private readonly ConditionalWeakTable<Permanent, Witness> _byRecipient = [];

    internal override string Id => "counted-damage";
    internal override (string Trigger, string Effect) Example => ("When ~ enters",
        "it deals damage to any target equal to the number of creatures you control");

    internal static TriggeredWords? Reading(string trigger, string effect) =>
        effect.Contains(" damage", StringComparison.Ordinal)
            ? TriggeredEffectGame.Reading(trigger, effect, All.OfType<CountedDamageEffectGame>()) : null;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        CountDamageWords.Read(effect) is { } printed
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = printed.Optional }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var printed = CountDamageWords.Read(words.OwnWords!)!;
        printed.Count.Arrange(game);
        printed.ArrangeGroup(game, you);
        var foe = game.Players.First(other => other != you);
        var target = printed.Aims ? printed.Target(game, you, foe) : null;
        // A mutation can change who controls the legal recipient. Keep the printed
        // target in the witness while letting the mutated ability choose legally.
        if (target is not null)
            game.Script(you).OtherTargets = request => request.LegalCandidates.Contains(target)
                ? [target] : request.LegalCandidates.Take(1).ToArray();
        var attacks = printed.Recipient == "defending player" ? game.Record<CreatureAttacksEvent>() : null;
        _games.AddOrUpdate(game, new(printed, you, source, target, game.Record<DamageDealtEvent>(), attacks));
    }

    internal void MeasureDeparture(TestGame game, Permanent permanent)
    {
        var witness = WitnessOf(game);
        if (witness.Printed.Count.Noun != "that creature's power") return;
        ObjectAmountWitness.SeparateBody(game, permanent);
        witness.DepartingPower = Math.Max(0, permanent.GetEffectivePower());
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var witness = WitnessOf(game);
        var source = witness.Source();
        if (witness.Attacks is null)
            witness.Recipients = [.. witness.Printed.Recipients(game, witness.Controller, witness.Target, source)];
        foreach (var recipient in witness.Recipients)
            if (recipient is Permanent permanent) _byRecipient.AddOrUpdate(permanent, witness);
        witness.Amount = witness.DepartingPower ?? witness.Printed.Amount(game, witness.Controller, source);
        witness.Lifelink = source?.HasEffectiveKeyword("Lifelink") == true
            ? source.Controller ?? witness.Controller : null;
        witness.Before = witness.Hits.Count;
    }

    private Witness WitnessOf(TestGame game) => _games.TryGetValue(game, out var witness)
        ? witness : throw new InvalidOperationException("The counted damage game was not arranged.");

    internal override bool ChangesUnnamed(Permanent permanent) => _byRecipient.TryGetValue(permanent, out _);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var witness = WitnessOf(game);
        var received = witness.Hits.Skip(witness.Before).Where(hit => hit.DamageType == DamageType.Ability).ToList();
        var source = witness.Source();
        var expected = witness.Amount <= 0 ? [] : witness.Attacks is { } attacks
            ? attacks.Where(attack => ReferenceEquals(attack.Attacker, source))
                .Take(firings).Select(attack => CountDamageWords.Receipt(attack.DefendingPlayer!, witness.Amount))
            : Enumerable.Range(0, firings)
                .SelectMany(_ => witness.Recipients.Select(target => CountDamageWords.Receipt(target, witness.Amount)));
        Assert.Equal(expected.Order(StringComparer.Ordinal),
            received.Select(CountDamageWords.FromPacket).Order(StringComparer.Ordinal));
        if (source is not null) Assert.All(received, hit => Assert.Same(source, hit.SourceCard));
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            var hit = received.Where(e => e.TargetPlayer == seat).Sum(e => e.Amount);
            var gain = seat == you && witness.Printed.Gain ? witness.Amount * firings : 0;
            if (seat == witness.Lifelink) gain += received.Sum(e => e.Amount);
            Assert.Equal(was[i].Life - hit + gain, now[i].Life);
            Assert.Equal(was[i].Hand.Count, now[i].Hand.Count);
        }
    }
}
