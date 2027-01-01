using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class StaticDeclarationGame
{
    internal static bool Owns(LineReading reading) =>
        reading.Parameters.StartsWith("declaration ", StringComparison.Ordinal) || reading.Parameters.EndsWith(";attack", StringComparison.Ordinal);

    internal static string TypeOf(string line) =>
        line.Contains("equipped creature", StringComparison.OrdinalIgnoreCase) ? "Artifact — Equipment"
        : PermanentBanGame.IsAuraBan(line) || line.Contains("enchanted creature", StringComparison.OrdinalIgnoreCase) || line.StartsWith("As long as enchanted permanent ", StringComparison.Ordinal)
            ? "Enchantment — Aura" : line.Contains("able to block this creature", StringComparison.Ordinal) ? "Creature" : "Enchantment";

    internal static Permanent Build(TestGame game, Player player, string text, AbilityDef? frame)
    {
        var builder = TypeOf(text) switch
        {
            "Artifact — Equipment" => CardDefinition.Artifact("Fixture", "{1}").WithSubtype(CardSubtype.Equipment),
            "Enchantment — Aura" => CardDefinition.Enchantment("Fixture", "{1}").WithSubtype(CardSubtype.Aura),
            "Creature" => CardDefinition.Creature("Fixture", "{1}", 3, 5),
            _ => CardDefinition.Enchantment("Fixture", "{1}"),
        };
        if (frame is not null) builder.WithAbility(frame);
        return game.Place(player, (Permanent)DefinitionBuild.Build(builder, player));
    }

    internal static async Task OnCard(string name, Variant variant, bool omitLine)
    {
        foreach (var line in new StaticCombatRestrictionFamily().LinesOf(name).Select(x => x.Reading).Where(Owns))
        {
            using var game = Table.New(variant, ScenarioKit.Library);
            var table = Table.Of(game);
            var text = new StaticCombatRestrictionFamily().TryRender(line)!;
            using var scope = game.Game.EnterScope();
            Permanent source;
            if (variant == Variant.Copy)
            {
                var original = table.Stage(name);
                // A group rule can be printed on an Aura. Token entry still needs a legal host (CR 303.4f).
                if (CurrentCharacteristics.HasSubtype(original, CardSubtype.Aura))
                    original.AttachTo((Permanent)game.Place(table.Foe, "Grizzly Bears"));
                source = table.TakeNow(original);
                source.ClearSummoningSickness();
                if (source.IsTapped) source.Untap();
            }
            else source = table.Put(name);
            if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(source));
            await Verify(game, source, text, omitLine: false);
        }
    }

    private static void CheckBlockRequirement(TestGame game, Permanent source, Player foe, string text, bool attached,
        bool omitLine)
    {
        var flyer = (Permanent)game.Place(foe, "Serra Angel");
        var reach = (Permanent)game.Place(foe, "Giant Spider");
        var bearer = attached ? DeclarationWitness.Place(game, source.Controller!) : source;
        var threshold = text.Contains("seven or more cards", StringComparison.Ordinal);
        if (attached) source.AttachTo(bearer);
        if (threshold)
        {
            Assert.Equal(0, DeclarationWitness.Blocks(game, flyer, bearer));
            for (var i = 0; i < 6; i++) game.Place(source.Controller!, "Forest", ZoneType.Graveyard);
            Assert.Equal(0, DeclarationWitness.Blocks(game, flyer, bearer));
            game.Place(source.Controller!, "Forest", ZoneType.Graveyard);
        }
        Assert.Equal(omitLine ? 0 : 1, DeclarationWitness.Blocks(game, flyer, bearer));
        Assert.Equal(omitLine || text.Contains("with flying", StringComparison.Ordinal) ? 0 : 1,
            DeclarationWitness.Blocks(game, reach, bearer));
        game.Leave(source, ZoneType.Graveyard);
        if (attached) Assert.Equal(0, DeclarationWitness.Blocks(game, flyer, bearer));
    }

    internal static Task Verify(TestGame game, Permanent source, string text, bool omitLine)
    {
        if (PermanentBanGame.IsAuraBan(text)) return PermanentBanGame.VerifyAura(game, source, text);
        var effects = game.Services.Effects;
        var you = source.Controller!;
        var foe = game.Players.First(player => player != you);
        var type = TypeOf(text);
        var attached = type is "Artifact — Equipment" or "Enchantment — Aura";
        var owner = type == "Enchantment — Aura" ? foe : you;
        if (text.Contains(" able to block ", StringComparison.Ordinal)
            && text.EndsWith(" do so.", StringComparison.Ordinal))
        {
            CheckBlockRequirement(game, source, foe, text, attached, omitLine);
            return Task.CompletedTask;
        }
        var bearer = game.Place(owner, new Creature("Bearer", "{1}", 3, 5));
        var rival = game.Place(owner == you ? foe : you, new Creature("Other creature", "{1}", 2, 5));
        if (attached) source.AttachTo(bearer);
        var permission = text.Contains("didn't have defender", StringComparison.Ordinal);
        var forced = text.Contains("each combat if able", StringComparison.Ordinal);
        var exposed = text.Contains("can't be blocked", StringComparison.Ordinal);
        var forbidsBlock = text.Contains("can't block", StringComparison.Ordinal);
        var forbidsAttack = text.Contains("can't attack", StringComparison.Ordinal);
        var hasGuard = text.Contains("as long as", StringComparison.OrdinalIgnoreCase) || text.Contains(" if it's ", StringComparison.Ordinal);
        var needsCreature = text.Contains("enchanted permanent is a creature", StringComparison.Ordinal);
        var needsSmall = text.Contains("its power is ", StringComparison.Ordinal);
        var needsDefender = text.Contains("has defender,", StringComparison.Ordinal);
        var enchantedGroup = text.Contains("that are enchanted", StringComparison.Ordinal);
        var avoidsFlying = text.Contains("without flying", StringComparison.Ordinal);
        var threshold = text.Contains("seven or more cards in your graveyard", StringComparison.Ordinal);
        var gate = text.Contains("control a Gate", StringComparison.Ordinal);
        var artifactLand = text.Contains("defending player controls an artifact land", StringComparison.Ordinal);
        var blessing = text.Contains("city's blessing", StringComparison.Ordinal);
        var color = text.Contains("it's black", StringComparison.Ordinal) ? ManaColor.Black : ManaColor.Blue;

        if (permission) effects.Register(AbilityEffects.Grant(bearer, "Defender"));
        if (text.StartsWith("Wall creatures", StringComparison.Ordinal)) effects.Register(TypeEffects.AddSubtype(bearer, CardSubtype.Wall));
        if (text.Contains("Detectives", StringComparison.Ordinal)) effects.Register(TypeEffects.AddSubtype(bearer, CardSubtype.Detective));
        if (text.StartsWith("Spiders you control ", StringComparison.Ordinal)) effects.Register(TypeEffects.AddSubtype(bearer, CardSubtype.Spider));
        if (blessing && !omitLine) you.GainCitysBlessing();
        if (enchantedGroup)
        {
            var aura = (Permanent)game.Place(you, "Rancor");
            aura.AttachTo(bearer);
        }

        var printedPt = System.Text.RegularExpressions.Regex.Match(text, @"gets? ([+-]\d+)/([+-]\d+)");
        var bonus = printedPt.Success ? (int.Parse(printedPt.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(printedPt.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) : (0, 0);
        var otherBonus = 0;
        if (bonus == (0, 0) && attached && !omitLine)
            otherBonus = bearer.GetEffectivePower() - 3; // Another printed line may already modify the bearer.
        Action? turnOffThreshold = null;
        Permanent? matchingGate = null;
        if (gate)
        {
            game.Place(foe, "Boros Guildgate");
            game.Place(you, "Island");
        }
        if (needsCreature)
        {
            effects.Register(TypeEffects.AddType(bearer, CardType.Artifact));
            var dormant = TypeEffects.NotACreature(bearer);
            effects.Register(dormant);
            Assert.False(bearer.IsEffectivelyCreature());
            effects.Unregister(dormant);
        }
        else if (gate || artifactLand || threshold || hasGuard && (exposed && !needsSmall || forbidsBlock) && !blessing || text.StartsWith("Modified ", StringComparison.Ordinal))
        {
            Check(wantsRule: false);
            if (gate) matchingGate = (Permanent)game.Place(you, "Boros Guildgate");
            else if (artifactLand)
            {
                game.Place(you, "Darksteel Citadel");
                game.Place(foe, "Island");
                game.Place(foe, "Mind Stone");
                Check(wantsRule: false);
                matchingGate = (Permanent)game.Place(foe, "Darksteel Citadel");
            }
            else if (threshold)
            {
                for (var i = 0; i < 6; i++) game.Place(you, "Forest", ZoneType.Graveyard);
                Check(wantsRule: false);
                var seventh = game.Place(you, "Forest", ZoneType.Graveyard);
                turnOffThreshold = () => GraveyardCountArrangement.Move(game, you, seventh, ZoneType.Exile);
            }
            else if (text.StartsWith("Modified ", StringComparison.Ordinal)) bearer.Counters.Add(CounterType.Charge, 1);
            else effects.Register(ColorEffects.BecomesColors(bearer, [color]));
        }

        Check(wantsRule: true);
        if (!attached && !omitLine) CheckWhoIsInTheGroup();
        if (turnOffThreshold is not null)
        {
            turnOffThreshold();
            Check(wantsRule: false);
        }
        if (needsSmall)
        {
            effects.Register(PtEffects.PumpUntilEndOfTurn(bearer, 1, 0));
            Check(wantsRule: false, extraPower: 1);
        }
        if (avoidsFlying)
        {
            effects.Register(AbilityEffects.Grant(bearer, "Flying"));
            Assert.Contains(bearer, Offer(owner).Eligible);
        }
        if (needsDefender)
        {
            var removeDefender = AbilityEffects.RemoveUntilEndOfTurn(bearer, "Defender");
            effects.Register(removeDefender);
            Assert.Contains(bearer, Offer(owner).Eligible);
            effects.Unregister(removeDefender);
        }
        if (!omitLine && (gate || artifactLand))
        {
            game.Leave(matchingGate!, ZoneType.Graveyard);
            Check(wantsRule: false);
        }
        if (!omitLine && attached)
        {
            game.Leave(source, ZoneType.Graveyard);
            Check(wantsRule: false, extraPower: needsSmall ? 1 : 0);
        }
        return Task.CompletedTask;

        void Check(bool wantsRule, int extraPower = 0)
        {
            var protectedBy = wantsRule && !omitLine;
            var actualBonus = protectedBy ? bonus : (0, 0);
            var other = enchantedGroup ? (2, 0) : source.IsPresentOnBattlefield ? (otherBonus, otherBonus) : (0, 0);
            var stats = StaticBonusProof.Stats(bearer);
            var expectedStats = (3 + actualBonus.Item1 + extraPower + other.Item1, 5 + actualBonus.Item2 + other.Item2);
            stats.Should().Be(expectedStats, text);

            if (forbidsAttack || permission)
            {
                var allowed = permission ? protectedBy : !protectedBy;
                var request = Offer(owner);
                (request.Eligible.Contains(bearer) && request.DefendersFor(bearer).Contains(rival.Controller!))
                    .Should().Be(allowed, text);
                Assert.Equal(allowed, request.Check(new CombatPlan([new(bearer, rival.Controller!)])) is null);
            }
            if (forced)
            {
                var request = Offer(owner);
                Assert.Equal(protectedBy, request.MustAttack.Contains(bearer));
                Assert.Equal(!protectedBy, request.Check(CombatPlan.None) is null);
                Assert.Null(request.Check(request.Repair(CombatPlan.None)));
            }
            if (forbidsBlock) Assert.Equal(!protectedBy, ConditionalCombatRestrictionInAGameTests.CanBlock(game, bearer, rival));
            if (exposed)
            {
                var borderline = text.Contains("power 3 or less", StringComparison.Ordinal);
                var flyers = text.Contains("by creatures with flying", StringComparison.Ordinal);
                var walls = text.Contains("by creatures with defender", StringComparison.Ordinal);
                var except = text.Contains("except by", StringComparison.Ordinal);
                if (borderline || flyers || walls)
                {
                    var matchingBlocker = game.Place(rival.Controller!, new Creature("Matching blocker", "{1}", 3, 5));
                    var bigger = PtEffects.PumpUntilEndOfTurn(rival, 2, 0);
                    if (borderline) effects.Register(bigger);
                    if (flyers) effects.Register(AbilityEffects.Grant(matchingBlocker, "Flying"));
                    if (walls) effects.Register(AbilityEffects.Grant(matchingBlocker, "Defender"));
                    Assert.Equal(!protectedBy || except, ConditionalCombatRestrictionInAGameTests.CanBlock(game, matchingBlocker, bearer));
                    Assert.Equal(!protectedBy || !except, ConditionalCombatRestrictionInAGameTests.CanBlock(game, rival, bearer));
                    if (borderline) effects.Unregister(bigger);
                }
                else Assert.Equal(!protectedBy, ConditionalCombatRestrictionInAGameTests.CanBlock(game, rival, bearer));
            }
            foreach (var keyword in new[] { "has shroud", "have double strike", "have haste" })
                if (text.Contains(keyword, StringComparison.Ordinal))
                    Assert.Equal(protectedBy, bearer.HasEffectiveKeyword(keyword[(keyword.IndexOf(' ') + 1)..]));
        }

        // CR 109.5. "You control" leaves the other seat's creatures alone. A group without it takes them in.
        void CheckWhoIsInTheGroup()
        {
            var yoursOnly = text.Contains("you control", StringComparison.Ordinal);
            if (permission)
            {
                effects.Register(AbilityEffects.Grant(rival, "Defender"));
                if (text.StartsWith("Wall creatures", StringComparison.Ordinal)) effects.Register(TypeEffects.AddSubtype(rival, CardSubtype.Wall));
                if (text.StartsWith("Modified ", StringComparison.Ordinal)) rival.Counters.Add(CounterType.Charge, 1);
            }
            var request = Offer(rival.Controller!);
            if (forbidsAttack) Assert.Equal(yoursOnly, request.Eligible.Contains(rival));
            if (permission) Assert.Equal(!yoursOnly, request.Eligible.Contains(rival));
            if (forced) Assert.Equal(!yoursOnly, request.MustAttack.Contains(rival));
            // "Non-Eye creatures": the named subtype is outside the group.
            if (Regex.Match(text, "^Non-(\\w+) creatures") is { Success: true } outside)
            {
                var spared = game.Place(owner, new Creature("Creature outside the group", "{1}", 3, 5));
                effects.Register(TypeEffects.AddSubtype(spared, Enum.Parse<CardSubtype>(outside.Groups[1].Value)));
                effects.Register(AbilityEffects.Grant(spared, "Haste"));
                Assert.Contains(spared, Offer(owner).Eligible);
            }
            if (enchantedGroup)
            {
                var bare = game.Place(you, new Creature("Creature without an Aura", "{1}", 3, 5));
                Assert.Equal((3, 5), StaticBonusProof.Stats(bare));
                Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, rival, bare));
            }
        }

        AttackRequest Offer(Player player) => new(player, CombatDeclarationRules.EligibleAttackers(player, game.Players, effects),
            game.Players, effects, game.Services.AttackRestrictions);
    }

    internal static ObjectFilter SelfCondition(string words, CardEntity card) =>
        StaticClause.ReadDeclarationCondition(words, card)
        ?? throw new InvalidOperationException($"No declaration condition for {words}.");

    internal static Action EnableSelf(TestGame game, Player player, Permanent card, ObjectFilter filter)
    {
        var effects = game.Services.Effects;
        if (filter is ObjectFilter.PowerCompared { AtLeast: true } size)
        {
            var boost = PtEffects.PumpUntilEndOfTurn(card, size.Value - card.GetEffectivePower(), 0);
            effects.Register(boost);
            return () => effects.Unregister(boost);
        }
        if (filter is ObjectFilter.WithCounters { Kind: null })
        {
            card.Counters.Add(CounterType.Charge, 1);
            return () => card.Counters.Remove(CounterType.Charge, 1);
        }
        return ConditionArrangement.Satisfy(game, player, card, filter);
    }
}
