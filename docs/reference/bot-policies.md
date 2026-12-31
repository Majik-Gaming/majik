# Adding a bot policy

1. Add a class in its own file under `Majik.Core/Players/Agents/BotPolicies/` for shared behavior, or `Majik.Bot/BotPolicies/` for a client-only rule.
2. Inherit `TargetChoice`, `CastHold`, `ActivationCheck`, `XChoice`, `FutureCastValue`, or `CastSetup`. Copy `TokenCopyTargets.cs` for a first target rule.
3. Give a position for each decision path that uses it: the engine's bot, the client's bot, for targets also the client's `strategy` pass. Lower positions run first. Zero leaves the rule out of that path, so a rule for both bots needs both numbers. For targets and X the first answer wins and each number is used once: choose one between the rules it must come after and before, not the next round one. Checks, holds and values may share a number. Use `ranked` for an engine rule that needs candidates in score order.
4. Implement the one method. Targets and X pass with `null`. An empty target set or X of zero is an answer.
5. A cast hold can veto, an activation check can refuse or supply candidates outside the battlefield, and future value contributions add together. A cast setup can prefer one offered cast before the one the bot chose. Pre-attackers cast holds must all agree.
6. Read the decision's context and keep the class stateless. The build discovers the subclasses and roots them in the compiled lists.
7. Play the new case with both bots. The client has a prompt-level target pass, then a strategy pass with its own ranking and copy fallback. New targets of a spell copy ask only the strategy rules below 70.
8. Run `BotPolicyDispatchGuardTests` to check registration, position collisions, and policy state.
9. Bringing over a line written for the old chains: `.Where(a => X.WorthActivating(a, ctx))` in `HeuristicBotAgent` and its `case` in `LegalActionEnumerator` become one `ActivationCheck`, a line in `Holds` a `CastHold`, and `if (X.Pick(...) is { } picks) return picks` a `TargetChoice`.

`StaticSpellPrice` holds a tax while its price on the bot's own hand is more than its body and its price on the opponents' hands, estimated from their size and what they have shown.
`PlaySpellDiscountFirst` can sequence a permanent before a spell it discounts when the bot can fund both prices.
