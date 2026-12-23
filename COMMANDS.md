# Moyai Commands

## PR publication settings (development2.0.4.2)

`repository-settings-get` also returns Githubie's `pr_publication_source_branches` and `pull_request_routes` when present. Old Provider omission remains absent; an explicit empty array remains `[]`. Update via the same connected CLI/MCP settings operation, for example:

```powershell
moyaictl repository-settings-update --project Example --changes '{"pr_publication_source_branches":["docs/topic"],"pull_request_routes":[{"source_branch":"develop","destination_branch":"main"},{"source_branch":"docs/topic","destination_branch":"main"}]}'
```

Read current settings first and include all entries to retain: each supplied array is a full replacement; omission preserves, `[]` clears, null/invalid entries and duplicates reject. Preserve case and order. The publication-source list is independent of ordinary commit permissions; no old values are imported. Githubie requires both source-list membership and an allowed exact route, rejects protected sources, and denies publication for missing/empty permission lists. Buckettie rejects these fields. Existing authentication/capability and Provider approval remain required. The example does not authorize a live update. See [ADR0012](docs/adr/0012-repository-settings-consumer.md).

## Hosting branch protection (development2.0.3.0)

Use `branch-protection-get`, `branch-protection-update` and `branch-protection-delete` with registered `--project` and exact `--branch`. Update takes `--edit <JSON>` (snake_case fields, null preserves) and optional `--create-if-missing true`. Changes require Provider Desktop approval and Moyai audit; unknown results are never automatically replayed. See [hosting protection](docs/branch-protection.md).

## Runtime diagnostics (development 2.0.2.0)

Run `moyaictl runtime-diagnostics [--project <registered-name>]` or MCP `runtime_diagnostics`. See [runtime diagnostics and tray control](docs/runtime-diagnostics.md).


## PR read and merge (development2.0.1.0)

MCP `pull_request_get(project, pullRequestId)` and CLI `moyaictl pull-request-get --project Example --pull-request-id 42` return the actual Provider PR snapshot. `project` is a registered Moyai Project name; `pullRequestId` is a positive Int64, bounded to2147483647 by Githubie before dispatch. The current implementation enables Githubie only; Buckettie state routing remains disabled.

MCP `pull_request_merge(project, pullRequestId, strategy, expectedSourceCommit, message?)` corresponds to `moyaictl pull-request-merge --project Example --pull-request-id 42 --strategy merge --expected-source-commit <approved-full-40-hex-SHA>`. Require explicit user approval for that PR, strategy and SHA before calling. Strategy is required: repository_default (Provider null/default), merge, squash or rebase for Githubie. Common fast_forward is explicitly refused; no substitution is made. SHA hex case and nonblank optional message are preserved; omitted/null message retains Provider defaults, blank is rejected.

Both routes require explicit capabilities and authenticated Provider access. Merge reads current PR state first and rejects source mismatch, draft/unavailable draft metadata and closed-unmerged state without mutation. An authenticated already-merged snapshot is an observation with no new merge request. Result fields are ok/operation/project/provider/pullRequest/error; snapshot includes id/url/state/sourceBranch/destinationBranch/sourceCommit/mergeCommit/draft (explicit null when unavailable). Errors include code/outcome/retryable/suggestedAction/correlationId/providerDetail. pending/unknown is never success and retryable is false. Use a separate authenticated get to reconcile; merge is never automatically replayed, including on assertion expiry. CLI failures use exit1. Installed older binaries and current scopes are unchanged by local publishing. See [ADR0018](docs/adr/0018-provider-pull-request-merge.md).

## MCP command client

Windows builds and packages include `moyaimcp.exe`, an executable alias of `moyaictl.exe` using the same CLI assembly and dependencies. Use `moyaimcp repository-status --project <registered-name>` to call the current user's running host. The sole configuration is `<INSTALLFOLDER>\config\moyai.json`. Optional `--config` before or after the command accepts only that same normalized path; other paths are rejected. The file's `serverUrl` selects that user's endpoint. `commands` queries tool schemas. `--help` and `--version` return local help and CLI version without loading a configuration; `version` queries the host version.

Both names preserve business commands, Project selection, approval, audit, output and exit codes. `Moyai.Mcp.exe` runs in the logged-on user's session. `host start|stop|restart|status` manages its process through a current-user-only named pipe. `autostart enable|disable|status` manages logon startup, a per-user Task Scheduler task, separately; neither setting changes the other. Keep the alias beside the packaged CLI files. See [ADR0017](docs/adr/0017-mcp-command-client-alias.md) and [ADR0019](docs/adr/0019-user-session-mcp-host.md).

## Diff remote selection (development)

