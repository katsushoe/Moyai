# ADR 0028: CLI-only key and token administration

Status: Accepted (2026-12-11 user request; Obsidian Moyai TODO "鍵管理Tool（activate／revoke等）のMCP公開範囲の見直し").

## Context

Moyai exposed the signing-key lifecycle (`assertion_key_prepare`, `assertion_key_activate`, `assertion_key_revoke`, `assertion_protector_rotate`, `assertion_secret_rewrap`) and the Provider service-token mutations (`token_issue`, `token_rotate`, `token_revoke`) as MCP tools. Any MCP client connected with the user's Bearer token, including an AI agent acting on instructions it read elsewhere, could therefore activate or revoke the signing key or mint a Provider token. These are rare operator actions whose effect reaches every Provider, and token secrets returned over MCP enter the AI conversation.

## Decision

Remove those eight tools from MCP and from the MCP-derived dynamic CLI. Keep the read-only `assertion_key_get` (public trust metadata only) and `token_cleanup` (deletes only expired tokens) on MCP.

Add the same eight operations as `moyaictl` commands (`token-issue`, `token-rotate`, `token-revoke`, `assertion-key-prepare`, `assertion-key-activate`, `assertion-key-revoke`, `assertion-protector-rotate`, `assertion-secret-rewrap`). The CLI sends them to the running host over the existing current-user-only control pipe (`PipeOptions.CurrentUserOnly`), not over HTTP, so an MCP connection or Bearer token cannot reach them. The host validates every option, rejects unknown options and commands before executing, and runs the existing `IAssertionAdministration` and `ServiceTokenLifecycleService` code; audit events and the activation confirmation (`--trust-distribution-confirmed true`) are unchanged.

The control pipe keeps its 10-second budget for `status` and `stop`. Administration commands extend both sides: the host allows 2 minutes, the CLI waits 150 seconds. If the response is lost after the command was sent, the CLI returns `result_unknown` and tells the operator to check key or token state before repeating; it never retries automatically. Typed failures are `invalid_argument`, `invalid_operation`, `administration_unavailable`, `administration_failed` (details only in the host log), and `host_not_running`.

## Alternatives

- Keep the MCP tools and require approval per call: rejected; an approval prompt does not keep token secrets out of the AI transcript, and Moyai has no approval UI of its own.
- Separate administration executable opening the database directly: rejected; it would bypass the running host's key protector state and could race its writes.
- Remove the operations entirely: rejected; key rotation and token migration still need an operator path.

## Scope, security and operation

Changes cover the MCP tool surface, the control-pipe request/response contract (optional `Options`, `Result`, `Message`), the host control service, the CLI, tests, and documentation. No database schema, Provider contract or assertion format changes. MCP clients that called the removed tools now get "unknown tool"; operators use `moyaictl` in the same Windows user session as the host. Token secrets are written only to the CLI's standard output and are not logged by the host.

## Validation and documentation

Tests confirm the eight tools are absent from MCP while `assertion_key_get` and `token_cleanup` remain, option validation rejects missing/unknown options before any mutation, token issue passes scopes through, and the control pipe returns results and typed errors without stopping the host. COMMANDS.md/ja and the provider authentication operations specification describe the CLI-only commands.
