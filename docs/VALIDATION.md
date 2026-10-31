# Validation — 2026-10-31

SDK: .NET8.0.425. PostgreSQL: isolated ancient_game_test on loopback55432.
Full worktree run:443 passed,0 failed,0 skipped. Build:0 warnings,0 errors.
Prepared Git source snapshot tested separately from unrelated uncommitted files:443 passed,0 failed,0 skipped. It was restored from cached packages without a network feed, without appsettings or private credentials; input workbooks were passed explicitly. An earlier snapshot run exposed missing source paths/registry; those dependencies were corrected before this successful run.

## Reproduce

Use the .NET8 SDK selected by global.json; on this Mac it is /Users/yarul/.dotnet/dotnet.
The source workbooks are inputs, not committed documents. Set these paths explicitly on another checkout:

```sh
export ANCIENT_CITY_XLSX='/path/to/Города.xlsx'
export ANCIENT_MOB_XLSX='/path/to/характеристики мобы.xlsx'
export ANCIENT_HERO_XLSX='/path/to/стройка_ресурсы_производство_05_июля_26.xlsx'
```

Start ONLY the isolated test PostgreSQL with scripts/test-db.sh up, then use scripts/test-db.sh test or export its printed test connection and run dotnet test AncientServer.sln. Never substitute a working/production connection. The fixture verifies the external database comment before any migrations/reset.

Content/source-hashes.v1.json contains only source filenames and SHA-256 fingerprints, not private home paths or secret settings. Integration tests migrate/reset only the marked test DB. Missing workbook inputs or missing test connection produce explicit skipped tests; a partial run must not be reported as a full pass.

Current full-run TRX artifacts are kept in the local conversation outputs/review-tests folder, not in Git. Real HTTP JWT middleware, Unity, deployment and production load were not exercised. See DEVELOPMENT-STAGES-1-3.md for scope and open data questions.

## D08 caster completion 2026-10-31
Latest complete suite after Sorcerer/Healer:454passed,0failed,0skipped. Build0warnings/0errors. Source verification explicitly sets ANCIENT_HERO_STATS_XLSX to the authorized original stats workbook; original SHA256 unchanged. Tests cover all250levels,4rarities and12stars for both added classes, using cached base cells and source star formulas/coefficient table. Test database remains loopback55432. See D08-CASTERS.md.