MCP `repository_diff(project)` / CLI `moyaictl repository-diff --project <name>` keep the same inputs. Buckettie can receive the Project's exact configured nonblank gitRemoteName after the supported remote-resolution capability is confirmed; caller-supplied remote/credentials are not added. Unsupported/failed capability preserves omission compatibility. Provider missing/ambiguous/mismatched-remote errors are preserved without origin fallback. Japanese/BOM/newline/multiple-hunk diff text is unchanged; this is local HEAD diff, not remote-branch comparison. Githubie Diff forwarding is not enabled. No fetch/push/config changes. Live acceptance and installation remain separate. See [ADR0016](docs/adr/0016-buckettie-diff-remote.md).

## Pull request creation (development)

MCP `pull_request_create(project, sourceBranch, destinationBranch, title, description, draft)` corresponds to `moyaictl pull-request-create --project Example --source-branch docs/proposal --destination-branch main --title "Docs update" --description "" --draft true`. All six inputs are required. Branches must be literal names; title is nonblank and at most255 characters without controls; description allows empty text, up to32768 characters without NUL. Draft is an explicit boolean. No develop/main/HEAD defaults.

Githubie maps to `github_pr_create` (`source_branch/destination_branch`), Buckettie to `bitbucket_pr_create` (`sourceBranch/destinationBranch`). Require explicit PR capability, exact dedicated PR assertion scope, mapped Repository/Project identity and Provider-approved route; Buckettie requires Moyai mode. Generic read/commit/push scope and legacy tokens are insufficient. No route edits, push, merge or fallback are performed.

Success returns `ok/operation/project/provider/pullRequest`. Example common data: `{"id":7,"title":"Docs update","sourceBranch":"docs/proposal","destinationBranch":"main","draft":null,"state":"open"}`, with nullable url/description. Githubie's absent draft remains explicit null; Buckettie reports its value. Errors return code/outcome/suggestedAction/providerDetail: e.g. `project_not_found`, `pull_request_invalid`, `provider_capability_missing`, `auth_scope_denied`, `pull_request_route_not_allowed`. CLI business failure exits1. Unknown outcome requires separate Provider PR inspection before another create; do not replay. Capability agreement, installed version and real external acceptance are separate. See [ADR0015](docs/adr/0015-provider-pull-request-create.md).

## Local branch creation (development)

MCP `branch_create_local(project, branch, source)` and CLI `moyaictl branch-create-local --project <name> --branch <new-local-branch> --source <local-branch|tag|full-SHA>` create without checkout. All arguments are required: `project` selects a registered Project, `branch` names the new local branch, `source` is a literal local branch/tag or full40-hex commit SHA. Example: `moyaictl branch-create-local --project Example --branch docs/proposal --source v1.0.1.0`. No implicit HEAD, revision expressions, fetch/push, remote branch creation or settings update.

Requires Githubie's explicit `data.local_branch_create=true` and exact `github_local_branch_create: [repository.branch.write]` assertion authorization. Buckettie and legacy routes are unsupported; never fall back to remote `branch_create`. Provider enforces allowlist/policy/approval, clean tree, no unresolved conflicts, source existence and target nonexistence. Only the new local ref changes, not HEAD/current branch, upstream, commits, remote refs or index/worktree.

Result: `RepositoryProviderResult` (`ok`, `operation`, `output`, `errorCode`, `errorMessage`, `resultUnknown`). Success example: `ok=true`, `operation=branch_create_local`; JSON string `output` retains Githubie `data.name/source/current_branch/head_sha`. Failure examples: pre-dispatch `provider_capability_missing` or preserved Provider `working_tree_dirty`, `unresolved_conflicts`, `branch_source_not_found`, `local_branch_already_exists`, `invalid_ref`. CLI failure exits1. Unknown post-dispatch outcome requires separate Provider-supported local-ref inspection, not replay. Source implementation does not establish installed capability or real-Provider acceptance. See [ADR0014](docs/adr/0014-provider-local-branch-create.md).

## Repository create (2.1.3.0)

MCP `repository_create(project, repositoryId, owner, name, visibility?, description?, localRoot?, developBranch?, mainBranch?)` and CLI `moyaictl repository-create --project <name> --repository-id <new-Githubie-ID> --owner <user|org> --name <repo> [--visibility private|public] [--description <text>] [--local-root <absolute-path>] [--develop-branch <name>] [--main-branch <name>]` create a new GitHub repository through Githubie's `github_repository_create`. Githubie shows a desktop approval prompt on the host; the repository is private unless `public` is given. Example: `moyaictl project-ensure --name Example` then `moyaictl repository-create --project Example --repository-id example --owner katsushoe --name Example --local-root E:\Workspace\Projects\Example`.

