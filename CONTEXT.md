# DesktopDisplayBoard — Domain Context

## Glossary

### Board
A user's personal task list — their Current tasks and Completed tasks. Every user has exactly one Board. A Board belongs to a single Owner.

### Owner
The Azure AD user whose Board a task lives on. Tasks have exactly one Owner at all times. Ownership does not transfer when a task is assigned — the sender retains a read-only Sent Receipt.

### Task
A unit of work with a Title, optional DueDate, a done/not-done state, a Privacy flag, and an AssignmentState. Tasks live on exactly one Board (the Owner's). The data model requires a server-assigned GUID (`Id`) to correlate tasks across users.

### AssignmentState
The lifecycle state of a Task with respect to assignment. One of:
- **None** — created by the Owner, never assigned
- **Sent** — Owner has pushed it to a Recipient; read-only on Owner's Board; appears as Incoming on Recipient's Board
- **Accepted** — Recipient accepted it; Owner's Board shows "accepted by [name]"; task is now active on Recipient's Board
- **Rejected** — Recipient rejected it; Recipient's copy is removed; Owner's Board shows "rejected by [name]" and task reverts to editable

### Sent Receipt
The read-only card that remains on the sender's Board after assignment. Shows AssignmentState (Sent / Accepted / Rejected) and the Recipient's display name. The sender cannot edit or reorder a Sent Receipt.

### Incoming Task
A Task that has arrived on a Recipient's Board but has not yet been accepted or rejected. Visually distinct from the Recipient's own tasks (different card style). Accepting moves it into the Recipient's Current list as a normal Task (with attribution). Rejecting removes it and notifies the sender.

### Attribution
The "from [Name] ↗" label shown on an Accepted Task on the Recipient's Board. Read-only metadata — never editable.

### Private Task
A Task flagged by its Owner as private (`IsPrivate = true`). Hidden from all Org Members' read-only Board views. Assignable tasks cannot be private (assigning requires the Recipient to see the task).

### Org
The set of Azure AD users within the same Microsoft 365 tenant. Membership is managed entirely by Azure AD — the app does not maintain its own user list. "Joining the org" means having an Azure AD account in the tenant.

### Presence
A coarse online/offline signal per Org Member. A user is considered **online** if their client has sent a heartbeat within the last 5 minutes. Shown as a green dot in the Org Sidebar. No fine-grained status (no "busy", "away", etc.).

### Org Sidebar
A panel within the widget listing all Org Members with their display name and Presence dot. Clicking a member opens a read-only view of their Board (Private Tasks are hidden). The sidebar is the entry point for both Board peeking and Task assignment.

### Assignment
The act of pushing a Task from your Board to an Org Member's Board. Changes the Task's AssignmentState to Sent on the Owner's Board and creates an Incoming Task on the Recipient's Board. Only non-private Tasks can be assigned.

### Widget
The WPF desktop application window. Always-on-top by default, toggleable via a pin icon in the header. Restores to the top-right of the primary screen on every startup. Minimisable to the taskbar.

### Connectivity State
The app is **online-only** — all writes require a live connection to the Azure backend. When disconnected, the widget displays a "reconnecting…" banner; the Board is read-only from cache. Internet-accessible (not LAN-only) via Azure App Service.

---

## Key Decisions (summary)

| Concern | Decision |
|---|---|
| Collaboration model | Assignment (C+A): own your board, push tasks, read-only peek at teammates |
| Identity & org membership | Azure AD / Microsoft 365 — zero onboarding beyond having a work account |
| Backend transport | Azure App Service + ASP.NET Core SignalR hub + Azure SQL |
| Offline behaviour | Online-only; read-only cache shown with reconnecting banner |
| Privacy | Public by default; per-task `IsPrivate` flag |
| Assigned task on sender's board | Stays as read-only Sent Receipt |
| Assigned task on recipient's board | Distinct Incoming card; explicit Accept / Reject; rejection notifies sender |
| Notifications | Windows toast (via `Microsoft.Toolkit.Uwp.Notifications`) + badge count on widget header |
| Window behaviour | Always-on-top by default; toggleable pin icon; startup position: top-right |
| Org Sidebar | Name + Presence dot; click to peek Board; click to assign |
