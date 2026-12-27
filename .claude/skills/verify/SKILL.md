---
name: verify
description: Vérifie un changement dans Cue avant de le terminer (build, tests, invariants, format, preuve à l'écran)
---

1. Bug : écrire d'abord un test qui échoue, puis corriger avec un diff minimal.
2. `powershell -File scripts/verify.ps1` doit être vert.
3. Changement visuel : `Cue.App.exe --preview <dossier>`, puis regarder les images. Ne prend pas le focus.
4. Clavier, crochet ou saisie : `Cue.App.exe --self-check <rapport.txt>`. Prend le clavier environ 20 s : demander avant.
5. Lecture d'une app : `Cue.App.exe --probe <rapport.txt>`. N'écrit aucun contenu, seulement des tailles.
6. Installer : arrêter Cue, `dotnet publish src/Cue.App -c Release -o dist --self-contained false`, puis relancer `dist\Cue.App.exe`.
