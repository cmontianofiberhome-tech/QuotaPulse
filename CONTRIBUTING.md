# Contributing

Build on Windows x64 from a fresh checkout. Run `./tests/run.ps1` in PowerShell and describe which checks passed, any untested Windows behaviors and the user-visible change.

- Use fictional account data in fixtures. Do not publish any profile, cache, balance, login link or screenshot from a real account.
- Keep local state out of the source tree. Review new files individually rather than adding build directories.
- Use only documented App Server methods for quota data. Keep sign-in under the user's control.
- Include a regression check for changes to window selection, graph continuity, reset notifications or settings.
- For visual changes, inspect fixture previews at typical Windows scaling factors. Render tests are not proof of live shell integration.
- Never run a live login as part of a pull request or automated build.

The repository intentionally allows only source, tests, documentation and the Windows check workflow by default. Update the allowlist deliberately if an additional file type is necessary.