The Project must already be registered (use `project_ensure` first; a Project that is not registered returns `project_not_found`) and must not have a repository URL (`project_repository_already_configured`, nothing is sent). Only the Githubie owner route is used; Buckettie and the legacy static route are rejected before dispatch. Moyai requires Githubie's explicit `data.repository_create=true` and `data.repository_registered=false` for the new ID (Githubie 2.2.6.4 or later). `repositoryId` must start with an ASCII letter and contain only ASCII letters and digits (up to 128 characters); other IDs return `repository_create_invalid` without dispatch. A Githubie that cannot report capabilities for an unregistered ID returns `provider_capability_missing`, and an ID that is already registered returns `provider_repository_id_in_use`, both without dispatch. With `localRoot`, Githubie sets `origin` on that existing local repository and registers it; push the history separately with `repository_push`.

On success Moyai records `repositoryUrl` (`https://github.com/<owner>/<name>.git`), the Githubie Provider that was used, the Provider repository ID and, if given, `sourcePath` on the Project in one revision (`project_repository_created` event). Provider errors keep their codes: `repository_already_exists`, `permission_denied`, `authentication_failed`, `approval_denied`, `remote_already_configured`, `token_unavailable`. If the repository was created but the Project could not be updated, the result is `project_update_failed`: do not create it again; set the values with `project_configure` and `project_provider_repository_set`. If `resultUnknown` is true, check GitHub before another request; Moyai never retries. See [ADR0029](docs/adr/0029-provider-repository-create.md).

## Repository description (2.1.5.0)

MCP `repository_description_get(project)` / `repository_description_update(project, description)` and CLI `moyaictl repository-description-get --project <name>` / `moyaictl repository-description-update --project <name> --description <text>` read and replace the GitHub repository Description through Githubie's `github_repository_description_get` / `github_repository_description_update`. Example: `moyaictl repository-description-update --project Example --description "Example service"`.

Result: `RepositoryDescriptionResult` (`ok`, `operation`, `project`, `provider`, `repository` = `owner`/`name`/`defaultBranch`/`description`, `error` = `code`/`outcome`/`retryable`/`suggestedAction`). `description=""` clears the Description (the result then shows `null`). More than 350 characters or control characters such as line breaks return `repository_description_invalid` without dispatch. Only the Githubie owner route is used, and only when Githubie lists both tools in its owner `operations`; Buckettie, the legacy static route and other Githubie setups return `provider_capability_missing` (`suggestedAction=use_supported_provider`) without dispatch, and Moyai never falls back to another route. Provider errors keep their codes. If an update's result is lost, or the returned Description differs from the requested one, `outcome` is `unknown`: read with `repository_description_get` before another update; Moyai never retries.

## Repository topics (2.1.6.0)

MCP `repository_topics_get(project)` / `repository_topics_update(project, topics[])` and CLI `moyaictl repository-topics-get --project <name>` / `moyaictl repository-topics-update --project <name> --topics <topic1,topic2,...>` read and replace the GitHub repository Topics (the labels in the About box) through Githubie's `github_repository_topics_get` / `github_repository_topics_update`. Example: `moyaictl repository-topics-update --project Example --topics csharp,windows`.

The update replaces the whole list; an empty array (CLI `--topics ""`) removes all Topics. At most 20 unique topics of 1-50 lowercase letters, digits or hyphens, each starting with a letter or digit; other input returns `repository_topics_invalid` without dispatch. Result: `RepositoryTopicsResult` (`ok`, `operation`, `project`, `provider`, `repository` = `owner`/`name`/`topics`, `error` as for the Description). Only the Githubie owner route is used, and only when Githubie reports `repository_topics=true` and lists the tool in its owner `operations` (Githubie 2.2.7.0 or later); Buckettie, the legacy static route and older Githubie versions return `provider_capability_missing` (`suggestedAction=use_supported_provider`) without dispatch. Provider errors keep their codes. If an update's result is lost, or the returned Topics differ from the requested ones (the order is ignored), `outcome` is `unknown`: read with `repository_topics_get` before another update; Moyai never retries.

## Local merge (2.1.1.0)

MCP `repository_merge(project, branch, expectedHead, sourceKind, source, expectedSourceSha, fastForward, message?, resolutions?)` and CLI `moyaictl repository-merge --project <name> --branch <current-branch> --expected-head <full-SHA> --source-kind <branch|remote_branch|tag|commit> --source <name|full-SHA> --expected-source-sha <full-SHA> --fast-forward <allow|never|only> [--message <text>] [--resolutions <JSON-array>]` merge an explicit source into the currently checked-out local branch through Githubie. Nothing is pushed. Example: `moyaictl repository-merge --project Example --branch develop --expected-head <40-hex> --source-kind remote_branch --source origin/main --expected-source-sha <40-hex> --fast-forward never`.

