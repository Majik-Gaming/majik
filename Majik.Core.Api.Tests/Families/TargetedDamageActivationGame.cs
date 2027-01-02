using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="TargetedDamageActivationFamily"/>, the line read here from its words and never from the engine's
/// reading. Every seat has the board of <see cref="TargetedRemovalSpellGame"/>. The offered targets are exactly the players
/// and permanents the words name (CR 115.4), the printed costs are paid before anything resolves (CR 601.2h), and the source
/// deals the printed amount once to the chosen one and to nothing else (CR 120.3, 608.2b), even when it has left (CR 113.7a,
/// 608.2h).
/// </summary>
internal static partial class TargetedDamageActivationGame
{
    [GeneratedRegex(@"^(?<costs>[^:]+): (?<source>[^:]+?) deals (?:(?<amount>\d+|X) damage|damage equal to (?<object>its power|its toughness|the sacrificed creature\x27s power|the sacrificed artifact\x27s mana value)) to (?<words>[^.]+)\.(?<timing>(?: Activate only [^.]+|" + SharedActivationTiming.Rider + @"[^.]*)\.)?$")]
    private static partial Regex Line();

    /// <summary>A battle of the board (CR 310), named by "any target" only.</summary>
    private const string Battle = "Invasion of Zendikar // Awakened Skyclave";

    /// <summary>The doubling enchantment of the replacement scenario (CR 614, 120.4b).</summary>
    private const string Doubler = "Furnace of Rath";

    internal sealed record Printed(IReadOnlyList<string> Costs, int Amount, string Words, string Timing, string ObjectAmount)
    {
        internal static Printed Of(string line)
        {
            var match = Line().Match(line);
            if (!match.Success) throw new ArgumentException($"'{line}' is no line these games know.", nameof(line));
            var amount = match.Groups["amount"].Value;
            var costs = match.Groups["costs"].Value;
            var label = costs.IndexOf(" — ", StringComparison.Ordinal);
            if (label >= 0) costs = costs[(label + 3)..];
            return new Printed(costs.Split(", "),
                amount == "X" ? ActivationCostGame.X : amount.Length == 0 ? 0 : int.Parse(amount, System.Globalization.CultureInfo.InvariantCulture),
                match.Groups["words"].Value, match.Groups["timing"].Value.Trim(), match.Groups["object"].Value);
        }

        internal bool HasX => Costs.Any(c => c.Contains("{X}", StringComparison.Ordinal));

        internal bool Combat => Words.Contains("attacking", StringComparison.Ordinal)
            || Words.Contains("blocking", StringComparison.Ordinal);

        internal bool MayBeAPlayer => Words == "any target" || Words.Contains("player", StringComparison.Ordinal)
            || Words.Contains("opponent", StringComparison.Ordinal);

        internal bool MayBeAPermanent => !Words.EndsWith(" player", StringComparison.Ordinal) && Words != "target opponent";
    }

    private static string Key(object target) => target switch
    {
        Player player => "player " + player.Name,
        Permanent permanent => permanent.InstanceId.ToString(),
        _ => target.ToString() ?? "",
    };

