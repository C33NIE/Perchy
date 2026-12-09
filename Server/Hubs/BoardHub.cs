using DesktopDisplayBoard.Server.Data;
using DesktopDisplayBoard.Server.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace DesktopDisplayBoard.Server.Hubs;

[Authorize]
public class BoardHub(AppDbContext db) : Hub
{
    // Each user joins a personal group keyed by their Azure AD object ID.
    // The server pushes targeted events by calling Clients.Group(userId).
    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId();
        await Groups.AddToGroupAsync(Context.ConnectionId, userId);
        await base.OnConnectedAsync();
    }

    // Client calls this every 2 minutes to maintain presence.
    public async Task Heartbeat(string displayName)
    {
        var userId = GetUserId();
        var presence = await db.Presences.FindAsync(userId);

        if (presence is null)
        {
            presence = new UserPresence { UserId = userId, DisplayName = displayName };
            db.Presences.Add(presence);
        }
        else
        {
            presence.DisplayName = displayName;
            presence.LastHeartbeat = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();

        // Broadcast presence change to all connected clients
        await Clients.All.SendAsync("PresenceChanged", userId, displayName, true);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        // We don't immediately mark offline — the 5-minute heartbeat window handles that.
        await base.OnDisconnectedAsync(exception);
    }

    private string GetUserId() =>
        Context.User?.FindFirstValue("oid")
        ?? Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new HubException("Unauthenticated");
}
