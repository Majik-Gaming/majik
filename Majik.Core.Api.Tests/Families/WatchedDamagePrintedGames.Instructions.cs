using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
    private static Action<int> Watch(TestGame game, Permanent source, Card dealer, object recipient, HitWords hit)
    {
        var you = source.Controller!;
        var namesDealer = IsHost(hit.Dealer) && hit.Recipient != "a creature" || IsSelf(hit.Recipient)
            || PlayerSubject(hit.Recipient) || hit.Recipient.Length == 0;
        var named = namesDealer ? dealer as Permanent : recipient as Permanent ?? dealer as Permanent;
        var words = Regex.Replace(hit.Instruction, @"^(?:if (?:this artifact|~) is untapped, )?(?:you may )?", "")
            .Split(". This ability", StringSplitOptions.None)[0].TrimEnd('.');
        var lower = words.ToLowerInvariant();
        lower = Regex.Replace(lower, @"^if there are four or more card types among cards in your graveyard, ", "");
        lower = lower.Replace("deals that amount of damage", "deals that much damage", StringComparison.Ordinal);
        var hand = game.Players.ToDictionary(player => player, player => player.Zones.Hand.CardsView.Count);
        var library = game.Players.ToDictionary(player => player, player => player.Zones.Library.CardsView.Count);
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var poison = game.Players.ToDictionary(player => player, player => player.PoisonCounters);
        var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).ToHashSet();

        if (lower.StartsWith("destroy ", StringComparison.Ordinal))
        {
            var victim = lower.StartsWith("destroy that creature", StringComparison.Ordinal) && recipient is Player
                ? (Permanent)dealer : named!;
            if (lower.Contains("can't be regenerated", StringComparison.Ordinal)) victim.AddRegenerationShield();
            return amount => Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Battlefield, victim.Zone);
        }
        if (lower is "that source's controller gains control of this creature" or "that source's controller gains control of ~")
        {
            var controller = dealer.Controller!;
            return amount => Assert.Same(amount > 0 && source.IsPresentOnBattlefield ? controller : you, source.Controller);
        }
        if (Regex.Match(lower, @"^(?:that player|that source's controller) sacrifices (a|that many) permanents? of their choice$")
            is { Success: true } given)
        {
            // CR 701.21a: the dealer's controller gives that many permanents of theirs, and nobody else gives any.
            var giver = ((Permanent)dealer).Controller!;
            for (var i = 0; i < 12; i++) game.Place(giver, "Mind Stone");
            var held = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Battlefield.CardsView.Count(card => card != source));
            return amount => Assert.All(game.Players, seat => Assert.Equal(
                held[seat] - (seat != giver || amount == 0 ? 0 : given.Groups[1].Value == "a" ? 1 : amount),
                seat.Zones.Battlefield.CardsView.Count(card => card != source)));
        }
        if (lower.StartsWith("sacrifice ", StringComparison.Ordinal))
            return amount => Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
        if (lower == "exile that creature")
            return amount => Assert.Equal(amount > 0 ? ZoneType.Exile : ZoneType.Battlefield, named!.Zone);
        if (lower.StartsWith("return it ", StringComparison.Ordinal))
            return amount => Assert.Equal(amount > 0 ? ZoneType.Hand : ZoneType.Battlefield, dealer.Zone);

        if (lower.Contains(" counter", StringComparison.Ordinal))
        {
            if (lower.Contains("poison counter", StringComparison.Ordinal))
                return amount => Assert.All(game.Players, seat =>
                    Assert.Equal(poison[seat] + (amount > 0 && seat == dealer.Controller ? 1 : 0), seat.PoisonCounters));
            var match = Regex.Match(lower, @"^put (.+?) (\S+) counters? on (.+)$");
            Assert.True(match.Success, words);
            var counter = CounterWords.Of(match.Groups[2].Value)!.Counter;
            var holder = match.Groups[3].Value is "it" or "that creature" ? named! : source;
            var before = holder.Counters.Count(counter);
            return amount => Assert.Equal(before + Count(match.Groups[1].Value, amount), holder.Counters.Count(counter));
        }

        if (lower.Contains("token", StringComparison.Ordinal))
        {
            var match = Regex.Match(words, @"^(?:(?<receiver>its controller|you) )?creates? (?<count>that many|\S+) (?<tapped>tapped )?(?<body>.+)$");
            Assert.True(match.Success, words);
            var count = match.Groups["count"].Value;
            var body = match.Groups["body"].Value;
            var tokenWords = TokenWords.Of("Create " + (count == "that many" ? "two" : count) + " " + body);
            var predefined = PredefinedToken.All.FirstOrDefault(token => body == $"{token.Name} token" || body == $"{token.Name} tokens");
            Assert.True(tokenWords is not null || predefined is not null, $"No printed token check for {words}");
            var countOnFire = tokenWords?.Count ?? (count == "that many" ? 0 : Count(count == "an" ? "a" : count, 1));
            var receiver = match.Groups["receiver"].Value == "its controller" ? named!.Controller! : you;
            return amount =>
            {
                var tokens = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
                    .OfType<Permanent>().Where(card => !board.Contains(card)).ToArray();
                Assert.Equal(amount == 0 ? 0 : count == "that many" ? amount : countOnFire, tokens.Length);
                Assert.All(tokens, token =>
                {
                    Assert.Same(receiver, token.Owner);
                    Assert.Same(receiver, token.Controller);
                    var tapped = match.Groups["tapped"].Success;
                    if (tokenWords is not null) tokenWords.Check(token, words, tapped);
                    else
                    {
                        Assert.True(token.IsToken);
                        Assert.Equal(predefined!.TokenName, token.Name);
                        Assert.Equal(tapped, token.IsTapped);
                    }
                });
            };
        }

        var change = TurnChangeWords.Of(lower);
        if (change.Power != 0 || change.Toughness != 0 || change.Keywords.Length != 0)
        {
            if (lower.StartsWith("creatures you control", StringComparison.Ordinal))
            {
                var ally = new WatchedCreatureFixtures.Creature().Place(game, you);
                var bystander = new WatchedCreatureFixtures.Creature().Place(game, game.Players.First(seat => seat != you));
                var checks = new[] { ally, bystander, source }.Select(card => (Card: card, Check: change.Watch(card))).ToArray();
                return amount => Assert.All(checks, entry => entry.Check(amount > 0
                    && entry.Card.IsPresentOnBattlefield && entry.Card.Controller == you ? 1 : 0));
            }
            var check = change.Watch(source);
            return amount => check(amount > 0 ? 1 : 0);
        }

        var drawing = Regex.Match(lower, @"draws? (a|one|\d+|that many) cards?");
        if (drawing.Success)
            return amount => Assert.All(game.Players, seat =>
                Assert.Equal(hand[seat] + (seat == you ? Count(drawing.Groups[1].Value, amount) : 0), seat.Zones.Hand.CardsView.Count));

        var milling = Regex.Match(lower, @"mills? (a|one|\d+|that many) cards?");
        if (milling.Success)
            return amount => Assert.All(game.Players, seat => Assert.Equal(library[seat]
                - (seat == (lower.StartsWith("that player ", StringComparison.Ordinal) ? recipient : dealer.Controller)
                    ? Count(milling.Groups[1].Value, amount) : 0), seat.Zones.Library.CardsView.Count));

        if (lower.Contains("discards a card", StringComparison.Ordinal))
        {
            if (recipient is not Player seat) return amount => Assert.Equal(0, amount);
            var discarded = game.Place(seat, "Forest", ZoneType.Hand);
            game.Script(seat).QueueFromHand(discarded);
            return amount => Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Hand, discarded.Zone);
        }

        var lifeChange = Regex.Match(lower, @"(?:gain|gains|loses?) (that much|\d+) life");
        if (lifeChange.Success)
        {
            var receiver = lower.StartsWith("its controller", StringComparison.Ordinal) ? named!.Controller : you;
            var sign = lifeChange.Value.StartsWith("los", StringComparison.Ordinal) ? -1 : 1;
            return amount => Assert.All(game.Players, seat => Assert.Equal(life[seat]
                + (seat == receiver ? Count(lifeChange.Groups[1].Value, amount) * sign : 0), seat.LifeTotal));
        }

        var damage = Regex.Match(lower, @"^(.+) deals (?:(that much|\d+) damage|damage equal to its power) to (.+)");
        Assert.True(damage.Success, $"No printed instruction check for {source.Name}: {words}");
        var dealing = damage.Groups[1].Value == "it" ? named! : source;
        var who = damage.Groups[3].Value;
        object hurt = who switch
        {
            "that creature's controller" or "its controller" => named!.Controller!,
            "that spell's controller" or "that source's controller" => dealer.Controller!,
            "that creature" => named!,
            "target creature that player controls" => new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, recipient as Player ?? you),
            "target player or planeswalker" or "target opponent" or "target player" or "target opponent or planeswalker"
                => game.Players.Last(seat => seat != you),
            "target creature" or "target permanent" => new WatchedCreatureFixtures.Creature(Toughness: 15)
                .Place(game, game.Players.Last(seat => seat != you)),
            _ when who.StartsWith("any target", StringComparison.Ordinal) =>
                new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, game.Players[^1]),
            _ => throw new InvalidOperationException($"No printed damage recipient check for '{who}'."),
        };
        var wrongTarget = who == "target creature that player controls"
            ? new WatchedCreatureFixtures.Creature().Place(game, game.Players.First(seat => seat != (recipient as Player ?? you)))
            : Regex.Match(who, @"^any target that isn't a (.+)$") is { Success: true } excluded
                ? new WatchedCreatureFixtures.Creature(Type: Enum.Parse<CardSubtype>(excluded.Groups[1].Value, ignoreCase: true))
                    .Place(game, game.Players[^1]) : null;
        var targetCount = game.Script(you).TargetRequestsSeen.Count;
        if (who.StartsWith("target", StringComparison.Ordinal) || who.StartsWith("any target", StringComparison.Ordinal))
            game.Script(you).QueueTargets([hurt]);
        var printedPower = damage.Groups[2].Success ? 0 : dealing.GetEffectivePower();
        var hits = game.Record<DamageDealtEvent>();
        return amount =>
        {
            var total = damage.Groups[2].Success ? Count(damage.Groups[2].Value, amount) : amount > 0 ? printedPower : 0;
            if (wrongTarget is not null && total > 0)
            {
                var prompt = Assert.Single(game.Script(you).TargetRequestsSeen.Skip(targetCount));
                Assert.Contains(hurt, prompt.LegalCandidates);
                Assert.DoesNotContain(wrongTarget, prompt.LegalCandidates);
            }
            var caused = hits.Where(hit => hit.SourceCard == dealing).ToArray();
            if (total == 0) Assert.Empty(caused);
            else
            {
                var hit = Assert.Single(caused);
                Assert.Equal(total, hit.Amount);
                Assert.Same(hurt, (object?)hit.TargetCard ?? hit.TargetPlayer);
            }
        };
    }

    private static int Count(string text, int amount)
    {
        var count = text switch
        {
            "that many" or "that much" => amount,
            "a" or "one" => 1,
            "two" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            "six" => 6,
            "seven" => 7,
            "eight" => 8,
            "nine" => 9,
            "ten" => 10,
            _ => int.Parse(text, CultureInfo.InvariantCulture),
        };
        return amount == 0 ? 0 : count;
    }

    private static async Task PlaySiblingInteraction(TestGame game, Permanent source, Permanent? host, Player foe)
    {
        var you = source.Controller!;
        var lines = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(source.Name)!);
        foreach (var line in lines)
        {
            var text = line.RecordText;
            var activation = Regex.Match(text, @"^(\{[^:]+): .+ deals (\d+) damage to target creature\.$");
            if (activation.Success)
            {
                var target = new WatchedCreatureFixtures.Creature(Toughness: 15).Place(game, foe);
                var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
                game.AddMana(you, activation.Groups[1].Value);
                Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), target));
                await game.ResolveAsync();
                Assert.Equal(Count(activation.Groups[2].Value, 1), target.MarkedDamage);
                Assert.Equal(counters + 1, source.Counters.Count(CounterType.PlusOnePlusOne));
            }
            var joinedDeath = Regex.Match(text,
                @"^Whenever another .+ you control dies, .+ deals (\d+) damage to target opponent and you gain (\d+) life\.$");
            if (joinedDeath.Success)
            {
                var dead = new WatchedCreatureFixtures.Creature().Place(game, you);
                var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
                var life = (you.LifeTotal, foe.LifeTotal);
                game.Script(you).QueueTargets([foe]);
                game.Leave(dead, ZoneType.Graveyard);
                await game.ResolveAsync();
                Assert.Equal(life.Item1 + Count(joinedDeath.Groups[2].Value, 1), you.LifeTotal);
                Assert.Equal(life.Item2 - Count(joinedDeath.Groups[1].Value, 1), foe.LifeTotal);
                Assert.Equal(counters + 1, source.Counters.Count(CounterType.PlusOnePlusOne));
            }
            if (host is not null && text.StartsWith("When this Aura is put into a graveyard from the battlefield, return ", StringComparison.Ordinal))
            {
                game.Leave(host, ZoneType.Graveyard);
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Hand, source.Zone);
                Assert.Contains(source, source.Owner!.Zones.Hand.CardsView);
            }
        }
    }
}
