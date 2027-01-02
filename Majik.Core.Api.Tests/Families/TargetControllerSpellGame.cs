using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="TargetControllerSpellFamily"/>. Every seat has the same board; the spell removes one permanent
/// and the player who controls it, and no other, gets what the second sentence says (CR 608.2b, 608.2c, 608.2h). What that
/// is, <see cref="Owed"/> reads from the printed words apart from the engine's reader.
/// </summary>
internal static class TargetControllerSpellGame
{
    private static readonly string[] Cards =
    [
        "Giant Spider", "Serra Angel", "Walking Corpse", "Llanowar Elves", "Glorious Anthem", "Mind Stone",
        "Seat of the Synod", "Plains", "Island", "Mountain",
    ];

    /// <summary>What the second sentence gives the controller.</summary>
    internal sealed record Debt(int Life, string CountedLife, bool ForCaster, bool LosesCount, int Damage, int Tokens, string Token,
        string Size, string Colors, string Keyword, bool? SearchesTapped)
    {
        internal bool CountedTokens { get; init; }

        internal int TokensOwed(int counted) => CountedTokens ? counted : Tokens;

        internal int AmountOf(Permanent permanent)
        {
            var creature = permanent as Creature;
            if (CountedTokens) return CurrentCharacteristics.ManaValue(permanent);
            var amount = CountedLife switch
            {
                "its power" => Math.Max(0, creature!.GetEffectivePower()),
                "its toughness" => Math.Max(0, creature!.GetEffectiveToughness()),
                "its mana value" => CurrentCharacteristics.ManaValue(permanent),
                "its power plus its toughness" => Math.Max(0, creature!.GetEffectivePower() + creature.GetEffectiveToughness()),
                _ => 0,
            };
            return LosesCount ? -amount : amount;
        }

        internal int LifeChange(int counted) => Life - Damage + (CountedTokens ? 0 : counted);
    }

    internal static Debt Owed(string words)
    {
        var sentence = words.TrimEnd('.');
        var forCaster = sentence.Contains(". you gain ", StringComparison.OrdinalIgnoreCase)
            || sentence.Contains(". you lose ", StringComparison.OrdinalIgnoreCase)
            || sentence.Contains(". create X ", StringComparison.OrdinalIgnoreCase);
        sentence = sentence[(sentence.LastIndexOf(". ", StringComparison.Ordinal) + 2)..];
        static int Count(string word) => word is "a" or "an" ? 1 : word == "two" ? 2
            : throw new InvalidOperationException($"The games do not count \"{word}\".");
        static int Number(Match match) => match.Success
            ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

        var made = Regex.Match(sentence,
            @"[Cc]reates? (?<count>a|an|two|X) (?:(?<size>\d+/\d+) (?<colors>colorless|(?:white|blue|black|red|green)(?: and (?:white|blue|black|red|green))?) )?(?<token>[A-Z][A-Za-z ]*?) (?:artifact )?(?:creature )?tokens?(?: with (?<keyword>\w+))?(?:, where X is that (?:artifact|creature|enchantment|permanent|spell)'s mana value)?$");
        var countedTokens = made.Groups["count"].Value == "X";
        var searches = sentence.Contains("may search their library for a basic land card", StringComparison.Ordinal);
        var debt = new Debt(
            Number(Regex.Match(sentence, @"gains (\d+) life")) - Number(Regex.Match(sentence, @"loses (\d+) life")),
            Regex.Match(sentence, @"life equal to (its power(?: plus its toughness)?|its toughness|its mana value|that permanent's mana value)$")
                .Groups[1].Value.Replace("that permanent's mana value", "its mana value", StringComparison.Ordinal),
            forCaster,
            sentence.Contains("lose life equal to ", StringComparison.OrdinalIgnoreCase)
                || sentence.Contains("loses life equal to ", StringComparison.OrdinalIgnoreCase),
            Number(Regex.Match(sentence, @"deals (\d+) damage to that")),
            made.Success && !countedTokens ? Count(made.Groups["count"].Value) : 0,
            made.Groups["token"].Value, made.Groups["size"].Value,
            made.Groups["colors"].Value == "colorless" ? "" : made.Groups["colors"].Value,
            made.Groups["keyword"].Value,
            searches ? sentence.Contains("onto the battlefield tapped", StringComparison.Ordinal) : null)
        {
            CountedTokens = countedTokens,
        };
        (debt is { Life: 0, CountedLife: "", Damage: 0, Tokens: 0, CountedTokens: false, SearchesTapped: null }).Should()
            .BeFalse($"the games read \"{sentence}\"");
        return debt;
    }

