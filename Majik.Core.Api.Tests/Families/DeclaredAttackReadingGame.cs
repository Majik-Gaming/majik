using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

internal static class DeclaredAttackReadingGame
{
    internal static bool Plays(TriggeredAbilityDef? frame) => frame is
        { When: TriggerDef.AttacksAlone or TriggerDef.DeclaredGroup }
        or { When: TriggerDef.PlayerAttacks, Effect: EffectDef.AttackedPlayerRewards { Creation: EffectDef.Draw or EffectDef.GainLife } }
        || frame is { When: TriggerDef.PlayerAttacks, Effect: EffectDef.GainLife gain }
            && gain.Amount.AsCounted?.Expression is Quantity.CountOf
                { Selector: Targeting.ZoneSelector { Filter: Targeting.ObjectFilter.And(_, Targeting.ObjectFilter.IsAttackingNow) } }
        || frame is { When: TriggerDef.PlayerAttacks, Effect: var effect }
            && CardText.Families.TurnChangeRows.Of(effect)?.Who is Affected.DeclaredAttackers;

    internal static async Task Play(TestGame game, TriggeredAbilityDef printed, string line, Permanent source,
        bool sourceLeaves = false, bool doubled = false)
    {
        var you = source.Controller!;
        var foe = game.Players.First(player => player != you);
        var head = line[..line.IndexOf(", ", StringComparison.Ordinal)];
        var words = line[(head.Length + 2)..];
        var byOpponent = printed.When is TriggerDef.DeclaredGroup { Form: TriggerDef.DeclaredGroupForm.CreaturesAttackYou
            or TriggerDef.DeclaredGroupForm.OpponentAttacksYou or TriggerDef.DeclaredGroupForm.OpponentAttacksYourPlaneswalker
            or TriggerDef.DeclaredGroupForm.OpponentsCreaturesAttack };
        var actor = byOpponent ? foe : you;
        object target = byOpponent ? you : foe;
        if (printed.When is TriggerDef.DeclaredGroup { Form: TriggerDef.DeclaredGroupForm.OpponentAttacksYourPlaneswalker })
            target = game.Place(you, DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), you));

        var layout = WatchedCreatureFixtures.For(head).First(example => example.Fits).Body;
        if (head.Contains("Merfolk", StringComparison.Ordinal)) layout = layout with { Type = CardSubtype.Merfolk };
        if (head.Contains("Halflings", StringComparison.Ordinal)) layout = layout with { Type = CardSubtype.Halfling };
        if (head.Contains("Demons", StringComparison.Ordinal)) layout = layout with { Type = CardSubtype.Demon };
        if (head.Contains("Elves", StringComparison.Ordinal)) layout = layout with { Type = CardSubtype.Elf };
        var atSource = printed.When is TriggerDef.AttacksAlone { IsSelf: true } or TriggerDef.DeclaredGroup
            { Form: TriggerDef.DeclaredGroupForm.SourceAndOthers or TriggerDef.DeclaredGroupForm.YouAttackWithSourceAndAnother };
        var attacker = atSource ? source : layout.Place(game, actor);
        if (head.Contains("other Warrior", StringComparison.Ordinal)) layout = layout with { Type = CardSubtype.Warrior };
        if (head.Contains("another legendary creature", StringComparison.Ordinal)) layout = layout with { Legendary = true };
        var count = printed.When switch
        {
            TriggerDef.AttacksAlone => 1,
            TriggerDef.DeclaredGroup { IsCompanionGroup: true } group => group.AtLeast + 1,
            TriggerDef.DeclaredGroup group => group.AtLeast,
            TriggerDef.PlayerAttacks plan => Math.Max(2, plan.AtLeast),
            _ => 1,
        };
        var attacking = new[] { attacker }.Concat(Enumerable.Range(1, count - 1).Select(_ => layout.Place(game, actor))).ToArray();
        var standing = Bear(game, actor);
        if (head.StartsWith("Whenever equipped creature", StringComparison.Ordinal)) source.AttachTo(attacker);
        if (head == "Whenever enchanted player is attacked") source.AttachAura(foe);
        var tap = Bear(game, foe);
        var land = game.Place(foe, "Forest");
        var sacrifices = words.StartsWith("defending player sacrifices a creature", StringComparison.Ordinal);
        if (sacrifices) for (var i = 0; i < 2; i++) Bear(game, foe);
        var creatures = game.Players.Select(Creatures).ToArray();
        var artifact = words.StartsWith("return target artifact card", StringComparison.Ordinal)
            ? game.Place(you, "Sol Ring", ZoneType.Graveyard) : null;
        var countsArtifacts = words.Contains("deals damage equal to the number of artifacts you control to target player",
            StringComparison.Ordinal);
        if (countsArtifacts)
        {
            game.Place(you, "Sol Ring");
            game.Place(you, "Mind Stone");
        }
        var artifacts = you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.HasType(CardType.Artifact));
        game.Script(you).OtherTargets = request =>
        {
            if (words.Contains("tap target creature", StringComparison.Ordinal)) Assert.DoesNotContain(land, request.LegalCandidates);
            var targetsOpponent = words.StartsWith("target opponent ", StringComparison.Ordinal);
            if (targetsOpponent) Assert.DoesNotContain(you, request.LegalCandidates);
            object legalTarget = targetsOpponent || countsArtifacts || words.Contains(" damage to any target", StringComparison.Ordinal) ? foe
                : artifact is not null ? artifact
                : words.StartsWith("target attacking creature", StringComparison.Ordinal) ? attacker : tap;
            return request.LegalCandidates.Contains(legalTarget) ? [legalTarget] : request.LegalCandidates.Take(1).ToArray();
        };
        game.Script(you).QueueYesNo(true);
        var look = TopTakeObserver.Reads(words) ? new TopTakeObserver(game, you, words) : null;
        look?.Queue();
        var hand = you.Zones.Hand.Count;
        var life = you.LifeTotal;
        var enemyLife = foe.LifeTotal;
        var soldiers = you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Soldier)).ToHashSet();
        var clues = Tokens(CardSubtype.Clue);
        var food = Tokens(CardSubtype.Food);
        var landers = Tokens(CardSubtype.Lander);
        var counters = attacker.Counters.Count(CounterType.PlusOnePlusOne);
        var changes = TurnChangeWords.Of(words);
        var groupChanges = words.StartsWith("attacking creatures ", StringComparison.Ordinal)
            || !atSource && printed.When is not TriggerDef.AttacksAlone && !words.StartsWith("target ", StringComparison.Ordinal);
        var check = (groupChanges ? attacking : [attacker])
            .Select(creature => (Creature: creature, Observe: changes.Watch(creature))).ToArray();
        var standingPower = standing.GetEffectivePower();
        var power = attacker.GetEffectivePower();
        var toughness = attacker.GetEffectiveToughness();
        var countsCardTypes = words.Contains("number of card types among cards in all graveyards", StringComparison.Ordinal);
        if (countsCardTypes)
        {
            game.Place(you, "Forest", ZoneType.Graveyard);
            game.Place(foe, "Forest", ZoneType.Graveyard);
            game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
            game.Place(foe, "Lightning Bolt", ZoneType.Graveyard);
        }
        var controlled = you.Zones.Battlefield.CardsView.Creatures().Count();
        var livingSource = source.IsEffectivelyCreature();
        await Declare(game, actor, attacking.Select(creature => (creature, target)).ToArray());
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        if (TimedTopPlayObserver.Reads(words))
        {
            await new TimedTopPlayObserver(game, you, words).ResolveFirings(1);
            return;
        }
        await game.ResolveAsync();

        if (words.Contains(" tap ", StringComparison.Ordinal) || words.StartsWith("tap ", StringComparison.Ordinal))
            Assert.True(tap.IsTapped);
        else if (sacrifices)
            // What doubles tokens and counters leaves the number sacrificed alone (CR 614.1a).
            Assert.Equal(creatures.Select((was, seat) => was - (game.Players[seat] == foe ? 1 : 0)
                - (sourceLeaves && livingSource && game.Players[seat] == you ? 1 : 0)), game.Players.Select(Creatures));
        else if (artifact is not null)
            Assert.Equal(ZoneType.Battlefield, artifact.Zone);
        else if (look is not null)
            look.Check();
        else if (countsArtifacts)
            Assert.Equal(enemyLife - artifacts + (sourceLeaves && source.HasType(CardType.Artifact) ? 1 : 0), foe.LifeTotal);
        else if (words.Contains("can't block this turn", StringComparison.Ordinal))
            Assert.True(game.Services.Effects.HasRestriction(tap, CombatRestriction.CannotBlock));
        else if (words.Contains("deals 1 damage to any target", StringComparison.Ordinal)
            || words.Contains("deals 3 damage to any target", StringComparison.Ordinal))
        {
            var damage = words.Contains("deals 3 damage", StringComparison.Ordinal) ? 3 : 1;
            Assert.Equal(enemyLife - damage, foe.LifeTotal);
            if (words.Contains("gain 3 life", StringComparison.Ordinal)) Assert.Equal(life + 3, you.LifeTotal);
        }
        else if (words.Contains("white Soldier creature token with lifelink", StringComparison.Ordinal))
        {
            var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card =>
                card.IsToken && card.HasSubtype(CardSubtype.Soldier) && !soldiers.Contains(card)).ToArray();
            Assert.Equal(doubled ? 2 : 1, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasLifelink(token));
                Assert.Equal([Majik.Core.ValueObjects.ManaColor.White], CurrentCharacteristics.Colors(token));
            });
        }
        else if (words.StartsWith("investigate", StringComparison.Ordinal))
            Assert.Equal(clues + (doubled ? 2 : 1), Tokens(CardSubtype.Clue));
        else if (words.Contains("Food token", StringComparison.Ordinal))
            Assert.Equal(food + (doubled ? 2 : 1), Tokens(CardSubtype.Food));
        else if (words.Contains("Lander token", StringComparison.Ordinal))
            Assert.Equal(landers + (doubled ? 2 : 1), Tokens(CardSubtype.Lander));
        else if (words.Contains("draw a card", StringComparison.Ordinal))
        {
            Assert.Equal(hand + 1, you.Zones.Hand.Count);
            if (words.Contains("lose 1 life", StringComparison.Ordinal))
            {
                Assert.Equal(life - 1, you.LifeTotal);
                Assert.Equal(enemyLife, foe.LifeTotal);
            }
        }
        else if (words.Contains("+1/+1 counter", StringComparison.Ordinal))
            Assert.Equal(sourceLeaves && attacker == source ? 0 : counters + (doubled ? 2 : 1),
                attacker.Counters.Count(CounterType.PlusOnePlusOne));
        else if (words.Contains("for each attacking creature", StringComparison.Ordinal)
            || words.Contains("life equal to the number of attacking creatures", StringComparison.Ordinal))
            Assert.Equal(life + count, you.LifeTotal);
        else if (words.Contains(" life.", StringComparison.Ordinal) || words.Contains(" life ", StringComparison.Ordinal))
        {
            var gain = words.Contains("gain 2 life", StringComparison.Ordinal) ? 2 : 1;
            Assert.Equal(life + gain, you.LifeTotal);
            if (words.Contains("loses ", StringComparison.Ordinal) || words.Contains("damage to that player", StringComparison.Ordinal))
                Assert.Equal(enemyLife - gain, foe.LifeTotal);
        }
        else if (words.Contains("number of creatures you control", StringComparison.Ordinal))
            Assert.Equal(power + controlled - (sourceLeaves && livingSource ? 1 : 0), attacker.GetEffectivePower());
        else if (words.Contains("for each other creature you control", StringComparison.Ordinal))
            Assert.Equal(power + controlled - 1, attacker.GetEffectivePower());
        else if (countsCardTypes)
        {
            Assert.Equal(power + 3, attacker.GetEffectivePower());
            Assert.Equal(toughness + 3, attacker.GetEffectiveToughness());
        }
        else
        {
            Assert.True(changes.Power != 0 || changes.Toughness != 0 || changes.Keywords.Length > 0, line);
            foreach (var (creature, observe) in check)
                observe(sourceLeaves && creature == source ? 0 : 1);
            if (!sourceLeaves && words.Contains("Untap it", StringComparison.Ordinal)) Assert.False(attacker.IsTapped);
            if (groupChanges) Assert.Equal(standingPower, standing.GetEffectivePower());
        }

        static int Creatures(Majik.Core.Players.Player player) => player.Zones.Battlefield.CardsView.Creatures().Count();

        int Tokens(CardSubtype subtype) => you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(subtype));
    }
}
