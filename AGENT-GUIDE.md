# AGENTS.md — moncenter

> Canonical instructions for this repository, read by Claude Code, Codex and other
> agents. Keep it short: no file tree and no symbol index, they rot. Use `ls`, `grep`
> and the module docs instead.

MonCenter is a gaming-style DDC/CI control panel for external monitors on Linux, on top of
`ddcutil`. Licence: MIT. This repository is public: nothing private (credentials, host names,
internal paths) goes in.

## Layout

- `app/moncenter.py` (Python, PySide6) — runs `ddcutil`, parses its output, exposes the monitor to QML, tray and global shortcuts.
- `app/Main.qml` — the window: picture modes, input and audio, device info.
- `package/` — the KDE Plasma 6 panel widget with the same controls.
- `install.sh` — dependencies, DDC/CI access, per-user install and uninstall.

## Rules worth knowing

- MonCenter writes to monitor hardware. Show only what the monitor's capabilities report, and keep the input auto-revert: an input with no picture must not leave the user with a black screen.
- Only standard MCCS codes; vendor-only picture modes are not exposed.
- The installer is safe to re-run and never removes system packages.

## Gate

Run this before opening a pull request. CI runs the same checks.

```sh
just check   # ruff, shellcheck, the file-size gate, then tests/run.sh
```

## Testing

Every feature and fix starts with a failing test: write the test, run it and see it fail, then change the
code until it passes. CI (`scripts/require-tests.py`) fails a pull request that changes production code
without changing a test; for a change that cannot have one (a pure move, a comment), write
`[skip-tests: <reason>]` in the pull request description.

`tests/run.sh` needs no monitor: it covers the output parsers, loads `Main.qml` offscreen and
checks the installer. Add a parser test with real `ddcutil` output for every monitor quirk you
fix; say in the pull request which monitor you tried a change on, or why you could not.

## Workflow

- Work in a git worktree on a branch, never on `main`. Fetch and base the branch on the latest `origin/main`.
- `main` is protected: every change is a pull request with green CI. Never push to `main`.
- A large pull request (more than 200 changed lines without lockfiles, or more than 10 files) links an issue:
  `Closes #N`. Open the issue yourself when there is none, and also for a problem you find during other
  work or a request made in chat. CI checks it (`scripts/require-issue.py`); Dependabot is exempt.
- Open the pull request first, without auto-merge: `gh pr create --title "fix: what changed" --body-file body.md`.
  Run `/code-review` on it and fix the confirmed findings and push. Then mark the review done with a
  comment that names the current head:
  `gh pr comment <url> --body "<!-- code-review: done --> head $(git rev-parse HEAD): findings fixed"` (run from the branch's checkout, after the push).
  Only then turn auto-merge on: `gh pr merge --auto --squash`. If a session ends before that, the scheduled
  shared `dependabot-automerge.yml` (`ansromanov/ci-workflows`) arms a pull request whose owner's marker
  names its current head, or merges it at once when it is already mergeable; a new commit voids the marker.
  To hold a marked pull request, convert it to a draft (turning auto-merge off is not enough). Then handle the review-bot threads (`gh-pr-threads wait|list|resolve`) and follow
  `gh pr checks --watch`. Never merge by hand or with `--admin`. Small tasks of one subsystem go into one pull
  request (`Closes #A`, `Closes #B`). Dependabot's pull requests get auto-merge from
  `dependabot-automerge.yml`; the same workflow arms a marked pull request as the owner (`RELEASE_TOKEN`).
  The required check `code-review` (`.github/workflows/code-review.yml`, shared action) is green only when the marker names the current head.
- The review is the author's own `/code-review` and the marker comment above; no review bot gates merges.
- Commit messages and pull request titles are [Conventional Commits](https://www.conventionalcommits.org)
  (`feat:`, `fix:`, `docs:`, `refactor:`, `ci:`, `chore:`).
- Files stay at or below 800 lines (`scripts/check-file-size.py`). Split the file; never raise the limit.
- Update README.md in the same pull request as the behaviour.
- Releases are automatic except the decision to publish: `release-pr.yml` keeps the pull
  request `chore(release): vX.Y.Z` up to date once a day (03:00 UTC) and on demand (`gh workflow run
  release-pr.yml`), never on every merge (the version and the notes come from the Conventional Commits).
  Dispatch it only when a release is due (a security fix, a broken released version, a fix someone is
  waiting for, a deployment that needs the version) and say why in the run's summary or a comment.
  Only the owner merges it to publish. Never bump the version or write release notes by hand.
- Never commit secrets. CI scans for them; a finding is a blocker, not noise.
