# Adding a bot policy

1. Add a class in its own file under `Majik.Core/Players/Agents/BotPolicies/` for shared behavior, or `Majik.Bot/BotPolicies/` for a client-only rule.
2. Inherit `TargetChoice`, `CastHold`, `ActivationCheck`, `XChoice`, or `FutureCastValue`. Copy `TokenCopyTargets.cs` for a first target rule.
3. Pick an unused position for each decision path that uses it. Lower positions run first. Zero leaves the rule out of that path. Use `ranked` for an engine rule that needs candidates in score order.
4. Implement the one method. Targets and X pass with `null`. An empty target set or X of zero is an answer.
5. A cast hold can veto, an activation check can refuse, and future value contributions add together. Pre-attackers cast holds must all agree.
6. Read the decision's context and keep the class stateless. The build discovers the subclasses and roots them in the compiled lists.
7. Play the new case with both bots. The client has a prompt-level target pass, then a strategy pass with its own ranking and copy fallback.
8. Run `BotPolicyDispatchGuardTests` to check registration, position collisions, and policy state.