    /// <summary>What the printed target words name, among the players and permanents there are.</summary>
    internal static IReadOnlyList<object> Named(TestGame game, Player you, string words)
    {
        var players = game.Players.Where(p => !p.HasLost).Cast<object>().ToList();
        var opponents = players.Where(p => !ReferenceEquals(p, you)).ToList();
        var permanents = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().OfType<Permanent>()).ToList();
        IEnumerable<object> Walkers() => permanents.Where(p => p.HasType(CardType.Planeswalker));
        return words switch
        {
            "any target" => [.. players, .. permanents.Where(p => p.IsEffectivelyCreature()
                || p.HasType(CardType.Planeswalker) || p.IsBattle)],
            "target player" => players,
            "target opponent" => opponents,
            "target player or planeswalker" => [.. players, .. Walkers()],
            "target opponent or planeswalker" => [.. opponents, .. Walkers()],
            _ => [.. TargetedRemovalSpellGame.Named(game, you, words)],
        };
    }

    /// <summary>What a game does beside the line itself.</summary>
    internal enum Twist
    {
        None,
        /// <summary>Every damage is doubled (CR 614.1a).</summary>
        Doubled,
        /// <summary>The target permanent leaves and returns with the ability on the stack (CR 400.7, 608.2b).</summary>
        TargetBlinks,
        /// <summary>The source leaves with the ability on the stack (CR 113.7a).</summary>
        SourceLeaves,
        /// <summary>A permanent is picked where the words also name a player.</summary>
        AtAPermanent,
        /// <summary>The battle is picked where the words name one (CR 120.3h).</summary>
        AtABattle,
        /// <summary>The creatures of the activating player are the attackers, not a foe's.</summary>
        YouAttack,
    }

    /// <summary>The installed ability of this line.</summary>
    internal static ActivatedAbility? Ability(Permanent source, string line)
    {
        var family = (IAbilitySourceWriter)FamilyRegistry.LineFamily(TargetedDamageActivationFamily.FamilyName);
        var activated = source.Abilities.OfType<ActivatedAbility>().ToArray();
        return activated.FirstOrDefault(a => a.Definition is ActivatedAbilityDef frame
                && family.TryPrintAbility(frame with { SourceParagraph = null }) == line)
            ?? (activated is [var only] ? only : null);
    }

    /// <summary>The whole game of one line on <paramref name="source"/>: the offer, the payment and the resolution.</summary>
    internal static async Task PlayLine(TestGame game, Player you, Permanent source, string line, Twist twist = Twist.None)
    {
        var printed = Printed.Of(line);
        if (line.Contains(SharedActivationTiming.Rider, StringComparison.Ordinal))
        {
            var (observed, expected) = SharedActivationTiming.Observe(game, you, Ability(source, line), line);
            observed.Should().Be(expected, line);
        }
        // The stock permanents also fire an optional source untap. Its own line game plays that choice.
        game.Services.Triggers.AddAbilitySuppression(new object(), ability => ability is TriggeredAbility
            { Source: var bearer, Program: TriggerProgram.FrameProgram { Frame: { Optional: true, Effect: EffectDef.Untap { Who: Affected.ThisObject } } } }
            && ReferenceEquals(bearer, source));
        // An unrestricted ability is activated on another player's turn, so a reading with a restriction shows.
        var foeTurn = printed.Timing.Length == 0;
        var foe = game.Players.First(p => !ReferenceEquals(p, you));
        game.SetTurn(you);
        await TargetedRemovalSpellGame.Board(game, twist == Twist.YouAttack ? foe : you, foeTurn || printed.Combat);
        // CR 115.4: "any target" is a battle too, and no other words here are.
        var battle = (Permanent)await game.EnterAsync(foe, Battle);
        await game.ResolveAsync();
        battle.Counters.Count(CounterType.Defense).Should().BePositive();
        if (twist == Twist.Doubled) await ScenarioKit.PutReplacement(game, foe, Doubler);
        source.ClearSummoningSickness();
        if (source.IsTapped) source.Untap();
        ActivationCostGame.Stock(source, printed.Costs);
        var fodder = ActivationCostGame.FodderNoun(printed.Costs) is { } noun ? ActivationCostGame.Fodder(game, you, noun) : null;
        ICard? discard = printed.Costs.Contains("Discard a card") ? game.Place(you, "Forest", ZoneType.Hand) : null;
        var mana = ActivationCostGame.Mana(printed.Costs);

        var named = Named(game, you, printed.Words);
        named.Should().NotBeEmpty($"the board has something \"{printed.Words}\" names");
        var permanents = named.OfType<Permanent>()
            .Where(p => !ReferenceEquals(p, source) && !ReferenceEquals(p, fodder)).ToList();
        var theirs = permanents.Where(p => !ReferenceEquals(p.Controller, you)).ToList();
        var opponent = named.OfType<Player>().FirstOrDefault(p => !ReferenceEquals(p, you));
        var wantPermanent = twist is Twist.AtAPermanent or Twist.TargetBlinks || opponent is null;
        object picked = twist == Twist.AtABattle ? battle : wantPermanent && permanents.Count > 0
            ? theirs.FirstOrDefault(p => p.IsEffectivelyCreature()) ?? theirs.FirstOrDefault() ?? permanents[0]
            : opponent ?? (object)named[0];
        var ability = Ability(source, line);
        ability.Should().NotBeNull($"{source.Name} has the ability its line prints: {line}");

        void Pay()
        {
            if (printed.HasX) game.Script(you).QueueX(ActivationCostGame.X);
            if (mana.Length > 0) ManaPayment.Add(game, you, ManaPayment.Pay(mana, 0, 0).Units);
            if (fodder is not null) game.Script(you).QueueChoice(_ => [fodder]);
        }

        var onlyUpkeep = printed.Timing.Contains("your upkeep", StringComparison.Ordinal);
        if (onlyUpkeep || printed.Timing.Contains("sorcery", StringComparison.Ordinal)
            || printed.Timing.Contains("your turn", StringComparison.Ordinal))
        {
            var step = onlyUpkeep ? StateMachine.StepStateType.Upkeep : StateMachine.StepStateType.PreCombatMain;
            game.SetTurn(foe, step);
            Pay();
            game.Script(you).QueueTargets([picked]);
            (await game.ActivateAsync(you, ability!)).Should().BeFalse($"{line}: not on another player's turn (CR 602.5b)");
            game.Script(you).DiscardQueuedAnswers();
            you.EmptyManaPool();
            game.SetTurn(you, step);
        }

        if (ConditionArrangement.PrintedCondition(line, source) is { } condition)
        {
            var filter = condition.AsFilter();
            var restore = condition.Holds(source, you) ? ConditionArrangement.Deny(game, you, source, filter) : null;
            condition.Holds(source, you).Should().BeFalse(line);
            Pay();
            game.Script(you).QueueTargets([picked]);
            await ConditionArrangement.RefusesActivation(game, you, source, ability!, line);
            game.Script(you).DiscardQueuedAnswers();
            you.EmptyManaPool();
            restore?.Invoke();
            if (!condition.Holds(source, you)) ConditionArrangement.Satisfy(game, you, source, filter);
            condition.Holds(source, you).Should().BeTrue(line);
            named = Named(game, you, printed.Words);
        }

        var before = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().OfType<Permanent>()).ToList();
        var untapped = before.Where(p => ReferenceEquals(p.Controller, you) && !p.IsTapped
            && !ReferenceEquals(p, source)).ToList();
        var lives = game.Players.ToDictionary(p => p, p => p.LifeTotal);
        var poison = game.Players.ToDictionary(p => p, p => p.PoisonCounters);
        var infect = EmbeddedCardRepository.Shared.GetByName(source.Name) is { } printedSource
            && PrintedLines.Of(printedSource).Any(line => line.Text == "Infect");
        var hits = game.Record<DamageDealtEvent>();
        var measured = printed.ObjectAmount is "its power" or "its toughness" ? source
            : printed.ObjectAmount.Length > 0 ? fodder : null;
        if (measured is not null)
            game.Services.Effects.Register(Effects.PtEffects.BecomesPt(measured, 3, 7));
        var amount = measured is null ? printed.Amount : printed.ObjectAmount switch
        {
            "its toughness" => measured.GetEffectiveToughness(),
            "the sacrificed artifact's mana value" => measured.GetEffectiveManaValue(),
            _ => measured.GetEffectivePower(),
        };
        Pay();
        game.Script(you).QueueTargets([picked]);
        (await game.ActivateAsync(you, ability!)).Should().BeTrue($"{line} is activated ({source.Name})");
        game.Script(you).DiscardQueuedAnswers();

        var asked = game.Script(you).TargetRequestsSeen[^1];
        asked.LegalCandidates.Select(Key).Should().BeEquivalentTo(named.Select(Key), $"these are what \"{printed.Words}\" names");
        (asked.MinTargets, asked.MaxTargets).Should().Be((1, 1));

        // CR 601.2h: the printed costs, and no other, are paid before anything resolves.
        you.ManaPool.Total.Should().Be(0, line);
        untapped.Where(p => p.Zone == ZoneType.Battlefield && p.IsTapped).Select(p => p.Name).Should()
            .BeEmpty($"the mana added pays \"{line}\" exactly, so nothing is tapped for more");
        if (ActivationCostGame.SacrificesSource(printed.Costs)) source.Zone.Should().NotBe(ZoneType.Battlefield, "the source is sacrificed");
        else source.IsTapped.Should().Be(printed.Costs.Contains("{T}"), line);
        fodder?.Zone.Should().NotBe(ZoneType.Battlefield, "the chosen permanent is sacrificed");
        discard?.Zone.Should().Be(ZoneType.Graveyard, "the card is discarded");
        foreach (var cost in printed.Costs)
            if (!ActivationCostGame.SacrificesSource(printed.Costs) && ActivationCostGame.Removing().Match(cost) is { Success: true } remove)
                source.Counters.Count(ActivationCostGame.CounterOf(remove.Groups["counter"].Value)).Should().Be(1, cost);
        hits.Should().BeEmpty("nothing is dealt until the ability resolves (CR 608.2)");

        var target = picked as Permanent;
        var marked = target?.MarkedDamage ?? 0;
        var minusCounters = target?.Counters.Count(CounterType.MinusOneMinusOne) ?? 0;
        var defense = battle.Counters.Count(CounterType.Defense);
        var toughness = target?.IsEffectivelyCreature() == true ? target.GetEffectiveToughness() - target.MarkedDamage : 0;
        var walker = target?.HasType(CardType.Planeswalker) == true;
        var loyalty = walker ? target!.Counters.Count(CounterType.Loyalty) : 0;
        if (twist == Twist.TargetBlinks && target is not null)
        {
            var controller = target.Controller!;
            using (game.Game.EnterScope())
            {
                game.Services.Zones.MoveCard((Card)target, ZoneType.Battlefield, ZoneType.Exile);
                if (!target.IsToken) game.Services.Zones.MoveCard((Card)target, ZoneType.Exile, ZoneType.Battlefield, controller);
            }

            await game.ResolveAsync();
            hits.Should().BeEmpty("the new object was never the target (CR 400.7, 608.2b)");
            return;
        }

        if (twist == Twist.SourceLeaves && source.Zone == ZoneType.Battlefield)
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard((Card)source, ZoneType.Battlefield, ZoneType.Hand);

        var dealt = twist == Twist.Doubled ? amount * 2 : amount;
        // CR 310.12b: a defeated Siege's controller may cast its back face, and does not here.
        if (twist == Twist.AtABattle && dealt >= defense) game.Script(foe).QueueYesNo(false);
        // CR 603.5: a separate optional trigger from the hit can be declined while measuring the activation.
        game.Script(you).OtherOptionalAnswer = static () => false;
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle($"{line} deals its damage once").Subject;
        hit.Amount.Should().Be(dealt, line);
        ReferenceEquals(hit.SourceCard, source).Should().BeTrue("the source deals the damage (CR 120.7)");
        hit.DamageType.Should().Be(DamageType.Ability);
        if (picked is Player seat)
        {
            hit.TargetPlayer.Should().BeSameAs(seat);
            // CR 120.3a–b, 702.90b: infect deals damage to a player in poison counters.
            seat.LifeTotal.Should().Be(lives[seat] - (infect ? 0 : dealt), line);
            seat.PoisonCounters.Should().Be(poison[seat] + (infect ? dealt : 0), line);
        }
        else
        {
            hit.TargetCard.Should().BeSameAs(target);
            if (twist == Twist.AtABattle)
            {
                battle.Counters.Count(CounterType.Defense).Should().Be(Math.Max(0, defense - dealt), "CR 120.3h");
                return;
            }

            var lethal = toughness > 0 && dealt >= toughness || walker && dealt >= loyalty;
            if (lethal) target!.Zone.Should().NotBe(ZoneType.Battlefield, $"{dealt} damage fells {target.Name} (CR 704.5g, 704.5i)");
            else if (walker) target!.Counters.Count(CounterType.Loyalty).Should().Be(loyalty - dealt, "CR 120.3c");
            else
            {
                target!.MarkedDamage.Should().Be(marked + (infect ? 0 : dealt), "CR 120.3d–e");
                target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(minusCounters + (infect ? dealt : 0),
                    "CR 120.3d, 702.90c");
            }
        }

        foreach (var (player, life) in lives)
            if (!ReferenceEquals(player, picked))
                player.LifeTotal.Should().Be(life + (player == you && Combat.CombatAbilities.HasLifelink(source) ? dealt : 0), line);
    }

    /// <summary>Every line of the family on the card, at the table of the scenario.</summary>
    internal static Task Plays(string name, Variant variant) => PlaysWith(name, variant, Twist.None);

    internal static Task AtAPermanent(string name, Variant variant) => PlaysWith(name, variant, Twist.AtAPermanent);

    /// <summary>CR 400.7, 608.2b, 113.7a: a target that left and came back is not dealt damage; a source that left still
    /// deals it.</summary>
    internal static async Task LastKnown(string name, Variant variant)
    {
        await PlaysWith(name, variant, Twist.TargetBlinks);
        await PlaysWith(name, variant, Twist.SourceLeaves);
    }

    internal static Task Replaced(string name, Variant variant) => PlaysWith(name, variant, Twist.Doubled);

    private static async Task PlaysWith(string name, Variant variant, Twist twist)
    {
        foreach (var line in Lines(name))
        {
            using var game = Table.New(variant, TargetedRemovalSpellGame.Deck);
            var table = Table.Of(game);
            ControlStateEventGame.SustainForOtherLines(game, name);
            var source = variant == Variant.Copy ? Copy(game, table, name) : CreatureAuraEnchantGame.PlaceSource(game, table, name);
            await PlayLine(game, table.You, source, line, twist);
        }
    }

    internal static IEnumerable<string> Lines(string name) =>
        FamilyRegistry.LineFamily(TargetedDamageActivationFamily.FamilyName).LinesOf(name).Select(l => l.Text).Distinct();

    private static Permanent Copy(TestGame game, Table table, string name)
    {
        var staged = table.Stage(name);
        if (staged.HasSubtype(CardSubtype.Aura)) game.Place(table.You, "Grizzly Bears");
        var copy = table.TakeNow(staged);
        copy.ClearSummoningSickness();
        if (copy.IsTapped) copy.Untap();
        return copy;
    }
}
