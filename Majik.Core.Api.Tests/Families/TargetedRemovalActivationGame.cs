using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="Majik.Core.CardText.Families.TargetedRemovalActivationFamily"/>, the line read here from its
/// words and never from the engine's reading. Every seat has the board of <see cref="TargetedRemovalSpellGame"/> and what
/// the words name beside it. The offered targets are exactly the permanents the words name, the printed costs are paid,
/// and the permanent picked, under a regeneration shield, is the only one destroyed or exiled (CR 602.2b, 608.2b).
/// </summary>
internal static partial class TargetedRemovalActivationGame
{
    [GeneratedRegex(@"^(?<costs>[^:]+): (?<verb>Destroy|Exile) (?<words>[^.]+)\.(?<rider> It can't be regenerated\.)?(?<timing> Activate only [^.]+\.)?$")]
    private static partial Regex Line();

    internal sealed record Printed(
        IReadOnlyList<string> Costs, bool Exiles, string Words, bool NoRegeneration, string Timing)
    {
        internal static Printed Of(string line)
        {
            var match = Line().Match(line);
            if (!match.Success) throw new ArgumentException($"'{line}' is no line these games know.", nameof(line));
            return new Printed(match.Groups["costs"].Value.Split(", "), match.Groups["verb"].Value == "Exile",
                match.Groups["words"].Value, match.Groups["rider"].Success, match.Groups["timing"].Value.Trim());
        }

        internal bool Sorcery => Timing.Contains("as a sorcery", StringComparison.Ordinal);

        internal ChosenCost? Counted => Costs.Select(PrintedActivation.ChosenOf).FirstOrDefault(cost => cost is
            { Kind: "tap" or "sacrifice" });
        internal bool SacrificesSource => Counted is not { Kind: "sacrifice" } && ActivationCostGame.SacrificesSource(Costs);
        internal bool BlocksSource => Words.Contains(" blocking this creature", StringComparison.Ordinal);

        internal string? Fodder => ActivationCostGame.FodderNoun(Costs);

        internal bool Combat => Words.Contains("attacking", StringComparison.Ordinal)
            || Words.Contains("blocking", StringComparison.Ordinal);
    }

    /// <summary>What the printed target words name, among the permanents there are.</summary>
    internal static IReadOnlyList<Permanent> Named(TestGame game, Player you, Permanent source, string words)
    {
        var blocksSource = words.Contains(" blocking this creature", StringComparison.Ordinal);
        if (blocksSource) words = words.Replace(" blocking this creature", "", StringComparison.Ordinal);
        var another = words.StartsWith("another ", StringComparison.Ordinal);
        if (another) words = words["another ".Length..];
        if (words.StartsWith("up to one ", StringComparison.Ordinal)) words = words["up to one ".Length..];
        var yours = words.EndsWith(" you control", StringComparison.Ordinal);
        if (yours) words = words[..^" you control".Length];
        var countered = words.EndsWith(" with a counter on it", StringComparison.Ordinal);
        if (countered) words = words[..^" with a counter on it".Length];
        var token = words.EndsWith(" creature token", StringComparison.Ordinal) || words == "target creature token";
        if (token) words = words[..^" token".Length];
        return [.. TargetedRemovalSpellGame.Named(game, you, words).Where(p =>
            (!another || !ReferenceEquals(p, source)) && (!yours || ReferenceEquals(p.Controller, you))
            && (!blocksSource || game.Game.Combat?.BlockersOf(source).Contains(p) == true)
            && (!countered || p.Counters.HasAny) && (!token || p.IsToken))];
    }

    // The permanents the common board has none of: one of each on every seat.
    private static void Extras(TestGame game, string words)
    {
        foreach (var player in game.Players)
        {
            foreach (Match capital in Regex.Matches(words, @"[A-Z][a-z]+"))
            {
                var word = capital.Value;
                var subtype = Enum.Parse<CardSubtype>(word.EndsWith("s", StringComparison.Ordinal) && !Enum.TryParse<CardSubtype>(word, out _)
                    ? word[..^1] : word);
                ActivationCostGame.Typed(game, player, subtype);
            }

            // The common board's only tapped creature is black.
            if (words.Contains("tapped", StringComparison.Ordinal)) ((Permanent)game.Place(player, "Hill Giant")).Tap();

            if (words.Contains("with a counter", StringComparison.Ordinal))
                CountersService.Add((Permanent)game.Place(player, "Grizzly Bears"), CounterType.PlusOnePlusOne, 1);
        }
    }