Requires Githubie's explicit `data.repository_merge=true` and `repository.commit` authorization. Buckettie and legacy routes return `provider_capability_missing` or `auth_scope_denied` without contacting the Provider. A conflict changes nothing and returns `merge_conflict` with the conflicted paths in the error detail (`candidates`). To commit, repeat the request with `resolutions` for every conflicted path, for example `[{"path":"README.md","choice":"source"}]`, or `choice` `content` with the full resolved text in `content`. Protected branches are rejected. If `resultUnknown` is true, read `repository_status` before sending another request; Moyai never retries automatically.

## Local branch switch (development1.3.12.0)

MCP `branch_switch(project, branch)` and CLI `moyaictl branch-switch --project <name> --branch <existing-local-branch>` switch through the registered Provider. Project identity, mapped Repository ID and URL remain unchanged; gitDefaultBranch is not updated. The Tool is destructive and requires an explicit capability plus repository.branch.write on github_branch_switch or buckettie_branch_switch. Buckettie must use Moyai integration mode. Legacy is rejected.

No fetch, remote checkout, creation, source or remote argument is added. Provider checks local branch existence/ref/policy and dirty-tree safety. Same-branch no-op follows Provider policy. Existing RepositoryProviderResult.output keeps the Provider JSON: Githubie before/after in data.previous_branch/current_branch; Buckettie in data.branch_switch (plus switched). Preserve working_tree_dirty, branch_not_found, invalid_ref, Buckettie branch_switch_invalid_ref and policy codes. If resultUnknown=true, read repository status before another request; no automatic replay. Installed operation availability/scopes and disposable real-Provider acceptance are separate. See [ADR0013](docs/adr/0013-provider-branch-switch.md).

## Repository settings (development1.3.11.0)

Githubie extension (development): `changes` also accepts `local_commit_branches`, an exact replacement string array. Example: `moyaictl repository-settings-update --project Example --changes '{"local_commit_branches":["codex/docs-main-v1010","develop"]}'`. Read the current list and retain desired existing entries; omission preserves, `[]` clears, and null/wrong-type/blank elements are rejected. This controls local commits, not push or PR routes. GET exposes the optional property only when Githubie returns it; absent and empty are distinct. Buckettie rejects this update field and retains the eight common settings. Existing Project-bound write scope and Provider approval are mandatory. Implementation does not change installed permissions or authorize the example update. See the extension in [ADR0012](docs/adr/0012-repository-settings-consumer.md).

MCP `repository_settings_get(project)` / `repository_settings_update(project, changes)` have CLI counterparts `moyaictl repository-settings-get --project <name>` and `moyaictl repository-settings-update --project <name> --changes '<JSON object>'` (plus `--config` as needed). Example changes: `{"commit_author_name":"Test Author","commit_author_email":"test@example.invalid"}`. CLI connects to the service, never the DB.

Agreed Githubie and Buckettie routing is implemented; runtime enablement and live acceptance are separate. Exact capability flags and assertion scopes are required; Buckettie requires Moyai integration mode even for get. Get returns eight common registered settings plus the optional Githubie extension above, with null authors when unset. Update accepts only specified fields; omission preserves, false is explicit, arrays replace. Reject empty changes, unknown/null/wrong-type fields and incomplete/invalid author pairs. Buckettie's extra `pull_request_routes` is outside these eight fields. Policy validation and human approval remain Provider-owned. The typed result exposes ok/operation/project/provider/settings/changedFields/approved/error, with provider identifying githubie or buckettie on success, never raw Provider output. Errors retain auth/capability/settings codes and safe correlation IDs. Update success requires approved=true. Unknown transport/save outcomes return error.outcome=unknown and require a separate get before another update; no automatic update retry. No local Git/config changes or direct/legacy fallback. See [ADR0012](docs/adr/0012-repository-settings-consumer.md).

[English](COMMANDS.md) | [日本語](COMMANDS.ja.md)