    internal static async Task Board(TestGame game, string? extra = null)
    {
        foreach (var player in game.Players)
        {
            foreach (var name in Cards) game.Place(player, name);
            if (extra is not null) game.Place(player, extra);
            await game.EnterAsync(player, "Jace Beleren");
        }
        await game.ResolveAsync();
    }

    internal static IReadOnlyList<Permanent> Permanents(TestGame game) =>
        [.. game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().OfType<Permanent>())];

    internal static async Task DeclareAttackers(TestGame game, Player caster, Player attacker, string paragraph)
    {
        if (!paragraph.Contains("attacking creature", StringComparison.Ordinal)) return;
        game.SetTurn(attacker, StepStateType.DeclareAttackers, turn: 2);
        var attacking = Permanents(game).Where(p => p.Controller == attacker && p.IsEffectivelyCreature()
            && p.Name is "Giant Spider" or "Walking Corpse");
        await DefendingPlayerDamageInAGameTests.Declare(game, attacker, [.. attacking.Select(p => (p, (object)caster))]);
    }

    /// <summary>What every player has, before something is paid out.</summary>
    internal sealed class Before
    {
        private readonly Dictionary<Player, int> _life;
        private readonly HashSet<Guid> _permanents;

        internal Before(TestGame game)
        {
            _life = game.Players.ToDictionary(p => p, p => p.LifeTotal);
            _permanents = [.. Permanents(game).Select(p => p.InstanceId)];
        }

        internal IReadOnlyList<Permanent> NewFor(Player player) =>
            [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => !_permanents.Contains(p.InstanceId))];

        internal int Gained(Player player) => player.LifeTotal - _life[player];
    }

    /// <summary>The controller got exactly what the words say, <paramref name="counted"/> being measured on the original target, and each other player got nothing.</summary>
    internal static void Paid(TestGame game, Before before, Debt debt, Player recipient, int counted,
        Player? otherCreator = null, int otherCount = 0)
    {
        foreach (var player in game.Players)
        {
            var owed = ReferenceEquals(player, recipient) || ReferenceEquals(player, otherCreator);
            var amount = ReferenceEquals(player, otherCreator) ? otherCount : counted;
            before.Gained(player).Should().Be(owed ? debt.LifeChange(amount) : 0, $"{player.Name}'s life");
            var entered = before.NewFor(player);
            var tokens = debt.TokensOwed(amount);
            entered.Should().HaveCount(owed ? tokens + (debt.SearchesTapped is null ? 0 : 1) : 0,
                $"{player.Name}'s new permanents");
            if (!owed) continue;
            foreach (var token in entered.Where(_ => tokens > 0))
            {
                token.IsToken.Should().BeTrue();
                token.Owner.Should().BeSameAs(player, "its creator owns it (CR 111.2)");
                foreach (var subtype in debt.Token.Split(' '))
                    token.HasSubtype(Enum.Parse<CardSubtype>(subtype)).Should().BeTrue($"the token is a {debt.Token}");
                if (debt.Size.Length == 0) continue;
                var creature = (Creature)token;
                // Each Glorious Anthem its controller still has adds +1/+1 to the printed size.
                var bonus = player.Zones.Battlefield.GetCards().Count(card => card.Name == "Glorious Anthem");
                var size = debt.Size.Split('/').Select(int.Parse).ToArray();
                (creature.GetEffectivePower() - bonus, creature.GetEffectiveToughness() - bonus).Should().Be((size[0], size[1]));
                CardColors.GetColors(token).Should().BeEquivalentTo(debt.Colors.Length == 0 ? []
                    : debt.Colors.Split(" and ").Select(c => Enum.Parse<ManaColor>(c, ignoreCase: true)));
                if (debt.Keyword.Length > 0) creature.HasEffectiveKeyword(debt.Keyword).Should().BeTrue();
            }

            if (debt.SearchesTapped is { } tapped)
            {
                var land = entered.Single();
                land.HasSupertype(CardSupertype.Basic).Should().BeTrue("a basic land card was searched for");
                land.IsTapped.Should().Be(tapped, "the words say how it enters");
            }
        }
    }

    /// <summary>The searcher says yes and takes a Forest.</summary>
    internal static void Searches(TestGame game, Player searcher)
    {
        game.Script(searcher).QueueYesNo(true);
        game.Script(searcher).QueueLibraryPick(cards => cards.First(card => card.Name == "Forest"));
    }

    /// <summary>The first candidate of a foe's, else the first.</summary>
    internal static Permanent Pick(IReadOnlyList<Permanent> offered, Player you) =>
        offered.FirstOrDefault(p => !ReferenceEquals(p.Controller, you)) ?? offered[0];

    /// <summary>One target, chosen by <paramref name="choose"/> among what is offered.</summary>
    private static Func<Permanent?> Choosing(TestGame game, Player caster, Func<IReadOnlyList<Permanent>, Permanent> choose)
    {
        Permanent? picked = null;
        game.Script(caster).OtherTargets = request =>
        {
            picked = choose([.. request.LegalCandidates.OfType<Permanent>()]);
            return [picked];
        };
        return () => picked;
    }

    internal static string ParagraphOf(CardEntity row) => row.OracleText!.Split('\n')
        .Select(line => Regex.Replace(line, @" \([^)]*\)", ""))
        .Single(line => line.Contains(". Create X ", StringComparison.Ordinal)
            && line.Contains("'s mana value", StringComparison.Ordinal)
            || (line.StartsWith("Destroy target ", StringComparison.Ordinal)
            || line.StartsWith("Exile target ", StringComparison.Ordinal))
            && (line.Contains("controller", StringComparison.Ordinal) || line.Contains(". You gain life equal to ", StringComparison.Ordinal)
                || line.Contains(". You lose life equal to ", StringComparison.Ordinal)));

    internal static string? BoardExtra(string paragraph)
    {
        if (paragraph.Contains("target colorless creature", StringComparison.Ordinal)) return "Ornithopter";
        // The caster keeps their Anthem in the control-change game, so it needs another enchantment.
        return paragraph.Contains("target enchantment", StringComparison.Ordinal) ? "Propaganda" : null;
    }

    private static void Pay(TestGame game, Player caster, CardEntity row) =>
        game.AddMana(caster, SpellLines.Mana(row.ManaCost));

    internal static async Task Plays(string name, Variant variant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (TargetControllerDiscardGame.Reads(row))
        {
            await TargetControllerDiscardGame.Play(name, variant);
            if (variant == Variant.Plain && row.OracleText!.Contains("unless", StringComparison.Ordinal))
                await TargetControllerDiscardGame.Play(name, variant, pay: true);
            if (variant == Variant.Plain && row.OracleText!.StartsWith("Destroy target creature", StringComparison.Ordinal))
                await TargetControllerDiscardGame.Play(name, variant, indestructible: true);
            return;
        }
        var paragraph = ParagraphOf(row);
        if (IsCounter(paragraph))
        {
            await TargetSpellBatchGame.Plays(row, paragraph, variant);
            return;
        }
        var debt = Owed(paragraph);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var caster = variant == Variant.Copy ? owner : you;
        game.SetTurn(caster);
        await Board(game, BoardExtra(paragraph));
        // CR 108.3, 608.2h: the rider is the controller's, so the caster's cards are given to a foe who then gets it.
        if (variant == Variant.ControlChange)
        {
            var other = table.Foe;
            // The caster keeps their Glorious Anthem: a foe with two would have no creature of power 2 or less.
            foreach (var permanent in you.Zones.Battlefield.GetCards().OfType<Permanent>()
                         .Where(p => p.Name != "Glorious Anthem").ToList())
                game.Services.Effects.Register(ControlEffects.Gain(permanent, other));
        }

        var attacker = variant == Variant.ControlChange ? table.Foe : game.Players.Last(p => p != caster);
        await DeclareAttackers(game, caster, attacker, paragraph);
        var payment = ScenarioKit.SupplyPrintedCastCosts(game, caster, row);
        var chosen = Choosing(game, caster, offered => variant switch
        {
            Variant.ControlChange => offered.First(p => ReferenceEquals(p.Owner, caster) && !ReferenceEquals(p.Controller, caster)),
            // The last foe's, so that the first foe is a bystander.
            Variant.ThreeSeats => offered.Last(p => !ReferenceEquals(p.Controller, caster)),
            _ => Pick(offered, caster),
        });

        Card spell;
        Pay(game, caster, row);
        DeclineDemonstrate(game, caster, row);
        if (variant == Variant.ControlChange)
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            var way = PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue($"{name} is cast");
        }
        else
        {
            spell = game.Place(caster, name, ZoneType.Hand);
            (await game.CastAsync(caster, spell)).Should()
                .BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        }

        payment?.Zone.Should().Be(ZoneType.Graveyard);
        var target = chosen()!;
        var controller = target.Controller!;
        var damage = game.Record<DamageDealtEvent>();

        if (target is Creature && debt.CountedLife is "its power" or "its toughness")
            ObjectAmountWitness.SeparateBody(game, target);
        var counted = debt.AmountOf(target);
        if (debt.SearchesTapped is not null) Searches(game, controller);
        if (variant == Variant.Copy)
        {
            await PlaysWithItsCopy(game, you, caster, debt, target, controller, counted);
        }
        else
        {
            var before = new Before(game);
            await game.ResolveAsync();
            Paid(game, before, debt, debt.ForCaster ? caster : controller, counted);
        }

        (target.Zone == ZoneType.Battlefield).Should().BeFalse($"{name} removed its target");
        if (!target.IsToken) target.Zone.Should().Be(Destination(paragraph));
        spell.Zone.Should().Be(ZoneType.Graveyard, "a finished instant or sorcery goes to its owner's graveyard (CR 608.2n)");
        if (debt.Damage > 0 && variant != Variant.Copy)
            damage.Should().ContainSingle(e => ReferenceEquals(e.TargetPlayer, controller))
                .Which.SourceCard.Should().BeSameAs(spell, "the spell deals the damage (CR 120.7)");
    }

    internal static bool IsCounter(string paragraph) => paragraph.StartsWith("counter ", StringComparison.OrdinalIgnoreCase);

    internal static ZoneType Destination(string paragraph) =>
        paragraph.StartsWith("destroy ", StringComparison.OrdinalIgnoreCase) ? ZoneType.Graveyard
        : paragraph.StartsWith("return ", StringComparison.OrdinalIgnoreCase) ? ZoneType.Hand : ZoneType.Exile;

    internal const string Demonstrated = "Excavation Technique";

    // CR 702.144a, 707.10: each copy is its own controller's spell, aimed at a permanent of their choice, and each pays
    // the controller of the one it removes.
    internal static async Task PlaysDemonstrate(int seats)
    {
        using var floor = seats > 2 ? TestGame.AtLeastSeats(seats) : null;
        using var game = new TestGame(playersGame: true);
        var (alice, opponent) = (game.Alice, game.Players.Count == 2 ? game.Bob : game.Carol);
        game.SetTurn(alice);
        var mine = new[] { game.Place(alice, "Grizzly Bears"), game.Place(alice, "Hill Giant") };
        var theirs = game.Place(opponent, "Ornithopter");
        var spell = await ScenarioKit.Cast(game, alice, Demonstrated, "3W", mine[0]);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([mine[1]]);
        game.Script(alice).QueueChoice(_ => [opponent]);
        game.Script(opponent).QueueTargets([theirs]);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        mine.Append(theirs).Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        foreach (var player in game.Players)
            player.Zones.Battlefield.GetCards().Count(card => card.Name == "Treasure Token").Should()
                .Be(player == alice ? 4 : player == opponent ? 2 : 0, $"{player.Name}'s Treasures");
    }

    // CR 702.144a: a spell with demonstrate asks its caster whether to copy it; these games copy it only on purpose.
    private static void DeclineDemonstrate(TestGame game, Player caster, CardEntity row)
    {
        if (row.OracleText!.StartsWith("Demonstrate", StringComparison.Ordinal))
            game.Script(caster).QueueYesNo(false);
    }

    // CR 707.10, 707.10c: the copier chooses a new target. The copy resolves first and pays that permanent's
    // controller, then the original pays its own.
    private static async Task PlaysWithItsCopy(TestGame game, Player copier, Player caster, Debt debt,
        Permanent target, Player controller, int counted)
    {
        var original = game.Services.Stack.GetAll().Single();
        var reverberate = game.Place(copier, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(copier, "RR");
        game.Script(copier).QueueTargets([original]);
        Permanent? second = null;
        Player? theirs = null;
        var copyAmount = 0;
        game.Script(copier).OtherTargets = request =>
        {
            var candidates = request.LegalCandidates.OfType<Permanent>().Where(p => p != target).ToArray();
            second = candidates.FirstOrDefault(p => !ReferenceEquals(p.Controller, controller)) ?? candidates.First();
            theirs = second.Controller!;
            if (second is Creature && debt.CountedLife is "its power" or "its toughness")
                ObjectAmountWitness.SeparateBody(game, second);
            copyAmount = debt.AmountOf(second);
            if (debt.SearchesTapped is not null) Searches(game, theirs);
            return [second];
        };
        (await game.CastAsync(copier, reverberate)).Should().BeTrue("the spell is copied");
        var before = new Before(game);
        await game.ResolveAsync();

        second.Should().NotBeNull("the copy was given a new target");
        (second!.Zone == ZoneType.Battlefield).Should().BeFalse("the copy removed its own target");
        foreach (var player in game.Players)
        {
            var originalRecipient = debt.ForCaster ? caster : controller;
            var copyRecipient = debt.ForCaster ? copier : theirs;
            var originalOwed = ReferenceEquals(player, originalRecipient);
            var copyOwed = ReferenceEquals(player, copyRecipient);
            var search = debt.SearchesTapped is null ? 0 : 1;
            before.Gained(player).Should().Be((originalOwed ? debt.LifeChange(counted) : 0)
                + (copyOwed ? debt.LifeChange(copyAmount) : 0), $"{player.Name}'s life");
            before.NewFor(player).Should().HaveCount(
                (originalOwed ? debt.TokensOwed(counted) + search : 0)
                + (copyOwed ? debt.TokensOwed(copyAmount) + search : 0), $"{player.Name}'s new permanents");
        }
    }

    /// <summary>CR 608.2b, 701.6a, 400.7: a countered spell pays nobody, and neither does one whose only target left and
    /// came back as a new object.</summary>
    internal static async Task CounteredAndBlinked(string name, Variant variant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (TargetControllerDiscardGame.Reads(row))
        {
            await TargetControllerDiscardGame.Play(name, variant, invalid: true);
            return;
        }
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var (you, foe) = (game.Alice, game.Bob);
        if (IsCounter(ParagraphOf(row)))
        {
            await TargetSpellBatchGame.TargetCountered(game, row);
            return;
        }
        game.SetTurn(you);
        await Board(game, BoardExtra(ParagraphOf(row)));
        await DeclareAttackers(game, you, foe, ParagraphOf(row));
        var chosen = Choosing(game, you, offered => Pick(offered, you));
        var spell = game.Place(you, name, ZoneType.Hand);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        Pay(game, you, row);
        DeclineDemonstrate(game, you, row);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        var before = new Before(game);
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();
        foreach (var player in game.Players)
        {
            before.Gained(player).Should().Be(0, "a countered spell does not resolve (CR 701.6a)");
            before.NewFor(player).Should().BeEmpty();
        }
        chosen()!.Zone.Should().Be(ZoneType.Battlefield);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        Pay(game, you, row);
        DeclineDemonstrate(game, you, row);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        var target = chosen()!;
        var controller = target.Controller!;
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, controller);
        }
        before = new Before(game);
        var hands = game.Players.Select(p => p.Zones.Hand.Count).ToList();
        await game.ResolveAsync();
        foreach (var player in game.Players)
        {
            before.Gained(player).Should().Be(0, "the new object was never the target (CR 400.7, 608.2b)");
            before.NewFor(player).Should().BeEmpty();
        }
        // With its only target gone nothing of the spell happens, not even a later "Draw a card" (CR 608.2b).
        game.Players.Select(p => p.Zones.Hand.Count).Should().Equal(hands);
        target.Zone.Should().Be(ZoneType.Battlefield);
    }
}
