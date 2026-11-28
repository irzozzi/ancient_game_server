# Ancient Game server

Read `docs/ROADMAP-CURRENT.md` and `docs/SERVER-COMPLETION-20261128.md` first. Archive notes are historical evidence, not an active queue.

The owner authorized Codex implementation, review, tests, cleanup, commit and push on 28 November 2026. Do not restore the old Cline-only/deferred-push workflow from archived files. Do not message other chats without human authorization.

- Never read or print real signing keys, provider credentials, local appsettings, raw chat exports or database dumps into model context. Use environment configuration and `appsettings.Example.json`.
- Never operate on working PostgreSQL port 5432. Integration tests require a marked loopback database on 55432; HTTP demo checks use a separate synthetic database.
- Use .NET SDK 8 from `/Users/yarul/.dotnet/dotnet`. Build/test with `--no-restore -m:1 /nodeReuse:false`.
- Run database suites sequentially. `PostgresFixture` also takes a process-spanning advisory lease.
- Preserve city -> sorted player IDs -> guild lock order. Commands must be atomic, ownership checked and retry-safe. Persist deadlines and combat snapshots; never trust client-provided rewards, time, stats or owners.
- Keep workbook-derived values and explicitly provisional balance separate. Do not edit source XLSX files or claim imported values where defaults were used.
- Review all existing changes before inclusion. Do not force-push, rewrite shared history, delete player data or apply production migrations as part of a code push.
