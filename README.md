# Azure DevOps MCP Server

MCP server for Azure DevOps with read and controlled write operations across repositories, pull requests, work items, and pipelines.

## Features

- Structured JSON response envelope for all tools.
- Read tools across core Azure DevOps domains.
- Safe-by-default write tools with explicit runtime gating.
- PAT-based auth with startup validation.
- Resilient API client with retries, timeout, and typed error mapping.
- Paging defaults (`top=50`, max `200`) and continuation token metadata.
- Optional legacy text output for compatibility (`AZDO_LEGACY_TEXT_OUTPUT=true`).

## Required Environment Variables

- `AZDO_ORG`: Azure DevOps organization name.
- `AZDO_PAT`: Personal Access Token with required scopes.

## Optional Environment Variables

- `AZDO_REQUEST_TIMEOUT_SECONDS` (default `30`)
- `AZDO_MAX_RETRIES` (default `3`)
- `AZDO_RETRY_BASE_DELAY_MS` (default `250`)
- `AZDO_MAX_FILE_CONTENT_BYTES` (default `200000`)
- `AZDO_LEGACY_TEXT_OUTPUT` (default `false`)
- `AZDO_ENABLE_WRITE_TOOLS` (default `false`)
- `AZDO_WRITE_PROJECT_ALLOWLIST` (comma-separated project names)

## Tool Catalog

Compatibility tools (existing names):
- `ListProjects`
- `ListRepositories`
- `ListBranches`
- `ListItems`
- `GetFileContent`

Repository tools:
- `ListCommits`
- `GetCommit`
- `CreateRepository` (write)
- `CreateInitialCommit` (write)
- `CreateRepositoryWithInitialCommit` (write)
- `SetDefaultBranch` (write)
- `CreateBranch` (write)

Pull request tools:
- `ListPullRequests`
- `GetPullRequest`
- `ListPullRequestThreads`
- `AddPullRequestComment` (write)

Work item tools:
- `GetWorkItem`
- `QueryWorkItems`
- `GetWorkItemRelations`
- `CreateWorkItem` (write)

Pipeline tools:
- `ListPipelines`
- `ListPipelineRuns`
- `GetPipelineRun`
- `QueuePipelineRun` (write)

## Write Tool Safety Model

Write tools execute only when all checks pass:
- `confirm=true` on the tool call.
- `AZDO_ENABLE_WRITE_TOOLS=true`.
- target project is in `AZDO_WRITE_PROJECT_ALLOWLIST`.

When blocked, tools return `ok=false` with error code `policy_denied` and reason details.

Optional `idempotencyKey` is accepted by write tools, sent as `Idempotency-Key` header, and echoed in response metadata.

## Repository Bootstrap File Input

`CreateInitialCommit` and `CreateRepositoryWithInitialCommit` accept `RepositoryFileInput` items:

```json
{
  "path": "/README.md",
  "content": "# repo",
  "contentBase64": null,
  "contentType": null,
  "overwrite": false
}
```

Rules:
- `path` is required and must start with `/`.
- Exactly one of `content` or `contentBase64` must be provided.
- `content` is treated as UTF-8 text (`rawtext`).
- `contentBase64` is treated as binary-safe base64 (`base64encoded`).

## Response Format

All tools return:

```json
{
  "ok": true,
  "summary": "Retrieved 3 project(s).",
  "data": {},
  "errors": [],
  "meta": {
    "requestId": "...",
    "apiVersion": "7.1",
    "durationMs": 42,
    "paging": {
      "top": 50,
      "continuationToken": null,
      "hasMore": false
    }
  }
}
```

On failures, `ok=false` and `errors` can include:
- `validation_error`
- `policy_denied`
- `auth_failed`
- `not_found`
- `rate_limited`
- `upstream_error`
- `request_failed`
- `internal_error`

## Security Notes

- Do not commit plaintext PAT values in config files.
- Prefer environment-variable injection for local MCP config.
- Rotate PAT tokens before enabling write tools in shared environments.

## Write Examples

Create repository only:

```json
{
  "project": "MyProject",
  "name": "new-repo",
  "confirm": true
}
```

Create repository with initial commit:

```json
{
  "project": "MyProject",
  "name": "new-repo",
  "branchRef": "refs/heads/main",
  "commitMessage": "Initial commit",
  "includeReadme": true,
  "gitignoreTemplate": "dotnet",
  "licenseKind": "MIT",
  "confirm": true
}
```

Create branch from main:

```json
{
  "project": "MyProject",
  "repository": "new-repo",
  "newBranchRef": "refs/heads/feature/demo",
  "fromRef": "refs/heads/main",
  "confirm": true
}
```

## Run

```bash
dotnet build azure-devops.sln
dotnet run --project azure-devops.csproj
```

## Test

```bash
dotnet test azure-devops.sln
```
