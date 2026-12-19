# Gemini Helium on held-out set 2 (2026-12-19)

- Setup: `benchmarks/run.ps1 -Round <round> -Bench C:\bench\helium-20261219 -Arms skill,none -Models antigravity:gemini-helium:low
  -TaskName <task> -Step setup` for each round (task copy, kit snapshot, warehouses, empty run folders). Prompts: the Neon/Hydrogen
  prompt wording with the round and folder changed (`prompt-*-example.txt` are round h121901's). Each run was one T3 Code delegated
  task to Antigravity, model `gemini-helium`, thought level low; up to four at a time.
- Rounds: h121901 Regions, h121902 WideReport, h121903 Restart (repeat 1); h121911-h121913 (repeat 2); h121921-h121923 (repeat 3).
  Round h121901 ran first on its own (two runs), as a one-round trial; the other 16 runs followed about 80 minutes later.
- `h121921-geminiheliumlow-skill` (Regions, kit, repeat 3) wrote its whole project to `C:\bench\helium-20261219\h121921-geminiheliumlow_skill`
  (underscore typo) instead of its empty working folder. It used its own warehouse and touched no other run's folder. Counted;
  re-checked from that folder (`collect.py` FOLDER, `verify.py` second argument).
- The first version of `collect.py` ran `verify.py` while the first wave was still running. Only `h121903-geminiheliumlow-skill`
  had a project then; its own acceptance run ended at 07:37:18Z and the re-check started at 07:37:26Z, so they did not overlap.
  The others had no .ispac yet, so `verify.py` stopped before running anything. `collect.py` now takes the tags of finished runs.
- Times: T3 Code's `requestedAt` and `completedAt` for each delegated run (`harness-times.tsv`). On the Neon/Hydrogen runs these
  were a median 8 s longer than the first-to-last span of the Antigravity transcript.
- Usage: `set ANTIGRAVITY_BRAIN=<...\antigravity-acp\brain>` then `python -I collect.py [tag ...]` (writes helium-runs.csv).
