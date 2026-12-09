# ADR 0001 — Azure-hosted backend with SignalR for real-time task sync

**Status:** Accepted  
**Date:** 2026-06-10

## Context

DesktopDisplayBoard needs to sync tasks between Org Members in real time: assigned tasks must appear on the Recipient's board instantly, and Presence dots must reflect live online state. The app targets remote workers — LAN-only solutions are ruled out.

Alternatives considered:
- **SharePoint / OneDrive via Graph API (polling):** No new infrastructure, but polling introduces 30–60s delays, making the Assignment feature feel broken. Rejected.
- **Peer-to-peer via Azure SignalR Relay (no server code):** Eliminates server logic but loses a durable store — tasks exist only in memory of connected clients. If both parties are offline simultaneously, tasks are lost. Rejected.
- **Self-hosted on-prem server:** Works on LAN but breaks remote/VPN scenarios without additional network configuration. Rejected.

## Decision

Deploy a small ASP.NET Core API + SignalR hub to Azure App Service (F1 free tier to start, upgradeable to B1 at ~$13/month). Task state persisted in Azure SQL (free serverless tier). Azure AD / Microsoft 365 used for identity — the backend validates Azure AD tokens on every request.

## Consequences

- Real-time push: assigned tasks and Accept/Reject state changes arrive on the recipient's widget within ~200ms.
- Heartbeat endpoint enables Presence — clients ping every 2 minutes.
- Connectivity required for writes; widget falls back to read-only cache when disconnected.
- Azure subscription required. Free tier sufficient for teams under ~15 concurrent users.
- The WPF client needs `Microsoft.AspNetCore.SignalR.Client` NuGet package and MSAL for Azure AD token acquisition.