    /// <summary>The installed ability of this line.</summary>
    internal static ActivatedAbility? Ability(Permanent source, string line)
    {
        var activated = source.Abilities.OfType<ActivatedAbility>().ToArray();
        var matching = activated.Where(a => a.Definition is ActivatedAbilityDef
            { Effect: EffectDef.Destroy or EffectDef.Exile } frame
            && Majik.Core.CardText.Grammar.Engine.Start().Render(Majik.Core.CardText.NodeKind.Ability,
                frame with { SourceParagraph = null }) == line).ToArray();
        return matching.FirstOrDefault() ?? (activated is [var only] ? only : null);
    }

    /// <summary>What a game does beside the line itself.</summary>
    internal enum Twist
    {
        None,
        /// <summary>Rest in Peace exiles what would go to a graveyard (CR 614.6).</summary>
        Replaced,
        /// <summary>The target leaves and returns with the ability on the stack (CR 400.7, 608.2b).</summary>
        TargetBlinks,
        /// <summary>The source leaves with the ability on the stack (CR 113.7a).</summary>
        SourceLeaves,
        /// <summary>The creatures of the activating player are the attackers, not a foe's.</summary>
        YouAttack,
    }

    /// <summary>The whole game of one line on <paramref name="source"/>: the offer, the payment and the resolution.</summary>
    internal static async Task PlayLine(TestGame game, Player you, Permanent source, string line, Twist twist = Twist.None)
    {
        var printed = Printed.Of(line);
        // An unrestricted ability is activated on another player's turn, so a reading with a restriction shows.
        var foeTurn = printed.Timing.Length == 0;
        var foe = game.Players.First(p => !ReferenceEquals(p, you));
        game.SetTurn(you);
        await TargetedRemovalSpellGame.Board(game, twist == Twist.YouAttack ? foe : you, !printed.BlocksSource && (foeTurn || printed.Combat));
        if (printed.BlocksSource)
        {
            game.SetTurn(you, StepStateType.DeclareBlockers);
            var other = (Permanent)game.Place(you, "Grizzly Bears");
            LiveAttack.Declare(you, foe, source, other);
            LiveAttack.Block((Permanent)game.Place(foe, "Hill Giant"), source);
            LiveAttack.Block((Permanent)game.Place(foe, "Grizzly Bears"), other);
        }
        Extras(game, printed.Words);
        // CR 108.3: the owner and the controller are told apart by one permanent each way.
        if (printed.Words.EndsWith(" you own", StringComparison.Ordinal))
        {
            ControlledNotOwned.Put(game, you, foe, "Hill Giant");
            ControlledNotOwned.Put(game, foe, you, "Hill Giant");
        }
        var replaced = twist == Twist.Replaced;
        if (replaced) await ScenarioKit.PutReplacement(game, foe, ScenarioKit.GraveyardReplacement);
        var bin = replaced ? ZoneType.Exile : ZoneType.Graveyard;
        source.ClearSummoningSickness();
        if (source.IsTapped) source.Untap();
        ActivationCostGame.Stock(source, printed.Costs);
        var fodder = printed.Fodder is { } noun ? ActivationCostGame.Fodder(game, you, noun) : null;
        ICard? discard = printed.Costs.Contains("Discard a card") ? game.Place(you, "Forest", ZoneType.Hand) : null;
        var comparesX = TargetedRemovalSpellGame.UsesComparisonX(printed.Words);
        var count = printed.Words.StartsWith("X target ", StringComparison.Ordinal) ? 2 : 1;
        var x = comparesX ? TargetedRemovalSpellGame.ComparisonX : count > 1 ? count : ActivationCostGame.X;
        var mana = ActivationCostGame.Mana(printed.Costs, x);
        var chosen = printed.Counted is { } payment
            ? Enumerable.Range(0, payment.Count).Select(i => TapNouns.Fodder(game, you, payment.Noun, i)).ToArray()
            : [];

        var named = Named(game, you, source, printed.Words);
        named.Should().NotBeEmpty($"the board has something \"{printed.Words}\" names");
        var picked = named.FirstOrDefault(p => !ReferenceEquals(p.Controller, you) && !ReferenceEquals(p, source))
            ?? named.FirstOrDefault(p => !ReferenceEquals(p, source) && !ReferenceEquals(p, fodder)) ?? named[0];
        var picks = new[] { picked }.Concat(named.Where(p => !ReferenceEquals(p, picked)).Take(count - 1)).ToList();
        // A shield would replace the destruction itself, and nothing would reach the replaced zone.
        if (!replaced) picked.AddRegenerationShield();
        var ability = Ability(source, line);
        ability.Should().NotBeNull($"{source.Name} has the ability its line prints: {line}");

        void Pay()
        {
            if (comparesX || count > 1) game.Script(you).QueueX(x);
            if (mana.Length > 0) ManaPayment.Add(game, you, ManaPayment.Pay(mana, 0, 0).Units);
            if (fodder is not null) game.Script(you).QueueChoice(_ => [fodder]);
            if (chosen.Length > 0) game.Script(you).QueueChoice(candidates => [.. chosen.Where(candidates.Contains)]);
        }

        if (printed.Timing.Contains("sorcery", StringComparison.Ordinal)
            || printed.Timing.Contains("your turn", StringComparison.Ordinal))
        {
            game.SetTurn(foe);
            Pay();
            game.Script(you).QueueTargets([.. picks]);
            (await game.ActivateAsync(you, ability!)).Should().BeFalse($"{line}: not on another player's turn (CR 602.5b)");
            game.Script(you).DiscardQueuedAnswers();
            you.EmptyManaPool();
            game.SetTurn(you);
        }

        var before = Permanents(game);
        var untapped = before.Where(p => ReferenceEquals(p.Controller, you) && !p.IsTapped
            && !ReferenceEquals(p, source)).ToList();
        var life = you.LifeTotal;
        Pay();
        game.Script(you).QueueTargets([.. picks]);
        (await game.ActivateAsync(you, ability!)).Should().BeTrue($"{line} is activated ({source.Name})");
        game.Script(you).DiscardQueuedAnswers();

        var asked = game.Script(you).TargetRequestsSeen[^1];
        asked.LegalCandidates.OfType<Permanent>().Select(TargetedRemovalSpellGame.Id).Should()
            .BeEquivalentTo(named.Select(TargetedRemovalSpellGame.Id), $"these are what \"{printed.Words}\" names");
        asked.MaxTargets.Should().Be(count);

        // CR 601.2h: the printed costs, and no other, are paid before anything resolves.
        you.ManaPool.Total.Should().Be(0, line);
        var paidByTapping = printed.Counted is { Kind: "tap" } ? chosen : [];
        untapped.Where(p => p.Zone == ZoneType.Battlefield && p.IsTapped).Should()
            .BeEquivalentTo(paidByTapping, "only the chosen permanents are tapped for the written cost");
        if (printed.Counted is { Kind: "sacrifice" })
            chosen.Should().OnlyContain(permanent => permanent.Zone == bin, "the chosen permanents have already paid");
        if (printed.SacrificesSource) source.Zone.Should().NotBe(ZoneType.Battlefield, "the source is sacrificed");
        else source.IsTapped.Should().Be(printed.Costs.Contains("{T}"), line);
        fodder?.Zone.Should().NotBe(ZoneType.Battlefield, "the chosen permanent is sacrificed");
        discard?.Zone.Should().Be(bin, "the card is discarded");
        foreach (var cost in printed.Costs)
            if (!printed.SacrificesSource && ActivationCostGame.Removing().Match(cost) is { Success: true } remove)
                source.Counters.Count(ActivationCostGame.CounterOf(remove.Groups["counter"].Value)).Should().Be(1, cost);
        you.LifeTotal.Should().Be(life, line);

        picked.Zone.Should().Be(ZoneType.Battlefield, "nothing has resolved");
        if (twist == Twist.TargetBlinks)
        {
            await Blinks(game, picked, picks.Skip(1).ToArray(), printed.SacrificesSource ? source : null);
            return;
        }

        if (twist == Twist.SourceLeaves && source.Zone == ZoneType.Battlefield)
        {
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard((Card)source, ZoneType.Battlefield, ZoneType.Hand);
            before = [.. before.Where(p => !ReferenceEquals(p, source))];
        }

        await game.ResolveAsync();
        // It blocked the source when that left, which is what counts for its ability (CR 608.2b, 608.2h).
        foreach (var target in picks)
        {
            if (replaced && !target.IsToken) target.Zone.Should().Be(bin, line);
            else if (replaced) target.Zone.Should().NotBe(ZoneType.Battlefield, line);
            else if (!ReferenceEquals(target, picked) && !printed.Exiles) target.Zone.Should().Be(ZoneType.Graveyard, line);
            else Removed(target, printed);
        }

        // Everything else stays, but an Aura that lost what it enchanted (CR 704.5m).
        var paid = new[] { printed.SacrificesSource ? source : null, fodder }.Concat(chosen);
        before.Where(p => !picks.Contains(p) && !paid.Contains(p) && p.Zone != ZoneType.Battlefield
            && !p.HasSubtype(CardSubtype.Aura)).Select(p => p.Name).Should().BeEmpty(line);
    }