Local MCP registration management: `configure codex|claude [--profile <path>] [--config <path>]`, `unconfigure codex|claude [--profile <path>]`; recovery: `client-transaction codex|claude --phase rollback|commit [--profile <path>]`. `--transaction` retains rollback state for MSI. These are installation commands, not service business tools. See [MCP setup](MCP_SETUP.md#installer-client-registration).

This document is the public command contract for `moyaictl.exe`. MCP tools use the same operation names with underscores. MCP also exposes `list_projects` as the AI-oriented alias of `project_list`; `project-list` is the corresponding CLI operation.

## Service connection and management

All business commands, including `version`, connect to the service. Only `<INSTALLFOLDER>\config\moyai.json` supplies JSON settings; `--config` cannot select another file. `commands` returns the running service's commands and input schemas. `help` works offline.

Host commands are `host start|stop|restart|status`; autostart commands are `autostart enable|disable|status`. `profile-init` initializes the canonical configuration when absent and user-scoped runtime directories and enables autostart for a new profile, or always with `--autostart install` (the MSI passes it for a new installation; the default `preserve` keeps the current autostart choice). `profile-uninstall` removes only the product-owned startup entry; user data remains. The old `service` command family is no longer supported. Management commands do not execute business logic or access SQLite directly.

`host start` waits up to 60 seconds for readiness. A connected control response has its own 10-second limit. A timeout or a connection lost before the response does not establish that the host stopped: check `host status` before repeating a lifecycle command. `host restart` waits up to 15 seconds for the acknowledged process to exit and aborts without launching a replacement if exit is unconfirmed. See [ADR0019](docs/adr/0019-user-session-mcp-host.md).

## Command Groups

Provider authentication administration: `assertion-key-get --kid <id>` (MCP and CLI) returns public trust metadata only. Since 2.1.2.0 the key-changing commands `assertion-key-prepare`, `assertion-key-activate --kid <id> --trust-distribution-confirmed true [--overlap-seconds 86400]`, `assertion-key-revoke --kid <id>`, `assertion-protector-rotate` and `assertion-secret-rewrap` are CLI only: `moyaictl` sends them to the running host over the current-user control pipe, and they are not MCP tools ([ADR 0028](docs/adr/0028-cli-only-key-and-token-administration.md)). If the CLI reports `result_unknown`, check the key state with `assertion-key-get` before repeating. See [the operational contract](docs/specifications/provider-authentication-operations.md) for state transitions, failure codes, migration and trust distribution requirements.

| Group | Commands | Purpose |
| :--- | :--- | :--- |
| Project | `project-list`, `project-get`, `project-create`, `project-ensure`, `project-configure`, `project-rename`, `project-provider-repository-set`, `project-update`, `project-set-archived`, `project-overview`, `project-changes-since` | Project state and aggregate views |
| Work item | `work-item-list`, `work-item-get`, `work-item-create`, `work-item-update`, `work-item-set-deleted`, `work-item-transition`, `work-item-history`, `item-search` | Work tracking, history, and FTS5 search |
| Collaboration | `relation-add/remove/list`, `comment-add/list`, `task-link-add/remove/list`, `commit-link-add/remove/list` | Persistent WorkItem collaboration records |
| Repository | `repository-status`, `repository-diff`, `repository-commit`, `repository-push`, `repository-pull` | Provider-routed Git operations |
| Token | `token-issue`, `token-rotate`, `token-revoke` (CLI only), `token-cleanup` | Internal service authentication |
| Release | `release-create/get/list/update/transition/delete-draft`, `release-add/remove/list-items`, `release-add/remove/list-artifacts`, `release-prepare/mark-ready/publish/retry/withdraw`, `release-latest/overview` | Release state, contents, and publishing |
| Build | `build`, `build-start`, `build-get`, `build-list`, `build-artifacts`, `build-clean` | Tracked build execution and artifacts |
| Deployment | `deployment-target-get/update`, `deploy/start/get/list/status/retry/rollback` | Tracked Local and KelpieSSH deployment |

## Common Options

Repository business failures (`ok:false`) fail even when MCP `isError` is false/absent. The CLI returns exit `1` and a structured stderr error with the original failure payload in `error.message`. Invalid Repository responses return `provider_invalid_response`; `repository_not_found` becomes `provider_not_found`. Structured content is preferred, and an explicit failure in either structured or text JSON cannot become success. Existing non-envelope list/record/version results remain supported. See [response contract](docs/adr/0006-provider-result-failures.md).

Options use `--kebab-case`. Mutations require `--actor-type` and `--actor-name`; concurrency-protected mutations also require `--expected-revision`. Success is JSON on standard output with exit code `0`. Failure is JSON on standard error with exit code `1`, containing `command`, `summary`, `ok`, `fatal`, and `error`.

## Commands

Project name lookup, duplicate registration checks, and update targeting use ordinal case-insensitive comparison. The originally registered name casing remains canonical unless `project-rename` or `project-update` explicitly supplies a new name.

Each command below has the syntax, processing rule, and result contract. Returned Project or WorkItem fields reflect persisted SQLite state; list filters change inclusion, and mutation results contain the new `revision`.

### Project commands

- `project-list`: `project-list [--include-archived]`; returns all non-archived projects unless the flag is present. Example: `moyaictl.exe project-list`.
- `project-get`: `project-get --name <name>`; returns the persisted project or an error when absent. Example: `moyaictl.exe project-get --name Sample`.
- `project-create`: requires only `--name`; creates a Project without requiring a path or Repository. Execution settings are optional. Names must be unique.
- `project-ensure`: requires only `--name`; creates a missing Project or returns the existing one without changing settings, revision or archive state. Concurrent calls create one record and one creation event.
- `project-configure`: requires `--name --expected-revision`; optional `--source-path --install-path --repository-url --repository-provider --build-provider --deploy-mode` associate execution settings later. Omitted values are retained. Stale revisions are rejected. Create/ensure/configure accept optional `--actor-type --actor-name`, defaulting to `client`/`unspecified` (unavailable attribution, not authentication).
- `project-rename`: requires `--current-name --name --expected-revision`. Preserves ID, all settings, archive state, and related data; updates the name, timestamp, and revision and records `project_renamed`. Blank names, duplicate names, stale revisions, and missing projects fail without persistence. Same-name and case-only renames also advance the revision. Optional actors default to `client`/`unspecified`. MCP: `project_rename`. Example: `moyaictl.exe project-rename --current-name Sample --name NewName --expected-revision 1`.
- `project-update`: requires `--current-name --name --git-remote-name --expected-revision --actor-type --actor-name`; optional `--repository-url --repository-provider --description --build-config-json --git-user-name --git-user-email --git-default-branch`; updates and returns the project, rejecting stale revisions. A supplied URL with no Provider re-runs Provider inference; a supplied Provider changes routing explicitly.
- `project-set-archived`: requires `--name --expected-revision --archived --actor-type --actor-name`; archives or restores and returns the project.
- `project-overview`: requires `--project`; optional `--recent-limit` defaults to `10` and must be `1..100`; returns open WorkItem counts, blockers, latest stable release, planned release, and recent events.
- `project-changes-since`: requires `--project --since`; optional `--offset --limit` default to `0` and `50`; returns events strictly after the ISO 8601 timestamp in deterministic chronological order.

#### `project-provider-repository-set`

Purpose: set, update, or explicitly clear a Provider registration ID without renaming the Moyai Project. MCP tool: `project_provider_repository_set`.

Syntax: `moyaictl project-provider-repository-set --project <name> --expected-revision <revision> (--provider-repository-id <id> | --clear-mapping) [--actor-type <type>] [--actor-name <name>]`.

`project` selects an existing Project; `expectedRevision` is its current revision. `providerRepositoryId` must be a valid registration ID (see CONFIG). `clearMapping` defaults to false. Specify an ID or clear, never both. Optional actors default to `client` / `unspecified`, providing audit attribution rather than authentication.

Example: `moyaictl project-provider-repository-set --project Neon_SDK --expected-revision 1 --provider-repository-id neonsdk`. Read the actual revision from `project-get` before using this example; do not assume revision 1 for an existing Project. To clear the mapping: `moyaictl project-provider-repository-set --project Neon_SDK --expected-revision 2 --clear-mapping`.

The service saves the mapping and `project_provider_repository_set` audit event atomically, increments revision, and preserves UUID, name, other settings, archive state, and linked data. Results return the persisted Project with `providerRepositoryId` and the new revision; an explicit clear stores null and restores the legacy Project-name fallback. Example result fields: `{"name":"Neon_SDK","providerRepositoryId":"neonsdk","revision":2}` (the real result also includes the other Project fields).

Missing Project, stale revision, invalid ID, omitted ID without clear, or simultaneous ID/clear fails without persistence (CLI exit 1). The CLI connects to the service; it never modifies SQLite directly. The mapping does not create a Provider registration, alter credentials, or bypass Provider UUID/Repository URL validation. Live commit/push is not needed to verify this configuration operation.

### Work item commands

- `work-item-list`: `work-item-list --project <name> [--include-deleted]`; returns persisted items, excluding deleted items by default.
- `work-item-get`: requires `--project --key`; optional `--include-deleted`; returns one item or an error.
- `work-item-create`: requires `--project --type --title --actor-type --actor-name`; `type` is `Issue`, `Bug`, `ChangeRequest`, `Feature`, `Risk`, or `Decision`; creates an atomic project/type key and returns the item.
- `work-item-update`: requires `--project --key --title --priority --expected-revision --actor-type --actor-name`; optional `--description --severity --owner --metadata-json`; priority is `Low`, `Medium`, `High`, or `Critical`; severity is `Minor`, `Major`, or `Critical`; returns the updated item.
- `work-item-set-deleted`: requires `--project --key --expected-revision --deleted --actor-type --actor-name`; soft-deletes or restores and returns the item.
- `work-item-transition`: requires `--project --key --next-status --expected-revision --actor-type --actor-name`; applies the workflow for the item type and returns the item.
- `work-item-history`: requires `--project --key`; returns append-only audit events for the item and its collaboration records.
- `item-search`: requires `--project --query`; optional `--type --status --priority --owner --created-after --updated-after --offset --limit`; searches title, description, and Comment body through FTS5. Deleted WorkItems are excluded. Pagination defaults to offset `0`, limit `50`, with a maximum limit of `100`.

### Collaboration commands

- `relation-add`: requires `--project --source-key --target-key --relation --actor-type --actor-name`; returns the relation and warnings. Supported relations are `relates_to`, `depends_on`, `blocks`, `duplicates`, `caused_by`, `implements`, and `supersedes`. A `depends_on`/`blocks` cycle is saved with `relation_cycle_detected`; reverse `relates_to` duplicates are rejected.
- `relation-remove`: requires `--project --relation-id --actor-type --actor-name`; returns whether a relation was removed. `relation-list` requires `--project --key`.
- `comment-add`: requires `--project --key --body --actor-type --actor-name`; appends an immutable comment. `comment-list` requires `--project --key`.
- `task-link-add`: requires `--project --key --task-system --task-id --relation --actor-type --actor-name`; `hataori` is the standard task system. Remove uses `--project --link-id --actor-type --actor-name`; list uses `--project --key`.
- `commit-link-add`: requires `--project --key --commit-hash --relation --actor-type --actor-name`; relation is `implements`, `fixes`, or `relates_to`. Remove uses `--project --link-id --actor-type --actor-name`; list uses `--project --key`.

### Repository commands

- `repository-status`: `repository-status --project <name>`; returns Provider status.
- `repository-diff`: `repository-diff --project <name>`; returns Provider diff.
- `repository-commit`: requires `--project --message`; creates a Provider commit and returns Provider data.
- `repository-push`: `repository-push --project <name>`; publishes allowed commits and returns Provider data.
- `repository-pull`: `repository-pull --project <name>`; performs the Provider's allowed pull and returns Provider data.

### Token commands

`token-issue`, `token-rotate` and `token-revoke` are CLI only since 2.1.2.0. They run in the current user's host through the control pipe, so the secret is returned only to the CLI's standard output and never to an MCP client. The host must be running (`moyaictl host start`). `token-cleanup` remains available over MCP.

- `token-issue`: requires `--audience --scopes --actor-type --actor-name`; optional `--expires-at`; scopes are comma-separated; returns the newly issued secret once.
- `token-rotate`: same arguments as issue; invalidates the prior audience token and returns the replacement once.
- `token-revoke`: requires `--audience --actor-type --actor-name`; revokes the audience token and returns the lifecycle result.
- `token-cleanup`: requires `--actor-type --actor-name`; deletes expired tokens and returns the deleted count.

### Lifecycle commands

- `build` / `build-start`: require `--project --actor-type --actor-name`; optional `--configuration` defaults to `Release`. Repository Provider status supplies the source commit and dirty state; dirty standard builds are rejected before the configured Build Provider runs.
- `build-get`: requires `--project --build-id`. `build-list --project` returns newest first. `build-artifacts --project --build-id` returns immutable artifact metadata. `build-clean --project --actor-type --actor-name` invokes Provider cleanup while preserving Build and Artifact history.
- `release-create`: requires `--version --channel`; optional `--notes`; creates a draft release in Moyai.
- `release-get` / `release-list`: read Release state; `--include-deleted` includes soft-deleted rows.
- `release-update`: requires `--version --channel --expected-revision`; accepts `--tag-name --commit-hash --notes --planned-at`.
- `release-transition`: requires `--version --next-status --expected-revision` and follows the v1 Release workflow.
- `release-delete-draft`: requires `--project --version --expected-revision --actor-type --actor-name`; soft deletes a release that is still `draft` and records `release_deleted`. It never calls the repository Provider. Any other status is rejected with an error that names the current status and changes nothing; withdraw a released version with `release-withdraw` instead. The deleted row stays visible with `--include-deleted`, and the same version cannot be created again.
- `release-add-item`: requires `--project --version --work-item-key --relation --actor-type --actor-name`; relation is `includes`, `fixes`, `implements`, or `resolves`. Remove requires `--relation-id`; list requires `--project --version`.
- `release-add-artifact`: requires `--project --version --name --artifact-type --platform --architecture --file-name --actor-type --actor-name`; optional metadata is `--build-artifact-id --file-path --download-url --file-size --sha256 --signature-path --signature-url`. Remove requires `--artifact-id`; list requires `--project --version`. File content is not stored.
- `release-prepare` / `release-mark-ready`: require `--project --version --expected-revision --actor-type --actor-name` and move `planned -> preparing -> ready`.
- `release-publish`: requires the same options and explicit approval; persists `publishing` before calling the Provider, then records `released` or `failed`. Repeating an already released version is idempotent and does not call the Provider.
- `release-retry`: requires the same options and explicit approval; moves `failed -> ready`, queries the Provider for the version, and then creates an absent release or publishes an existing draft. A published release is reconciled as an idempotent success only when its version/tag, recorded commit, and artifacts match; mismatches return `provider_conflict` with the differing fields. `release-withdraw` withdraws a released version through the Provider and is idempotent after completion. See [ADR 0007](docs/adr/0007-provider-release-reconciliation.md).
- `release-latest --project` returns the latest released stable version by `released_at`. `release-overview --project --version` returns the Release, WorkItem relations, and artifact metadata.
- `release-publish`: requires `--project --version --actor-type --actor-name`; publishes an existing release.
- `release-withdraw`: requires the same options; withdraws an existing release.
- `release-retag`: requires `--project --tag-name --actor-type --actor-name` plus either `--version --expected-revision` or `--provider-release-id`, and explicit approval. Binds an existing GitHub release to another tag that already exists (Githubie 2.2.5.0 or later). With `--version`, Moyai finds the GitHub release by the record's current tag (or `v{version}`); if none has that tag, it looks for the one release named after the version (several such releases return `provider_conflict`). It updates the record's `tagName` after GitHub reports the new tag. With `--provider-release-id`, it retags that GitHub release, for example one left as `untagged-…`, and changes no record. A response bound to another tag returns `provider_tag_mismatch`; Bitbucket returns `provider_capability_missing`.
- `deployment-target-get`: requires `--project`. `deployment-target-update` requires `--project --name --mode --destination-path --expected-revision --actor-type --actor-name`; use revision `0` for first creation. Server mode also requires `--kelpie-target`, and optional `--config-json` never contains credentials.
- `deploy` / `deploy-start`: require `--project --build-id --artifact-id --actor-type --actor-name`; optional `--version` links a Release. Only a succeeded managed Build and its verified immutable Artifact are accepted.
- `deploy-get`, `deploy-status`: require `--project --deployment-id`; `deploy-list` requires `--project`. `deploy-retry` additionally requires `--artifact-id --actor-type --actor-name`. `deploy-rollback` requires actor options and records `rollback_failed` rather than hiding failure.

## Safety Notes

Review Provider targets before commit, push, pull, build, release, or deploy. `release-publish` and `deploy` require explicit approval for the exact target. Never place returned token secrets in logs, source, or documentation.

Moyai v1 models exactly one Repository as part of each Project. It has no independent `repository-register` or `repository-unregister` command; archive the Project to stop using the association.
# Repository branches

For explicit fixed-SHA PR source publication, use the dedicated [create/status commands](docs/pr-source-publication.md). Both connect to the same user host; create requires an explicit draft boolean and original operation UUID. Ordinary pull-request-create does not publish a source branch.

`branch_create` requires `project`, `branch`, and an explicit `source`. `source` must be a literal branch name or a full 40-character commit SHA. Moyai never substitutes `main`, `develop`, or the current `HEAD` when it is omitted.
`tag_create` likewise requires `project`, `tag`, and an explicit literal branch or full commit SHA `source`; Moyai forwards it unchanged when the Provider supports explicit tag sources.
# Repository stash delegation

The `repository_stash_push`, `repository_stash_list`, `repository_stash_apply`, and `repository_stash_drop` MCP tools delegate through the configured Repository Provider. `repository_stash_push` accepts an optional `paths` array of repository-relative paths; omitting it stashes all changes. Apply and drop require the full stash object ID returned by list/push. Assertion scopes are `repository.read` for listing and `repository.stash.write` for mutations.

CLI examples: `moyaictl repository-stash-push --project Buckettie --message "split changes" --paths "src/a.cs,docs/readme.md"`, `moyaictl repository-stash-list --project Buckettie`, `moyaictl repository-stash-apply --project Buckettie --stash-id <40-character-id>`, and `moyaictl repository-stash-drop --project Buckettie --stash-id <40-character-id>`. The `paths` CLI value is comma-separated; use MCP directly when a filename contains a comma.

`repository_commit_selected` forwards `expected_head` and a unified diff `patch` through the Provider, and runs only when Provider capabilities explicitly advertise support. Unselected working-tree changes remain; the Provider rejects the operation when staged changes exist.
