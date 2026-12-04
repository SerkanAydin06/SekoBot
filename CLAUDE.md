# SekoBot (PARDUS)

Windows Forms bot (.NET 10, `net10.0-windows`) that reads the game's memory (read-only) and sends input.
`src/SekoBot` is the app, `tests/SekoBot.Tests` the xUnit tests. CI (`.github/workflows/build-windows.yml`)
tests every push and publishes the single-file EXE as the rolling `preview` release from `main`; running
copies update themselves from it, so **every push to `main` ships to every running bot**.

## Build and test

- `dotnet build tests/SekoBot.Tests/SekoBot.Tests.csproj -c Release` also builds on Linux
  (`EnableWindowsTargeting`); the tests themselves need Windows (CI runs them).
- `Directory.Build.props` sets `TreatWarningsAsErrors`: the code is warning-free; fix a new warning, don't
  suppress it.

## Code rules

- **Background work:** never `_ = SomethingAsync()` or `_ = Task.Run(...)`. Use `Background.Run` /
  `Background.Forget` (errors are reported) and `Background.SuperviseAsync` for loops that must keep
  running (restarted with backoff). Shut down with `Background.WaitToEnd`, not `try { t.Wait(); } catch { }`.
- **Timers and UI callbacks:** a timer's `Tick` (and anything posted to the UI thread) runs its work through
  `Background.Step` / `Background.StepAsync`: an error is told (deduplicated) and PARDUS keeps running instead of
  closing. The bot tick reports through `TickFaults` (keys released, bot stopped after 30 s of failures).
- **Processes:** start or look up processes with `Native.Processes` (every `Process` object is disposed).
- **Action outcomes:** read a `BotAction.Completion` with `.Ended()` / `.Sent()` (`Completions`), never
  `Task.Result`: the bot tick must not block or throw.
- **Exceptions:** no empty `catch { }`. Catch the exceptions the call documents. Where a failure must never
  propagate (startup, teardown, cosmetic Windows settings) a broad `catch (Exception ex)` is allowed with
  a comment saying why, and it must log: `Trouble.Tell` (shown to the user, deduplicated) or
  `Background.Quiet` (log file only).
- **Big files:** keep a file to one topic. Large classes are `partial` and split by topic
  (`MainForm.*.cs`, `BotEngine.*.cs`, `Brain.*.cs`, `GameWorld.*.cs`); add to the matching file or start a
  new one rather than growing `MainForm.cs` / `GameWorld.cs`.
- User-facing text is Turkish; code, comments and commit messages are English.

## Commit messages

The history must answer "what changed and why" without opening the diff. **Never** commit with a generic
subject such as `Güncelleme`, `Update`, `Fix`, `WIP` or `changes`.

- Subject: imperative, ≤ 72 characters, says what the change does
  (`Stop the Telegram loop from dying on one bad command`, not `Telegram fix`).
- Blank line, then a body for anything non-trivial: what was wrong or missing, why this approach, anything
  a reader could not guess (behaviour kept on purpose, risks, what was verified).
- One logical change per commit; refactors (moves, renames) separate from behaviour changes.
- When merging a pull request, prefer squash merge with a descriptive title over merge commits such as
  `Merge remote-tracking branch 'origin/main' into …`.

`.gitmessage` holds the template: `git config commit.template .gitmessage`.