    // CR 400.7: what came back is a new object the ability does not remove; a token does not come back (CR 111.8).
    private static async Task Blinks(TestGame game, Permanent picked, IReadOnlyList<Permanent> survivingTargets, Permanent? sacrificedSource)
    {
        var card = (Card)picked;
        var controller = card.Controller!;
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            if (!picked.IsToken) game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, controller);
        }

        var there = Permanents(game).Where(p => !survivingTargets.Contains(p) && !p.HasSubtype(CardSubtype.Aura)).Select(TargetedRemovalSpellGame.Id).ToList();
        await game.ResolveAsync();
        // An unrelated death trigger can return the permanent spent on the activation (CR 702.79a).
        Permanents(game).Where(p => !ReferenceEquals(p, sacrificedSource) && !p.HasSubtype(CardSubtype.Aura))
            .Select(TargetedRemovalSpellGame.Id).Should()
            .BeEquivalentTo(there, "the new object was never the target, and the legal targets resolve (CR 400.7, 608.2b)");
    }

    private static IReadOnlyList<Permanent> Permanents(TestGame game) =>
        [.. game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().OfType<Permanent>())];

    /// <summary>Every line of the family on the card, at the table of the scenario.</summary>
    internal static Task Plays(string name, Variant variant) => PlaysWith(name, variant, Twist.None);

    /// <summary>CR 400.7, 608.2b, 113.7a: a target that left and came back stays; a source that left changes nothing.</summary>
    internal static async Task LastKnown(string name, Variant variant)
    {
        await PlaysWith(name, variant, Twist.TargetBlinks);
        await PlaysWith(name, variant, Twist.SourceLeaves);
    }

    internal static Task Replaced(string name, Variant variant) => PlaysWith(name, variant, Twist.Replaced);

    private static async Task PlaysWith(string name, Variant variant, Twist twist)
    {
        foreach (var line in Lines(name))
        {
            using var game = Table.New(variant, TargetedRemovalSpellGame.Deck);
            var table = Table.Of(game);
            var source = variant == Variant.Copy ? Copy(game, table, name) : table.Put(name);
            await PlayLine(game, table.You, source, line, twist);
        }
    }

    internal static IEnumerable<string> Lines(string name) =>
        FamilyRegistry.LineFamily(TargetedRemovalActivationFamily.FamilyName).LinesOf(name).Select(l => l.Text).Distinct();

    private static Permanent Copy(TestGame game, Table table, string name)
    {
        var copy = table.TakeNow(table.Stage(name));
        copy.ClearSummoningSickness();
        if (copy.IsTapped) copy.Untap();
        return copy;
    }

    /// <summary>The permanent went where the instruction sends it, or a regeneration shield kept it (CR 701.19a, 701.19c).</summary>
    internal static void Removed(Permanent picked, Printed printed)
    {
        var expected = printed.Exiles ? ZoneType.Exile : printed.NoRegeneration ? ZoneType.Graveyard : ZoneType.Battlefield;
        if (picked.IsToken && expected != ZoneType.Battlefield)
        {
            picked.Zone.Should().NotBe(ZoneType.Battlefield, "a token leaves and ceases to exist (CR 111.7)");
            return;
        }

        picked.Zone.Should().Be(expected, $"{picked.Name} was the target of \"{printed.Words}\"");
        if (expected != ZoneType.Battlefield) return;
        picked.RegenerationShieldCount.Should().Be(0, $"{picked.Name} was destroyed, so it regenerated");
        picked.IsTapped.Should().BeTrue($"{picked.Name} regenerated");
    }
}
