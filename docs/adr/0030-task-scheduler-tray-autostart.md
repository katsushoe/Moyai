# ADR 0030: Tray autostart through Task Scheduler

Status: Accepted (2026-12-23 user request).

## Context

The tray was registered in the current user's `Run` registry key. Explorer processes that key at sign-in. On 2026-12-23 Explorer crashed at sign-in and the tray, and with it the MCP host, was not started.

## Decision

Register autostart as one Task Scheduler task per user, `Akatsukisoft.Moyai.Tray.<user SID>`, with a logon trigger for that user, an interactive token and least privilege. The Task Scheduler service starts it independently of Explorer. The task ignores further instances, has no execution time limit, runs on battery and uses normal priority; the Task Scheduler defaults would skip it on battery, stop it after 72 hours and lower its priority. Its access list gives the user full control, so a task registered by an elevated installer can still be changed from the tray.

The CLI, the tray menu and the MSI helper share `TrayAutostart` in `Moyai.Configuration`. Enabling registers the task and deletes the old `Run` value. An upgrade moves a `Run` value that starts this product's tray to the task; a value that the user turned off in Windows startup settings is deleted without creating a task. Installer rollback restores the previous task and `Run` value. Uninstallation removes only registrations that start this product's tray.

## Alternatives

- Keep `Run` and add the task as a second entry: rejected; two entries make the on/off state ambiguous.
- Startup folder: rejected; Explorer processes it as well.
- Windows Service: rejected by ADR 0019.

## Validation

Tests cover registration, migration, the user's disabled choice, ownership, rollback, and a real register/read/delete round trip under a separate task name.
