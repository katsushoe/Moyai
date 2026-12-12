# ADR 0029: Repository creation through the Githubie owner route

Status: Accepted (2026-12-12 user request; CR-2026-09-24-repository-create from Hataori).

## Context

Hataori asked for a Moyai operation that creates a remote repository so that agents do not fall back to `gh` or direct API calls. Githubie provides `github_repository_create` (desktop approval as the authorization boundary, no repository-scoped assertion because the repository does not exist yet) and advertises `repository_create: true`. Moyai's owner route reads `github_provider_capabilities` for the target repository ID before every dispatch, but the ID passed to creation is by definition not registered yet, and Githubie up to 2.2.6.3 answers `repository_not_found` for it. Githubie is adding host-wide capabilities with `repository_registered: false` for a well-formed unregistered ID (CR-2026-12-12-provider-capabilities-before-create).

## Decision

Add `repository_create` (MCP) and `repository-create` (CLI) for a registered Project without a repository URL. Route only through a Githubie Provider that uses the owner route; when the Project has no Provider, use the configured owner-route Githubie Provider. Dispatch only when the capabilities for the new ID contain explicit booleans `repository_create: true` and `repository_registered: false`; otherwise return `provider_capability_missing` (capabilities unavailable for unregistered IDs) or `provider_repository_id_in_use` without dispatch. Forward the Githubie arguments exactly, with `visibility` defaulting to `private`; pass the Project's git author only together with `local_root`.

After success, record the repository URL, the Provider name actually used, the Provider repository ID and the optional source path on the Project in one optimistic-concurrency update with a `project_repository_created` event. Existing repository settings are never overwritten. Provider error codes are preserved; unknown outcomes are never retried.

## Alternatives

- Probe capabilities with another registered repository: rejected; it depends on an unrelated repository and fails when none is registered.
- Skip the capability check for creation: rejected; the owner route's guarantee is that every mutation is backed by an advertised capability and owner-authentication contract.
- Create the Project as part of the command: rejected; `project_ensure` already does this, and keeping the steps separate keeps failures distinguishable.

## Scope, security and operation

Changes cover the routing service, the Githubie owner contract, the MCP provider transport and response classification, the MCP tool, CLI help and tests. No database schema change. Buckettie and the legacy static route are unchanged and rejected. Live use requires the Githubie version that implements the capability change; until then the command returns `provider_capability_missing` without contacting GitHub.

## Validation and documentation

Tests cover exact argument forwarding and the private default, omission of unset optional values, capability gating (missing, non-boolean, registered, unregistered), preserved Provider error codes, single dispatch with unknown outcome, non-owner rejection, input validation, Project recording in one revision, and failure/unknown results leaving the Project unchanged. COMMANDS.md/ja describe the command.
