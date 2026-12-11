- Delta kit runs (rep2, both models): first acceptance failed because Ssis.YyyyMm returns yyyyMM, task wants yyyy-MM
- Void g121121 hyd-none attempt1 ran 17 min and FAILED (28/33) with 11 acceptance runs; Aggregate config. Voided only because of the prep path bug.

## Quota interruption (rep3)
- 2026-12-11 ~10:08Z: g121135-geminihydrogen4low-none run failed with "Antigravity quota reached" (infrastructure, not a model failure). Voided and rerun from a fresh folder/DB after the quota reset.
- Same quota stop also hit g121137-geminineon4low-skill and g121137-geminineon4low-none (both voided + reset). Antigravity said "Resets in ~15m30s" at ~10:08Z.
- g121137-geminihydrogen4low-skill also stopped by the quota; voided + reset.
- Reruns launched 10:25Z after the quota reset.
- g121138-geminihydrogen4low-skill first launch cancelled within seconds (accidentally a 5th concurrent run); voided + reset, relaunched when a slot freed.
- g121132-geminihydrogen4low-none: once ran acceptance with --work-folder ...\g121132-geminihydrogen4low_none\accept (underscore typo), creating a sibling folder holding only acceptance fixtures. No other run folder touched.
