# ADR 0002 — Shared team folder for task assignment (interim to ADR 0001)

**Status:** Accepted
**Date:** 2026-12-08

## Context

ADR 0001 plans an Azure backend (Azure AD + SignalR + Azure SQL). That needs an Azure subscription, a tenant app registration and a .NET 8 deployment before any team can use assignment, and none of that is set up yet. We want managers to be able to hand out tasks now.

## Decision

A team is a folder every member can read and write — a OneDrive/SharePoint/Google Drive shared folder or a network drive:

```
team.xml                 team name + manager ids
members/<userId>.xml     name + last seen (each person writes only their own file)
assignments/<id>.xml     a task a manager gave someone; the recipient updates its status
```

The client polls every 8 s and also uses a FileSystemWatcher, so on a local/network drive updates are near-instant and on cloud-synced folders they arrive as fast as the sync client delivers them. Writes go to a temp file then replace, with retries, so a half-synced file is never read.

Roles: the team creator is a manager; managers can promote others. Roles are trust-based (anyone with folder access could edit `team.xml`), which is fine for small teams that already share a folder.

## Consequences

- Works today with zero infrastructure or sign-in, and offline for personal tasks.
- Latency depends on the sync provider (seconds on a network drive, up to ~a minute on some cloud drives).
- No real access control beyond folder permissions.
- `TeamService` is the only place that knows about the folder layout, so the Azure backend in ADR 0001 can replace it later without touching the UI.
