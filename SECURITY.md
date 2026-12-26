# Privacy and security

## Local data

QuotaPulse uses a dedicated directory in the current Windows user's local application data. The CLI stores its own authentication state under `%LOCALAPPDATA%\QuotaPulse\codex-profile` using its file credential store. Treat the entire directory as private, including backups. Do not sync it to a shared location or commit it to Git.

Settings, usage percentages, reset times, balances, notification history and diagnostics are stored in the parent QuotaPulse directory. These can reveal activity, subscription information and local paths. This app has no project-operated backend. The CLI connects to OpenAI for authentication and account data. Opening analytics launches your system browser.

Only use a trusted Codex installation. Check the executable resolved on your PATH or pass a trusted absolute executable using `--codex`. Never send a sign-in URL, code or credential to a maintainer.

## Removing local data

Quit the widget before managing its files. Remove any startup shortcut you created. If you want to remove local state, delete only your QuotaPulse application-data directory after deciding whether to keep your history. Removing files does not by itself revoke server-side sessions. This project never asks you to copy credentials from another Codex installation.

## Reporting

Use GitHub's private vulnerability reporting feature if the repository has it enabled. Otherwise open a minimal issue requesting a private contact method, without disclosing sensitive details. Do not attach profile directories, raw logs, personal usage history, real account screenshots or authentication responses. Use synthetic examples.

If a credential is exposed, revoke it through the relevant provider. Deleting it from the latest commit alone is not sufficient.
