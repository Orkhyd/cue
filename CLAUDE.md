# Cue

- Vérifier : `powershell -File scripts/verify.ps1` (build, tests, invariants, format). Le hook `Stop` le lance après une modification de code.
- Les règles du projet sont des tests : `tests/Cue.Tests/InvariantTests.cs` (code source) et `RuleTests.cs` (comportement). Une règle qui compte devient un invariant, pas un commentaire ni une phrase ici.
- Checklist avant de terminer : skill `verify`.
