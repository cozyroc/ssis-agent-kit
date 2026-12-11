# Voided launches (repeats 2 and 3)

Eleven launches do not count. Each was rerun from a fresh run folder and a freshly created warehouse, with the same prompt;
the voided folders were kept aside, not reused. `tokens.py` keeps, for each tag, the Antigravity transcript that started
last (always the counted run) and lists the others as voided.

| Tag | When (UTC) | Why | What the voided launch had done |
|---|---|---|---|
| g121121, all four cells (CustomerSales, repeat 2) | 2026-12-11 ~09:07 | Setup bug: the task copy's `REQUIREMENTS-r2.md` pointed the acceptance command at repeat 1's task folder (`task-g121001`). The prompt and every other file were correct. | All four finished before the bug was found. Neon kit, Hydrogen kit and Neon no-kit reported passing. **Hydrogen no-kit failed** (28 of 33 checks after 17 minutes, 11 acceptance runs, stuck on the Aggregate settings). All four are voided because their acceptance command pointed at the wrong task folder; all four reruns passed. |
| g121135-geminihydrogen4low-none (Reconcile, no kit, repeat 3) | ~10:08 | Antigravity usage quota reached mid-run ("Individual quota reached ... Resets in 15m"). | Stopped partway; no result. |
| g121137-geminineon4low-skill, g121137-geminineon4low-none, g121137-geminihydrogen4low-skill (Regions, repeat 3) | ~10:08 | Same quota stop. | Stopped partway; no result. |
| g121137-geminihydrogen4low-skill, g121137-geminineon4low-none (second launches) | 10:25 | Relaunched a few seconds before the quota reset and refused at once. | Nothing: the run folders were still empty. |
| g121138-geminihydrogen4low-skill (WideReport, kit, repeat 3) | ~10:31 | Launched by mistake as a fifth concurrent run (the limit is four); cancelled within seconds. | Nothing written to the run folder. |

One counted run (g121132-geminihydrogen4low-none) once passed `--work-folder ...\g121132-geminihydrogen4low_none\accept`
(underscore typo) to the acceptance test, which created a sibling folder with the acceptance fixtures only. No other run's
folder was touched.
